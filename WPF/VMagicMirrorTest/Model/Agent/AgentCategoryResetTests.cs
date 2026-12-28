using Baku.VMagicMirror;
using NUnit.Framework;
using System;
using System.IO;
using System.Threading.Tasks;

namespace Baku.VMagicMirrorConfig.Test
{
    public partial class AgentEditorTests
    {
        [Test]
        public async Task CategoryResetsRestoreAllAffectedModelsAndPreserveOtherCategories()
        {
            using var h = new IsolatedAgent("resets,dialogs,devices,network", (_, _) => Task.FromResult(true));
            var deviceArgs = new { confirm = true, allowDevices = true };
            h.Motion.CameraDeviceName.Value = "fake-device";
            h.Motion.EnableFaceTracking.Value = false;
            h.Motion.EnableLipSync.Value = false;
            h.Microphone.ShowMicrophoneVolume.Value = true;
            h.Tracker.EnableExternalTrackerPerfectSync.Value = true;
            h.Tracker.IFacialMocapTargetIpAddress.Value = "fake-target";
            h.Tracker.CalibrateData.Value = "fake-calibration";
            h.Tracker.FaceSwitchSetting.Items[0].ThresholdPercent = 29;
            h.Tracker.SaveFaceSwitchSetting();
            h.Motion.SerializedTrackingLostFaceSwitchSetting.Value = "fake-tracking";
            h.Pad.GamepadEnabled.Value = false;
            h.Pad.GamepadLeanRightStick.Value = true;
            h.Sent.Clear();

            var result = await Verified(h, "Motion.ResetFaceBasicSetting", deviceArgs);
            Assert.That(result.ToString(), Does.Not.Contain("fake-"));
            Assert.That(h.Motion.CameraDeviceName.Value, Is.Empty);
            Assert.That(h.Motion.EnableFaceTracking.Value, Is.EqualTo(MotionSetting.Default.EnableFaceTracking));
            Assert.That(h.Microphone.ShowMicrophoneVolume.Value, Is.False);
            Assert.That(h.Tracker.EnableExternalTrackerPerfectSync.Value, Is.True);
            await Verified(h, "Motion.ResetWebCameraHighPowerModeSettings", deviceArgs);
            Assert.That(h.Tracker.EnableExternalTrackerPerfectSync.Value, Is.False);
            await Verified(h, "ExternalTracker.ResetExternalTrackerSettings",
                new { confirm = true, allowDevices = true, allowNetwork = true });
            Assert.That(h.Tracker.IFacialMocapTargetIpAddress.Value, Is.Empty);
            Assert.That(h.Tracker.CalibrateData.Value, Is.Empty);
            Assert.That(h.Tracker.FaceSwitchSetting.Items[0].ThresholdPercent, Is.EqualTo(29));
            await Verified(h, "ExternalTracker.ResetFaceSwitchSetting", new { confirm = true });
            Assert.That(h.Tracker.FaceSwitchSetting.Items[0].ThresholdPercent, Is.EqualTo(70));
            Assert.That(h.Motion.SerializedTrackingLostFaceSwitchSetting.Value, Is.Empty);
            await Verified(h, "Gamepad.ResetGamepadSetting", deviceArgs);
            Assert.That(h.Pad.GamepadLeanLeftStick.Value, Is.True);
            Assert.That(h.Pad.GamepadEnabled.Value, Is.True);
            Assert.That(h.Sent, Does.Contain(VmmCommands.EnableGamepad));
            Assert.That(h.Sent, Does.Contain(VmmCommands.ExTrackerSetFaceSwitchSetting));
            Assert.That((await Get(h, "Agent.LastApproval")).ToString(), Does.Not.Contain("fake-"));
        }

        [Test]
        public async Task CategoryResetsRequireEachOptInAndRejectStaleApprovals()
        {
            const string id = "Motion.ResetFaceBasicSetting";
            var deviceArgs = new { confirm = true, allowDevices = true };
            foreach (string groups in new[] { "", "resets,devices", "dialogs,devices", "dialogs,resets" })
            {
                using var disabled = new IsolatedAgent(groups, (_, _) => Task.FromResult(true));
                await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(disabled, id, deviceArgs));
                Assert.That(disabled.Sent, Is.Empty);
            }
            var decision = new TaskCompletionSource<bool>();
            using var h = new IsolatedAgent("resets,dialogs,devices", (_, _) => decision.Task);
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, id, new { confirm = true }));
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, "ExternalTracker.ResetExternalTrackerSettings",
                new { confirm = true, allowDevices = true, allowNetwork = true }));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Invoke(h, id,
                new { confirm = true, allowDevices = false }));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Request(h, "/invoke",
                new { id, arguments = deviceArgs }, true));
            Assert.That(h.Sent, Is.Empty);
            var pending = await Invoke(h, id, deviceArgs);
            Assert.That(pending.GetProperty("verified").GetBoolean(), Is.False);
            h.Motion.MicrophoneSensitivity.Value = 6;
            h.Sent.Clear();
            decision.SetResult(true);
            Assert.That((await Get(h, "Agent.LastApproval")).GetProperty("verification").GetString(), Is.EqualTo("stale"));
            Assert.That(h.Motion.MicrophoneSensitivity.Value, Is.EqualTo(6));
            Assert.That(h.Sent, Is.Empty);
        }
    }
}
