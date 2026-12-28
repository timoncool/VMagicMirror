using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Baku.VMagicMirrorConfig
{
    // A binding is to a live RProperty, never to a file, CLR member supplied by
    // a client, or an untyped Unity command. Construct and use on the UI thread.
    internal sealed partial class AgentCatalog
    {
        private sealed record Result(object Value, bool Verified, string Verification);
        private delegate Task<Result> Invoke(JsonElement arguments, CancellationToken cancellation);
        private sealed record Binding(string Type, Func<object?>? Read = null,
            Func<JsonElement, object>? Set = null, Invoke? Execute = null,
            int? Min = null, int? Max = null, object? Choices = null, object? Arguments = null);

        private readonly SortedDictionary<string, Binding> _items = new(StringComparer.Ordinal);
        internal bool TestHost { get; init; }
        internal static readonly JsonDocumentOptions JsonOptions = new() { MaxDepth = 12, AllowDuplicateProperties = false };

        internal async Task<object> ExecuteAsync(string path, JsonElement request, bool inspect, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (path == "/catalog")
            {
                return new
                {
                    readOnly = inspect, testHost = TestHost,
                    items = _items.Select(pair => new
                    {
                        id = pair.Key, type = pair.Value.Type, read = pair.Value.Read != null,
                        write = !inspect && pair.Value.Set != null, invoke = !inspect && pair.Value.Execute != null,
                        min = pair.Value.Min, max = pair.Value.Max, choices = pair.Value.Choices,
                        arguments = pair.Value.Arguments,
                    }).ToArray()
                };
            }
            if (path == "/snapshot") return new { values = Snapshot() };
            if (inspect && path != "/get") throw new UnauthorizedAccessException();
            switch (path)
            {
                case "/get": RequireKeys(request, "id"); break;
                case "/set": RequireKeys(request, "id", "value"); break;
                case "/invoke": RequireKeys(request, "id", "arguments"); break;
                default: throw new InvalidDataException();
            }
            string id = request.GetProperty("id").GetString() ?? throw new InvalidDataException();
            if (!_items.TryGetValue(id, out var item)) throw new InvalidDataException();
            if (path == "/get" && item.Read != null) return new { id, value = item.Read() };
            if (path == "/set" && item is { Set: not null, Read: not null })
            {
                object expected = item.Set(request.GetProperty("value"));
                var value = item.Read();
                return new { id, value, verified = Equals(value, expected), verification = "wpf-readback" };
            }
            if (path == "/invoke" && item.Execute != null)
            {
                var result = await item.Execute(request.GetProperty("arguments"), cancellation);
                return new { id, value = result.Value, verified = result.Verified, verification = result.Verification };
            }
            throw new UnauthorizedAccessException();
        }

        private Dictionary<string, object?> Snapshot(string prefix = "") => _items
            .Where(pair => pair.Value.Read != null && pair.Key.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(pair => pair.Key, pair => pair.Value.Read!());

        private static void RequireKeys(JsonElement obj, params string[] keys)
        {
            if (obj.ValueKind != JsonValueKind.Object || obj.EnumerateObject().Count() != keys.Length ||
                keys.Any(key => !obj.TryGetProperty(key, out _))) throw new InvalidDataException();
        }

        private static int Integer(JsonElement element, int min, int max)
        {
            if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out int value)
                || value < min || value > max) throw new InvalidDataException();
            return value;
        }

        private void Property<T>(string id, RProperty<T> prop, string type, Func<JsonElement, T>? parse = null,
            int? min = null, int? max = null, object? choices = null) where T : notnull
        {
            _items.Add(id, new(type, () => prop.Value,
                parse == null ? null : json => prop.Value = parse(json), Min: min, Max: max, Choices: choices));
        }

        private void Bool(string id, RProperty<bool> prop) => Property(id, prop, "boolean", json => json.GetBoolean());

        private void Int(string id, RProperty<int> prop, int min, int max, params int[] choices) =>
            Property(id, prop, "integer", json =>
            {
                int value = Integer(json, min, max);
                if (choices.Length > 0 && !choices.Contains(value)) throw new InvalidDataException();
                return value;
            }, min, max, choices.Length == 0 ? null : choices);

        private void Float(string id, RProperty<float> prop, int min, int max) =>
            Property(id, prop, "number", json =>
            {
                double value = json.GetDouble();
                if (!double.IsFinite(value) || value < min || value > max) throw new InvalidDataException();
                return (float)value;
            }, min, max);

        private void Action(string id, Invoke execute, object? arguments = null) =>
            _items.Add(id, new("action", Execute: execute, Arguments: arguments ?? new { }));

        private void Reset(string id, System.Action reset, Func<bool> verify)
        {
            Action(id, (args, _) =>
            {
                RequireKeys(args);
                reset();
                return Task.FromResult(new Result(Snapshot(id[..(id.IndexOf('.') + 1)]), verify(), "wpf-readback"));
            });
        }
    }
}
