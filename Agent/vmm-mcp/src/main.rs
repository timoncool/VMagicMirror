//! A local, typed MCP adapter for the VMM bridge. No arbitrary dispatch, paths or OS input.
use rmcp::{
    ServiceExt,
    handler::server::wrapper::Parameters,
    schemars::{self, JsonSchema},
    tool, tool_router,
    transport::{
        stdio,
        streamable_http_server::{
            StreamableHttpServerConfig, StreamableHttpService, session::local::LocalSessionManager,
        },
    },
};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::{collections::BTreeMap, sync::Arc, time::Duration};

type Reply = Result<String, String>;
#[derive(Clone)]
struct Mirror {
    http: reqwest::Client,
    url: String,
    read_only: bool,
}
#[derive(Deserialize, JsonSchema)]
#[serde(deny_unknown_fields)]
struct Face {
    /// Preset keys Aa, Ih, Ou, Ee, Oh, Happy, Angry, Sad, Relaxed, Surprised, Blink or exact custom key names mapped to 0..1.
    keys: BTreeMap<String, f32>,
    fade: Option<f32>,
    replace: Option<bool>,
    override_mode: Option<bool>,
}
#[derive(Deserialize, JsonSchema)]
struct Look {
    /// camera, point, or release
    mode: String,
    x: Option<f32>,
    y: Option<f32>,
}
#[derive(Deserialize, Serialize, JsonSchema)]
#[serde(deny_unknown_fields)]
struct Hand {
    pos: [f32; 3],
    rot: [f32; 3],
    weight: f32,
}
#[derive(Deserialize, Serialize, JsonSchema)]
#[serde(deny_unknown_fields)]
struct Body {
    offset: [f32; 3],
    pitch: f32,
    yaw: f32,
    roll: f32,
}
#[derive(Deserialize, Serialize, JsonSchema)]
struct Finger {
    finger: u8,
    angle: f32,
}
#[derive(Deserialize, JsonSchema)]
#[serde(deny_unknown_fields)]
struct Pose {
    left: Option<Hand>,
    right: Option<Hand>,
    body: Option<Body>,
    fingers: Option<Vec<Finger>>,
    release_fingers: Option<bool>,
    fade: Option<f32>,
}
#[derive(Deserialize, JsonSchema)]
struct Camera {
    position: [f32; 3],
    rotation: [f32; 3],
}
#[derive(Deserialize, JsonSchema)]
struct Motion {
    /// Installed .vrma filename including extension, never a path.
    clip: String,
}
#[derive(Deserialize, JsonSchema)]
struct Switch {
    key: String,
    enabled: bool,
}
#[derive(Deserialize, JsonSchema)]
struct Level {
    key: String,
    value: i32,
}
const FLAGS: &[&str] = &[
    "EnableWaitMotion",
    "EnableVoiceBasedMotion",
    "EnableTwistBodyMotion",
    "EnableBodyLeanZ",
    "EnableShoulderMotionModify",
    "EnableHeadRotationBasedBlinkAdjust",
    "EnableLipSyncBasedBlinkAdjust",
    "AdjustLipSyncByVolume",
    "EnableEyeMotionDuringClipApplied",
    "EnableWebCamApplyBlink",
    "EnableWebCamApplyLipSync",
    "EnableWebCamQuickMotion",
    "HidVisibility",
    "ShadowEnable",
    "BloomEnable",
    "AmbientOcclusionEnable",
    "OutlineEffectEnable",
    "SetRimEnabled",
    "WindEnable",
    "SetDisableHdrAlways",
];
const LEVELS: &[(&str, i32, i32)] = &[
    ("SetMicrophoneSensitivity", -20, 30),
    ("SetSpineAngleOffset", -30, 30),
    ("ShoulderRotationOffset", -100, 100),
    ("SetTargetFramerate", 15, 120),
    ("SetKeyboardAndMouseMotionMode", -1, 3),
    ("LightYaw", -180, 180),
    ("LightPitch", -90, 90),
    ("WindYaw", -180, 180),
];
fn fade(v: Option<f32>) -> Result<f32, String> {
    let v = v.unwrap_or(0.18);
    if !(0.0..=10.0).contains(&v) {
        return Err("fade must be 0..10 s".into());
    }
    Ok(v)
}
fn clip(s: &str) -> bool {
    s.len() > 5
        && s.len() < 255
        && s.ends_with(".vrma")
        && !s.contains("..")
        && !s.contains(['/', '\\', ':'])
        && !s.chars().any(char::is_control)
}
impl Mirror {
    async fn rpc(&self, path: &str, payload: Option<Value>) -> Result<Value, String> {
        let url = format!("{}{path}", self.url);
        let req = match payload {
            None => self.http.get(url),
            Some(v) => {
                if self.read_only {
                    return Err("inspect profile: read only".into());
                }
                self.http.post(url).json(&v)
            }
        };
        let v: Value = req
            .send()
            .await
            .map_err(|_| "VMM bridge offline")?
            .error_for_status()
            .map_err(|_| "bridge request refused")?
            .json()
            .await
            .map_err(|_| "invalid bridge response")?;
        if v["state"] == "error" || v["error"].as_str().is_some_and(|s| !s.is_empty()) {
            return Err(v["error"].to_string());
        }
        Ok(v)
    }
    async fn cmd(&self, name: &str, s: String) -> Reply {
        self.rpc(
            "/command",
            Some(json!({"command":name,"type":"string","stringValue":s})),
        )
        .await
        .map(|v| v.to_string())
    }
    async fn expressions(&self) -> Result<BTreeMap<String, String>, String> {
        let result = self.rpc("/expressions", None).await?;
        let mut keys = BTreeMap::new();
        for item in result["output"]
            .as_str()
            .unwrap_or("")
            .split(" || ")
            .next()
            .unwrap_or("")
            .split(';')
        {
            if let Some((lhs, value)) = item.split_once('=') {
                if let Some((preset, key)) = lhs.split_once('|') {
                    let mut name = key.to_owned();
                    if preset != "custom" {
                        if let Some(first) = name.get_mut(0..1) {
                            first.make_ascii_uppercase()
                        }
                    }
                    keys.insert(name, value.to_owned());
                }
            }
        }
        if keys.is_empty() {
            return Err("No active avatar".into());
        }
        Ok(keys)
    }
}
#[tool_router(server_handler)]
impl Mirror {
    #[tool(
        description = "Check the VMM bridge, available toggles and numeric ranges. All actions are local. Acknowledgement is not a completion signal."
    )]
    async fn avatar_status(&self) -> Reply {
        let v = self.rpc("/status", None).await?;
        Ok(
            json!({"state":v["state"],"readOnly":self.read_only,"flags":FLAGS,"levels":LEVELS})
                .to_string(),
        )
    }
    #[tool(
        description = "Discover current VRM expression names and live base weights before overrides."
    )]
    async fn avatar_expressions(&self) -> Reply {
        Ok(json!(self.expressions().await?).to_string())
    }
    #[tool(description = "Inspect hand IK targets, upper body bones and relative transforms.")]
    async fn avatar_skeleton(&self) -> Reply {
        let v = self.rpc("/ikinfo", None).await?;
        Ok(v.to_string())
    }
    #[tool(
        description = "Blend requested expression weights. Empty keys releases the face layer. Does not switch on any sensor."
    )]
    async fn avatar_face(&self, Parameters(p): Parameters<Face>) -> Reply {
        let keys = self.expressions().await?;
        let mut items = Vec::new();
        for (name, value) in p.keys {
            if !keys.contains_key(&name) || !(0.0..=1.0).contains(&value) {
                return Err(format!("invalid expression or weight: {name}"));
            }
            items.push(json!({ "name":name,"value":value }))
        }
        self.cmd("BridgeFace",json!({"keys":items,"fade":fade(p.fade)?,"replace":p.replace.unwrap_or(true),"overrideMode":p.override_mode.unwrap_or(false)}).to_string()).await
    }
    #[tool(
        description = "Direct gaze at camera, release, or point with normalized top-left coordinates."
    )]
    async fn avatar_look(&self, Parameters(p): Parameters<Look>) -> Reply {
        let s = match p.mode.as_str() {
            "camera" | "release" => p.mode,
            "point" => {
                let (x, y) = (p.x.unwrap_or(-1.), p.y.unwrap_or(-1.));
                if !(0.0..=1.0).contains(&x) || !(0.0..=1.0).contains(&y) {
                    return Err("invalid point".into());
                }
                format!("{x},{y}")
            }
            _ => return Err("invalid target".into()),
        };
        self.cmd("BridgeLook", s).await
    }
    #[tool(
        description = "Position both hand IK targets, fingers 0..9, torso offset and rotation. Use avatar_skeleton for coordinate references. Metres, Euler degrees and weight 0..1."
    )]
    async fn avatar_pose(&self, Parameters(p): Parameters<Pose>) -> Reply {
        for h in [&p.left, &p.right].into_iter().flatten() {
            if h.pos.iter().any(|v| v.abs() > 3.)
                || h.rot.iter().any(|v| v.abs() > 360.)
                || !(0.0..=1.0).contains(&h.weight)
            {
                return Err("hand out of range".into());
            }
        }
        if let Some(b) = &p.body {
            if b.offset.iter().any(|v| v.abs() > 1.)
                || [b.pitch, b.yaw, b.roll].iter().any(|v| v.abs() > 90.)
            {
                return Err("body out of range".into());
            }
        }
        if p.fingers
            .iter()
            .flatten()
            .any(|f| f.finger >= 10 || f.angle.abs() > 180.)
        {
            return Err("invalid finger".into());
        }
        self.cmd("BridgeGesture",json!({"left":p.left,"right":p.right,"body":p.body,"fingers":p.fingers,"releaseFingers":p.release_fingers.unwrap_or(false),"fade":fade(p.fade)?}).to_string()).await
    }
    #[tool(
        description = "Queue a local VRMA from VMagicMirror Motions. Acknowledges dispatch only."
    )]
    async fn avatar_motion(&self, Parameters(p): Parameters<Motion>) -> Reply {
        if !clip(&p.clip) {
            return Err("expected a .vrma basename".into());
        }
        self.cmd("PlayWordToMotionItem",json!({"MotionType":2,"CustomMotionClipName":p.clip,"Word":"agent","BuiltInAnimationClipName":"","PreferLipSync":true,"UseBlendShape":false,"BlendShapeValues":{}}).to_string()).await
    }
    #[tool(description = "Move the virtual camera only, in metres and XYZ Euler degrees.")]
    async fn avatar_camera(&self, Parameters(p): Parameters<Camera>) -> Reply {
        if p.position.iter().any(|x| x.abs() > 25.) || p.rotation.iter().any(|x| x.abs() > 360.) {
            return Err("camera out of range".into());
        }
        self.cmd("SetCustomCameraPosition",json!({"values":([p.position,p.rotation].concat()),"hasHeadPosition":false,"headPosition":{"x":0,"y":0,"z":0}}).to_string()).await
    }
    #[tool(
        description = "Set an animation or visual flag from avatar_status. Does not enable camera or microphone."
    )]
    async fn avatar_toggle(&self, Parameters(p): Parameters<Switch>) -> Reply {
        if !FLAGS.contains(&p.key.as_str()) {
            return Err("unknown switch".into());
        }
        Ok(self
            .rpc(
                "/command",
                Some(json!({"type":"bool","command":p.key,"boolValue":p.enabled})),
            )
            .await?
            .to_string())
    }
    #[tool(description = "Set a numeric avatar parameter within avatar_status ranges.")]
    async fn avatar_level(&self, Parameters(p): Parameters<Level>) -> Reply {
        if !LEVELS
            .iter()
            .any(|(k, a, b)| *k == p.key && (*a..=*b).contains(&p.value))
        {
            return Err("invalid setting or range".into());
        }
        Ok(self
            .rpc(
                "/command",
                Some(json!({"type":"int","command":p.key,"intValue":p.value})),
            )
            .await?
            .to_string())
    }
    #[tool(description = "Release face, gaze, fingers, both hand IK overrides and the torso pose.")]
    async fn avatar_release(&self) -> Reply {
        self.cmd(
            "BridgeFace",
            json!({"keys":[],"replace":true,"fade":0.15}).to_string(),
        )
        .await?;
        self.cmd("BridgeLook", "release".into()).await?;
        let off = json!({"weight":0,"pos":[0,0,0],"rot":[0,0,0]});
        self.cmd("BridgeGesture",json!({"left":off,"right":off,"body":{"offset":[0,0,0]},"releaseFingers":true,"fade":0.2}).to_string()).await
    }
}
#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let port = std::env::var("VMM_BRIDGE_PORT")
        .unwrap_or_else(|_| "47800".into())
        .parse::<u16>()?;
    let api = Mirror {
        http: reqwest::Client::builder()
            .timeout(Duration::from_secs(4))
            .redirect(reqwest::redirect::Policy::none())
            .no_proxy()
            .build()?,
        url: format!("http://127.0.0.1:{port}"),
        read_only: std::env::args().any(|a| a == "--inspect"),
    };
    if !std::env::args().any(|a| a == "--http") {
        api.serve(stdio()).await?.waiting().await?;
        return Ok(());
    }
    let service = StreamableHttpService::new(
        move || Ok(api.clone()),
        Arc::new(LocalSessionManager::default()),
        StreamableHttpServerConfig::default()
            .with_allowed_hosts(["localhost", "127.0.0.1"])
            .with_allowed_origins(["http://127.0.0.1:8798", "http://localhost:8798"]),
    );
    let l = tokio::net::TcpListener::bind("127.0.0.1:8798").await?;
    axum::serve(l, axum::Router::new().nest_service("/mcp", service))
        .with_graceful_shutdown(async {
            let _ = tokio::signal::ctrl_c().await;
        })
        .await?;
    Ok(())
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn only_local_clips() {
        assert!(clip("Жест.vrma"));
        for s in [
            "..\\a.vrma",
            "/a.vrma",
            "a.exe",
            "x:abc.vrma",
            "A.vrma\n",
            "",
        ] {
            assert!(!clip(s))
        }
    }
    #[test]
    fn no_sensor_start() {
        for cmd in [
            "EnableLipSync",
            "EnableFaceTracking",
            "EnableExternalTracking",
            "EnableImageBasedHandTracking",
            "OpenVrm",
            "BuddyEnable",
        ] {
            assert!(!FLAGS.contains(&cmd));
        }
    }
    #[test]
    fn fade_checks() {
        assert!(fade(Some(-0.2)).is_err());
        assert_eq!(fade(None).unwrap(), 0.18)
    }
}
