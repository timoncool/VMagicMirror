using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Serialization;

namespace Baku.VMagicMirrorConfig
{
    internal sealed partial class AgentCatalog
    {
        // An additional opt-in. Never accept a path, replace a slot, or load
        // an entire profile (that can activate devices, network or local files).
        internal void AddPresets(Func<int, string> slotPath, Func<SaveData> capture)
        {
            _items.Add("SaveFile.OccupiedSlots", new("array", () => Enumerable.Range(1, SaveFileManager.FileCount)
                .Where(slot => File.Exists(slotPath(slot))).ToArray()));
            var arguments = new { slot = new { type = "integer", min = 1, max = SaveFileManager.FileCount } };
            Action("SaveFile.SaveNew", (args, cancellation) =>
            {
                int slot = PresetSlot(args);
                string path = slotPath(slot);
                using var bytes = new MemoryStream();
                new XmlSerializer(typeof(SaveData)).Serialize(bytes, capture());
                var content = bytes.ToArray();
                cancellation.ThrowIfCancellationRequested();
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(content);
                var verified = File.ReadAllBytes(path).SequenceEqual(content);
                return Task.FromResult(new Result(new { slot, size = content.Length }, verified, "slot-byte-readback"));
            }, arguments);

            Action("SaveFile.LoadAppearance", (args, cancellation) =>
            {
                int slot = PresetSlot(args);
                string path = slotPath(slot);
                using var file = File.OpenRead(path);
                if (file.Length > 16 * 1024 * 1024) throw new InvalidDataException();
                var data = new XmlSerializer(typeof(SaveData)).Deserialize(file) as SaveData;
                if (data?.LightSetting == null || data.LayoutSetting == null) throw new InvalidDataException();
                // Only the same typed settings as /set. Preflight the complete
                // selection before invoking any of the model's change handlers.
                var values = JsonSerializer.SerializeToElement(data.LightSetting);
                var selected = _items.Where(p => p.Key.StartsWith("Light.", StringComparison.Ordinal) && p.Value.Set != null)
                    .ToDictionary(p => p.Key, p => values.GetProperty(p.Key["Light.".Length..]));
                selected.Add("Layout.CameraFov", JsonSerializer.SerializeToElement(data.LayoutSetting.CameraFov));
                foreach (var (id, json) in selected)
                {
                    var binding = _items[id];
                    if (binding.Type == "integer") Integer(json, binding.Min!.Value, binding.Max!.Value);
                    else if (binding.Type == "boolean") json.GetBoolean();
                    else throw new InvalidDataException();
                }
                cancellation.ThrowIfCancellationRequested();
                foreach (var (id, json) in selected) _items[id].Set!(json);
                var actual = selected.ToDictionary(p => p.Key, p => _items[p.Key].Read!());
                bool verified = selected.All(p => JsonElement.DeepEquals(p.Value, JsonSerializer.SerializeToElement(actual[p.Key])));
                return Task.FromResult(new Result(new { slot, settings = actual }, verified, "wpf-readback"));
            }, arguments);
        }

        private static int PresetSlot(JsonElement args)
        {
            RequireKeys(args, "slot");
            return Integer(args.GetProperty("slot"), 1, SaveFileManager.FileCount);
        }
    }
}
