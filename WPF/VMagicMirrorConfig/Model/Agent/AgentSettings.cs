using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Baku.VMagicMirrorConfig
{
    internal sealed partial class AgentCatalog
    {
        // Explicit bindings and panel ranges. Adding a new RProperty must not
        // silently grant a local client permission to edit it. Device/network
        // start switches are read-only; paths and serialized inputs are private.
        internal static AgentCatalog FromLiveSettings()
        {
            var resolver = ModelResolver.Instance;
            var root = resolver.Resolve<RootSettingModel>();
            var catalog = new AgentCatalog();
            catalog.ConfigureEditors(Environment.GetEnvironmentVariable("VMM_WPF_EDIT"));
            catalog.AddLayout(root.Layout);
            catalog.AddRoot(root, resolver.Resolve<AvatarLoader>(), resolver.Resolve<IMessageReceiver>());
            if (Environment.GetEnvironmentVariable("VMM_WPF_PRESETS") == "save")
                catalog.AddPresets(SpecialFilePath.GetSaveFilePath, resolver.Resolve<SettingFileIo>().CaptureInternalPreset);
            catalog.AddAutomation(root.Automation);
            catalog.AddBuddy(root.Buddy);
            catalog.AddExternalTracker(root.ExternalTracker);
            catalog.AddGameInput(resolver.Resolve<GameInputSettingModel>());
            catalog.AddGamepad(root.Gamepad);
            catalog.AddHotKey(resolver.Resolve<HotKeySettingModel>());
            catalog.AddLight(root.Light);
            catalog.AddMotion(root.Motion, resolver.Resolve<FaceMotionBlendShapeNameStore>());
            catalog.AddPreference(resolver.Resolve<PreferenceSettingModel>());
            catalog.AddVMCP(root.VMCP);
            catalog.AddWindow(root.Window);
            catalog.AddWordToMotion(root.WordToMotion);
            if (catalog.Enabled("motion"))
                catalog.AddMotionEditor(root.WordToMotion,
                    () => resolver.Resolve<CustomMotionList>().CustomMotionClipNames.ToArray(),
                    () => root.Accessory.Files.Select(f => f.FileId).ToArray(),
                    resolver.Resolve<WordToMotionRuntimeConfig>().LoadDefaultItems);
            if (catalog.Enabled("bindings"))
            {
                catalog.AddHotKeyEditor(resolver.Resolve<HotKeySettingModel>(),
                    () => root.Accessory.Files.Select(f => f.FileId).ToArray(),
                    () => root.WordToMotion.MotionRequests.Requests.Length);
                catalog.AddGameEditor(resolver.Resolve<GameInputSettingModel>(), Environment.GetEnvironmentVariable("VMM_WPF_KEY_SLOTS"));
            }
            catalog.AddUi();
            if (catalog.Enabled("resets") && catalog.Enabled("dialogs"))
                catalog.AddCategoryResets(root.Motion, root.Gamepad, root.ExternalTracker, resolver.Resolve<MicrophoneStatus>());
            return catalog;
        }

        internal void AddAutomation(AutomationSettingModel m)
        {
            Property("Automation.IsAutomationEnabled", m.IsAutomationEnabled, "boolean");
            Property("Automation.AutomationPortNumber", m.AutomationPortNumber, "integer");
        }

        internal void AddBuddy(BuddySettingModel m)
        {
            Bool("Buddy.SyncShadowToMainAvatar", m.SyncShadowToMainAvatar);
            Property("Buddy.DeveloperModeActive", m.DeveloperModeActive, "boolean");
            Property("Buddy.InteractionApiEnabled", m.InteractionApiEnabled, "boolean");
            Property("Buddy.DeveloperModeLogLevel", m.DeveloperModeLogLevel, "integer");
        }

        internal void AddExternalTracker(ExternalTrackerSettingModel m)
        {
            Property("ExternalTracker.EnableExternalTracking", m.EnableExternalTracking, "boolean");
            Bool("ExternalTracker.EnableExternalTrackerLipSync", m.EnableExternalTrackerLipSync);
            Bool("ExternalTracker.EnableExternalTrackerPerfectSync", m.EnableExternalTrackerPerfectSync);
            Property("ExternalTracker.TrackSourceType", m.TrackSourceType, "integer");
        }

        internal void AddGameInput(GameInputSettingModel m)
        {
            Property("GameInput.GamepadEnabled", m.GamepadEnabled, "boolean");
            Property("GameInput.KeyboardEnabled", m.KeyboardEnabled, "boolean");
            Bool("GameInput.AlwaysRun", m.AlwaysRun);
            Property("GameInput.LocomotionStyle", m.LocomotionStyle, "integer", json => (GameInputLocomotionStyle)Integer(json, 0, 2), 0, 2);
            Bool("GameInput.UseMouseToLookAround", m.UseMouseToLookAround);
            Bool("GameInput.UseWasdMove", m.UseWasdMove);
            Bool("GameInput.UseArrowKeyMove", m.UseArrowKeyMove);
            Bool("GameInput.UseShiftRun", m.UseShiftRun);
            Bool("GameInput.UseSpaceJump", m.UseSpaceJump);
        }

        internal void AddGamepad(GamepadSettingModel m)
        {
            Property("Gamepad.GamepadEnabled", m.GamepadEnabled, "boolean");
            Property("Gamepad.PreferDirectInputGamepad", m.PreferDirectInputGamepad, "boolean");
            Bool("Gamepad.GamepadVisibility", m.GamepadVisibility);
            Bool("Gamepad.GamepadLeanNone", m.GamepadLeanNone);
            Bool("Gamepad.GamepadLeanLeftButtons", m.GamepadLeanLeftButtons);
            Bool("Gamepad.GamepadLeanLeftStick", m.GamepadLeanLeftStick);
            Bool("Gamepad.GamepadLeanRightStick", m.GamepadLeanRightStick);
            Bool("Gamepad.GamepadLeanReverseHorizontal", m.GamepadLeanReverseHorizontal);
            Bool("Gamepad.GamepadLeanReverseVertical", m.GamepadLeanReverseVertical);
            Reset("Gamepad.ResetVisibility", m.ResetVisibility, () => !m.GamepadVisibility.Value);
        }

        internal void AddHotKey(HotKeySettingModel m)
        {
            Property("HotKey.EnableHotKey", m.EnableHotKey, "boolean");
        }

        internal void AddLight(LightSettingModel m)
        {
            Int("Light.AntiAliasStyle", m.AntiAliasStyle, 0, 4);
            Int("Light.TargetFramerateStyle", m.TargetFramerateStyle, 0, 2);
            Bool("Light.UseFrameReductionEffect", m.UseFrameReductionEffect);
            Bool("Light.DisableHdrAlways", m.DisableHdrAlways);
            Int("Light.LightIntensity", m.LightIntensity, 0, 500);
            Int("Light.LightYaw", m.LightYaw, -180, 180);
            Int("Light.LightPitch", m.LightPitch, -90, 90);
            Int("Light.LightR", m.LightR, 0, 255);
            Int("Light.LightG", m.LightG, 0, 255);
            Int("Light.LightB", m.LightB, 0, 255);
            // This switch starts a desktop capture, not just a lighting effect.
            Property("Light.UseDesktopLightAdjust", m.UseDesktopLightAdjust, "boolean");
            Bool("Light.EnableShadow", m.EnableShadow);
            Int("Light.ShadowR", m.ShadowR, 0, 255);
            Int("Light.ShadowG", m.ShadowG, 0, 255);
            Int("Light.ShadowB", m.ShadowB, 0, 255);
            Int("Light.ShadowBlur", m.ShadowBlur, 0, 100);
            Int("Light.ShadowIntensity", m.ShadowIntensity, 0, 100);
            Int("Light.ShadowYaw", m.ShadowYaw, -180, 180);
            Int("Light.ShadowPitch", m.ShadowPitch, -90, 90);
            Int("Light.ShadowDepthOffset", m.ShadowDepthOffset, 1, 250);
            Bool("Light.EnableFixedShadowAlways", m.EnableFixedShadowAlways);
            Bool("Light.EnableFixedShadowWhenLocomotionActive", m.EnableFixedShadowWhenLocomotionActive);
            Bool("Light.EnableAmbientOcclusion", m.EnableAmbientOcclusion);
            Int("Light.AmbientOcclusionIntensity", m.AmbientOcclusionIntensity, 0, 200);
            Int("Light.AmbientOcclusionR", m.AmbientOcclusionR, 0, 255);
            Int("Light.AmbientOcclusionG", m.AmbientOcclusionG, 0, 255);
            Int("Light.AmbientOcclusionB", m.AmbientOcclusionB, 0, 255);
            Bool("Light.EnableBloom", m.EnableBloom);
            Int("Light.BloomIntensity", m.BloomIntensity, 0, 500);
            Int("Light.BloomThreshold", m.BloomThreshold, 0, 500);
            Int("Light.BloomR", m.BloomR, 0, 255);
            Int("Light.BloomG", m.BloomG, 0, 255);
            Int("Light.BloomB", m.BloomB, 0, 255);
            Bool("Light.EnableOutlineEffect", m.EnableOutlineEffect);
            Int("Light.OutlineEffectThickness", m.OutlineEffectThickness, 1, 150);
            Bool("Light.OutlineEffectHighQualityMode", m.OutlineEffectHighQualityMode);
            Int("Light.OutlineEffectR", m.OutlineEffectR, 0, 255);
            Int("Light.OutlineEffectG", m.OutlineEffectG, 0, 255);
            Int("Light.OutlineEffectB", m.OutlineEffectB, 0, 255);
            Bool("Light.RimEnabled", m.RimEnabled);
            Int("Light.RimIntensity", m.RimIntensity, 0, 100);
            Int("Light.RimThickness", m.RimThickness, 0, 100);
            Int("Light.RimAngle", m.RimAngle, 0, 360);
            Int("Light.RimR", m.RimR, 0, 255);
            Int("Light.RimG", m.RimG, 0, 255);
            Int("Light.RimB", m.RimB, 0, 255);
            Int("Light.RimHdrColorIntensity", m.RimHdrColorIntensity, -10, 100);
            Bool("Light.EnableWind", m.EnableWind);
            Int("Light.WindStrength", m.WindStrength, 10, 1000);
            Int("Light.WindInterval", m.WindInterval, 10, 500);
            Int("Light.WindYaw", m.WindYaw, -180, 180);

            var defaults = LightSetting.Default;
            Reset("Light.ResetImageQuality", m.ResetImageQuality, () =>
                m.TargetFramerateStyle.Value == defaults.TargetFramerateStyle &&
                m.UseFrameReductionEffect.Value == defaults.UseFrameReductionEffect &&
                m.DisableHdrAlways.Value == defaults.DisableHdrAlways);
            Reset("Light.ResetLightSetting", m.ResetLightSetting, () =>
                m.LightR.Value == defaults.LightR &&
                m.LightG.Value == defaults.LightG &&
                m.LightB.Value == defaults.LightB &&
                m.LightIntensity.Value == defaults.LightIntensity &&
                m.LightYaw.Value == defaults.LightYaw &&
                m.LightPitch.Value == defaults.LightPitch);
            Reset("Light.ResetShadowSetting", m.ResetShadowSetting, () =>
                m.EnableShadow.Value == defaults.EnableShadow &&
                m.ShadowR.Value == defaults.ShadowR &&
                m.ShadowG.Value == defaults.ShadowG &&
                m.ShadowB.Value == defaults.ShadowB &&
                m.ShadowBlur.Value == defaults.ShadowBlur &&
                m.ShadowIntensity.Value == defaults.ShadowIntensity &&
                m.ShadowYaw.Value == defaults.ShadowYaw &&
                m.ShadowPitch.Value == defaults.ShadowPitch &&
                m.ShadowDepthOffset.Value == defaults.ShadowDepthOffset &&
                m.EnableFixedShadowAlways.Value == defaults.EnableFixedShadowAlways &&
                m.EnableFixedShadowWhenLocomotionActive.Value == defaults.EnableFixedShadowWhenLocomotionActive);
            Reset("Light.ResetAmbientOcclusionSetting", m.ResetAmbientOcclusionSetting, () =>
                m.EnableAmbientOcclusion.Value == defaults.EnableAmbientOcclusion &&
                m.AmbientOcclusionIntensity.Value == defaults.AmbientOcclusionIntensity &&
                m.AmbientOcclusionR.Value == defaults.AmbientOcclusionR &&
                m.AmbientOcclusionG.Value == defaults.AmbientOcclusionG &&
                m.AmbientOcclusionB.Value == defaults.AmbientOcclusionB);
            Reset("Light.ResetBloomSetting", m.ResetBloomSetting, () =>
                m.EnableBloom.Value == defaults.EnableBloom &&
                m.BloomR.Value == defaults.BloomR &&
                m.BloomG.Value == defaults.BloomG &&
                m.BloomB.Value == defaults.BloomB &&
                m.BloomIntensity.Value == defaults.BloomIntensity &&
                m.BloomThreshold.Value == defaults.BloomThreshold);
            Reset("Light.ResetOutlineEffectSetting", m.ResetOutlineEffectSetting, () =>
                m.EnableOutlineEffect.Value == defaults.EnableOutlineEffect &&
                m.OutlineEffectThickness.Value == defaults.OutlineEffectThickness &&
                m.OutlineEffectR.Value == defaults.OutlineEffectR &&
                m.OutlineEffectG.Value == defaults.OutlineEffectG &&
                m.OutlineEffectB.Value == defaults.OutlineEffectB &&
                m.OutlineEffectHighQualityMode.Value == defaults.OutlineEffectHighQualityMode);
            Reset("Light.ResetRimSetting", m.ResetRimSetting, () =>
                m.RimEnabled.Value == defaults.RimEnabled &&
                m.RimIntensity.Value == defaults.RimIntensity &&
                m.RimThickness.Value == defaults.RimThickness &&
                m.RimAngle.Value == defaults.RimAngle &&
                m.RimR.Value == defaults.RimR &&
                m.RimG.Value == defaults.RimG &&
                m.RimB.Value == defaults.RimB &&
                m.RimHdrColorIntensity.Value == defaults.RimHdrColorIntensity);
            Reset("Light.ResetWindSetting", m.ResetWindSetting, () =>
                m.EnableWind.Value == defaults.EnableWind &&
                m.WindStrength.Value == defaults.WindStrength &&
                m.WindInterval.Value == defaults.WindInterval &&
                m.WindYaw.Value == defaults.WindYaw);
        }

        internal void AddMotion(MotionSettingModel m, FaceMotionBlendShapeNameStore clips)
        {
            _items.Add("Motion.ClipNames", new("array", () => clips.BlendShapeNames.ToArray()));
            string Clip(JsonElement json) => json.GetString() is { } clip && (clip == "" || clips.BlendShapeNames.Contains(clip))
                ? clip : throw new InvalidDataException();
            Int("Motion.KeyboardAndMouseMotionMode", m.KeyboardAndMouseMotionMode, -1, 2);
            Int("Motion.GamepadMotionMode", m.GamepadMotionMode, 0, 2);
            Bool("Motion.EnableNoHandTrackMode", m.EnableNoHandTrackMode);
            Property("Motion.EnableGameInputLocomotionMode", m.EnableGameInputLocomotionMode, "boolean");
            Bool("Motion.EnableTwistBodyMotion", m.EnableTwistBodyMotion);
            Int("Motion.TwistBodyMotionStrength", m.TwistBodyMotionStrength, 0, 200);
            Int("Motion.SpineAngleOffset", m.SpineAngleOffset, -100, 100);
            Bool("Motion.EnableCustomHandDownPose", m.EnableCustomHandDownPose);
            Property("Motion.CustomHandDownPose", m.CustomHandDownPose, "string");
            Property("Motion.EnableFaceTracking", m.EnableFaceTracking, "boolean");
            Bool("Motion.EnableBodyLeanZ", m.EnableBodyLeanZ);
            Bool("Motion.EnableBlinkAdjust", m.EnableBlinkAdjust);
            Property("Motion.EnableVoiceBasedMotion", m.EnableVoiceBasedMotion, "boolean");
            Bool("Motion.DisableFaceTrackingHorizontalFlip", m.DisableFaceTrackingHorizontalFlip);
            Property("Motion.EnableWebCamHighPowerMode", m.EnableWebCamHighPowerMode, "boolean");
            Bool("Motion.EnableWebCamApplyBlink", m.EnableWebCamApplyBlink);
            Bool("Motion.EnableWebCamQuickMotion", m.EnableWebCamQuickMotion);
            Int("Motion.WebCamMouseLookAtMode", m.WebCamMouseLookAtMode, 0, 2);
            Property("Motion.EnableImageBasedHandTracking", m.EnableImageBasedHandTracking, "boolean");
            Property("Motion.EnableImageBasedElbowTracking", m.EnableImageBasedElbowTracking, "boolean");
            Bool("Motion.AlwaysUseSingleMediaPipeTask", m.AlwaysUseSingleMediaPipeTask);
            Bool("Motion.ShowEffectDuringHandTracking", m.ShowEffectDuringHandTracking);
            Bool("Motion.DisableHandTrackingHorizontalFlip", m.DisableHandTrackingHorizontalFlip);
            Property("Motion.EnableSendHandTrackingResult", m.EnableSendHandTrackingResult, "boolean");
            Int("Motion.HandTrackingMotionScale", m.HandTrackingMotionScale, 1, 300);
            Int("Motion.HandTrackingMotionOffsetX", m.HandTrackingMotionOffsetX, -100, 100);
            Int("Motion.HandTrackingMotionOffsetY", m.HandTrackingMotionOffsetY, -100, 100);
            Int("Motion.HandTrackingHeadPoseAdjustFactor", m.HandTrackingHeadPoseAdjustFactor, 0, 100);
            Int("Motion.FaceDefaultFun", m.FaceDefaultFun, 0, 100);
            Property("Motion.FaceNeutralClip", m.FaceNeutralClip, "string", Clip);
            Property("Motion.FaceOffsetClip", m.FaceOffsetClip, "string", Clip);
            Bool("Motion.MoveEyesDuringFaceClipApplied", m.MoveEyesDuringFaceClipApplied);
            Bool("Motion.DisableBlendShapeInterpolate", m.DisableBlendShapeInterpolate);
            Bool("Motion.PerfectSyncExpressionCaseSensitive", m.PerfectSyncExpressionCaseSensitive);
            Bool("Motion.PerfectSyncUseMeshBlendShapes", m.PerfectSyncUseMeshBlendShapes);
            Property("Motion.EnableWebCameraHighPowerModeLipSync", m.EnableWebCameraHighPowerModeLipSync, "boolean");
            Int("Motion.WebCamEyeOpenBlinkValue", m.WebCamEyeOpenBlinkValue, 0, 100);
            Int("Motion.WebCamEyeCloseBlinkValue", m.WebCamEyeCloseBlinkValue, 0, 100);
            Bool("Motion.WebCamEyeApplySameBlinkValueBothEye", m.WebCamEyeApplySameBlinkValueBothEye);
            Bool("Motion.WebCamEyeApplyCorrectionToPerfectSync", m.WebCamEyeApplyCorrectionToPerfectSync);
            Bool("Motion.UseAvatarEyeBoneMap", m.UseAvatarEyeBoneMap);
            Int("Motion.EyeBoneRotationScale", m.EyeBoneRotationScale, 1, 500);
            Int("Motion.EyeBoneRotationScaleWithMap", m.EyeBoneRotationScaleWithMap, 1, 500);
            Property("Motion.EnableLipSync", m.EnableLipSync, "boolean");
            Int("Motion.MicrophoneSensitivity", m.MicrophoneSensitivity, -50, 50);
            Bool("Motion.AdjustLipSyncByVolume", m.AdjustLipSyncByVolume);
            Bool("Motion.EnableHidRandomTyping", m.EnableHidRandomTyping);
            Bool("Motion.EnableShoulderMotionModify", m.EnableShoulderMotionModify);
            Int("Motion.ShoulderRotationOffset", m.ShoulderRotationOffset, -200, 200);
            Bool("Motion.EnableHandDownTimeout", m.EnableHandDownTimeout);
            Int("Motion.WaistWidth", m.WaistWidth, 1, 100);
            Int("Motion.ElbowCloseStrength", m.ElbowCloseStrength, 0, 100);
            Bool("Motion.EnableFpsAssumedRightHand", m.EnableFpsAssumedRightHand);
            Bool("Motion.ShowPresentationPointer", m.ShowPresentationPointer);
            Int("Motion.PresentationArmRadiusMin", m.PresentationArmRadiusMin, 1, 100);
            Int("Motion.LengthFromWristToTip", m.LengthFromWristToTip, 0, 50);
            Int("Motion.HandYOffsetBasic", m.HandYOffsetBasic, 0, 50);
            Int("Motion.HandYOffsetAfterKeyDown", m.HandYOffsetAfterKeyDown, 0, 50);
            Bool("Motion.EnableWaitMotion", m.EnableWaitMotion);
            Int("Motion.WaitMotionScale", m.WaitMotionScale, 1, 500);
            Int("Motion.WaitMotionPeriod", m.WaitMotionPeriod, 1, 30);

            var defaults = MotionSetting.Default;
            Reset("Motion.ResetFaceEyeSetting", m.ResetFaceEyeSetting, () =>
                m.EnableBlinkAdjust.Value == defaults.EnableBlinkAdjust &&
                m.MoveEyesDuringFaceClipApplied.Value == defaults.MoveEyesDuringFaceClipApplied &&
                m.UseAvatarEyeBoneMap.Value == defaults.UseAvatarEyeBoneMap &&
                m.EyeBoneRotationScale.Value == defaults.EyeBoneRotationScale &&
                m.EyeBoneRotationScaleWithMap.Value == defaults.EyeBoneRotationScaleWithMap);
            Reset("Motion.ResetFaceBlendShapeSetting", m.ResetFaceBlendShapeSetting, () =>
                m.FaceDefaultFun.Value == defaults.FaceDefaultFun &&
                m.FaceNeutralClip.Value == defaults.FaceNeutralClip &&
                m.FaceOffsetClip.Value == defaults.FaceOffsetClip &&
                m.DisableBlendShapeInterpolate.Value == defaults.DisableBlendShapeInterpolate);
            Reset("Motion.ResetPerfectSyncSetting", m.ResetPerfectSyncSetting, () =>
                m.PerfectSyncExpressionCaseSensitive.Value == defaults.PerfectSyncExpressionCaseSensitive &&
                m.PerfectSyncUseMeshBlendShapes.Value == defaults.PerfectSyncUseMeshBlendShapes);
            Reset("Motion.ResetArmSetting", m.ResetArmSetting, () =>
                m.KeyboardAndMouseMotionMode.Value == defaults.KeyboardAndMouseMotionMode &&
                m.GamepadMotionMode.Value == defaults.GamepadMotionMode &&
                m.EnableHidRandomTyping.Value == defaults.EnableHidRandomTyping &&
                m.EnableHandDownTimeout.Value == defaults.EnableHandDownTimeout &&
                m.WaistWidth.Value == defaults.WaistWidth &&
                m.ElbowCloseStrength.Value == defaults.ElbowCloseStrength &&
                m.EnableFpsAssumedRightHand.Value == defaults.EnableFpsAssumedRightHand &&
                m.ShowPresentationPointer.Value == defaults.ShowPresentationPointer &&
                m.PresentationArmRadiusMin.Value == defaults.PresentationArmRadiusMin);
            Reset("Motion.ResetShoulderAndBackSetting", m.ResetShoulderAndBackSetting, () =>
                m.SpineAngleOffset.Value == defaults.SpineAngleOffset &&
                m.EnableShoulderMotionModify.Value == defaults.EnableShoulderMotionModify &&
                m.ShoulderRotationOffset.Value == defaults.ShoulderRotationOffset);
            Reset("Motion.ResetHandSetting", m.ResetHandSetting, () =>
                m.LengthFromWristToTip.Value == defaults.LengthFromWristToTip &&
                m.HandYOffsetBasic.Value == defaults.HandYOffsetBasic &&
                m.HandYOffsetAfterKeyDown.Value == defaults.HandYOffsetAfterKeyDown);
            Reset("Motion.ResetWaitMotionSetting", m.ResetWaitMotionSetting, () =>
                m.EnableWaitMotion.Value == defaults.EnableWaitMotion &&
                m.WaitMotionScale.Value == defaults.WaitMotionScale &&
                m.WaitMotionPeriod.Value == defaults.WaitMotionPeriod);
        }

        internal void AddPreference(PreferenceSettingModel m)
        {
            Bool("Preference.MinimizeOnLaunch", m.MinimizeOnLaunch);
            Bool("Preference.ShowVMCPTabOnControlPanel", m.ShowVMCPTabOnControlPanel);
            Property("Preference.SkipLocalVrmLicenseCheck", m.SkipLocalVrmLicenseCheck, "boolean");
        }

        internal void AddVMCP(VMCPSettingModel m)
        {
            Property("VMCP.VMCPEnabled", m.VMCPEnabled, "boolean");
            Bool("VMCP.EnableVMCPReceiveLerp", m.EnableVMCPReceiveLerp);
            Bool("VMCP.EnableUpperBodyAdditionalMove", m.EnableUpperBodyAdditionalMove);
            Property("VMCP.VMCPSendEnabled", m.VMCPSendEnabled, "boolean");
            Bool("VMCP.ShowEffectDuringVMCPSendEnabled", m.ShowEffectDuringVMCPSendEnabled);
        }

        internal void AddWindow(WindowSettingModel m)
        {
            Int("Window.R", m.R, 0, 255);
            Int("Window.G", m.G, 0, 255);
            Int("Window.B", m.B, 0, 255);
            Bool("Window.IsTransparent", m.IsTransparent);
            Bool("Window.WindowDraggable", m.WindowDraggable);
            Bool("Window.TopMost", m.TopMost);
            Int("Window.WholeWindowTransparencyLevel", m.WholeWindowTransparencyLevel, 0, 4);
            Int("Window.AlphaValueOnTransparent", m.AlphaValueOnTransparent, 32, 255);
            Property("Window.EnableSpoutOutput", m.EnableSpoutOutput, "boolean");
            Int("Window.SpoutResolutionType", m.SpoutResolutionType, 0, 8);
            Bool("Window.EnableCrop", m.EnableCrop);
            Float("Window.CropSize", m.CropSize, 0, 100);
            Float("Window.CropBorderWidth", m.CropBorderWidth, 0, 10);
            Int("Window.CropSquareRate", m.CropSquareRate, 0, 100);
            Int("Window.CropBorderR", m.CropBorderR, 0, 255);
            Int("Window.CropBorderG", m.CropBorderG, 0, 255);
            Int("Window.CropBorderB", m.CropBorderB, 0, 255);

            var defaults = WindowSetting.Default;
            Reset("Window.ResetBackgroundColor", m.ResetBackgroundColor, () =>
                m.R.Value == defaults.R &&
                m.G.Value == defaults.G &&
                m.B.Value == defaults.B);
            Reset("Window.ResetOpacity", m.ResetOpacity, () =>
                m.WholeWindowTransparencyLevel.Value == defaults.WholeWindowTransparencyLevel &&
                m.AlphaValueOnTransparent.Value == defaults.AlphaValueOnTransparent);
            Reset("Window.ResetSpoutOutput", m.ResetSpoutOutput, () =>
                m.EnableSpoutOutput.Value == defaults.EnableSpoutOutput &&
                m.SpoutResolutionType.Value == defaults.SpoutResolutionType);
            Reset("Window.ResetCrop", m.ResetCrop, () =>
                m.EnableCrop.Value == defaults.EnableCrop &&
                m.CropSize.Value == defaults.CropSize &&
                m.CropBorderWidth.Value == defaults.CropBorderWidth &&
                m.CropSquareRate.Value == defaults.CropSquareRate &&
                m.CropBorderR.Value == defaults.CropBorderR &&
                m.CropBorderG.Value == defaults.CropBorderG &&
                m.CropBorderB.Value == defaults.CropBorderB);
        }

        internal void AddWordToMotion(WordToMotionSettingModel m)
        {
            Property("WordToMotion.SelectedDeviceType", m.SelectedDeviceType, "integer");
            Property("WordToMotion.EnablePreview", m.EnablePreview, "boolean");
            AddMotionPlayback(m);
        }
    }
}
