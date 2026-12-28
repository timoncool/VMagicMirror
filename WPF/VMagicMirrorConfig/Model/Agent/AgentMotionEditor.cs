using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Baku.VMagicMirrorConfig
{
    internal sealed partial class AgentCatalog
    {
        // Same seven display values as WordToMotionItemViewModel.InitializeBuiltInClipNames.
        private static readonly string[] BuiltInClips = { "Reset", "Wave", "Rokuro", "Good", "Nod", "Shake", "Clap" };

        internal void AddMotionEditor(WordToMotionSettingModel m, Func<string[]> custom,
            Func<string[]> accessories, Action loadDefaults)
        {
            string[] Extras() => m.ExtraBlendShapeClipNames.Where(name => !string.IsNullOrEmpty(name)).ToArray();
            string[] Basics() => DefaultBlendShapeNameStore.LoadDefaultNames().Skip(1)
                .Select(DefaultBlendShapeNameStore.GetVrm10KeyName).ToArray();
            MotionRequest[] Items() => m.MotionRequests.Requests;
            bool Synced() => m.ItemsContentString.Value == m.MotionRequests.ToJsonForSave() &&
                m.ItemsContentStringToSync.Value == m.MotionRequests.ToJsonForVrm10();
            object View(MotionRequest request, int index) => new
            {
                index, word = request.Word, motionType = request.MotionType,
                clip = request.MotionType == 1 ? request.BuiltInAnimationClipName :
                       request.MotionType == 2 && custom().Contains(request.CustomMotionClipName)
                           ? request.CustomMotionClipName : "",
                accessory = accessories().Contains(request.AccessoryName) ? request.AccessoryName : "",
                duration = request.DurationWhenOnlyBlendShape, useFace = request.UseBlendShape,
                hold = request.HoldBlendShape, preferLipSync = request.PreferLipSync,
                face = request.ToVrm10Request().BlendShapeValues,
                extraFace = request.ExtraBlendShapeValues.Where(x => x.Name != null)
                    .ToDictionary(x => x.Name!, x => x.Value)
            };
            _items.Add("WordToMotion.Entries", new("array", () => Items().Select(View).ToArray()));
            _items.Add("WordToMotion.Choices", new("object", () => new
            {
                builtIn = BuiltInClips, custom = custom(), accessories = accessories(),
                face = Basics(), extraFace = Extras()
            }));

            var indexed = new { index = new { type = "integer", min = 0 } };
            Action("WordToMotion.Add", (args, _) =>
            {
                RequireKeys(args);
                int before = Items().Length;
                m.AddNewItem();
                return Checked(View(Items()[^1], before), Items().Length == before + 1 && Synced());
            });
            Action("WordToMotion.Edit", (args, _) =>
            {
                RequireKeys(args, "index", "patch");
                int index = Index(args, Items().Length);
                var patch = args.GetProperty("patch");
                AllowFields(patch, "word", "motionType", "clip", "accessory", "duration",
                    "useFace", "hold", "preferLipSync", "face", "extraFace");
                if (!patch.EnumerateObject().Any()) throw new InvalidDataException();
                // Build a detached copy, preserving inactive fields until every input validates.
                var current = Items()[index];
                var next = JsonSerializer.Deserialize<MotionRequest>(JsonSerializer.Serialize(current))!;
                if (patch.TryGetProperty("word", out var word)) next.Word = Plain(word);
                if (patch.TryGetProperty("motionType", out var type)) next.MotionType = Integer(type, 0, 2);
                if (patch.TryGetProperty("clip", out var clip))
                {
                    string name = Plain(clip);
                    if (next.MotionType == 1 && BuiltInClips.Contains(name))
                        next.BuiltInAnimationClipName = name;
                    else if (next.MotionType == 2 && custom().Contains(name) &&
                        name.Length > 0 && name.IndexOfAny(new[] { '/', '\\', ':' }) < 0 && !name.Contains(".."))
                        next.CustomMotionClipName = name;
                    else throw new InvalidDataException();
                }
                else if (next.MotionType != 0 && current.MotionType != next.MotionType)
                    throw new InvalidDataException();
                if (patch.TryGetProperty("accessory", out var item))
                {
                    next.AccessoryName = Plain(item);
                    if (next.AccessoryName != "" && !accessories().Contains(next.AccessoryName)) throw new InvalidDataException();
                }
                if (patch.TryGetProperty("duration", out var duration))
                {
                    var seconds = duration.GetDouble();
                    if (!double.IsFinite(seconds) || seconds < 0.1 || seconds > 10) throw new InvalidDataException();
                    next.DurationWhenOnlyBlendShape = (float)seconds;
                }
                if (patch.TryGetProperty("useFace", out var use)) next.UseBlendShape = use.GetBoolean();
                if (patch.TryGetProperty("hold", out var hold)) next.HoldBlendShape = hold.GetBoolean();
                if (patch.TryGetProperty("preferLipSync", out var prefer)) next.PreferLipSync = prefer.GetBoolean();
                if (patch.TryGetProperty("face", out var face))
                {
                    AllowFields(face, Basics());
                    foreach (var pair in face.EnumerateObject())
                        next.BlendShapeValues[DefaultBlendShapeNameStore.GetVrm0KeyName(pair.Name)] = Integer(pair.Value, 0, 100);
                }
                if (patch.TryGetProperty("extraFace", out var extra))
                {
                    AllowFields(extra, Extras());
                    foreach (var pair in extra.EnumerateObject())
                    {
                        var previous = next.ExtraBlendShapeValues.Find(e => e.Name == pair.Name);
                        int value = Integer(pair.Value, 0, 100);
                        if (previous != null) previous.Value = value;
                        else next.ExtraBlendShapeValues.Add(new BlendShapePairItem { Name = pair.Name, Value = value });
                    }
                }
                var expected = next.ToVrm10Json();
                var all = Items().ToArray();
                all[index] = next;
                m.ReplaceRequests(all);
                return Checked(View(Items()[index], index), Synced() && Items()[index].ToVrm10Json() == expected);
            }, new { index = indexed.index, patch = "any of word, motionType (0 none, 1 built-in, 2 custom), clip, accessory, duration 0.1..10, useFace, hold, preferLipSync, face/extraFace {name:0..100}; see Choices" });

            System.Threading.Tasks.Task<Result> Move(JsonElement args, int delta)
            {
                RequireKeys(args, "index");
                int index = Index(args, Items().Length);
                var item = Items()[index];
                int target = index + delta;
                if (target < 0 || target >= Items().Length) throw new InvalidDataException();
                if (delta == -1) m.MoveUpItem(item); else m.MoveDownItem(item);
                return Checked(new { index = target }, ReferenceEquals(Items()[target], item) && Synced());
            }
            Action("WordToMotion.MoveUp", (args, _) => Move(args, -1), indexed);
            Action("WordToMotion.MoveDown", (args, _) => Move(args, 1), indexed);

            _items.Add("WordToMotion.MidiNotes", new("array", () =>
                m.MidiNoteToMotionMap.Items.Select(x => new { index = x.ItemIndex, note = x.NoteNumber }).ToArray()));
            Action("WordToMotion.SetMidiNote", (args, _) =>
            {
                RequireKeys(args, "index", "note");
                var map = m.MidiNoteToMotionMap.CreateCopy();
                var index = Index(args, map.Items.Count);
                var note = Integer(args.GetProperty("note"), -1, 127);
                if (note >= 0 && map.Items.Any(i => i.ItemIndex != index && i.NoteNumber == note)) throw new InvalidDataException();
                map.Items.Single(i => i.ItemIndex == index).NoteNumber = note;
                var expected = map.ToJson();
                m.RefreshMidiNoteMap(map);
                return Checked(new { index, note }, m.MidiNoteMapString.Value == expected &&
                    m.MidiNoteToMotionMap.Items.Single(i => i.ItemIndex == index).NoteNumber == note);
            }, new { index = indexed.index, note = "0..127 or -1 to clear" });

            if (!Enabled("dialogs")) return;
            Action("WordToMotion.Delete", (args, _) =>
            {
                RequireKeys(args, "index");
                int index = Index(args, Items().Length);
                var original = Items();
                var target = original[index];
                string word = target.Word;
                return Confirm("WordToMotion.Delete", MessageIndication.DeleteWordToMotionItem, word,
                    () => original == Items() && target.Word == word, () =>
                    {
                        m.ReplaceRequests(Items().Where((_, i) => i != index).ToArray());
                        return new Result(new { index }, !Items().Contains(target) && Synced(), "wpf-readback");
                    });
            }, indexed);
            Action("WordToMotion.ResetByDefaultItems", (args, _) =>
            {
                RequireKeys(args);
                string original = m.MotionRequests.ToJsonForSave();
                return Confirm("WordToMotion.ResetByDefaultItems", MessageIndication.ResetSingleCategoryConfirmation, "",
                    () => original == m.MotionRequests.ToJsonForSave(), () =>
                    {
                        loadDefaults();
                        bool matches = Items().Select(i => i.ToVrm10Json())
                            .SequenceEqual(MotionRequest.GetDefaultMotionRequestSet().Select(i => i.ToVrm10Json()));
                        return new Result(new { count = Items().Length }, matches && Synced(), "wpf-readback");
                    });
            }, new { confirmation = "native" });
            Action("WordToMotion.ForgetClip", (args, _) =>
            {
                RequireKeys(args, "name");
                string name = Plain(args.GetProperty("name"));
                if (!Extras().Contains(name)) throw new InvalidDataException();
                string original = m.MotionRequests.ToJsonForSave();
                return Confirm("WordToMotion.ForgetClip", MessageIndication.ForgetBlendShapeClip, name,
                    () => Extras().Contains(name) && original == m.MotionRequests.ToJsonForSave(), () =>
                    {
                        m.ExtraBlendShapeClipNames.RemoveAll(n => n == name);
                        foreach (var item in Items()) item.ExtraBlendShapeValues.RemoveAll(x => x.Name == name);
                        m.ReplaceRequests(Items());
                        return new Result(new { name }, !Items().Any(i => i.ExtraBlendShapeValues.Any(v => v.Name == name))
                            && Synced(), "wpf-readback");
                    });
            }, new { name = "extraFace key from Choices" });
        }
    }
}
