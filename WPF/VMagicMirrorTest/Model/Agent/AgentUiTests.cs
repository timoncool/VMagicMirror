using Baku.VMagicMirrorConfig.ViewModel;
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
        public async Task InvokesRealCommandsOnlyForMatchingEnabledSiteAndEffects()
        {
            using var h = new IsolatedAgent("ui,dialogs,updates");
            var targets = await Get(h, "Ui.Targets");
            Assert.That(targets.GetArrayLength(), Is.EqualTo(2));
            const string id = "Ui.UpdateNotification.SkipThisVersion";
            var site = targets.EnumerateArray().Single(x => x.GetProperty("id").GetString() == id);
            var target = site.GetProperty("target").GetString();
            var args = new { target, effects = new[] { "updates" } };
            var update = (UpdateNotificationViewModel)h.Sites[1].Owner;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Invoke(h, id, new { target, effects = Array.Empty<string>() }));
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, id, new { target = "unknown", args.effects }));
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, id, new { target, args.effects, path = "other" }));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Request(h, "/invoke", new { id, arguments = args }, true));
            Assert.That(update.DialogResult, Is.Null);
            var run = await Invoke(h, id, args);
            Assert.That(run.GetProperty("verified").GetBoolean(), Is.False);
            Assert.That((await Get(h, "Ui.LastRun")).GetProperty("state").GetString(), Is.EqualTo("command-returned"));
            Assert.That(update.DialogResult, Is.True);
            Assert.That(update.Result, Is.EqualTo(UpdateDialogResult.SkipThisVersion));
            h.Sites.RemoveAt(1);
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, id, args));
            Assert.That(h.Sent, Is.Empty);
        }

        [Test]
        public async Task HonorsEditorLifetimeAndRejectsAnUnboundCommand()
        {
            using var h = new IsolatedAgent("ui,dialogs");
            var editor = (MidiNoteToMotionEditorViewModel)h.Sites[0].Owner;
            editor.After.Items[0].NoteNumber = 12;
            var targets = await Get(h, "Ui.Targets");
            Assert.That(targets.GetArrayLength(), Is.EqualTo(1));
            var target = targets[0].GetProperty("target").GetString();
            var id = targets[0].GetProperty("id").GetString();
            var args = new { target, effects = Array.Empty<string>() };
            await Invoke(h, id, args);
            Assert.That(editor.After.Items[0].NoteNumber, Is.EqualTo(-1));
            h.Sites[0] = new AgentCatalog.Site(editor, new ActionCommand(() => Assert.Fail("unbound")));
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, id, args));
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, "Ui.Help.OpenManualUrl", args));
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, "Ui.SettingIo.ToggleSkipLocalVrmLicenseCheck", args));
            Assert.That(h.Sent, Is.Empty);
        }
    }
}
