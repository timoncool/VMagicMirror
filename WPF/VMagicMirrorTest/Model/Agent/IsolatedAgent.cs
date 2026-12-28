#nullable enable
using Baku.VMagicMirror;
using Baku.VMagicMirror.IpcMessage;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Baku.VMagicMirrorConfig.Test
{
    // Only constructor-injected models. Never run ModelInstaller, live input,
    // personalization, shared memory, file-backed configuration, or a window.
    internal sealed class IsolatedAgent : IMessageSender, IMessageReceiver, IDisposable
    {
        private readonly AutomationSettingModel _automation;
        internal AgentCatalog Catalog { get; } = new() { TestHost = true };
        internal LayoutSettingModel Layout { get; }
        internal LightSettingModel Light { get; }
        internal List<VmmCommands> Sent { get; } = new();
        internal string Pose { get; set; } = "{\"values\":[0,1.4,2,0,180,0]}";
        internal bool IgnoreCamera { get; set; }
        internal TaskCompletionSource<string>? PendingQuery { get; set; }

        internal List<AgentCatalog.Site> Sites { get; } = new();
        internal GamepadSettingModel Pad { get; }
        internal MotionSettingModel Motion { get; }
        internal ExternalTrackerSettingModel Tracker { get; }
        internal MicrophoneStatus Microphone { get; }
        internal GameInputSettingModel Game { get; }
        internal HotKeySettingModel HotKeys { get; }
        internal WordToMotionSettingModel Motions { get; }
        internal IsolatedAgent(string? editors = null, Func<string, string, Task<bool>>? decide = null, string? inputDir = null)
        {
            Layout = new LayoutSettingModel(this, this);
            Light = new LightSettingModel(this);
            _automation = new AutomationSettingModel(this);
            Catalog.ConfigureEditors(editors, decide);
            Catalog.AddLayout(Layout);
            Catalog.AddAutomation(_automation);
            Catalog.AddBuddy(new BuddySettingModel(this, new BuddySettingsSender(this)));
            Tracker = new ExternalTrackerSettingModel(this);
            Catalog.AddExternalTracker(Tracker);
            Game = new GameInputSettingModel(this, new CustomMotionList(this));
            Catalog.AddGameInput(Game);
            Pad = new GamepadSettingModel(this);
            Catalog.AddGamepad(Pad);
            HotKeys = new HotKeySettingModel(this);
            Catalog.AddHotKey(HotKeys);
            Catalog.AddLight(Light);
            Motion = new MotionSettingModel(this, this);
            Microphone = new MicrophoneStatus(this, this, Motion);
            Catalog.AddMotion(Motion, new FaceMotionBlendShapeNameStore());
            Catalog.AddCategoryResets(Motion, Pad, Tracker, Microphone);
            Catalog.AddPreference(new PreferenceSettingModel());
            Catalog.AddVMCP(new VMCPSettingModel(this, this));
            Catalog.AddWindow(new WindowSettingModel(this));
            Motions = new WordToMotionSettingModel(this, this);
            Catalog.AddWordToMotion(Motions);
            if (Catalog.Enabled("motion"))
            {
                Motions.ExtraBlendShapeClipNames.Add("Custom");
                Catalog.AddMotionEditor(Motions, () => new[] { "Fixture.vrma" }, () => new[] { "hat.png" },
                    () => Motions.LoadDefaultMotionRequests(Motions.ExtraBlendShapeClipNames));
            }
            if (Catalog.Enabled("bindings"))
            {
                Catalog.AddHotKeyEditor(HotKeys, () => new[] { "hat.png" }, () => Motions.MotionRequests.Requests.Length);
                Catalog.AddGameEditor(Game, inputDir);
            }
            if (Catalog.Enabled("ui"))
            {
                // Actual viewmodels without any Window, Application, MIDI receiver or update check.
                var midi = new ViewModel.MidiNoteToMotionEditorViewModel(
                    new ViewModel.MidiNoteToMotionMapViewModel(Motions.MidiNoteToMotionMap), null);
                var update = new ViewModel.UpdateNotificationViewModel(UpdateCheckResult.NoUpdateNeeded());
                Sites.Add(new AgentCatalog.Site(midi, midi.ResetToCurrentSettingCommand));
                Sites.Add(new AgentCatalog.Site(update, update.SkipThisVersionCommand));
                Catalog.AddUi(() => Sites);
            }
            Sent.Clear();
        }

        public void SendMessage(Message message)
        {
            if (message.Command == VmmCommands.QuickLoadViewPoint && !IgnoreCamera)
                Pose = MessageDeserializer.ToString(message.Data);
            Sent.Add(message.Command);
        }

        public Task<string> QueryMessageAsync(Message message)
        {
            if (message.Command != VmmCommands.CurrentCameraPosition) throw new NotSupportedException();
            Sent.Add(message.Command);
            return PendingQuery?.Task ?? Task.FromResult(Pose);
        }

        public void Start() { }
        public void Stop() { }
        public event Action<CommandReceivedData>? ReceivedCommand { add { } remove { } }
        public event EventHandler<QueryReceivedEventArgs>? ReceivedQuery { add { } remove { } }
        public void Dispose() => _automation.Dispose();
    }
}
