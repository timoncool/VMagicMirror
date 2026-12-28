using Baku.VMagicMirrorConfig.ViewModel;
using Streaming = Baku.VMagicMirrorConfig.ViewModel.StreamingTabViewModels;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Baku.VMagicMirrorConfig
{
    internal sealed partial class AgentCatalog
    {
        // A point in VMM's own visual tree, never a system handle. Do not
        // materialize hidden windows, log texts, paths or control contents.
        internal sealed record Site(object Owner, ICommand Command, Action? CloseColor = null, Button? Source = null);
        private sealed record Target(string Id, string Token, Site Site, string[] Effects);
        private sealed record Route(string Id, Func<object, ICommand?> Command, string[] Effects, LocalPrompt Prompt);
        private sealed record Identity(string Token);
        private readonly ConditionalWeakTable<object, Identity> _views = new();
        private readonly Dictionary<Type, List<Route>> _ui = new();
        private Func<IEnumerable<Site>> _sites = LiveSites;
        private object _lastUi = new { state = "idle" };
        private bool _uiPending;
        private readonly HashSet<(string Id, string Token)> _uiActive = new();
        private long _uiTicket;

        private static IEnumerable<Site> LiveSites()
        {
            if (Application.Current?.MainWindow is not MahApps.Metro.Controls.MetroWindow { IsVisible: true })
                yield break;
            foreach (var root in Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible && w.IsEnabled))
            {
                if (root is View.ColorEditWindow && root.DataContext is ColorEditViewModel color)
                    yield return new Site(color, color.CloseCommand, root.Close);
                var todo = new Stack<DependencyObject>();
                todo.Push(root);
                while (todo.TryPop(out var item))
                {
                    if (item is not Visual || item is UIElement { IsVisible: false } or UIElement { IsEnabled: false })
                        continue;
                    if (item is FrameworkElement { DataContext: { } vm } &&
                        item is ICommandSource { Command: { } command, CommandParameter: null })
                        yield return new Site(vm, command, Source: item as Button);
                    if (item is TextBlock text)
                        foreach (var link in text.Inlines.OfType<Hyperlink>())
                            if (link is { DataContext: { } owner, IsEnabled: true, Command: { } open, CommandParameter: null })
                                yield return new Site(owner, open);
                    if (item is MahApps.Metro.Controls.DropDownButton { DataContext: HelpViewModel help } menu)
                        foreach (var entry in menu.Items.OfType<MenuItem>())
                            if (entry is { IsEnabled: true, Visibility: Visibility.Visible, Command: { } bound, CommandParameter: null })
                                yield return new Site(help, bound);
                    for (int i = VisualTreeHelper.GetChildrenCount(item) - 1; i >= 0; i--)
                        todo.Push(VisualTreeHelper.GetChild(item, i));
                }
            }
        }

        private IEnumerable<Target> Targets()
        {
            var seen = new HashSet<(string, string)>();
            foreach (var site in _sites())
            {
                if (!_ui.TryGetValue(site.Owner.GetType(), out var routes)) continue;
                if (site.Owner is SaveLoadFileItemViewModel { CanChooseThisItem: false }) continue;
                foreach (var route in routes)
                {
                    if (!ReferenceEquals(site.Command, route.Command(site.Owner)) ||
                        ReferenceEquals(site.Command, ActionCommand.Empty) || !site.Command.CanExecute(null)) continue;
                    if (!CanPrompt(site, route.Prompt)) continue;
                    var instance = route.Prompt == LocalPrompt.None ? site.Owner : site.Source!;
                    string token = _views.GetValue(instance, _ => new Identity(Guid.NewGuid().ToString("N"))).Token;
                    if (!_uiActive.Contains((route.Id, token)) && seen.Add((route.Id, token)))
                        yield return new Target(route.Id, token, site, route.Effects);
                }
            }
        }

        private Target ResolveTarget(string id, string token) =>
            Targets().FirstOrDefault(t => t.Id == id && t.Token == token) ?? throw new InvalidDataException();

        private void Ui<T>(string id, Func<T, ICommand> command, string effects, LocalPrompt prompt = LocalPrompt.None) where T : class
        {
            var required = effects.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (!required.All(Enabled)) return;
            if (!_ui.TryGetValue(typeof(T), out var list)) _ui[typeof(T)] = list = new();
            list.Add(new Route(id, instance => command((T)instance), required, prompt));

            Action(id, (args, cancellation) =>
            {
                RequireKeys(args, "target", "effects");
                string token = Plain(args.GetProperty("target"));
                var approved = args.GetProperty("effects").EnumerateArray().Select(x => Plain(x)).ToArray();
                if (!approved.SequenceEqual(required) || _uiPending) throw new UnauthorizedAccessException();
                var expected = ResolveTarget(id, token);
                cancellation.ThrowIfCancellationRequested();
                long ticket = ++_uiTicket;
                _uiPending = true;
                _lastUi = new { ticket, id, state = "scheduled" };
                async void Run()
                {
                    try
                    {
                        // The view, instance and enabled binding must still match when the
                        // dispatcher reaches us. A closed modal cannot retarget a new one.
                        var actual = ResolveTarget(id, token);
                        if (prompt == LocalPrompt.CopyBuddyLog)
                        {
                            _lastUi = new { ticket, id, state = "awaiting-local-decision" };
                            if (!await AskBeforeCopy(actual.Site))
                            {
                                _lastUi = new { ticket, id, state = "declined-or-stale" };
                                return;
                            }
                            actual = ResolveTarget(id, token);
                        }
                        if (!ReferenceEquals(expected.Site.Command, actual.Site.Command) ||
                            !ReferenceEquals(expected.Site.Owner, actual.Site.Owner) ||
                            !ReferenceEquals(expected.Site.Source, actual.Site.Source) ||
                            !CanPrompt(actual.Site, prompt)) throw new InvalidDataException();
                        // Modal commands can pump a nested dispatcher. Allow a child
                        // dialog action but not a recursive call to this same command.
                        _uiActive.Add((id, token));
                        _uiPending = false;
                        // The preference and restart ICommands show their own
                        // native OK/Cancel. Never submit a decision for them.
                        actual.Site.Command.Execute(null);
                        actual.Site.CloseColor?.Invoke();
                        if (_uiTicket == ticket)
                            _lastUi = new { ticket, id, state = prompt is LocalPrompt.LicensePreference or LocalPrompt.EraseAndRestart
                                ? "requested-local-decision" : "command-returned" };
                    }
                    catch (Exception)
                    {
                        if (_uiTicket == ticket) _lastUi = new { ticket, id, state = "unavailable" };
                    }
                    finally
                    {
                        if (_uiTicket == ticket) _uiPending = false;
                        _uiActive.Remove((id, token));
                    }
                }
                // A modal may block synchronously, so let HTTP complete first.
                if (TestHost) Run();
                else Dispatcher.CurrentDispatcher.InvokeAsync(Run, DispatcherPriority.Background);
                return Task.FromResult(new Result(new { ticket, id }, false, "check-Ui.LastRun"));
            }, new { target = "opaque token for this ID from Ui.Targets", effects = required });
        }

        private IEnumerable<(string Name, Selector Tabs)> TabStrips()
        {
            if (TestHost || Application.Current == null) yield break;
            foreach (Window window in Application.Current.Windows)
                if (window.IsEnabled && window.IsVisible && window.FindName("MainTabControl") is Selector
                    { IsVisible: true, IsEnabled: true } tabs)
                    yield return (window.GetType().Name, tabs);
        }

        internal void AddUi(Func<IEnumerable<Site>>? testSites = null)
        {
            if (!Enabled("ui") || !Enabled("dialogs")) return;
            if (testSites != null)
            {
                if (!TestHost) throw new InvalidOperationException();
                _sites = testSites;
            }
            _items.Add("Ui.Targets", new("array", () => Targets().Select(t => new
            {
                id = t.Id, target = t.Token, effects = t.Effects,
                slot = (t.Site.Owner as SaveLoadFileItemViewModel)?.Index,
                load = (t.Site.Owner as SaveLoadFileItemViewModel)?.IsLoadMode,
            }).ToArray()));
            _items.Add("Ui.LastRun", new("object", () => _lastUi));

            _items.Add("Ui.Tabs", new("array", () => TabStrips().Select(strip => new
            {
                window = strip.Name, selected = strip.Tabs.SelectedIndex,
                tabs = strip.Tabs.Items.Cast<object>().Select((obj, index) => new
                {
                    index, enabled = obj is TabItem { IsEnabled: true, Visibility: Visibility.Visible },
                    panel = (obj as TabItem)?.Content?.GetType().Name
                }).ToArray()
            }).ToArray()));
            Action("Ui.SelectTab", (args, _) =>
            {
                RequireKeys(args, "window", "index");
                string name = Plain(args.GetProperty("window"));
                var tabs = TabStrips().Single(pair => pair.Name == name).Tabs;
                int index = Index(args, tabs.Items.Count);
                if (tabs.Items[index] is not TabItem { IsEnabled: true, Visibility: Visibility.Visible })
                    throw new InvalidDataException();
                tabs.SetCurrentValue(Selector.SelectedIndexProperty, index);
                return Checked(new { window = name, index = tabs.SelectedIndex }, tabs.SelectedIndex == index);
            }, new { window = "window key from Ui.Tabs", index = "enabled zero-based index" });

            // Compile-time member references only, no property name lookup, user URL,
            // command line, host-supplied files, key synthesis or arbitrary ICommand.
            Ui<BuddyItemViewModel>("Ui.BuddyItem.CopyLogMessage", vm => vm.CopyLogMessageCommand, "buddy clipboard-logs", LocalPrompt.CopyBuddyLog);
            Ui<SettingIoViewModel>("Ui.SettingIo.ToggleSkipLocalVrmLicenseCheck", vm => vm.ToggleSkipLocalVrmLicenseCheckCommand, "license-preferences", LocalPrompt.LicensePreference);
            Ui<HomeViewModel>("Ui.Home.ResetToDefault", vm => vm.ResetToDefaultCommand, "files profiles devices erase-restart", LocalPrompt.EraseAndRestart);

            Ui<AccessorySettingViewModel>("Ui.AccessorySetting.OpenAccessoryFolder", vm => vm.OpenAccessoryFolderCommand, "files");
            Ui<AccessorySettingViewModel>("Ui.AccessorySetting.OpenAccessoryTipsUrl", vm => vm.OpenAccessoryTipsUrlCommand, "links");
            Ui<BuddyItemViewModel>("Ui.BuddyItem.ClearLog", vm => vm.ClearLogCommand, "buddy");
            Ui<BuddyItemViewModel>("Ui.BuddyItem.OpenLogFile", vm => vm.OpenLogFileCommand, "buddy files");
            Ui<BuddyItemViewModel>("Ui.BuddyItem.Reload", vm => vm.ReloadCommand, "files buddy");
            Ui<BuddyItemViewModel>("Ui.BuddyItem.ResetSettings", vm => vm.ResetSettingsCommand, "buddy");
            Ui<BuddyPropertyViewModel>("Ui.BuddyProperty.SetFilePathStringByDialog", vm => vm.SetFilePathStringByDialogCommand, "files buddy");
            Ui<BuddySettingViewModel>("Ui.BuddySetting.OpenBuddyFolder", vm => vm.OpenBuddyFolderCommand, "files buddy");
            Ui<BuddySettingViewModel>("Ui.BuddySetting.OpenDeveloperModeDocUrl", vm => vm.OpenDeveloperModeDocUrlCommand, "links");
            Ui<BuddySettingViewModel>("Ui.BuddySetting.OpenDocUrl", vm => vm.OpenDocUrlCommand, "links");
            Ui<BuddySettingViewModel>("Ui.BuddySetting.OpenFullEditionDownloadUrl", vm => vm.OpenFullEditionDownloadUrlCommand, "links");
            Ui<BuddySettingViewModel>("Ui.BuddySetting.ReloadAll", vm => vm.ReloadAllCommand, "files buddy");
            Ui<ColorEditViewModel>("Ui.ColorEdit.Close", vm => vm.CloseCommand, "");
            Ui<FaceTrackerViewModel>("Ui.FaceTracker.OpenEyeCalibrationWindow", vm => vm.OpenEyeCalibrationWindowCommand, "devices");
            Ui<FaceTrackerViewModel>("Ui.FaceTracker.OpenIFMTroubleShoot", vm => vm.OpenIFMTroubleShootCommand, "links");
            Ui<FaceTrackerViewModel>("Ui.FaceTracker.OpenInstructionUrl", vm => vm.OpenInstructionUrlCommand, "links");
            Ui<FaceTrackerViewModel>("Ui.FaceTracker.OpenPerfectSyncTipsUrl", vm => vm.OpenPerfectSyncTipsUrlCommand, "links");
            Ui<FaceTrackerViewModel>("Ui.FaceTracker.RefreshIFacialMocapTarget", vm => vm.RefreshIFacialMocapTargetCommand, "network");
            Ui<FaceTrackerViewModel>("Ui.FaceTracker.RefreshMachineIpAddress", vm => vm.RefreshMachineIpAddressCommand, "network");
            Ui<FaceTrackerViewModel>("Ui.FaceTracker.ShowMissingBlendShapeNotification", vm => vm.ShowMissingBlendShapeNotificationCommand, "");
            Ui<FaceTrackerEyeCalibrationViewModel>("Ui.FaceTrackerEyeCalibration.OpenDocUrl", vm => vm.OpenDocUrlCommand, "links");
            Ui<FaceTrackerEyeCalibrationViewModel>("Ui.FaceTrackerEyeCalibration.ResetCurrentBlendShapeValue", vm => vm.ResetCurrentBlendShapeValueCommand, "");
            Ui<HandTrackingViewModel>("Ui.HandTracking.OpenFullEditionDownloadUrl", vm => vm.OpenFullEditionDownloadUrlCommand, "links");
            Ui<HandTrackingViewModel>("Ui.HandTracking.OpenHandTrackingPageUrl", vm => vm.OpenHandTrackingPageUrlCommand, "links");
            Ui<HelpViewModel>("Ui.Help.CheckUpdate", vm => vm.CheckUpdateCommand, "network updates");
            Ui<HelpViewModel>("Ui.Help.OpenFanboxUrl", vm => vm.OpenFanboxUrlCommand, "links");
            Ui<HelpViewModel>("Ui.Help.OpenFullDownloadUrl", vm => vm.OpenFullDownloadUrlCommand, "links");
            Ui<HelpViewModel>("Ui.Help.OpenManualUrl", vm => vm.OpenManualUrlCommand, "links");
            Ui<HelpViewModel>("Ui.Help.OpenStandardDownloadUrl", vm => vm.OpenStandardDownloadUrlCommand, "links");
            Ui<HelpViewModel>("Ui.Help.ShowLicense", vm => vm.ShowLicenseCommand, "");
            Ui<HomeViewModel>("Ui.Home.ExportSettingToFile", vm => vm.ExportSettingToFileCommand, "files profiles");
            Ui<HomeViewModel>("Ui.Home.ImportSettingFromFile", vm => vm.ImportSettingFromFileCommand, "files profiles devices network buddy");
            Ui<HomeViewModel>("Ui.Home.OpenSettingWindow", vm => vm.OpenSettingWindowCommand, "");
            Ui<HomeViewModel>("Ui.Home.OpenVRoidHub", vm => vm.OpenVRoidHubCommand, "links");
            Ui<HomeViewModel>("Ui.Home.ShowLoadModal", vm => vm.ShowLoadModalCommand, "files profiles");
            Ui<HomeViewModel>("Ui.Home.ShowSaveModal", vm => vm.ShowSaveModalCommand, "files profiles");
            Ui<KeyAssignViewModel>("Ui.KeyAssign.OpenDocUrl", vm => vm.OpenDocUrlCommand, "links");
            Ui<LayoutSettingViewModel>("Ui.LayoutSetting.OpenTextureReplaceTipsUrl", vm => vm.OpenTextureReplaceTipsUrlCommand, "links");
            Ui<LayoutSettingViewModel>("Ui.LayoutSetting.ShowPenUnavaiableWarning", vm => vm.ShowPenUnavaiableWarningCommand, "");
            Ui<MidiNoteToMotionEditorViewModel>("Ui.MidiNoteToMotionEditor.ResetToCurrentSetting", vm => vm.ResetToCurrentSettingCommand, "");
            Ui<Streaming.MotionViewModel>("Ui.Motion.OpenGameInputSettingWindow", vm => vm.OpenGameInputSettingWindowCommand, "devices");
            Ui<MotionSettingViewModel>("Ui.MotionSetting.OpenGameInputSettingWindow", vm => vm.OpenGameInputSettingWindowCommand, "devices");
            Ui<SaveLoadDataViewModel>("Ui.SaveLoadData.Cancel", vm => vm.CancelCommand, "");
            Ui<SaveLoadFileItemViewModel>("Ui.SaveLoadFileItem.SelectThis", vm => vm.SelectThisCommand, "files profiles devices network buddy");
            Ui<SettingIoViewModel>("Ui.SettingIo.ApplyPortNumber", vm => vm.ApplyPortNumberCommand, "network");
            Ui<SettingIoViewModel>("Ui.SettingIo.OpenInstructionUrl", vm => vm.OpenInstructionUrlCommand, "links");
            Ui<SettingIoViewModel>("Ui.SettingIo.RequestDisableAutomation", vm => vm.RequestDisableAutomationCommand, "network");
            Ui<SettingIoViewModel>("Ui.SettingIo.RequestEnableAutomation", vm => vm.RequestEnableAutomationCommand, "network");
            Ui<UpdateNotificationViewModel>("Ui.UpdateNotification.AskMeLater", vm => vm.AskMeLaterCommand, "updates");
            Ui<UpdateNotificationViewModel>("Ui.UpdateNotification.GetLatestVersion", vm => vm.GetLatestVersionCommand, "updates links network");
            Ui<UpdateNotificationViewModel>("Ui.UpdateNotification.OpenChangeLogPage", vm => vm.OpenChangeLogPageCommand, "links");
            Ui<UpdateNotificationViewModel>("Ui.UpdateNotification.SkipThisVersion", vm => vm.SkipThisVersionCommand, "updates");
            Ui<VMCPControlPanelViewModel>("Ui.VMCPControlPanel.OpenDocUrl", vm => vm.OpenDocUrlCommand, "links");
            Ui<VMCPControlPanelViewModel>("Ui.VMCPControlPanel.OpenFullEditionDownloadUrl", vm => vm.OpenFullEditionDownloadUrlCommand, "links");
            Ui<VMCPControlPanelViewModel>("Ui.VMCPControlPanel.RevertChange", vm => vm.RevertChangeCommand, "");
            Ui<VMCPControlPanelViewModel>("Ui.VMCPControlPanel.RevertSendSettings", vm => vm.RevertSendSettingsCommand, "");
            Ui<VMCPSettingViewModel>("Ui.VMCPSetting.OpenDocUrl", vm => vm.OpenDocUrlCommand, "links");
            Ui<VMCPSourceItemViewModel>("Ui.VMCPSourceItem.Reset", vm => vm.ResetCommand, "network");
            Ui<Streaming.VisibilityViewModel>("Ui.Visibility.ShowPenUnavaiableWarning", vm => vm.ShowPenUnavaiableWarningCommand, "");
            Ui<WindowSettingViewModel>("Ui.WindowSetting.ResetWindowPosition", vm => vm.ResetWindowPositionCommand, "");
            Ui<WordToMotionItemViewModel>("Ui.WordToMotionItem.OpenWordToMotionCustomHowTo", vm => vm.OpenWordToMotionCustomHowToCommand, "links");
            Ui<WordToMotionSettingViewModel>("Ui.WordToMotionSetting.OpenKeyAssignmentEditor", vm => vm.OpenKeyAssignmentEditorCommand, "devices");
        }
    }
}
