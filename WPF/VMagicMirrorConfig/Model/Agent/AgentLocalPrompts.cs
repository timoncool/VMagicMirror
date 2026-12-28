using Baku.VMagicMirrorConfig.ViewModel;
using MahApps.Metro.Controls;
using MahApps.Metro.Controls.Dialogs;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Baku.VMagicMirrorConfig
{
    internal sealed partial class AgentCatalog
    {
        private enum LocalPrompt { None, CopyBuddyLog, LicensePreference, EraseAndRestart }

        // MessageBoxWrapper treats a missing MetroWindow as approval. For
        // sensitive commands, require the actual loaded WPF button, owner and
        // main window, including on the dispatcher turn just before Execute.
        // Never substitute the test host's approval provider here.
        private bool CanPrompt(Site site, LocalPrompt prompt)
        {
            if (prompt == LocalPrompt.None) return true;
            if (TestHost || _approval is { IsCompleted: false } ||
                Application.Current?.MainWindow is not View.MainWindow
                    { IsVisible: true, IsEnabled: true, IsLoaded: true, WindowState: not WindowState.Minimized } main ||
                site.Source is not { IsLoaded: true, IsVisible: true, IsEnabled: true, IsHitTestVisible: true } button ||
                PresentationSource.FromVisual(button) == null ||
                !ReferenceEquals(button.Command, site.Command) || !ReferenceEquals(button.DataContext, site.Owner) ||
                Application.Current.Windows.OfType<MetroWindow>().Any(w => w.IsAnyDialogOpen) ||
                Window.GetWindow(button) is not MetroWindow
                    { IsVisible: true, IsEnabled: true, IsLoaded: true, WindowState: not WindowState.Minimized } window)
                return false;
            return prompt switch
            {
                LocalPrompt.CopyBuddyLog => ReferenceEquals(main, window) && site.Owner is BuddyItemViewModel buddy &&
                    (buddy.IsDeveloperMode.Value ? buddy.LogMessages.Count > 0 : buddy.CurrentFatalError.Value != null),
                LocalPrompt.LicensePreference => window is View.SettingWindow && site.Owner is SettingIoViewModel,
                LocalPrompt.EraseAndRestart => ReferenceEquals(main, window) && site.Owner is HomeViewModel,
                _ => false,
            };
        }

        // This is the only one of the three standard commands without its own
        // confirmation. Keep the message objects inside WPF; not even the
        // Buddy name or a log preview is included in the HTTP response.
        private async Task<bool> AskBeforeCopy(Site site)
        {
            if (!CanPrompt(site, LocalPrompt.CopyBuddyLog) ||
                Application.Current?.MainWindow is not View.MainWindow main ||
                site.Owner is not BuddyItemViewModel buddy) return false;
            bool developer = buddy.IsDeveloperMode.Value;
            var lines = developer ? buddy.LogMessages.ToArray() : [];
            var error = buddy.CurrentFatalError.Value;
            var name = new string(buddy.DisplayName.Value
                .Where(c => char.IsLetterOrDigit(c) || c is ' ' or '_' or '-').Take(60).ToArray());
            string text = developer
                ? "Copy all current Buddy log messages to the system clipboard?\nСкопировать весь текущий журнал Buddy в буфер обмена?"
                : "Copy the current Buddy fatal error to the system clipboard?\nСкопировать текущую критическую ошибку Buddy в буфер обмена?";
            var result = await main.ShowMessageAsync("VMagicMirror · MCP · Buddy: " + name,
                text + "\n\nOther apps may read the clipboard. Другие приложения могут прочитать буфер.",
                MessageDialogStyle.AffirmativeAndNegative,
                new MetroDialogSettings
                {
                    AffirmativeButtonText = "Copy / Копировать",
                    NegativeButtonText = LocalizedString.GetString("Common_Cancel"),
                    DefaultButtonFocus = MessageDialogResult.Negative,
                    DialogResultOnCancel = MessageDialogResult.Negative,
                    AnimateHide = false
                });
            if (result != MessageDialogResult.Affirmative || developer != buddy.IsDeveloperMode.Value) return false;
            return developer ? lines.SequenceEqual(buddy.LogMessages) : ReferenceEquals(error, buddy.CurrentFatalError.Value);
        }
    }
}
