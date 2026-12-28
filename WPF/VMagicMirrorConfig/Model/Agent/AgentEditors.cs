using MahApps.Metro.Controls;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;

namespace Baku.VMagicMirrorConfig
{
    internal sealed partial class AgentCatalog
    {
        // Per-process opt-ins. Configuring a group never performs an operation.
        private HashSet<string> _edit = new(StringComparer.Ordinal);
        internal bool Enabled(string group) => _edit.Contains(group);
        private Func<string, string, Task<bool>>? _testDecision;
        private Task<Result>? _approval;
        private long _serial;

        internal void ConfigureEditors(string? groups, Func<string, string, Task<bool>>? testDecision = null)
        {
            if (!TestHost && testDecision != null) throw new InvalidOperationException();
            _edit = (groups ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.Ordinal);
            _testDecision = testDecision;
            if (Enabled("dialogs"))
                _items.Add("Agent.LastApproval", new("object", () => new
                {
                    ticket = _serial,
                    pending = _approval is { IsCompleted: false },
                    verified = _approval?.IsCompletedSuccessfully == true && _approval.Result.Verified,
                    verification = _approval?.IsCompletedSuccessfully == true ? _approval.Result.Verification : null,
                    value = _approval?.IsCompletedSuccessfully == true ? _approval.Result.Value : null
                }));
        }

        // A real user's decision outlives a short HTTP request. Single flight;
        // recheck the requested target after the dialog, never replay on timeout.
        private Task<Result> Confirm(string id, Func<MessageIndication> message, string argument,
            Func<bool> unchanged, Func<Result> apply, string warning = "")
        {
            if (!Enabled("dialogs") || _approval is { IsCompleted: false })
                throw new UnauthorizedAccessException();
            var ticket = ++_serial;
            async Task<Result> Request()
            {
                try
                {
                    bool accepted;
                    if (TestHost)
                        accepted = _testDecision != null && await _testDecision(id, argument);
                    else
                    {
                        // MessageBoxWrapper returns true without a main window. Fail closed instead.
                        if (Application.Current?.MainWindow is not MetroWindow { IsVisible: true })
                            throw new InvalidOperationException();
                        var prompt = message();
                        var body = argument.Length == 0 ? prompt.Content : string.Format(prompt.Content, argument);
                        if (warning.Length != 0) body += "\n\n" + warning;
                        accepted = await MessageBoxWrapper.Instance.ShowAsync(prompt.Title, id + "\n\n" + body,
                            MessageBoxWrapper.MessageBoxStyle.OKCancel);
                    }
                    if (!accepted) return new Result(new { ticket, id }, false, "declined");
                    if (!unchanged()) return new Result(new { ticket, id }, false, "stale");
                    return apply();
                }
                catch (Exception) { return new Result(new { ticket, id }, false, "failed"); }
            }
            _approval = Request();
            return _approval.IsCompletedSuccessfully
                ? _approval : Task.FromResult(new Result(new { ticket, id }, false, "awaiting-native-confirmation"));
        }

        private static void AllowFields(JsonElement input, params string[] allowed)
        {
            if (input.ValueKind != JsonValueKind.Object || input.EnumerateObject().Any(p => !allowed.Contains(p.Name)))
                throw new InvalidDataException();
        }

        private static string Plain(JsonElement input, int maximum = 255)
        {
            if (input.ValueKind != JsonValueKind.String || input.GetString() is not { } text ||
                text.Length > maximum || text.Any(char.IsControl)) throw new InvalidDataException();
            return text;
        }

        private static int Index(JsonElement input, int length) => Integer(input.GetProperty("index"), 0, length - 1);
        private static Task<Result> Checked(object value, bool verified) =>
            Task.FromResult(new Result(value, verified, "wpf-readback"));
    }
}
