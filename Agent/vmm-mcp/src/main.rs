//! A local, typed MCP adapter for the VMM bridge. No arbitrary dispatch, paths or OS input.
mod controls;
use rmcp::{
    ServiceExt,
    handler::server::router::tool::ToolRouter,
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
    routes: ToolRouter<Self>,
    http: reqwest::Client,
    url: String,
    wpf_url: String,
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
#[serde(deny_unknown_fields)]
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
#[serde(deny_unknown_fields)]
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
#[serde(deny_unknown_fields)]
struct Camera {
    position: [f32; 3],
    rotation: [f32; 3],
}
#[derive(Deserialize, JsonSchema)]
#[serde(deny_unknown_fields)]
struct Motion {
    /// Exact installed .vrma basename or built-in name from avatar_motions. Never a path.
    clip: String,
    /// Set only for names in builtIn.
    built_in: Option<bool>,
}
#[derive(Deserialize, JsonSchema)]
#[serde(deny_unknown_fields)]
struct Switch {
    key: String,
    enabled: bool,
}
#[derive(Deserialize, JsonSchema)]
#[serde(deny_unknown_fields)]
struct Level {
    key: String,
    value: i32,
}
#[derive(Deserialize, JsonSchema)]
#[serde(deny_unknown_fields)]
struct Color {
    key: String,
    /// Red, green and blue from 0 to 255.
    rgb: [u8; 3],
}
const FLAGS: &[&str] = &[
    "EnableWaitMotion",
    "EnableVoiceBasedMotion",
    "EnableTwistBodyMotion",
    "EnableBodyLeanZ",
    "EnableShoulderMotionModify",
    "EnableTypingHandDownTimeout",
    "EnableHeadRotationBasedBlinkAdjust",
    "EnableLipSyncBasedBlinkAdjust",
    "AdjustLipSyncByVolume",
    "EnableEyeMotionDuringClipApplied",
    "EnableWebCamApplyBlink",
    "EnableWebCamQuickMotion",
    "HidVisibility",
    "ShadowEnable",
    "BloomEnable",
    "AmbientOcclusionEnable",
    "OutlineEffectEnable",
    "OutlineEffectHighQualityMode",
    "SetRimEnabled",
    "WindEnable",
    "SetDisableHdrAlways",
];
const LEVELS: &[(&str, i32, i32)] = &[
    ("SetMicrophoneSensitivity", -20, 30),
    ("SetSpineAngleOffset", -30, 30),
    ("ShoulderRotationOffset", -100, 100),
    ("SetTwistBodyMotionStrength", 0, 200),
    ("SetTargetFramerate", 15, 120),
    ("SetKeyboardAndMouseMotionMode", -1, 2),
    ("WaitMotionScale", 1, 500),
    ("WaitMotionPeriod", 1, 30),
    ("LengthFromWristToTip", 0, 50),
    ("HandYOffsetBasic", 0, 50),
    ("HandYOffsetAfterKeyDown", 0, 50),
    ("PresentationArmRadiusMin", 1, 100),
    ("SetWaistWidth", 1, 100),
    ("SetElbowCloseStrength", 0, 100),
    ("CameraFov", 1, 179),
    ("LightIntensity", 0, 500),
    ("LightYaw", -180, 180),
    ("LightPitch", -90, 90),
    ("ShadowIntensity", 0, 100),
    ("ShadowBlur", 0, 100),
    ("ShadowPitch", -90, 90),
    ("ShadowYaw", -180, 180),
    ("ShadowDepthOffset", 1, 250),
    ("BloomIntensity", 0, 500),
    ("BloomThreshold", 0, 500),
    ("AmbientOcclusionIntensity", 0, 200),
    ("OutlineEffectThickness", 1, 150),
    ("SetRimIntensity", 0, 100),
    ("SetRimThickness", 0, 100),
    ("SetRimAngle", 0, 360),
    ("SetRimColorHdrIntensity", -10, 100),
    ("WindStrength", 10, 1000),
    ("WindInterval", 10, 500),
    ("WindYaw", -180, 180),
];
const COLORS: &[&str] = &[
    "LightColor",
    "ShadowColor",
    "BloomColor",
    "AmbientOcclusionColor",
    "OutlineEffectColor",
    "SetRimColor",
];
fn fade(v: Option<f32>) -> Result<f32, String> {
    let v = v.unwrap_or(0.18);
    if !(0.0..=10.0).contains(&v) {
        return Err("fade must be 0..10 s".into());
    }
    Ok(v)
}
fn basename(s: &str) -> bool {
    !s.trim().is_empty()
        && s.len() < 255
        && !s.contains("..")
        && !s.contains(['/', '\\', ':', '*', '?', '"', '<', '>', '|'])
        && !s.chars().any(char::is_control)
}
fn clip(s: &str) -> bool {
    s.len() > 5 && basename(s) && s.to_ascii_lowercase().ends_with(".vrma")
}

impl Mirror {
    fn profile(inspect: bool) -> ToolRouter<Self> {
        let mut routes = Self::tool_router();
        routes.merge(Self::control_routes());
        if inspect {
            for tool in routes.list_all() {
                if !matches!(
                    tool.name.as_ref(),
                    "avatar_status"
                        | "avatar_expressions"
                        | "avatar_skeleton"
                        | "avatar_motions"
                        | "vmm_catalog"
                        | "vmm_get"
                        | "vmm_snapshot"
                ) {
                    routes.remove_route(&tool.name);
                }
            }
        }
        routes
    }
    async fn rpc(&self, path: &str, payload: Option<Value>) -> Result<Value, String> {
        self.request(&self.url, path, payload).await
    }

    async fn request(
        &self,
        base: &str,
        path: &str,
        payload: Option<Value>,
    ) -> Result<Value, String> {
        let url = format!("{base}{path}");
        let req = match payload {
            None => self.http.get(url),
            Some(v) => {
                if self.read_only && path != "/get" {
                    return Err("inspect profile: read only".into());
                }
                self.http.post(url).json(&v)
            }
        };
        let v: Value = req
            .header("X-VMM-Agent", "1")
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
        if let Some(map) = result["expressions"].as_object() {
            if map.is_empty() {
                return Err("No active avatar expressions".into());
            }
            return Ok(map
                .iter()
                .map(|(name, weight)| (name.clone(), weight.to_string()))
                .collect());
        }
        // Compatibility with earlier loopback bridges, which returned a delimited snapshot.
        let mut keys = BTreeMap::new();
        for item in result["output"]
            .as_str()
            .unwrap_or("")
            .split(" || ")
            .next()
            .unwrap_or("")
            .split(';')
        {
            if let Some((lhs, value)) = item.split_once('=')
                && let Some((preset, key)) = lhs.split_once('|')
            {
                let mut name = key.to_owned();
                if preset != "custom"
                    && let Some(first) = name.get_mut(0..1)
                {
                    first.make_ascii_uppercase()
                }
                keys.insert(name, value.to_owned());
            }
        }
        if keys.is_empty() {
            return Err("No active avatar".into());
        }
        Ok(keys)
    }
}
#[rmcp::tool_handler(router = self.routes, name = "vmm-mcp",
    instructions = "Start with avatar_status and vmm_catalog for each backend (unity or wpf). Prefer WPF settings for persistence, Unity for live state. Read expressions, skeleton and motions before use. avatar_release clears agent layers and stops the agent's clip; camera and rendering settings are separate.")]
impl rmcp::ServerHandler for Mirror {}

#[tool_router]
impl Mirror {
    #[tool(
        description = "Check the VMM bridge, available toggles and numeric ranges. All actions are local. Acknowledgement is not a completion signal."
    )]
    async fn avatar_status(&self) -> Reply {
        let v = self.rpc("/status", None).await?;
        Ok(
            json!({"state":v["state"],"bridge":v["bridge"],"readOnly":self.read_only || v["readOnly"] == true,"flags":FLAGS,"levels":LEVELS,"colors":COLORS})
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
        if p.left.is_none()
            && p.right.is_none()
            && p.body.is_none()
            && p.fingers.as_ref().is_none_or(Vec::is_empty)
            && !p.release_fingers.unwrap_or(false)
        {
            return Err("pose has no targets".into());
        }
        let mut fingers = [false; 10];
        for f in p.fingers.iter().flatten() {
            if f.finger >= 10
                || std::mem::replace(&mut fingers[f.finger as usize], true)
                || f.angle.abs() > 180.
            {
                return Err("invalid or duplicate finger".into());
            }
        }
        for h in [&p.left, &p.right].into_iter().flatten() {
            if h.pos.iter().any(|v| v.abs() > 3.)
                || h.rot.iter().any(|v| v.abs() > 360.)
                || !(0.0..=1.0).contains(&h.weight)
            {
                return Err("hand out of range".into());
            }
        }
        if let Some(b) = &p.body
            && (b.offset.iter().any(|v| v.abs() > 1.)
                || [b.pitch, b.yaw, b.roll].iter().any(|v| v.abs() > 90.))
        {
            return Err("body out of range".into());
        }
        self.cmd("BridgeGesture",json!({"left":p.left,"right":p.right,"body":p.body,"fingers":p.fingers,"releaseFingers":p.release_fingers.unwrap_or(false),"fade":fade(p.fade)?}).to_string()).await
    }
    #[tool(
        description = "List the available built-in and loaded VRMA clip names, not filesystem paths."
    )]
    async fn avatar_motions(&self) -> Reply {
        Ok(self.rpc("/motions", None).await?.to_string())
    }
    #[tool(
        description = "Play one clip from avatar_motions. Use built_in=true for built-in clips. Dispatch does not guarantee playback."
    )]
    async fn avatar_motion(&self, Parameters(p): Parameters<Motion>) -> Reply {
        let builtin = p.built_in.unwrap_or(false);
        if !basename(&p.clip) || (!builtin && !clip(&p.clip)) {
            return Err("expected a motion basename".into());
        }
        let (kind, built, local) = if builtin {
            (1, p.clip.as_str(), "")
        } else {
            (2, "", p.clip.as_str())
        };
        self.cmd("PlayWordToMotionItem",json!({"MotionType":kind,"CustomMotionClipName":local,"Word":"agent","BuiltInAnimationClipName":built,"PreferLipSync":true,"UseBlendShape":false,"BlendShapeValues":{}}).to_string()).await
    }
    #[tool(
        description = "Restore VMagicMirror's default virtual camera transform. Does not change the FOV."
    )]
    async fn avatar_reset_camera(&self) -> Reply {
        self.cmd("BridgeResetCamera", String::new()).await
    }
    #[tool(description = "Set RGB for a visual effect or light from avatar_status colors.")]
    async fn avatar_color(&self, Parameters(p): Parameters<Color>) -> Reply {
        if !COLORS.contains(&p.key.as_str()) {
            return Err("unknown color".into());
        }
        Ok(self
            .rpc(
                "/command",
                Some(json!({"type":"rgb","command":p.key,"rgb":p.rgb})),
            )
            .await?
            .to_string())
    }
    #[tool(description = "Move the virtual camera only, in metres and XYZ Euler degrees.")]
    async fn avatar_camera(&self, Parameters(p): Parameters<Camera>) -> Reply {
        if p.position.iter().chain(&p.rotation).all(|v| *v == 0.)
            || p.position.iter().any(|x| x.abs() > 25.)
            || p.rotation.iter().any(|x| x.abs() > 360.)
        {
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
    #[tool(
        description = "Release face, gaze, fingers, hand IK, torso and the agent's current clip; preserve camera and visual settings."
    )]
    async fn avatar_release(&self) -> Reply {
        if self.rpc("/status", None).await?["bridge"] == "avatar-agent/1" {
            return self.cmd("BridgeRelease", String::new()).await;
        }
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
fn http_router(api: Mirror) -> axum::Router {
    let service = StreamableHttpService::new(
        move || Ok(api.clone()),
        Arc::new(LocalSessionManager::default()),
        StreamableHttpServerConfig::default()
            .with_allowed_hosts(["localhost", "127.0.0.1"])
            .with_allowed_origins(["http://127.0.0.1:8798", "http://localhost:8798"]),
    );
    axum::Router::new().nest_service("/mcp", service)
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let port = std::env::var("VMM_BRIDGE_PORT")
        .unwrap_or_else(|_| "47800".into())
        .parse::<u16>()?;
    let wpf_port = std::env::var("VMM_WPF_PORT")
        .unwrap_or_else(|_| "47801".into())
        .parse::<u16>()?;
    if port == 0 || wpf_port == 0 || wpf_port == port {
        return Err("VMM_WPF_PORT must be nonzero and distinct from VMM_BRIDGE_PORT".into());
    }
    let mut inspect = false;
    let mut http = false;
    for arg in std::env::args().skip(1) {
        match arg.as_str() {
            "--inspect" => inspect = true,
            "--http" => http = true,
            _ => return Err("usage: vmm-mcp [--inspect] [--http]".into()),
        }
    }
    if port == 0 {
        return Err("VMM_BRIDGE_PORT cannot be zero".into());
    }
    let api = Mirror {
        routes: Mirror::profile(inspect),
        http: reqwest::Client::builder()
            .timeout(Duration::from_secs(4))
            .redirect(reqwest::redirect::Policy::none())
            .no_proxy()
            .build()?,
        url: format!("http://127.0.0.1:{port}"),
        wpf_url: format!("http://127.0.0.1:{wpf_port}"),
        read_only: inspect,
    };
    if !http {
        api.serve(stdio()).await?.waiting().await?;
        return Ok(());
    }
    let l = tokio::net::TcpListener::bind("127.0.0.1:8798").await?;
    axum::serve(l, http_router(api))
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
            "EnableWebCamApplyLipSync",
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
    fn inspect_only_exposes_read_tools() {
        let routes = Mirror::profile(true);
        assert_eq!(routes.list_all().len(), 7);
        for name in [
            "avatar_status",
            "avatar_expressions",
            "avatar_skeleton",
            "avatar_motions",
            "vmm_catalog",
            "vmm_snapshot",
            "vmm_get",
        ] {
            assert!(routes.has_route(name));
        }
        assert!(!routes.has_route("avatar_release"));
    }
    #[test]
    fn strict_tool_arguments() {
        assert!(
            serde_json::from_value::<Camera>(
                json!({"position":[0,0,1],"rotation":[0,0,0],"path":"x"})
            )
            .is_err()
        );
        assert!(
            serde_json::from_value::<Pose>(json!({"fingers":[{"finger":0,"angle":1,"raw":"x"}]}))
                .is_err()
        );
        assert!(
            serde_json::from_value::<Color>(json!({"key":"LightColor","rgb":[255,0,256]})).is_err()
        );
    }
    #[test]
    fn fade_checks() {
        assert!(fade(Some(-0.2)).is_err());
        assert_eq!(fade(None).unwrap(), 0.18)
    }
    #[tokio::test]
    async fn streamable_http_checks_origin_and_host() {
        let api = Mirror {
            routes: Mirror::profile(true),
            http: reqwest::Client::new(),
            url: String::new(),
            wpf_url: String::new(),
            read_only: true,
        };
        let socket = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
        let url = format!("http://{}/mcp", socket.local_addr().unwrap());
        let server = tokio::spawn(async move {
            axum::serve(socket, http_router(api)).await.unwrap();
        });
        let client = reqwest::Client::builder()
            .no_proxy()
            .timeout(Duration::from_secs(4))
            .build()
            .unwrap();
        let request = || {
            client.post(&url)
            .header("accept", "application/json, text/event-stream")
            .json(&json!({"jsonrpc":"2.0", "id":1, "method":"initialize",
                "params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"loopback-check","version":"1"}}}))
        };
        let response = request().send().await.unwrap();
        assert!(response.status().is_success());
        assert!(response.headers().contains_key("mcp-session-id"));
        for (key, value) in [
            ("Origin", "https://example.invalid"),
            ("Host", "example.invalid"),
        ] {
            let refused = request().header(key, value).send().await.unwrap();
            assert!(refused.status().is_client_error(), "foreign {key} accepted");
        }
        server.abort();
    }
}
