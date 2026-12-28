using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Baku.VMagicMirrorConfig
{
    internal sealed partial class AgentCatalog
    {
        private static T Named<T>(JsonElement args, string key) where T : struct, Enum
        {
            string name = Plain(args.GetProperty(key));
            if (!Enum.GetNames<T>().Contains(name)) throw new InvalidDataException();
            return Enum.Parse<T>(name);
        }

        internal void AddHotKeyEditor(HotKeySettingModel m, Func<string[]> accessories, Func<int> motionCount)
        {
            void EnsureEditable()
            {
                // The native setter registers global hotkeys if already enabled.
                if (m.EnableHotKey.Value && !Enabled("devices")) throw new UnauthorizedAccessException();
            }

            _items.Add("HotKey.Bindings", new("array", () => m.Items.Select((item, index) => new
            {
                index, key = item.Key.ToString(), modifiers = item.ModifierKeys.ToString(),
                action = item.ActionContent.Action.ToString(), number = item.ActionContent.ArgNumber,
                accessory = accessories().Contains(item.ActionContent.ArgString) ? item.ActionContent.ArgString : "",
                conflict = m.InvalidItems.Contains(item)
            }).ToArray()));

            Action("HotKey.Add", (args, _) =>
            {
                RequireKeys(args);
                EnsureEditable();
                var index = m.Items.Count;
                m.AddNewItem();
                m.RaiseUpdated();
                return Checked(new { index }, m.Items.Count == index + 1 && m.Items[index] == HotKeyRegisterItem.Empty());
            });
            Action("HotKey.Bind", (args, _) =>
            {
                AllowFields(args, "index", "key", "modifiers", "action", "number", "accessory");
                int index = Index(args, m.Items.Count);
                var key = Named<Key>(args, "key");
                var modifiers = ModifierKeys.None;
                if (args.TryGetProperty("modifiers", out var list))
                    foreach (var item in list.EnumerateArray())
                    {
                        var name = Plain(item);
                        if (!Enum.GetNames<ModifierKeys>().Contains(name)) throw new InvalidDataException();
                        modifiers |= Enum.Parse<ModifierKeys>(name);
                    }
                var action = Named<HotKeyActions>(args, "action");
                if (action is HotKeyActions.ToggleVMCPReceiveActive or HotKeyActions.EnableHandTracking
                    or HotKeyActions.ToggleHandTracking or HotKeyActions.DisableHandTracking && !Enabled("devices"))
                    throw new UnauthorizedAccessException();
                var range = action switch
                {
                    HotKeyActions.SetCamera => (1, 3),
                    HotKeyActions.CallWtm => (1, motionCount()),
                    HotKeyActions.SetBodyMotionStyle => (0, 2),
                    HotKeyActions.SetKeyMouseMotion => (0, 3),
                    _ => (0, 0)
                };
                int number = range.Item2 == 0 && range.Item1 == 0 ? 0 :
                    Integer(args.GetProperty("number"), range.Item1, range.Item2);
                if (action == HotKeyActions.SetBodyMotionStyle && number == 2 && !Enabled("devices"))
                    throw new UnauthorizedAccessException();
                var file = action == HotKeyActions.ToggleAccessory ? Plain(args.GetProperty("accessory")) : "";
                if (action == HotKeyActions.ToggleAccessory && !accessories().Contains(file)) throw new InvalidDataException();
                if (key != Key.None && m.Items.Where((_, i) => i != index).Any(i => i.Key == key && i.ModifierKeys == modifiers))
                    throw new InvalidDataException();
                var expected = new HotKeyRegisterItem(modifiers, key, new HotKeyActionContent(action, number, file));
                EnsureEditable();
                m.SetItem(index, expected);
                m.RaiseUpdated();
                var conflict = m.InvalidItems.Contains(expected);
                return Checked(new { index, conflict }, m.Items[index] == expected && !conflict);
            }, new { index = "zero-based", key = "WPF Key name", modifiers = new[] { "Alt", "Control", "Shift", "Windows" },
                action = Enum.GetNames<HotKeyActions>(), number = "camera 1..3; CallWtm 1-based; body style 0..2; key/mouse style 0..3",
                accessory = "listed accessory ID for ToggleAccessory" });

            Task<Result> Change(JsonElement args, int delta)
            {
                RequireKeys(args, "index");
                int index = Index(args, m.Items.Count);
                var target = index + delta;
                if (target < 0 || target >= m.Items.Count) throw new InvalidDataException();
                var expected = m.Items.ToList();
                var entry = expected[index];
                expected.RemoveAt(index);
                if (delta != 0) expected.Insert(target, entry);
                EnsureEditable();
                if (delta < 0) m.MoveUp(index);
                else if (delta > 0) m.MoveDown(index);
                else m.Delete(index);
                m.RaiseUpdated();
                return Checked(new { index = target, count = m.Items.Count }, m.Items.SequenceEqual(expected));
            }
            var indexed = new { index = "zero-based" };
            Action("HotKey.MoveUp", (args, _) => Change(args, -1), indexed);
            Action("HotKey.MoveDown", (args, _) => Change(args, 1), indexed);
            Action("HotKey.Delete", (args, _) => Change(args, 0), indexed);
            if (!Enabled("dialogs")) return;
            Action("HotKey.Reset", (args, _) =>
            {
                RequireKeys(args);
                EnsureEditable();
                var before = m.Items.ToArray();
                return Confirm("HotKey.Reset", MessageIndication.ResetSingleCategoryConfirmation, "",
                    () => m.Items.SequenceEqual(before), () =>
                    {
                        EnsureEditable();
                        m.ResetToDefault();
                        return new Result(new { count = m.Items.Count }, m.Items.SequenceEqual(DefaultHotKeySetting.Load()), "wpf-readback");
                    });
            }, new { confirmation = "native" });
        }

        internal void AddGameEditor(GameInputSettingModel m, string? directory)
        {
            static string ActionName(GameInputActionKey key) => key.ActionType == GameInputButtonAction.Custom
                ? "Custom:" + key.CustomActionKey : key.ActionType.ToString();

            GameInputActionKey ActionKey(JsonElement args)
            {
                string name = Plain(args.GetProperty("action"));
                var choices = m.GetAvailableActionKeys().Where(k => ActionName(k) == name).ToArray();
                if (choices.Length != 1) throw new InvalidDataException();
                return choices[0];
            }
            string ReadKey(GameInputActionKey key) => key.ActionType switch
            {
                GameInputButtonAction.Jump => m.KeyboardKeyAssign.JumpKeyCode,
                GameInputButtonAction.Run => m.KeyboardKeyAssign.RunKeyCode,
                GameInputButtonAction.Crouch => m.KeyboardKeyAssign.CrouchKeyCode,
                GameInputButtonAction.Punch => m.KeyboardKeyAssign.PunchKeyCode,
                GameInputButtonAction.Trigger => m.KeyboardKeyAssign.TriggerKeyCode,
                GameInputButtonAction.Custom => m.FindKeyCodeOfCustomAction(key),
                _ => throw new InvalidDataException()
            };
            Dictionary<string, string> Buttons()
            {
                var g = m.GamepadKeyAssign;
                var k = m.KeyboardKeyAssign;
                return new()
                {
                    ["pad.A"] = ActionName(g.ButtonAKey), ["pad.B"] = ActionName(g.ButtonBKey),
                    ["pad.X"] = ActionName(g.ButtonXKey), ["pad.Y"] = ActionName(g.ButtonYKey),
                    ["pad.LB"] = ActionName(g.ButtonLButtonKey), ["pad.RB"] = ActionName(g.ButtonRButtonKey),
                    ["pad.LTrigger"] = ActionName(g.ButtonLTriggerKey), ["pad.RTrigger"] = ActionName(g.ButtonRTriggerKey),
                    ["pad.View"] = ActionName(g.ButtonViewKey), ["pad.Menu"] = ActionName(g.ButtonMenuKey),
                    ["stick.Left"] = g.StickLeft.ToString(), ["stick.Right"] = g.StickRight.ToString(),
                    ["stick.DPadLeft"] = g.DPadLeft.ToString(), ["mouse.Left"] = ActionName(k.LeftClickKey),
                    ["mouse.Right"] = ActionName(k.RightClickKey), ["mouse.Middle"] = ActionName(k.MiddleClickKey)
                };
            }
            _items.Add("GameInput.Bindings", new("object", () => new
            {
                keys = m.GetAvailableActionKeys().Where(k => k.ActionType != GameInputButtonAction.None)
                    .ToDictionary(ActionName, ReadKey), buttons = Buttons()
            }));
            Action("GameInput.SetKey", (args, _) =>
            {
                RequireKeys(args, "action", "key");
                var action = ActionKey(args);
                if (action.ActionType == GameInputButtonAction.None) throw new InvalidDataException();
                var key = Named<Key>(args, "key");
                string name = key is Key.Delete or Key.Back or Key.None ? "" : key.ToString();
                m.SetKeyAction(action, name);
                return Checked(new { action = ActionName(action), key = ReadKey(action) }, ReadKey(action) == name);
            }, new { action = "key in GameInput.Bindings.keys", key = "WPF Key name or None to clear" });

            Action("GameInput.SetButton", (args, _) =>
            {
                RequireKeys(args, "button", "action");
                var button = Plain(args.GetProperty("button"));
                if (!Buttons().ContainsKey(button)) throw new InvalidDataException();
                var parts = button.Split('.');
                if (parts[0] == "stick")
                    m.SetGamepadStickAction(Enum.Parse<GameInputGamepadStick>(parts[1]), Named<GameInputStickAction>(args, "action"));
                else if (parts[0] == "mouse")
                    m.SetClickAction(Enum.Parse<GameInputMouseButton>(parts[1]), ActionKey(args));
                else m.SetGamepadButtonAction(Enum.Parse<GameInputGamepadButton>(parts[1]), ActionKey(args));
                string actual = Buttons()[button];
                return Checked(new { button, action = actual }, actual == args.GetProperty("action").GetString());
            }, new { button = "key in GameInput.Bindings.buttons", action = "stick: Move/LookAround/None; otherwise a key action or None" });

            static string Serialize(GameInputSetting settings) => Newtonsoft.Json.JsonConvert.SerializeObject(settings);
            string Current() => Serialize(m.BuildCurrentSetting());
            void Preflight(GameInputSetting next, bool allowDevices)
            {
                if ((next.KeyboardEnabled && !m.KeyboardEnabled.Value || next.GamepadEnabled && !m.GamepadEnabled.Value)
                    && (!Enabled("devices") || !allowDevices)) throw new UnauthorizedAccessException();
                if (next.KeyboardKeyAssign?.CustomActions == null || next.GamepadKeyAssign == null ||
                    next.LocomotionStyleValue is < 0 or > 2) throw new InvalidDataException();
            }
            Result Apply(GameInputSetting next, bool allowDevices)
            {
                Preflight(next, allowDevices);
                string expected = Serialize(next);
                m.ApplySetting(next);
                return new Result(new { applied = true }, Current() == expected, "wpf-readback");
            }
            if (Enabled("dialogs"))
                Action("GameInput.Reset", (args, _) =>
                {
                    RequireKeys(args, "allowDevices");
                    var allow = args.GetProperty("allowDevices").GetBoolean();
                    var next = GameInputSetting.LoadDefault();
                    Preflight(next, allow);
                    string before = Current();
                    return Confirm("GameInput.Reset", MessageIndication.ResetSingleCategoryConfirmation, "",
                        () => before == Current(), () => Apply(next, allow));
                }, new { allowDevices = "boolean; defaults enable keyboard/gamepad input, needs devices opt-in when inactive" });

            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) ||
                directory.StartsWith(@"\\", StringComparison.Ordinal) || !Directory.Exists(directory)) return;
            string SlotFile(int slot) => Path.Combine(directory, "input-" + slot + SpecialFilePath.GameInputSettingFileExt);
            _items.Add("GameInput.SavedSlots", new("array", () => Enumerable.Range(1, SaveFileManager.FileCount)
                .Where(slot => File.Exists(SlotFile(slot))).ToArray()));
            Action("GameInput.SaveNew", (args, _) =>
            {
                int slot = PresetSlot(args);
                string path = SlotFile(slot);
                var data = Encoding.UTF8.GetBytes(Current());
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(data);
                return Checked(new { slot }, File.ReadAllBytes(path).SequenceEqual(data));
            }, new { slot = "1..15, unused only" });
            Action("GameInput.Load", (args, _) =>
            {
                RequireKeys(args, "slot", "allowDevices");
                int slot = Integer(args.GetProperty("slot"), 1, SaveFileManager.FileCount);
                string path = SlotFile(slot);
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException();
                using var stream = File.OpenRead(path);
                if (stream.Length > 1024 * 1024) throw new InvalidDataException();
                using var parsed = JsonDocument.Parse(stream, JsonOptions);
                var next = parsed.RootElement.Deserialize<GameInputSetting>() ?? throw new InvalidDataException();
                // Only accept a full native export, not a loose object with implicit device defaults.
                using var canonical = JsonDocument.Parse(Serialize(next), JsonOptions);
                if (!JsonElement.DeepEquals(parsed.RootElement, canonical.RootElement)) throw new InvalidDataException();
                return Task.FromResult(Apply(next, args.GetProperty("allowDevices").GetBoolean()));
            }, new { slot = "1..15", allowDevices = "boolean; activation also needs devices opt-in" });
        }
    }
}
