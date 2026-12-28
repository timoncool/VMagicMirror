using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static Baku.VMagicMirror.AvatarProtocol;

namespace Baku.VMagicMirror
{
    internal sealed partial class AgentRegistry
    {
        private void Register()
        {
            // Reuse exactly the existing animation allowlist and bounds.
            foreach (var command in Flags.Values) Add(command, "boolean", false);
            foreach (var level in Levels.Values) Add(level.Command, "integer", false, level.Min, level.Max);
            foreach (var color in Colors.Values) Add(color, "array", false, 0, 255, "[red,green,blue]");
            Add(VmmCommands.WindowFrameVisibility, "boolean");
            Add(VmmCommands.IgnoreMouse, "boolean");
            Add(VmmCommands.TopMost, "boolean");
            Add(VmmCommands.WindowDraggable, "boolean");
            Add(VmmCommands.EnableSpoutOutput, "boolean");
            Add(VmmCommands.EnableCrop, "boolean");
            Add(VmmCommands.EnableNoHandTrackMode, "boolean");
            Add(VmmCommands.EnableGameInputLocomotionMode, "boolean");
            Add(VmmCommands.EnableCustomHandDownPose, "boolean");
            Add(VmmCommands.EnableHidRandomTyping, "boolean");
            Add(VmmCommands.EnableFpsAssumedRightHand, "boolean");
            Add(VmmCommands.EnableFaceTracking, "boolean");
            Add(VmmCommands.DisableFaceTrackingHorizontalFlip, "boolean");
            Add(VmmCommands.EnableImageBasedHandTracking, "boolean");
            Add(VmmCommands.EnableImageBasedElbowTracking, "boolean");
            Add(VmmCommands.EnableAlwaysUseSingleMediaPipeTask, "boolean");
            Add(VmmCommands.ShowEffectDuringHandTracking, "boolean");
            Add(VmmCommands.DisableHandTrackingHorizontalFlip, "boolean");
            Add(VmmCommands.EnableSendHandTrackingResult, "boolean");
            Add(VmmCommands.EnableWebCamExpressionTracking, "boolean");
            Add(VmmCommands.DisableBlendShapeInterpolate, "boolean");
            Add(VmmCommands.EnableWebCamApplyLipSync, "boolean");
            Add(VmmCommands.SetEyeBlendShapePreviewActive, "boolean");
            Add(VmmCommands.SetWebCamEyeApplySameBlinkBothEye, "boolean");
            Add(VmmCommands.SetWebCamEyeApplyBlinkCorrectionToPerfectSync, "boolean");
            Add(VmmCommands.EnableLipSync, "boolean");
            Add(VmmCommands.SetMicrophoneVolumeVisibility, "boolean");
            Add(VmmCommands.SetUseAvatarEyeBoneMap, "boolean");
            Add(VmmCommands.UseGamepadForGameInput, "boolean");
            Add(VmmCommands.UseKeyboardForGameInput, "boolean");
            Add(VmmCommands.EnableAlwaysRunGameInput, "boolean");
            Add(VmmCommands.EnableWasdMoveGameInput, "boolean");
            Add(VmmCommands.EnableArrowKeyMoveGameInput, "boolean");
            Add(VmmCommands.UseShiftRunGameInput, "boolean");
            Add(VmmCommands.UseSpaceJumpGameInput, "boolean");
            Add(VmmCommands.UseMouseMoveForLookAroundGameInput, "boolean");
            Add(VmmCommands.EnableFreeCameraMode, "boolean");
            Add(VmmCommands.SetPenVisibility, "boolean");
            Add(VmmCommands.MidiControllerVisibility, "boolean");
            Add(VmmCommands.HideUnusedDevices, "boolean");
            Add(VmmCommands.EnableDeviceFreeLayout, "boolean");
            Add(VmmCommands.EnableMidiRead, "boolean");
            Add(VmmCommands.EnableGamepad, "boolean");
            Add(VmmCommands.PreferDirectInputGamepad, "boolean");
            Add(VmmCommands.GamepadVisibility, "boolean");
            Add(VmmCommands.GamepadLeanReverseHorizontal, "boolean");
            Add(VmmCommands.GamepadLeanReverseVertical, "boolean");
            Add(VmmCommands.UseFrameReductionEffect, "boolean");
            Add(VmmCommands.UseDesktopLightAdjust, "boolean");
            Add(VmmCommands.FixedShadowAlwaysEnable, "boolean");
            Add(VmmCommands.FixedShadowWhenLocomotionActiveEnable, "boolean");
            Add(VmmCommands.EnableWordToMotionPreview, "boolean");
            Add(VmmCommands.RequireMidiNoteOnMessage, "boolean");
            Add(VmmCommands.ExTrackerEnable, "boolean");
            Add(VmmCommands.ExTrackerEnableLipSync, "boolean");
            Add(VmmCommands.ExTrackerEnablePerfectSync, "boolean");
            Add(VmmCommands.SetPerfectSyncExpressionCaseSensitive, "boolean");
            Add(VmmCommands.SetPerfectSyncUseMeshBlendShapes, "boolean");
            Add(VmmCommands.BuddySetInteractionApiEnabled, "boolean");
            Add(VmmCommands.BuddySetSyncShadowEnabled, "boolean");
            Add(VmmCommands.BuddySetDeveloperModeActive, "boolean");
            Add(VmmCommands.EnableVMCP, "boolean");
            Add(VmmCommands.EnableVMCPPoseLerp, "boolean");
            Add(VmmCommands.EnableVMCPUpperBodyAdditionalMove, "boolean");
            Add(VmmCommands.EnableVMCPSend, "boolean");
            Add(VmmCommands.ShowEffectDuringVMCPSendEnabled, "boolean");
            Add(VmmCommands.SetWholeWindowTransparencyLevel, "integer", min: 0, max: 4);
            Add(VmmCommands.SetAlphaValueOnTransparent, "integer", min: 32, max: 255);
            Add(VmmCommands.SetSpoutOutputResolution, "integer", min: 0, max: 8);
            Add(VmmCommands.SetCropSize, "integer", min: 0, max: 1000);
            Add(VmmCommands.SetCropBorderWidth, "integer", min: 0, max: 100);
            Add(VmmCommands.SetCropSquareRate, "integer", min: 0, max: 100);
            Add(VmmCommands.SetGamepadMotionMode, "integer", min: 0, max: 2);
            Add(VmmCommands.SetHandTrackingMotionScale, "integer", min: 1, max: 300);
            Add(VmmCommands.SetHandTrackingOffsetX, "integer", min: -100, max: 100);
            Add(VmmCommands.SetHandTrackingOffsetY, "integer", min: -100, max: 100);
            Add(VmmCommands.SetHandTrackingHeadPoseAdjustFactor, "integer", min: 0, max: 100);
            Add(VmmCommands.SetWebCamMouseLookAtMode, "integer", min: 0, max: 2);
            Add(VmmCommands.FaceDefaultFun, "integer", min: 0, max: 100);
            Add(VmmCommands.SetWebCamEyeOpenBlinkValue, "integer", min: 0, max: 100);
            Add(VmmCommands.SetWebCamEyeCloseBlinkValue, "integer", min: 0, max: 100);
            Add(VmmCommands.SetEyeBoneRotationScale, "integer", min: 1, max: 500);
            Add(VmmCommands.SetEyeBoneRotationScaleWithMap, "integer", min: 1, max: 500);
            Add(VmmCommands.SetGameInputLocomotionStyle, "integer", min: 0, max: 2);
            Add(VmmCommands.SetKeyboardTypingEffectType, "integer", min: -1, max: 4, choices: new JArray(-1, 0, 1, 3, 4));
            Add(VmmCommands.SetAntiAliasStyle, "integer", min: 0, max: 4);
            Add(VmmCommands.SetDeviceTypeToStartWordToMotion, "integer", min: -1, max: 3);
            Add(VmmCommands.ExTrackerSetSource, "integer", min: 0, max: 1);
            Add(VmmCommands.BuddySetDeveloperModeLogLevel, "integer", min: 0, max: 4);
            Add(VmmCommands.SetCropBorderColor, "array", min: 0, max: 255, hint: "[red,green,blue]");
            Add(VmmCommands.Chromakey, "array", min: 0, max: 255, hint: "[alpha,red,green,blue]");
            Add(VmmCommands.MoveWindow, "array", min: -32768, max: 32767, hint: "[x,y] pixels");

            Add(VmmCommands.CancelLoadVrm, "action");
            Add(VmmCommands.RequestAutoAdjust, "action");
            Add(VmmCommands.ResetWindowSize, "action");
            Add(VmmCommands.ResetCustomHandDownPose, "action");
            Add(VmmCommands.CalibrateFace, "action");
            Add(VmmCommands.ResetCameraPosition, "action", false);
            Add(VmmCommands.ResetDeviceLayout, "action");
            Add(VmmCommands.ExTrackerCalibrate, "action");
            Add(VmmCommands.RequestResetAllAccessoryLayout, "action");
            Add(VmmCommands.ReloadAccessoryFiles, "action");
            Add(VmmCommands.TakeScreenshot, "action");
            Add(VmmCommands.OpenScreenshotFolder, "action");
            Add(VmmCommands.OpenVRoidSdkUi, "action");
            Add(VmmCommands.CurrentCameraPosition, "object", false, query: true);
            Add(VmmCommands.GetQualitySettingsInfo, "object", false, query: true);
            Add(VmmCommands.GetAvailableCustomMotionClipNames, "array", query: true);
            Add(VmmCommands.CurrentMicrophoneDeviceName, "string", query: true);
            Add(VmmCommands.MicrophoneDeviceNames, "object", query: true);
            Add(VmmCommands.CameraDeviceNames, "object", query: true);
            Add(VmmCommands.ApplyDefaultImageQuality, "action", query: true);

            Add(VmmCommands.Language, "string", choices: new JArray("Japanese", "English", "Chinese_Simplified",
                "Chinese_Traditional", "Korean", "Spanish", "Russian"));
            Add(VmmCommands.GamepadLeanMode, "string", choices: new JArray("GamepadLeanNone",
                "GamepadLeanLeftStick", "GamepadLeanRightStick", "GamepadLeanLeftButtons"));
            Add(VmmCommands.SetImageQuality, "string", hint: "name from GetQualitySettingsInfo.ImageQualityNames");
            Add(VmmCommands.SetCameraDeviceName, "string", hint: "exact name from CameraDeviceNames.Names");
            Add(VmmCommands.SetMicrophoneDeviceName, "string", hint: "exact name from MicrophoneDeviceNames.Names");
            Add(VmmCommands.FaceNeutralClip, "string", hint: "expression name or empty");
            Add(VmmCommands.FaceOffsetClip, "string", hint: "tab-separated expression names or empty");
            const string camera = "{values:[x,y,z,pitch,yaw,roll],hasHeadPosition?:bool,headPosition?:{x,y,z}}";
            Add(VmmCommands.SetCustomCameraPosition, "object", false, hint: camera);
            Add(VmmCommands.QuickLoadViewPoint, "action", false, hint: camera);
            Add(VmmCommands.OpenEmbeddedAvatar, "action", hint: "{id:choice}", choices: new JArray(_embedded()));
            Add(VmmCommands.SetHandDownModeCustomPose, "object", hint: "{IsValid:true,LeftPosition:{x,y,z},LeftRotation:{x,y,z}}");
            Add(VmmCommands.SetDeviceLayout, "object", hint: "DeviceLayoutsData with gamepadModelScale and device {pos,rot,scale}");
            Add(VmmCommands.SetTrackingLostFaceSwitchSetting, "object", hint: "{clipName,accessoryName}");
            Add(VmmCommands.ExTrackerSetFaceSwitchSetting, "object", hint: "{items:[{clipName,accessoryName,source,threshold,keepLipSync}]}");
            Add(VmmCommands.PlayWordToMotionItem, "action", false, hint: "{clip:string,builtIn:boolean}");
            Add(VmmCommands.SendWordToMotionPreviewInfo, "action", hint: "{clip:string,builtIn:boolean}");
            Add(VmmCommands.ReloadMotionRequests, "object", hint: "{items:[{word,clip,builtIn}]}");
            Add(VmmCommands.LoadMidiNoteToMotionMap, "object", hint: "{Items:[{ItemIndex,NoteNumber}]}");
            Add(VmmCommands.SetSingleAccessoryLayout, "object", hint: "AccessoryItemLayout");
            Add(VmmCommands.SetAccessoryLayout, "object", hint: "{Items:[AccessoryItemLayout]}");
            Add(VmmCommands.RequestResetAccessoryLayout, "action", hint: "{FileIds:[basename]}");

            // Complex settings and sensitive targets must be predeclared by
            // the operator. Clients can choose a key, not supply a path,
            // endpoint, script, clipboard content or arbitrary serialized IPC.
            Named(VmmCommands.OpenVrm);
            Named(VmmCommands.OpenVrmPreview);
            Named(VmmCommands.SetBackgroundImagePath);
            Named(VmmCommands.RequestLoadVRoidWithId);
            Named(VmmCommands.BuddyEnable);
            Named(VmmCommands.BuddyDisable);
            Named(VmmCommands.BuddyRefreshData);
            Named(VmmCommands.BuddySetProperty);
            Named(VmmCommands.BuddyInvokeAction);
            Named(VmmCommands.SetVMCPSources);
            Named(VmmCommands.SetVMCPSendSettings);
            Named(VmmCommands.ExTrackerSetCalibrateData);
            Named(VmmCommands.SetCalibrateFaceDataHighPower);
            Named(VmmCommands.SetKeyboardGameInputKeyAssign);
            Named(VmmCommands.SetGamepadGameInputKeyAssign);

            Add(VmmCommands.MouseButton, "internal", reason: "hardware input, not a control");
            Add(VmmCommands.StartupEnded, "internal", reason: "application lifecycle");
            Add(VmmCommands.DebugSendLargeData, "internal", reason: "debug transport");
            Add(VmmCommands.RequestCustomMotionDoctor, "unavailable", reason: "not implemented upstream");
            Add(VmmCommands.ExTrackerSetApplicationValue, "unavailable", reason: "no upstream receiver");
        }

        private void Named(VmmCommands command)
        {
            var targets = _bindings[command.ToString()] as JObject;
            var options = new JArray();
            if (targets != null)
                foreach (var key in targets.Properties().Select(p => p.Name))
                    if (key.Length is > 0 and <= 80 && key.All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
                        options.Add(key);
            Add(command, "action", hint: "{token:choice}", choices: options);
        }

        private string EncodeStructured(IAvatarScene scene, Entry item, JToken token)
        {
            var command = item.Command;
            if (item.Type == "string")
            {
                var text = Text(token);
                Require(text.Length < 4096);
                switch (command)
                {
                    case VmmCommands.SetImageQuality:
                        Require(Parse(Query(VmmCommands.GetQualitySettingsInfo))["ImageQualityNames"]
                            .Values<string>().Contains(text));
                        break;
                    case VmmCommands.SetCameraDeviceName:
                    case VmmCommands.SetMicrophoneDeviceName:
                        var list = command == VmmCommands.SetCameraDeviceName
                            ? VmmCommands.CameraDeviceNames : VmmCommands.MicrophoneDeviceNames;
                        Require(Parse(Query(list))["Names"].Values<string>().Contains(text));
                        break;
                    case VmmCommands.FaceOffsetClip:
                    case VmmCommands.FaceNeutralClip:
                        if (text.Length > 0)
                        {
                            var names = command == VmmCommands.FaceOffsetClip ? text.Split('\t') : new[] { text };
                            Require(names.All(scene.Expressions.ContainsKey));
                        }
                        break;
                }
                return text;
            }

            if (item.Choices != null)
            {
                var embedded = command == VmmCommands.OpenEmbeddedAvatar;
                var key = embedded ? "id" : "token";
                var selected = Text(Fields(token, key)[key]);
                Require(item.Choices.Values<string>().Contains(selected));
                if (embedded) return selected;
                var target = _bindings[item.Id][selected];
                return BoundTarget(command, target);
            }

            switch (command)
            {
                case VmmCommands.SetCustomCameraPosition:
                case VmmCommands.QuickLoadViewPoint:
                    var camera = Fields(token, "values", "hasHeadPosition", "headPosition");
                    var pose = ArrayOf(camera["values"], 6);
                    Require(pose.Count == 6 && pose.Any(v => Number(v, -360, 360) != 0));
                    for (var i = 0; i < 6; i++) Number(pose[i], i < 3 ? -25 : -360, i < 3 ? 25 : 360);
                    if (camera["hasHeadPosition"] != null && Boolean(camera["hasHeadPosition"]))
                        XYZ(camera["headPosition"], -25, 25);
                    else if (camera["headPosition"] != null) XYZ(camera["headPosition"], -25, 25);
                    break;
                case VmmCommands.SetDeviceLayout:
                    var names = new[] { "keyboard", "touchPad", "midi", "gamepad", "arcadeStick", "carHandle", "penTablet" };
                    var layout = Fields(token, names.Append("gamepadModelScale").ToArray());
                    Number(layout["gamepadModelScale"], 0.01f, 10);
                    foreach (var name in names)
                    {
                        if (layout[name] == null) continue;
                        var device = Fields(layout[name], "pos", "rot", "scale");
                        XYZ(device["pos"], -25, 25);
                        XYZ(device["rot"], -360, 360);
                        XYZ(device["scale"], 0.001f, 50);
                    }
                    break;
                case VmmCommands.SetHandDownModeCustomPose:
                    var hand = Fields(token, "IsValid", "LeftPosition", "LeftRotation");
                    Require(Boolean(hand["IsValid"]));
                    XYZ(hand["LeftPosition"], -3, 3);
                    XYZ(hand["LeftRotation"], -360, 360);
                    break;
                case VmmCommands.SetTrackingLostFaceSwitchSetting:
                    Fields(token, "clipName", "accessoryName");
                    ValidateClip(scene, token);
                    break;
                case VmmCommands.ExTrackerSetFaceSwitchSetting:
                    foreach (var v in ArrayOf(Fields(token, "items")["items"], 7))
                    {
                        Fields(v, "clipName", "accessoryName", "keepLipSync", "threshold", "source");
                        ValidateClip(scene, v);
                        Boolean(v["keepLipSync"]);
                        Integer(v["threshold"], 0, 100);
                        Require(Text(v["source"]) is "mouthSmile" or "eyeSquint" or "eyeWide" or
                            "browUp" or "browDown" or "cheekPuff" or "tongueOut");
                    }
                    break;
                case VmmCommands.PlayWordToMotionItem:
                case VmmCommands.SendWordToMotionPreviewInfo:
                    var motion = Fields(token, "clip", "builtIn");
                    var clip = Text(motion["clip"]);
                    var built = Boolean(motion["builtIn"]);
                    Require(scene.Loaded && ValidClip(clip, built) && scene.Motions(built).Contains(clip));
                    if (command == VmmCommands.PlayWordToMotionItem)
                        return MotionJson(clip, built, "agent").ToString(Formatting.None);
                    return MotionJson(clip, built, "preview").ToString(Formatting.None);
                case VmmCommands.ReloadMotionRequests:
                    var requests = new JArray();
                    foreach (var v in ArrayOf(Fields(token, "items")["items"], 1024))
                    {
                        Fields(v, "word", "clip", "builtIn");
                        var name = Text(v["clip"]);
                        var builtin = Boolean(v["builtIn"]);
                        var word = Text(v["word"]);
                        Require(word.Length <= 256 && !word.Any(char.IsControl) &&
                            ValidClip(name, builtin) && scene.Motions(builtin).Contains(name));
                        requests.Add(MotionJson(name, builtin, word));
                    }
                    return new JObject { ["Requests"] = requests }.ToString(Formatting.None);
                case VmmCommands.LoadMidiNoteToMotionMap:
                    foreach (var v in ArrayOf(Fields(token, "Items")["Items"], 128))
                    {
                        Fields(v, "ItemIndex", "NoteNumber");
                        Integer(v["ItemIndex"], 0, 1023);
                        Integer(v["NoteNumber"], 0, 127);
                    }
                    break;
                case VmmCommands.SetSingleAccessoryLayout:
                    CheckAccessory(token);
                    break;
                case VmmCommands.SetAccessoryLayout:
                    foreach (var v in ArrayOf(Fields(token, "Items")["Items"], 512)) CheckAccessory(v);
                    break;
                case VmmCommands.RequestResetAccessoryLayout:
                    foreach (var v in ArrayOf(Fields(token, "FileIds")["FileIds"], 512))
                        Require(ValidClip(Text(v), true));
                    break;
                default:
                    Require(item.Action);
                    Fields(token);
                    return null;
            }
            return token.ToString(Formatting.None);
        }

        private static JObject MotionJson(string clip, bool built, string word) => new()
        {
            ["MotionType"] = built ? 1 : 2, ["Word"] = word,
            ["CustomMotionClipName"] = built ? "" : clip, ["BuiltInAnimationClipName"] = built ? clip : "",
            ["PreferLipSync"] = true, ["UseBlendShape"] = false, ["BlendShapeValues"] = new JObject(),
            ["ExtraBlendShapeValues"] = new JArray(), ["AccessoryName"] = ""
        };

        private static void XYZ(JToken v, float low, float high)
        {
            Fields(v, "x", "y", "z");
            Number(v["x"], low, high);
            Number(v["y"], low, high);
            Number(v["z"], low, high);
        }

        private static void ValidateClip(IAvatarScene scene, JToken v)
        {
            var name = Text(v["clipName"]);
            var accessory = Text(v["accessoryName"]);
            Require(name.Length == 0 || scene.Expressions.ContainsKey(name));
            Require(accessory.Length == 0 || ValidClip(accessory, true));
        }

        private static void CheckAccessory(JToken item)
        {
            Fields(item, "FileId", "Name", "IsVisible", "AttachTarget", "Position", "Rotation", "Scale",
                "UseBillboardMode", "FramePerSecond", "ResolutionLimit", "UseAsBlinkEffect");
            Require(ValidClip(Text(item["FileId"]), true));
            if (item["Name"] != null) Require(Text(item["Name"]).Length <= 255);
            Boolean(item["IsVisible"]);
            Integer(item["AttachTarget"], 0, 6);
            XYZ(item["Position"], -25, 25);
            XYZ(item["Rotation"], -360, 360);
            XYZ(item["Scale"], 0.0001f, 100);
            Boolean(item["UseBillboardMode"]);
            Integer(item["FramePerSecond"], 0, 240);
            Integer(item["ResolutionLimit"], 0, 4);
            Boolean(item["UseAsBlinkEffect"]);
        }

        private static string BoundTarget(VmmCommands command, JToken target)
        {
            switch (command)
            {
                case VmmCommands.OpenVrm:
                case VmmCommands.OpenVrmPreview:
                case VmmCommands.SetBackgroundImagePath:
                case VmmCommands.BuddyEnable:
                case VmmCommands.BuddyDisable:
                    var path = Text(target);
                    if (command == VmmCommands.SetBackgroundImagePath && path.Length == 0) return "";
                    Require(path.Length > 3 && char.IsLetter(path[0]) && path[1] == ':' &&
                        (path[2] == '/' || path[2] == '\\') && !path.Substring(2).Contains(":") &&
                        !path.Contains("..") && !path.Any(char.IsControl) &&
                        path.IndexOfAny(new[] { '*', '?', '"', '<', '>', '|' }) < 0);
                    if (command is VmmCommands.BuddyEnable or VmmCommands.BuddyDisable) return path;
                    var extensions = command == VmmCommands.SetBackgroundImagePath
                        ? new[] { ".jpg", ".png", ".jpeg" } : new[] { ".vrm", ".mouv" };
                    Require(extensions.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)));
                    return path;
                case VmmCommands.RequestLoadVRoidWithId:
                    var name = Text(target);
                    Require(ValidClip(name, true));
                    return name;
                default:
                    // A named, operator-provisioned object only. No JSON from
                    // the MCP caller enters these complex configuration APIs.
                    Require(target is JObject);
                    return target.ToString(Formatting.None);
            }
        }
    }
}
