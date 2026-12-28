using Baku.VMagicMirror;
using NUnit.Framework;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Baku.VMagicMirrorConfig.Test
{
    [Apartment(ApartmentState.STA)]
    public class WpfAgentTests
    {
        private IsolatedAgent _host;
        private AgentCatalog Catalog => _host.Catalog;

        [SetUp]
        public void SetUp() => _host = new IsolatedAgent();

        [TearDown]
        public void TearDown() => _host.Dispose();

        private async Task<JsonElement> Call(string path, object request = null, bool inspect = false,
            CancellationToken cancellation = default)
        {
            var input = JsonSerializer.SerializeToElement(request);
            return JsonSerializer.SerializeToElement(await Catalog.ExecuteAsync(path, input, inspect, cancellation));
        }

        private Task<JsonElement> Invoke(string id, object arguments) => Call("/invoke", new { id, arguments });
        private Task<JsonElement> Set(string id, object value) => Call("/set", new { id, value });

        [Test]
        public async Task CatalogMatchesAllLiveTestBindings()
        {
            var catalog = await Call("/catalog");
            var items = catalog.GetProperty("items").EnumerateArray().ToArray();
            var snapshot = (await Call("/snapshot")).GetProperty("values");
            Assert.That(catalog.GetProperty("testHost").GetBoolean(), Is.True);
            Assert.That(items.Length, Is.EqualTo(211));
            Assert.That(items.Count(x => x.GetProperty("write").GetBoolean()), Is.EqualTo(147));
            Assert.That(snapshot.EnumerateObject().Count(), Is.EqualTo(184));

            foreach (var item in items.Where(x => x.GetProperty("read").GetBoolean()))
            {
                string id = item.GetProperty("id").GetString();
                var value = snapshot.GetProperty(id);
                var get = await Call("/get", new { id });
                Assert.That(JsonElement.DeepEquals(value, get.GetProperty("value")), Is.True, id);
                if (!item.GetProperty("write").GetBoolean()) continue;
                var result = await Set(id, value);
                Assert.That(result.GetProperty("verified").GetBoolean(), Is.True, id);
            }
        }

        [Test]
        public async Task ReadOnlyDeniesMutationInCatalogAndHandler()
        {
            var catalog = await Call("/catalog", inspect: true);
            Assert.That(catalog.GetProperty("readOnly").GetBoolean(), Is.True);
            Assert.That(catalog.GetProperty("items").EnumerateArray().All(i =>
                !i.GetProperty("write").GetBoolean() && !i.GetProperty("invoke").GetBoolean()), Is.True);
            var get = await Call("/get", new { id = "Layout.CameraFov" }, true);
            Assert.That(get.GetProperty("value").GetInt32(), Is.EqualTo(_host.Layout.CameraFov.Value));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                Call("/set", new { id = "Layout.CameraFov", value = 53 }, true));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                Call("/invoke", new { id = "Layout.ResetCameraSetting", arguments = new { } }, true));
            Assert.That(_host.Sent, Is.Empty);
        }

        [TestCase("Layout.CameraFov", 0)]
        [TestCase("Layout.CameraFov", 180)]
        [TestCase("Layout.CameraFov", 1.5)]
        [TestCase("Layout.CameraFov", "59")]
        [TestCase("Layout.SelectedTypingEffectId", 2)]
        [TestCase("Light.LightR", 256)]
        [TestCase("Light.LightYaw", -181)]
        [TestCase("Motion.FaceNeutralClip", "unknown clip")]
        [TestCase("Window.CropBorderWidth", 10.1)]
        [TestCase("Window.CropBorderWidth", 10.00000001)]
        public async Task RejectInvalidValuesBeforeIpc(string id, object value)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => Set(id, value));
            Assert.That(_host.Sent, Is.Empty);
        }

        [TestCase("Window.BackgroundImagePath")]
        [TestCase("Motion.CameraDeviceName")]
        [TestCase("Motion.LipSyncMicrophoneDeviceName")]
        [TestCase("VMCP.SerializedVMCPSendSetting")]
        [TestCase("HotKey.SerializedItems")]
        [TestCase("SaveFile.OccupiedSlots")]
        [TestCase("Root.LastVrmLoadFilePath")]
        public async Task NoPrivateOrUnregisteredSettings(string id)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => Call("/get", new { id }));
        }

        [TestCase("Light.UseDesktopLightAdjust")]
        [TestCase("Window.EnableSpoutOutput")]
        [TestCase("Motion.EnableFaceTracking")]
        [TestCase("Motion.EnableLipSync")]
        [TestCase("Preference.SkipLocalVrmLicenseCheck")]
        [TestCase("Layout.EnableMidiRead")]
        [TestCase("VMCP.VMCPSendEnabled")]
        [TestCase("Automation.IsAutomationEnabled")]
        [TestCase("HotKey.EnableHotKey")]
        public async Task CannotStartDevicesOrListeners(string id)
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Set(id, true));
            Assert.That(_host.Sent, Is.Empty);
        }

        [Test]
        public async Task NoAdditionalArgumentsOrDuplicateFields()
        {
            Assert.Throws<JsonException>(() => JsonDocument.Parse("{\"id\":\"a\",\"id\":\"b\"}", AgentCatalog.JsonOptions));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                Call("/set", new { id = "Light.LightB", value = 1, other = false }));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                Invoke("Layout.QuickSaveViewPoint", new { slot = 1, path = "bad" }));
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke("Layout.QuickLoadViewPoint", new { slot = 4 }));
            Assert.That(_host.Sent, Is.Empty);
        }

        [Test]
        public async Task RestoreCameraWithPoseQueryAndRejectFalseAcknowledgement()
        {
            string initialPose = _host.Pose;
            var slot = new { slot = 2 };
            await Set("Layout.CameraFov", 53);
            var save = await Invoke("Layout.QuickSaveViewPoint", slot);
            Assert.That(save.GetProperty("verified").GetBoolean(), Is.True);
            Assert.That(_host.Layout.QuickSave1.Value, Is.Empty);
            await Set("Layout.CameraFov", 41);
            _host.Pose = "{\"values\":[1,2,3,4,5,6]}";
            _host.IgnoreCamera = true;
            var ignored = await Invoke("Layout.QuickLoadViewPoint", slot);
            Assert.That(ignored.GetProperty("verified").GetBoolean(), Is.False);
            _host.IgnoreCamera = false;
            var load = await Invoke("Layout.QuickLoadViewPoint", slot);
            Assert.That(load.GetProperty("verified").GetBoolean(), Is.True);
            Assert.That(load.GetProperty("value").GetProperty("pos").GetString(), Is.EqualTo(initialPose));
            Assert.That(_host.Layout.CameraFov.Value, Is.EqualTo(53));
            Assert.That(_host.Sent.Last(), Is.EqualTo(VmmCommands.CurrentCameraPosition));
            Assert.That(_host.Sent.Count(c => c == VmmCommands.QuickLoadViewPoint), Is.EqualTo(2));
        }

        [Test]
        public async Task CanceledOrMalformedCameraQueryCannotOverwritePreset()
        {
            var slot = new { slot = 1 };
            await Invoke("Layout.QuickSaveViewPoint", slot);
            string previous = _host.Layout.QuickSave1.Value;
            _host.Pose = "{\"values\":[1,2]}";
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke("Layout.QuickSaveViewPoint", slot));
            _host.PendingQuery = new TaskCompletionSource<string>();
            using var cancellation = new CancellationTokenSource();
            var save = Call("/invoke", new { id = "Layout.QuickSaveViewPoint", arguments = slot }, false, cancellation.Token);
            cancellation.Cancel();
            try { await save; Assert.Fail("Save did not cancel"); }
            catch (OperationCanceledException) { }
            _host.PendingQuery.SetResult("{\"values\":[1,2,3,4,5,6]}");
            Assert.That(_host.Layout.QuickSave1.Value, Is.EqualTo(previous));
        }

        [Test]
        public async Task AllResetActionsVerifyWpfValues()
        {
            await Set("Light.ShadowBlur", 73);
            await Set("Motion.WaitMotionScale", 488);
            await Set("Window.CropSize", 62.4);
            var catalog = await Call("/catalog");
            foreach (var item in catalog.GetProperty("items").EnumerateArray())
            {
                string id = item.GetProperty("id").GetString();
                if (!id.Contains(".Reset")) continue;
                var result = await Invoke(id, new { });
                Assert.That(result.GetProperty("verified").GetBoolean(), Is.True, id);
            }
            Assert.That(_host.Light.ShadowBlur.Value, Is.EqualTo(LightSetting.Default.ShadowBlur));
        }

        [Test]
        public async Task PlayUsesExistingRequestButDoesNotClaimItRendered()
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke("WordToMotion.Play", new { index = -1 }));
            var result = await Invoke("WordToMotion.Play", new { index = 0 });
            Assert.That(result.GetProperty("verified").GetBoolean(), Is.False);
            Assert.That(_host.Sent, Is.EqualTo(new[] { VmmCommands.PlayWordToMotionItem }));
        }

        [Test]
        public async Task PresetRefusesOverwriteAndRestoresOnlyAppearance()
        {
            var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"agent-test-{Guid.NewGuid():N}.xml");
            try
            {
                Catalog.AddPresets(_ => path, () => new SaveData
                {
                    LayoutSetting = new LayoutSetting { CameraFov = 73 },
                    LightSetting = new LightSetting { LightIntensity = 342, UseDesktopLightAdjust = true },
                    MotionSetting = new MotionSetting { EnableFaceTracking = true, EnableLipSync = true }
                });
                var slot = new { slot = 8 };
                await Assert.ThrowsAsync<InvalidDataException>(() => Invoke("SaveFile.SaveNew", new { slot = 0 }));
                var result = await Invoke("SaveFile.SaveNew", slot);
                Assert.That(result.GetProperty("verified").GetBoolean(), Is.True);
                await Assert.ThrowsAsync<IOException>(() => Invoke("SaveFile.SaveNew", slot));
                var loaded = await Invoke("SaveFile.LoadAppearance", slot);
                Assert.That(loaded.GetProperty("verified").GetBoolean(), Is.True);
                Assert.That(_host.Layout.CameraFov.Value, Is.EqualTo(73));
                Assert.That(_host.Light.LightIntensity.Value, Is.EqualTo(342));
                Assert.That(_host.Light.UseDesktopLightAdjust.Value, Is.False);
                Assert.That(_host.Sent, Does.Not.Contain(VmmCommands.UseDesktopLightAdjust));
                Assert.That(_host.Sent, Does.Not.Contain(VmmCommands.EnableFaceTracking));
                Assert.That(_host.Sent, Does.Not.Contain(VmmCommands.EnableLipSync));
            }
            finally { File.Delete(path); }
        }
    }
}
