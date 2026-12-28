using Baku.VMagicMirror;
using NUnit.Framework;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Baku.VMagicMirrorConfig.Test
{
    public partial class AgentEditorTests
    {
        [Test]
        public async Task HotkeyEditingRefreshesViewButDoesNotRunActions()
        {
            using var h = new IsolatedAgent("bindings,dialogs", (_, _) => Task.FromResult(true));
            await Verified(h, "HotKey.Reset");
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, "HotKey.MoveUp", new { index = 0 }));
            var count = h.HotKeys.Items.Count;
            int refreshed = 0;
            h.HotKeys.Updated += (_, _) => refreshed++;
            await Verified(h, "HotKey.Add");
            var binding = new { index = count, key = "F2", modifiers = new[] { "Shift" }, action = "SetCamera", number = 3 };
            await Verified(h, "HotKey.Bind", binding);
            Assert.That(h.HotKeys.Items.Last().ActionContent.ArgNumber, Is.EqualTo(3));
            await Verified(h, "HotKey.MoveUp", new { index = count });
            await Verified(h, "HotKey.MoveDown", new { index = count - 1 });
            await Verified(h, "HotKey.Delete", new { index = count });
            Assert.That(refreshed, Is.EqualTo(5));
            await Verified(h, "HotKey.Reset");
            Assert.That(h.HotKeys.EnableHotKey.Value, Is.False);
            Assert.That(h.Sent, Is.Empty);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Invoke(h, "HotKey.Bind",
                new { index = 0, key = "F3", action = "ToggleVMCPReceiveActive" }));
            h.HotKeys.EnableHotKey.Value = true; // no HotKeySetter or OS registrations in the test host
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Invoke(h, "HotKey.Add"));
        }

        [Test]
        public async Task BindAndClearKeyboardMousePadAndStickThroughNativeModel()
        {
            using var h = new IsolatedAgent("bindings,dialogs", (_, _) => Task.FromResult(true));
            await Verified(h, "GameInput.SetKey", new { action = "Jump", key = "F9" });
            Assert.That(h.Game.KeyboardKeyAssign.JumpKeyCode, Is.EqualTo("F9"));
            await Verified(h, "GameInput.SetKey", new { action = "Jump", key = "None" });
            Assert.That(h.Game.KeyboardKeyAssign.JumpKeyCode, Is.Empty);
            await Verified(h, "GameInput.SetButton", new { button = "mouse.Middle", action = "Crouch" });
            await Verified(h, "GameInput.SetButton", new { button = "pad.LB", action = "Punch" });
            await Verified(h, "GameInput.SetButton", new { button = "stick.Right", action = "Move" });
            Assert.That(h.Sent, Has.Member(VmmCommands.SetGamepadGameInputKeyAssign));
            Assert.That(h.Sent, Has.Member(VmmCommands.SetKeyboardGameInputKeyAssign));
            await Verified(h, "GameInput.Reset", new { allowDevices = false });
            Assert.That(h.Game.KeyboardKeyAssign.JumpKeyCode, Is.EqualTo("Space"));
            h.Game.KeyboardEnabled.Value = false;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Invoke(h, "GameInput.Reset", new { allowDevices = true }));
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, "GameInput.SetKey", new { action = "Jump", key = "39" }));
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, "GameInput.SetButton", new { button = "pad.Z", action = "None" }));
        }

        [Test]
        public async Task GameInputFilesUseBoundedSlotsAndCheckDeviceFlags()
        {
            var dir = Directory.CreateTempSubdirectory("vmm-keys-");
            var file = Path.Combine(dir.FullName, "input-3.vmm_gi");
            using var h = new IsolatedAgent("bindings", inputDir: dir.FullName);
            try
            {
                await Verified(h, "GameInput.SetKey", new { action = "Jump", key = "F7" });
                await Verified(h, "GameInput.SaveNew", new { slot = 3 });
                await Assert.ThrowsAsync<IOException>(() => Invoke(h, "GameInput.SaveNew", new { slot = 3 }));
                await Verified(h, "GameInput.SetKey", new { action = "Jump", key = "F5" });
                await Verified(h, "GameInput.Load", new { slot = 3, allowDevices = false });
                Assert.That(h.Game.KeyboardKeyAssign.JumpKeyCode, Is.EqualTo("F7"));
                h.Game.KeyboardEnabled.Value = false;
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Invoke(h, "GameInput.Load", new { slot = 3, allowDevices = true }));
                await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, "GameInput.SaveNew", new { slot = 1, path = file }));
                File.WriteAllText(file, "{}");
                await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, "GameInput.Load", new { slot = 3, allowDevices = false }));
            }
            finally { File.Delete(file); dir.Delete(); }
        }
    }
}
