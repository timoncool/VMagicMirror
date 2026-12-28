using System;
using System.Collections.Generic;

namespace Baku.VMagicMirrorConfig
{
    internal sealed partial class AgentCatalog
    {
        // Only compare private calibration/device fields locally. They never
        // appear in the result, catalog, snapshots or confirmation prompt.
        private void ModelReset<T>(string id, string warning, Func<T> read, T defaults, Action reset,
            bool devices = false, bool network = false)
        {
            if (devices && !Enabled("devices") || network && !Enabled("network")) return;

            var required = new List<string> { "confirm" };
            if (devices) required.Add("allowDevices");
            if (network) required.Add("allowNetwork");
            var schema = new Dictionary<string, bool>();
            foreach (var key in required) schema[key] = true;

            Action(id, (args, _) =>
            {
                RequireKeys(args, required.ToArray());
                foreach (var key in required)
                    if (!args.GetProperty(key).GetBoolean()) throw new UnauthorizedAccessException();
                var before = read();
                var equal = EqualityComparer<T>.Default;
                return Confirm(id, MessageIndication.ResetSingleCategoryConfirmation, "",
                    () => equal.Equals(before, read()),
                    () =>
                    {
                        reset();
                        return new Result(new { id }, equal.Equals(read(), defaults), "wpf-category-readback");
                    }, warning);
            }, schema);
        }

        internal void AddCategoryResets(MotionSettingModel motion, GamepadSettingModel pad,
            ExternalTrackerSettingModel tracker, MicrophoneStatus microphone)
        {
            if (!Enabled("resets") || !Enabled("dialogs")) return;

            var m = MotionSetting.Default;
            var p = GamepadSetting.Default;
            var e = ExternalTrackerSetting.Default;
            ModelReset("Motion.ResetFaceBasicSetting", "The default settings may start camera and microphone input.",
                () => (motion.EnableFaceTracking.Value, motion.CameraDeviceName.Value,
                    motion.EnableWebCamApplyBlink.Value, motion.EnableWebCamQuickMotion.Value,
                    motion.WebCamMouseLookAtMode.Value, motion.EnableVoiceBasedMotion.Value,
                    motion.DisableFaceTrackingHorizontalFlip.Value, motion.EnableImageBasedHandTracking.Value,
                    motion.EnableImageBasedElbowTracking.Value, motion.AlwaysUseSingleMediaPipeTask.Value,
                    motion.EnableLipSync.Value, motion.LipSyncMicrophoneDeviceName.Value,
                    motion.MicrophoneSensitivity.Value, motion.AdjustLipSyncByVolume.Value,
                    microphone.ShowMicrophoneVolume.Value),
                (m.EnableFaceTracking, m.CameraDeviceName, m.EnableWebCamApplyBlink, m.EnableWebCamQuickMotion,
                    m.WebCamMouseLookAtMode, m.EnableVoiceBasedMotion, m.DisableFaceTrackingHorizontalFlip,
                    m.EnableImageBasedHandTracking, m.EnableImageBasedElbowTracking, m.AlwaysUseSingleMediaPipeTask,
                    m.EnableLipSync, m.LipSyncMicrophoneDeviceName, m.MicrophoneSensitivity, m.AdjustLipSyncByVolume, false),
                () =>
                {
                    motion.ResetFaceBasicSetting();
                    microphone.ShowMicrophoneVolume.Value = false;
                }, devices: true);

            ModelReset("Motion.ResetWebCameraHighPowerModeSettings", "This also resets tracker Perfect Sync.",
                () => (motion.DisableFaceTrackingHorizontalFlip.Value, motion.EnableWebCameraHighPowerModeLipSync.Value,
                    motion.EnableWebCamApplyBlink.Value, motion.EnableWebCamQuickMotion.Value,
                    motion.WebCamMouseLookAtMode.Value, motion.EnableBodyLeanZ.Value,
                    tracker.EnableExternalTrackerPerfectSync.Value),
                (m.DisableFaceTrackingHorizontalFlip, m.EnableWebCameraHighPowerModeLipSync,
                    m.EnableWebCamApplyBlink, m.EnableWebCamQuickMotion, m.WebCamMouseLookAtMode,
                    m.EnableBodyLeanZ, e.EnableExternalTrackerPerfectSync),
                () =>
                {
                    motion.ResetWebCameraHighPowerModeSettings();
                    tracker.EnableExternalTrackerPerfectSync.Value = e.EnableExternalTrackerPerfectSync;
                }, devices: true);

            ModelReset("ExternalTracker.ResetExternalTrackerSettings", "This clears calibration and network target settings.",
                () => (tracker.EnableExternalTrackerLipSync.Value, tracker.EnableExternalTrackerPerfectSync.Value,
                    tracker.TrackSourceType.Value, tracker.IFacialMocapTargetIpAddress.Value, tracker.CalibrateData.Value),
                (e.EnableExternalTrackerLipSync, e.EnableExternalTrackerPerfectSync, e.TrackSourceType,
                    e.IFacialMocapTargetIpAddress, e.CalibrateData),
                tracker.ResetSettingExceptFaceSwitch, devices: true, network: true);

            ModelReset("ExternalTracker.ResetFaceSwitchSetting", "This includes the tracking-lost expression.",
                () => (tracker.FaceSwitchSetting.ToJson(), tracker.SerializedFaceSwitchSetting.Value,
                    motion.SerializedTrackingLostFaceSwitchSetting.Value),
                (ExternalTrackerFaceSwitchSetting.LoadDefault().ToJson(), ExternalTrackerFaceSwitchSetting.LoadDefault().ToJson(),
                    m.SerializedTrackingLostFaceSwitchSetting),
                () =>
                {
                    tracker.ResetFaceSwitchSetting();
                    motion.ResetTrackingLostFaceSwitchSetting();
                });

            ModelReset("Gamepad.ResetGamepadSetting", "This may start gamepad input.",
                () => (pad.GamepadEnabled.Value, pad.PreferDirectInputGamepad.Value, pad.GamepadVisibility.Value,
                    pad.GamepadLeanNone.Value, pad.GamepadLeanLeftButtons.Value, pad.GamepadLeanLeftStick.Value,
                    pad.GamepadLeanRightStick.Value, pad.GamepadLeanReverseHorizontal.Value, pad.GamepadLeanReverseVertical.Value),
                (p.GamepadEnabled, p.PreferDirectInputGamepad, p.GamepadVisibility, p.GamepadLeanNone,
                    p.GamepadLeanLeftButtons, p.GamepadLeanLeftStick, p.GamepadLeanRightStick,
                    p.GamepadLeanReverseHorizontal, p.GamepadLeanReverseVertical), pad.ResetToDefault, devices: true);
        }
    }
}
