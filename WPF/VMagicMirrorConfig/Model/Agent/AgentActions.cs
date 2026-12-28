using Baku.VMagicMirror;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Baku.VMagicMirrorConfig
{
    internal sealed partial class AgentCatalog
    {
        private void AddRoot(RootSettingModel root, AvatarLoader avatars, IMessageReceiver receiver)
        {
            var languages = LanguageSelector.Instance.AvailableLanguages.Select(l => l.Name).ToArray();
            Property("Root.LanguageName", root.LanguageName, "string",
                json => json.GetString() is { } name && languages.Contains(name) ? name : throw new InvalidDataException(),
                choices: languages);
            Property("Root.AutoLoadLastLoadedVrm", root.AutoLoadLastLoadedVrm, "boolean");
            Bool("Root.LoadCharacterWhenLoadInternalFile", root.LoadCharacterWhenLoadInternalFile);
            Bool("Root.LoadNonCharacterWhenLoadInternalFile", root.LoadNonCharacterWhenLoadInternalFile);

            _items.Add("Avatar.EmbeddedAvatars", new("array", () =>
                avatars.EmbeddedAvatars.Select(a => new { id = a.Id, name = a.DisplayName }).ToArray()));
            _items.Add("Avatar.LastLoadedEmbeddedAvatarId", new("string", () => root.LastLoadedEmbeddedAvatarId));
            Property("Avatar.IsLocalModelLoading", avatars.IsLocalModelLoading, "boolean");
            Action("Avatar.LoadEmbeddedAvatar", async (args, cancellation) =>
            {
                RequireKeys(args, "avatarId");
                string id = args.GetProperty("avatarId").GetString() ?? throw new InvalidDataException();
                if (id.Length == 0 || !avatars.EmbeddedAvatars.Any(a => a.Id == id) || avatars.IsLocalModelLoading.Value)
                    throw new InvalidDataException();

                // A previous load of this same id isn't evidence for this request.
                var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnReceived(CommandReceivedData data)
                {
                    if (data.Command == VmmServerCommands.EmbeddedAvatarLoaded)
                        completed.TrySetResult(data.GetStringValue() == id);
                }
                receiver.ReceivedCommand += OnReceived;
                try
                {
                    avatars.LoadEmbeddedAvatar(id);
                    if (!avatars.IsLocalModelLoading.Value && !completed.Task.IsCompleted)
                        throw new InvalidDataException();
                    await Task.WhenAny(completed.Task, Task.Delay(1200, cancellation));
                    cancellation.ThrowIfCancellationRequested();
                    bool verified = completed.Task.IsCompletedSuccessfully && completed.Task.Result &&
                        root.LastLoadedEmbeddedAvatarId == id;
                    return new Result(new { avatarId = id, loading = avatars.IsLocalModelLoading.Value,
                        current = root.LastLoadedEmbeddedAvatarId }, verified, "ipc-embedded-avatar-loaded");
                }
                finally { receiver.ReceivedCommand -= OnReceived; }
            }, new { avatarId = new { type = "string", choices = avatars.EmbeddedAvatars.Select(a => a.Id).ToArray() } });
        }

        private void AddMotionPlayback(WordToMotionSettingModel model)
        {
            // Do not expose the words, custom paths, or arbitrary motion payloads.
            _items.Add("WordToMotion.Requests", new("array", () => model.MotionRequests.Requests
                .Select((item, index) => new { index, motionType = item.MotionType }).ToArray()));
            Action("WordToMotion.Play", (args, _) =>
            {
                RequireKeys(args, "index");
                int index = Integer(args.GetProperty("index"), 0, model.MotionRequests.Requests.Length - 1);
                int motionType = model.MotionRequests.Requests[index].MotionType;
                model.Play(index);
                // WPF only has a one-way play command. Don't claim it rendered.
                return Task.FromResult(new Result(new { index, motionType, requested = true }, false, "ipc-request-only"));
            }, new { index = new { type = "integer", min = 0 } });
        }
    }
}
