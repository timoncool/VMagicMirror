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
    public partial class AgentEditorTests
    {
        private static async Task<JsonElement> Request(IsolatedAgent h, string path, object request, bool inspect = false)
        {
            var result = await h.Catalog.ExecuteAsync(path, JsonSerializer.SerializeToElement(request), inspect, default);
            return JsonSerializer.SerializeToElement(result);
        }
        private static Task<JsonElement> Invoke(IsolatedAgent h, string id, object args = null) =>
            Request(h, "/invoke", new { id, arguments = args ?? new { } });
        private static async Task<JsonElement> Get(IsolatedAgent h, string id) =>
            (await Request(h, "/get", new { id })).GetProperty("value");
        private static async Task<JsonElement> Verified(IsolatedAgent h, string id, object args = null)
        {
            var result = await Invoke(h, id, args);
            Assert.That(result.GetProperty("verified").GetBoolean(), Is.True, id);
            return result.GetProperty("value");
        }

        [Test]
        public async Task NativeSerializationAndReorder()
        {
            using var h = new IsolatedAgent("motion,dialogs", (_, _) => Task.FromResult(true));
            var m = h.Motions;
            int count = m.MotionRequests.Requests.Length;
            int events = 0;
            m.MotionRequestsReloaded += (_, _) => events++;
            await Verified(h, "WordToMotion.Add");
            var patch = new { word = "fixture", motionType = 1, clip = "Wave", useFace = true, hold = true,
                duration = 2.5, face = new { Happy = 71, Surprised = 14 }, extraFace = new { Custom = 81 },
                accessory = "hat.png", preferLipSync = true };
            await Verified(h, "WordToMotion.Edit", new { index = count, patch });
            Assert.That(events, Is.EqualTo(2));
            var restored = MotionRequestCollection.FromJson(new StringReader(m.ItemsContentString.Value));
            var last = restored.Requests.Last();
            Assert.That(last.Word, Is.EqualTo("fixture"));
            Assert.That(last.BlendShapeValues["Joy"], Is.EqualTo(71));
            Assert.That(last.BlendShapeValues["Surprised"], Is.EqualTo(14));
            Assert.That(last.ExtraBlendShapeValues.Single().Value, Is.EqualTo(81));
            Assert.That(h.Sent.Last(), Is.EqualTo(VmmCommands.ReloadMotionRequests));
            await Verified(h, "WordToMotion.MoveUp", new { index = count });
            await Verified(h, "WordToMotion.MoveDown", new { index = count - 1 });
            await Verified(h, "WordToMotion.ForgetClip", new { name = "Custom" });
            Assert.That(m.MotionRequests.Requests.Last().ExtraBlendShapeValues, Is.Empty);
            await Verified(h, "WordToMotion.SetMidiNote", new { index = 2, note = 62 });
            Assert.That(h.Sent.Last(), Is.EqualTo(VmmCommands.LoadMidiNoteToMotionMap));
            Assert.That((await Get(h, "WordToMotion.MidiNotes"))[2].GetProperty("note").GetInt32(), Is.EqualTo(62));
            await Verified(h, "WordToMotion.Delete", new { index = count });
            await Verified(h, "WordToMotion.ResetByDefaultItems");
            Assert.That(m.MotionRequests.Requests.Length, Is.EqualTo(count));
        }

        [Test]
        public async Task MotionInputValidationIsAtomic()
        {
            using var h = new IsolatedAgent("motion");
            var before = h.Motions.ItemsContentString.Value;
            foreach (var patch in new object[] { new { word = "valid", face = new { Happy = 102 } },
                new { motionType = 2, clip = "../bad.vrma" }, new { duration = 0 }, new { raw = true },
                new { accessory = "C:/other" }, new { extraFace = new { Missing = 10 } } })
                await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, "WordToMotion.Edit", new { index = 0, patch }));
            await Assert.ThrowsAsync<InvalidDataException>(() => Invoke(h, "WordToMotion.Delete", new { index = 0 }));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Request(h, "/invoke",
                new { id = "WordToMotion.Add", arguments = new { } }, true));
            Assert.That(h.Motions.ItemsContentString.Value, Is.EqualTo(before));
            Assert.That(h.Sent, Is.Empty);
        }

        [Test]
        public async Task NativeConsentIsNotAssumedOrReusedAfterModelChange()
        {
            var gate = new TaskCompletionSource<bool>();
            using var h = new IsolatedAgent("motion,dialogs", (_, _) => gate.Task);
            var pending = await Invoke(h, "WordToMotion.Delete", new { index = 0 });
            Assert.That(pending.GetProperty("verification").GetString(), Is.EqualTo("awaiting-native-confirmation"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Invoke(h, "WordToMotion.Delete", new { index = 1 }));
            var count = h.Motions.MotionRequests.Requests.Length;
            h.Motions.AddNewItem();
            gate.SetResult(true);
            var result = await Get(h, "Agent.LastApproval");
            Assert.That(result.GetProperty("verification").GetString(), Is.EqualTo("stale"));
            Assert.That(h.Motions.MotionRequests.Requests.Length, Is.EqualTo(count + 1));
            using var denied = new IsolatedAgent("motion,dialogs", (_, _) => Task.FromResult(false));
            Assert.That((await Invoke(denied, "WordToMotion.Delete", new { index = 0 }))
                .GetProperty("verification").GetString(), Is.EqualTo("declined"));
            Assert.That(denied.Sent, Is.Empty);
        }
    }
}
