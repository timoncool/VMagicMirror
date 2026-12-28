using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Baku.VMagicMirror.IpcMessage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Baku.VMagicMirror
{
    // The HTTP boundary is untrusted even when Rust runs in --inspect mode.
    // Only these methods, and never an arbitrary IPC command, are reachable.
    internal interface IAvatarScene
    {
        bool Loaded { get; }
        AgentRegistry Controls { get; }
        IReadOnlyDictionary<string, float> Expressions { get; }
        object Skeleton();
        string[] Motions(bool builtIn);
        void Play(string name, bool builtIn);
        void Dispatch(ReceivedCommand command);
        void Pose(AgentPose pose);
        void Gaze(float? x, float? y);
        void Release();
        AgentFace Face { get; }
    }

    internal sealed class AgentPose
    {
        public sealed class Hand
        {
            public float[] Position, Rotation;
            public float Weight;
        }

        public Hand Left, Right;
        public float[] Offset, Angles;
        public readonly Dictionary<int, float> Fingers = new();
        public bool ReleaseFingers;
        public float Fade;
    }

    internal static class AvatarProtocol
    {
        internal static readonly Dictionary<string, VmmCommands> Flags = new VmmCommands[]
        {
            VmmCommands.EnableWaitMotion,
            VmmCommands.EnableVoiceBasedMotion,
            VmmCommands.EnableTwistBodyMotion,
            VmmCommands.EnableBodyLeanZ,
            VmmCommands.EnableShoulderMotionModify,
            VmmCommands.EnableTypingHandDownTimeout,
            VmmCommands.EnableHeadRotationBasedBlinkAdjust,
            VmmCommands.EnableLipSyncBasedBlinkAdjust,
            VmmCommands.AdjustLipSyncByVolume,
            VmmCommands.EnableEyeMotionDuringClipApplied,
            VmmCommands.EnableWebCamApplyBlink,
            VmmCommands.EnableWebCamQuickMotion,
            VmmCommands.HidVisibility,
            VmmCommands.ShadowEnable,
            VmmCommands.BloomEnable,
            VmmCommands.AmbientOcclusionEnable,
            VmmCommands.OutlineEffectEnable,
            VmmCommands.OutlineEffectHighQualityMode,
            VmmCommands.SetRimEnabled,
            VmmCommands.WindEnable,
            VmmCommands.SetDisableHdrAlways,
        }.ToDictionary(c => c.ToString());

        internal static readonly Dictionary<string, (VmmCommands Command, int Min, int Max)> Levels =
            new (VmmCommands Command, int Min, int Max)[]
            {
                (VmmCommands.SetMicrophoneSensitivity, -20, 30),
                (VmmCommands.SetSpineAngleOffset, -30, 30),
                (VmmCommands.ShoulderRotationOffset, -100, 100),
                (VmmCommands.SetTwistBodyMotionStrength, 0, 200),
                (VmmCommands.SetTargetFramerate, 15, 120),
                (VmmCommands.SetKeyboardAndMouseMotionMode, -1, 2),
                (VmmCommands.WaitMotionScale, 1, 500),
                (VmmCommands.WaitMotionPeriod, 1, 30),
                (VmmCommands.LengthFromWristToTip, 0, 50),
                (VmmCommands.HandYOffsetBasic, 0, 50),
                (VmmCommands.HandYOffsetAfterKeyDown, 0, 50),
                (VmmCommands.PresentationArmRadiusMin, 1, 100),
                (VmmCommands.SetWaistWidth, 1, 100),
                (VmmCommands.SetElbowCloseStrength, 0, 100),
                (VmmCommands.CameraFov, 1, 179),
                (VmmCommands.LightIntensity, 0, 500),
                (VmmCommands.LightYaw, -180, 180),
                (VmmCommands.LightPitch, -90, 90),
                (VmmCommands.ShadowIntensity, 0, 100),
                (VmmCommands.ShadowBlur, 0, 100),
                (VmmCommands.ShadowPitch, -90, 90),
                (VmmCommands.ShadowYaw, -180, 180),
                (VmmCommands.ShadowDepthOffset, 1, 250),
                (VmmCommands.BloomIntensity, 0, 500),
                (VmmCommands.BloomThreshold, 0, 500),
                (VmmCommands.AmbientOcclusionIntensity, 0, 200),
                (VmmCommands.OutlineEffectThickness, 1, 150),
                (VmmCommands.SetRimIntensity, 0, 100),
                (VmmCommands.SetRimThickness, 0, 100),
                (VmmCommands.SetRimAngle, 0, 360),
                (VmmCommands.SetRimColorHdrIntensity, -10, 100),
                (VmmCommands.WindStrength, 10, 1000),
                (VmmCommands.WindInterval, 10, 500),
                (VmmCommands.WindYaw, -180, 180),
            }.ToDictionary(item => item.Command.ToString());

        internal static readonly Dictionary<string, VmmCommands> Colors = new VmmCommands[]
        {
            VmmCommands.LightColor,
            VmmCommands.ShadowColor,
            VmmCommands.BloomColor,
            VmmCommands.AmbientOcclusionColor,
            VmmCommands.OutlineEffectColor,
            VmmCommands.SetRimColor,
        }.ToDictionary(c => c.ToString());

        // Invoked only by the main thread. No JSON is deserialized to polymorphic types.
        public static object Execute(IAvatarScene scene, string path, string body, bool inspect)
        {
            if (path == "/status")
                return new { state = scene.Loaded ? "ready" : "no-avatar", readOnly = inspect, bridge = "avatar-agent/1" };

            if (path is "/catalog" or "/snapshot" or "/get" or "/set" or "/invoke")
                return scene.Controls.Execute(scene, path, body, inspect);
            Require(scene.Loaded);
            switch (path)
            {
                case "/expressions": return new { expressions = scene.Expressions };
                case "/ikinfo": return scene.Skeleton();
                case "/motions": return new { builtIn = scene.Motions(true), vrma = scene.Motions(false) };
                case "/command" when !inspect:
                    ExecuteCommand(scene, Parse(body));
                    return new { state = "accepted" };
                default: throw new ArgumentException();
            }
        }

        private static void ExecuteCommand(IAvatarScene scene, JObject data)
        {
            var command = Text(data["command"]);
            switch (Text(data["type"]))
            {
                case "bool" when Flags.TryGetValue(command, out var flag):
                    Fields(data, "command", "type", "boolValue");
                    Send(scene, MessageSerializer.Bool((ushort)flag, Boolean(data["boolValue"])));
                    return;
                case "int" when Levels.TryGetValue(command, out var level):
                    Fields(data, "command", "type", "intValue");
                    var value = Integer(data["intValue"], level.Min, level.Max);
                    Send(scene, MessageSerializer.Int((ushort)level.Command, value));
                    return;
                case "rgb" when Colors.TryGetValue(command, out var color):
                    Fields(data, "command", "type", "rgb");
                    var rgb = ArrayOf(data["rgb"], 3).Select(c => Integer(c, 0, 255)).ToArray();
                    Require(rgb.Length == 3);
                    Send(scene, MessageSerializer.IntArray((ushort)color, rgb));
                    return;
                case "string":
                    Fields(data, "command", "type", "stringValue");
                    ExecuteString(scene, command, Text(data["stringValue"]));
                    return;
                default: throw new ArgumentException();
            }
        }

        private static void ExecuteString(IAvatarScene scene, string command, string value)
        {
            switch (command)
            {
                case "BridgeLook":
                    if (value == "release") scene.Gaze(null, null);
                    else if (value == "camera") scene.Gaze(0.5f, 0.5f);
                    else
                    {
                        var xy = value.Split(',');
                        Require(xy.Length == 2);
                        scene.Gaze(Coordinate(xy[0]), Coordinate(xy[1]));
                    }
                    return;
                case "BridgeFace":
                    var face = Parse(value);
                    Fields(face, "keys", "replace", "overrideMode", "fade");
                    var weights = new Dictionary<string, float>();
                    foreach (var item in ArrayOf(face["keys"], scene.Expressions.Count))
                    {
                        var pair = Fields(item, "name", "value");
                        var name = Text(pair["name"]);
                        Require(scene.Expressions.ContainsKey(name) && !weights.ContainsKey(name));
                        weights.Add(name, Number(pair["value"], 0, 1));
                    }
                    scene.Face.Set(weights, Number(face["fade"], 0, 10), Boolean(face["replace"]),
                        face["overrideMode"] != null && Boolean(face["overrideMode"]));
                    return;
                case "BridgeGesture":
                    scene.Pose(ParsePose(Parse(value)));
                    return;
                case "BridgeRelease" when value == "":
                    scene.Release();
                    return;
                case "BridgeResetCamera" when value == "":
                    Send(scene, MessageSerializer.None((ushort)VmmCommands.ResetCameraPosition));
                    return;
                case "SetCustomCameraPosition":
                    var camera = Parse(value);
                    Fields(camera, "values", "hasHeadPosition", "headPosition");
                    Require(!Boolean(camera["hasHeadPosition"]));
                    var head = Fields(camera["headPosition"], "x", "y", "z");
                    foreach (var axis in new[] { "x", "y", "z" }) Number(head[axis], 0, 0);
                    var values = ArrayOf(camera["values"], 6)
                        .Select((v, i) => Number(v, i < 3 ? -25 : -360, i < 3 ? 25 : 360)).ToArray();
                    Require(values.Length == 6 && values.Any(v => v != 0));
                    // Rebuild the payload: no client-provided JSON is forwarded to VMM.
                    var payload = JsonConvert.SerializeObject(new { values, hasHeadPosition = false });
                    Send(scene, MessageSerializer.String((ushort)VmmCommands.SetCustomCameraPosition, payload));
                    return;
                case "PlayWordToMotionItem":
                    var motion = Parse(value);
                    Fields(motion, "MotionType", "CustomMotionClipName", "BuiltInAnimationClipName",
                        "Word", "PreferLipSync", "UseBlendShape", "BlendShapeValues");
                    var builtIn = Integer(motion["MotionType"], 1, 2) == 1;
                    var clip = Text(motion[builtIn ? "BuiltInAnimationClipName" : "CustomMotionClipName"]);
                    Require(Text(motion[builtIn ? "CustomMotionClipName" : "BuiltInAnimationClipName"]) == "");
                    Require(Text(motion["Word"]) == "agent" && Boolean(motion["PreferLipSync"]) &&
                        !Boolean(motion["UseBlendShape"]) && Fields(motion["BlendShapeValues"]).Count == 0);
                    Require(ValidClip(clip, builtIn) && scene.Motions(builtIn).Contains(clip));
                    scene.Play(clip, builtIn);
                    return;
                default: throw new ArgumentException();
            }
        }

        public static bool ValidClip(string name, bool builtIn) =>
            !string.IsNullOrWhiteSpace(name) && Encoding.UTF8.GetByteCount(name) < 255 &&
            name.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) < 0 &&
            !name.Contains("..") && !name.Any(char.IsControl) &&
            (builtIn || (name.Length > 5 && name.EndsWith(".vrma", StringComparison.OrdinalIgnoreCase)));

        private static AgentPose ParsePose(JObject obj)
        {
            Fields(obj, "left", "right", "body", "fingers", "releaseFingers", "fade");
            var result = new AgentPose
            {
                Left = ParseHand(obj["left"]),
                Right = ParseHand(obj["right"]),
                Fade = Number(obj["fade"], 0, 10),
                ReleaseFingers = Boolean(obj["releaseFingers"]),
            };
            if (!Empty(obj["body"]))
            {
                var body = Fields(obj["body"], "offset", "pitch", "yaw", "roll");
                result.Offset = Vector(body["offset"], 1);
                result.Angles = new[] { "pitch", "yaw", "roll" }
                    .Select(axis => Number(body[axis], -90, 90)).ToArray();
            }
            if (!Empty(obj["fingers"]))
            {
                foreach (var finger in ArrayOf(obj["fingers"], 10))
                {
                    var f = Fields(finger, "finger", "angle");
                    result.Fingers.Add(Integer(f["finger"], 0, 9), Number(f["angle"], -180, 180));
                }
            }
            Require(result.Left != null || result.Right != null || result.Offset != null ||
                result.ReleaseFingers || result.Fingers.Count > 0);
            return result;
        }

        private static AgentPose.Hand ParseHand(JToken value)
        {
            if (Empty(value)) return null;
            var hand = Fields(value, "pos", "rot", "weight");
            return new AgentPose.Hand
            {
                Position = Vector(hand["pos"], 3), Rotation = Vector(hand["rot"], 360),
                Weight = Number(hand["weight"], 0, 1)
            };
        }

        private static void Send(IAvatarScene scene, byte[] payload) => scene.Dispatch(new ReceivedCommand(payload));

        internal static JObject Parse(string text)
        {
            using var reader = new JsonTextReader(new StringReader(text))
            {
                MaxDepth = 12, DateParseHandling = DateParseHandling.None
            };
            var obj = JObject.Load(reader, new JsonLoadSettings
            {
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
            });
            Require(!reader.Read());
            return obj;
        }

        internal static JObject Fields(JToken token, params string[] keys)
        {
            if (token is not JObject obj || obj.Properties().Any(p => !keys.Contains(p.Name)))
                throw new ArgumentException();
            return obj;
        }

        internal static JArray ArrayOf(JToken token, int max)
        {
            if (token is not JArray array || array.Count > max) throw new ArgumentException();
            return array;
        }

        private static float[] Vector(JToken token, float bound)
        {
            var array = ArrayOf(token, 3);
            Require(array.Count == 3);
            return array.Select(v => Number(v, -bound, bound)).ToArray();
        }

        private static float Coordinate(string text)
        {
            var result = float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
            Require(result >= 0 && result <= 1);
            return result;
        }

        internal static float Number(JToken token, float min, float max)
        {
            Require(token?.Type is JTokenType.Integer or JTokenType.Float);
            var value = (double)token;
            Require(value >= min && value <= max);
            return (float)value;
        }

        internal static int Integer(JToken token, int min, int max)
        {
            Require(token?.Type == JTokenType.Integer);
            return (int)Number(token, min, max);
        }

        private static bool Empty(JToken token) => token == null || token.Type == JTokenType.Null;
        internal static bool Boolean(JToken token) =>
            token?.Type == JTokenType.Boolean ? (bool)token : throw new ArgumentException();
        internal static string Text(JToken token) =>
            token?.Type == JTokenType.String ? (string)token : throw new ArgumentException();
        internal static void Require(bool valid)
        {
            if (!valid) throw new ArgumentException();
        }
    }
}
