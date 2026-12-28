using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Baku.VMagicMirrorConfig
{
    internal sealed partial class AgentCatalog
    {
        internal void AddLayout(LayoutSettingModel model)
        {
            Int("Layout.CameraFov", model.CameraFov, 1, 179);
            Int("Layout.SelectedTypingEffectId", model.SelectedTypingEffectId, -1, 4, -1, 0, 1, 3, 4);
            Bool("Layout.MidiControllerVisibility", model.MidiControllerVisibility);
            Bool("Layout.HidVisibility", model.HidVisibility);
            Bool("Layout.PenVisibility", model.PenVisibility);
            Bool("Layout.HideUnusedDevices", model.HideUnusedDevices);
            Bool("Layout.EnableFreeCameraMode", model.EnableFreeCameraMode);
            Bool("Layout.EnableDeviceFreeLayout", model.EnableDeviceFreeLayout);
            Property("Layout.EnableMidiRead", model.EnableMidiRead, "boolean");
            Property("Layout.CameraPosition", model.CameraPosition, "string");
            Property("Layout.DeviceLayout", model.DeviceLayout, "string");
            Property("Layout.QuickSave1", model.QuickSave1, "string");
            Property("Layout.QuickSave2", model.QuickSave2, "string");
            Property("Layout.QuickSave3", model.QuickSave3, "string");

            var slotArgs = new { slot = new { type = "integer", min = 1, max = 3 } };
            Action("Layout.QuickSaveViewPoint", async (args, cancellation) =>
            {
                int slot = Slot(args);
                var pos = await model.ReadCurrentViewPoint().WaitAsync(cancellation);
                ValidatePosition(pos);
                cancellation.ThrowIfCancellationRequested();
                string saved = model.StoreViewPoint(slot, pos);
                string actual = model.GetViewPoint(slot);
                return new Result(new { slot, fov = model.CameraFov.Value, pos }, actual == saved, "wpf-slot-readback");
            }, slotArgs);

            Action("Layout.QuickLoadViewPoint", async (args, cancellation) =>
            {
                int slot = Slot(args);
                using var preset = JsonDocument.Parse(model.GetViewPoint(slot), JsonOptions);
                int fov = Integer(preset.RootElement.GetProperty("fov"), 1, 179);
                string pos = preset.RootElement.GetProperty("pos").GetString() ?? throw new InvalidDataException();
                var target = ValidatePosition(pos);
                model.ApplyViewPoint(fov, pos);
                var actual = await model.ReadCurrentViewPoint().WaitAsync(cancellation);
                var current = ValidatePosition(actual);
                bool verified = model.CameraFov.Value == fov && target.Zip(current).All(x => Math.Abs(x.First - x.Second) < 0.001);
                return new Result(new { slot, fov = model.CameraFov.Value, pos = actual }, verified, "wpf-fov-and-ipc-pose");
            }, slotArgs);

            Action("Layout.RequestResetCameraPosition", async (args, cancellation) =>
            {
                RequireKeys(args);
                model.RequestResetCameraPosition();
                var pos = await model.ReadCurrentViewPoint().WaitAsync(cancellation);
                ValidatePosition(pos);
                // No API to query the default pose independently.
                return new Result(new { pos }, false, "ipc-pose-only");
            });
            var defaults = LayoutSetting.Default;
            Reset("Layout.ResetHidSetting", model.ResetHidSetting, () =>
                model.HidVisibility.Value == defaults.HidVisibility && model.PenVisibility.Value == defaults.PenVisibility &&
                model.MidiControllerVisibility.Value == defaults.MidiControllerVisibility &&
                model.SelectedTypingEffectId.Value == defaults.SelectedTypingEffectId && model.HideUnusedDevices.Value == defaults.HideUnusedDevices);
            Reset("Layout.ResetCameraSetting", model.ResetCameraSetting, () =>
                model.CameraFov.Value == defaults.CameraFov && model.QuickSave1.Value == defaults.QuickSave1 &&
                model.QuickSave2.Value == defaults.QuickSave2 && model.QuickSave3.Value == defaults.QuickSave3);
            Reset("Layout.ResetMidiSetting", model.ResetMidiSetting, () =>
                model.EnableMidiRead.Value == defaults.EnableMidiRead && model.MidiControllerVisibility.Value == defaults.MidiControllerVisibility);
        }

        private static int Slot(JsonElement args)
        {
            RequireKeys(args, "slot");
            return Integer(args.GetProperty("slot"), 1, 3);
        }

        private static double[] ValidatePosition(string position)
        {
            using var data = JsonDocument.Parse(position, JsonOptions);
            var values = data.RootElement.GetProperty("values").EnumerateArray().Select(e => e.GetDouble()).ToArray();
            if (values.Length != 6 || values.Any(v => !float.IsFinite((float)v)) || values.All(v => v == 0))
                throw new InvalidDataException();
            return values;
        }
    }
}
