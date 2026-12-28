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
        private const string Copy = "Ui.BuddyItem.CopyLogMessage";
        private const string License = "Ui.SettingIo.ToggleSkipLocalVrmLicenseCheck";
        private const string Restart = "Ui.Home.ResetToDefault";
        private const string Common = "ui,dialogs,buddy,files,profiles,devices";

        [TestCase("", "")]
        [TestCase(",clipboard-logs", Copy)]
        [TestCase(",license-preferences", License)]
        [TestCase(",erase-restart", Restart)]
        public async Task LocalRequestsAreIndependentlyGated(string extras, string expected)
        {
            using var h = new IsolatedAgent(Common + extras);
            var local = new[] { Copy, License, Restart };
            var list = (await Request(h, "/catalog", new { })).GetProperty("items").EnumerateArray()
                .Where(i => i.GetProperty("invoke").GetBoolean())
                .Select(i => i.GetProperty("id").GetString())
                .Where(id => local.Contains(id)).ToArray();
            Assert.That(list, Is.EqualTo(expected == "" ? Array.Empty<string>() : new[] { expected }));
            Assert.That(h.Sent, Is.Empty);
        }

        [Test]
        public async Task ATestDecisionCannotReplaceTheLocalWindowOrConfirmation()
        {
            using var h = new IsolatedAgent(Common + ",clipboard-logs,license-preferences,erase-restart",
                (_, _) => throw new InvalidOperationException("test decisions forbidden"));
            using var automation = new AutomationSettingModel(h);
            var preference = new PreferenceSettingModel();
            var panel = new SettingIoViewModel(automation, preference);
            var before = panel.SkipLocalVrmLicenseCheck.Value;
            var meta = new BuddyMetadata(false, "fixture", "fixture", BuddyLocalizedText.Const("test"), "", "", "", []);
            var buddy = new BuddyItemViewModel(new BuddySettingsSender(h), new BuddyData(meta, []));
            buddy.CurrentFatalError.Value = new BuddyLogMessage(meta.BuddyId, "fake-private-log", 0);
            h.Sites.Clear();
            h.Sites.Add(new AgentCatalog.Site(panel, panel.ToggleSkipLocalVrmLicenseCheckCommand));
            h.Sites.Add(new AgentCatalog.Site(buddy, buddy.CopyLogMessageCommand));
            Assert.That((await Get(h, "Ui.Targets")).GetArrayLength(), Is.Zero);
            foreach (var (id, effects) in new[]
            {
                (Copy, new[] { "buddy", "clipboard-logs" }),
                (License, new[] { "license-preferences" }),
                (Restart, new[] { "files", "profiles", "devices", "erase-restart" }),
            })
            {
                await Assert.ThrowsAsync<InvalidDataException>(() =>
                    Invoke(h, id, new { target = "no-window", effects }));
                await Assert.ThrowsAsync<InvalidDataException>(() =>
                    Invoke(h, id, new { target = "no-window", effects, approve = true }));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    Invoke(h, id, new { target = "no-window", effects = Array.Empty<string>() }));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    Request(h, "/invoke", new { id, arguments = new { target = "none", effects } }, true));
            }
            var snapshot = await Request(h, "/snapshot", new { });
            Assert.That(snapshot.ToString(), Does.Not.Contain("fake-private-log"));
            Assert.That(panel.SkipLocalVrmLicenseCheck.Value, Is.EqualTo(before));
            Assert.That((await Get(h, "Ui.LastRun")).GetProperty("state").GetString(), Is.EqualTo("idle"));
            Assert.That(h.Sent, Is.Empty);
        }
    }
}
