using System;
using System.Collections.Generic;
using System.Linq;
using Baku.VMagicMirror.IpcMessage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static Baku.VMagicMirror.AvatarProtocol;

namespace Baku.VMagicMirror
{
    // The catalog is the dispatch table. An enum member alone never authorizes
    // an operation. The host supplies its live handler tables, not an IPC proxy.
    internal sealed partial class AgentRegistry
    {
        private readonly Dictionary<ushort, Action<ReceivedCommand>> _commands;
        private readonly Dictionary<ushort, Action<ReceivedQuery>> _queries;
        private readonly Func<float?> _fov;
        private readonly Func<string[]> _embedded;
        private readonly bool _full;
        private readonly Dictionary<string, Entry> _entries = new();
        private readonly Dictionary<VmmCommands, JToken> _seen = new();
        private readonly JObject _bindings;

        private sealed class Entry
        {
            public VmmCommands Command;
            public string Type;
            public int? Minimum, Maximum;
            public bool Full, Query, Action;
            public string Hint = "";
            public string Reason = "";
            public JArray Choices;
            public string Id => Command.ToString();
            public bool Scalar => !Query && Type is ("integer" or "boolean" or "array");
            public bool CanRead => (Query && !Action) || Scalar ||
                Command is VmmCommands.SetCustomCameraPosition or VmmCommands.SetImageQuality;
        }

        public AgentRegistry(Dictionary<ushort, Action<ReceivedCommand>> commands,
            Dictionary<ushort, Action<ReceivedQuery>> queries, bool full, Func<string[]> embedded,
            Func<float?> fov, string bindings = null)
        {
            _commands = commands;
            _queries = queries;
            _embedded = embedded;
            _fov = fov;
            _full = full;
            var raw = bindings ?? (full ? Environment.GetEnvironmentVariable("VMM_AGENT_BINDINGS") : null);
            try
            {
                _bindings = full && !string.IsNullOrWhiteSpace(raw) ? Parse(raw) : new JObject();
            }
            catch (JsonException)
            {
                throw new ArgumentException("Malformed VMM_AGENT_BINDINGS.");
            }
            Register();
            foreach (var pair in _bindings)
            {
                Require(_entries.TryGetValue(pair.Key, out var e) && e.Hint == "{token:choice}");
                if (pair.Value is not JObject options || e.Choices.Count != options.Count)
                    throw new ArgumentException("Invalid VMM_AGENT_BINDINGS token.");
                foreach (var option in options)
                    BoundTarget(e.Command, option.Value);
            }
        }

        private void Add(VmmCommands command, string type, bool full = true, int? min = null, int? max = null,
            string hint = "", bool query = false, string reason = "", JArray choices = null)
        {
            var entry = new Entry
            {
                Command = command, Type = type, Full = full, Minimum = min, Maximum = max,
                Action = type == "action", Query = query, Hint = hint, Reason = reason, Choices = choices,
            };
            _entries.Add(entry.Id, entry);
        }

        private string Restriction(Entry entry)
        {
            if (entry.Reason.Length > 0) return entry.Reason;
            if (entry.Full && !_full) return "requires --avatar-agent-full";
            var id = (ushort)entry.Command;
            if (!(entry.Query ? _queries.ContainsKey(id) : _commands.ContainsKey(id)))
                return "no handler in this player";
            var dependency = entry.Command switch
            {
                VmmCommands.SetImageQuality or VmmCommands.ApplyDefaultImageQuality => VmmCommands.GetQualitySettingsInfo,
                VmmCommands.SetCameraDeviceName => VmmCommands.CameraDeviceNames,
                VmmCommands.SetMicrophoneDeviceName => VmmCommands.MicrophoneDeviceNames,
                _ => VmmCommands.Unknown
            };
            if (dependency != VmmCommands.Unknown && !_queries.ContainsKey((ushort)dependency))
                return "missing required query " + dependency;
            if (entry.Choices != null && entry.Choices.Count == 0)
                return "no registered choices";
            return "";
        }

        // Called after successful dispatch only. Never retain raw messages,
        // file paths, text payloads, biometric data or device identifiers.
        public void Observe(ReceivedCommand command)
        {
            if (!_entries.TryGetValue(command.Command.ToString(), out var e) ||
                !e.Scalar || (e.Full && !_full)) return;
            switch (command.ValueType)
            {
                case MessageValueTypes.Bool when e.Type == "boolean":
                    _seen[e.Command] = command.ToBoolean();
                    break;
                case MessageValueTypes.Int when e.Type == "integer":
                    _seen[e.Command] = command.ToInt();
                    break;
                case MessageValueTypes.IntArray when e.Type == "array":
                    _seen[e.Command] = new JArray(command.ToIntArray());
                    break;
            }
        }

        private object Describe(Entry entry, bool inspect)
        {
            var reason = Restriction(entry);
            var enabled = reason == "";
            var canWrite = !entry.Action && !entry.Query;
            return new
            {
                id = entry.Id, type = entry.Type, min = entry.Minimum, max = entry.Maximum,
                read = enabled && entry.CanRead, write = enabled && !inspect && canWrite,
                invoke = enabled && !inspect && entry.Action, choices = entry.Choices,
                arguments = entry.Hint, full = entry.Full, reason,
                observed = _seen.ContainsKey(entry.Command)
            };
        }

        public object Execute(IAvatarScene scene, string path, string body, bool inspect)
        {
            if (path == "/catalog")
                return new
                {
                    readOnly = inspect, full = _full, backend = "unity",
                    items = _entries.Values.OrderBy(e => e.Id).Select(e => Describe(e, inspect)).ToArray()
                };
            if (path == "/snapshot")
            {
                var values = new JObject();
                var sources = new JObject();
                foreach (var entry in _entries.Values)
                {
                    if (Restriction(entry) != "" || (!entry.Scalar && entry.Command is not
                        (VmmCommands.CurrentCameraPosition or VmmCommands.GetQualitySettingsInfo))) continue;
                    var (value, source) = Read(entry);
                    if (value == null) continue;
                    values[entry.Id] = value;
                    sources[entry.Id] = source;
                }
                return new { values, sources, loaded = scene.Loaded };
            }

            var input = Parse(body);
            var id = Text(input["id"]);
            if (!_entries.TryGetValue(id, out var item) || Restriction(item) != "")
                throw new ArgumentException();

            if (path == "/get")
            {
                Fields(input, "id");
                if (!item.CanRead) throw new ArgumentException();
                var (value, source) = Read(item);
                return new { id, value, verification = source, verified = source == "live" };
            }

            if (inspect || (item.Query && !item.Action)) throw new ArgumentException();
            JToken requested;
            if (item.Action && path == "/invoke")
            {
                Fields(input, "id", "arguments");
                requested = input["arguments"] as JObject ?? throw new ArgumentException();
            }
            else if (!item.Action && path == "/set")
            {
                Fields(input, "id", "value");
                requested = input["value"] ?? throw new ArgumentException();
            }
            else throw new ArgumentException();

            if (item.Command == VmmCommands.ApplyDefaultImageQuality)
            {
                Fields(requested);
                var quality = Query(item.Command);
                var current = QualityName();
                return new { id, value = current, verified = current == quality, verification = "live" };
            }

            var command = new ReceivedCommand(Encode(scene, item, requested));
            _commands[(ushort)item.Command](command);
            Observe(command);

            // Don't confuse a synchronous handler returning with the avatar
            // completing a load, recording, animation, or a change of device.
            var (after, evidence) = Read(item);
            var verified = evidence == "live" && JToken.DeepEquals(after, requested);
            if (item.Command is VmmCommands.QuickLoadViewPoint or VmmCommands.SetCustomCameraPosition)
                verified = CameraMatches(after, requested);
            return new { id, value = after, verified, verification = evidence, state = "handled" };
        }

        private (JToken, string) Read(Entry item)
        {
            switch (item.Command)
            {
                case VmmCommands.CameraFov:
                    var fov = _fov();
                    if (fov.HasValue)
                    {
                        var number = fov.Value;
                        return (number == (int)number ? new JValue((int)number) : new JValue(number), "live");
                    }
                    break;
                case VmmCommands.SetCustomCameraPosition:
                case VmmCommands.ResetCameraPosition:
                case VmmCommands.QuickLoadViewPoint:
                case VmmCommands.CurrentCameraPosition:
                    if (_queries.ContainsKey((ushort)VmmCommands.CurrentCameraPosition))
                        return (Parse(Query(VmmCommands.CurrentCameraPosition)), "live");
                    break;
                case VmmCommands.SetImageQuality:
                    if (_queries.ContainsKey((ushort)VmmCommands.GetQualitySettingsInfo))
                        return (QualityName(), "live");
                    break;
                case VmmCommands.GetQualitySettingsInfo:
                case VmmCommands.MicrophoneDeviceNames:
                case VmmCommands.CameraDeviceNames:
                    return (Parse(Query(item.Command)), "live");
                case VmmCommands.CurrentMicrophoneDeviceName:
                    return (Query(item.Command), "live");
                case VmmCommands.GetAvailableCustomMotionClipNames:
                    return (new JArray(Query(item.Command).Split('\t').Where(n => ValidClip(n, true))), "live");
            }
            return _seen.TryGetValue(item.Command, out var last)
                ? (last.DeepClone(), "last-handled") : (null, item.Scalar ? "unobserved" : "handler-returned");
        }

        private string QualityName()
        {
            var info = Parse(Query(VmmCommands.GetQualitySettingsInfo));
            return Text(info["ImageQualityNames"][(int)info["CurrentQualityIndex"]]);
        }

        private string Query(VmmCommands command)
        {
            var id = (ushort)command;
            var query = new ReceivedQuery(command == VmmCommands.GetAvailableCustomMotionClipNames
                ? MessageSerializer.Bool(id, false) : MessageSerializer.None(id));
            _queries[id](query);
            return query.Result;
        }

        private byte[] Encode(IAvatarScene scene, Entry entry, JToken value)
        {
            var id = (ushort)entry.Command;
            if (entry.Choices != null && entry.Type != "action" && !entry.Choices.Any(c => JToken.DeepEquals(c, value)))
                throw new ArgumentException();
            switch (entry.Type)
            {
                case "boolean": return MessageSerializer.Bool(id, Boolean(value));
                case "integer": return MessageSerializer.Int(id, Integer(value, entry.Minimum.Value, entry.Maximum.Value));
                case "array":
                    var count = entry.Command switch
                    {
                        VmmCommands.MoveWindow => 2, VmmCommands.Chromakey => 4, _ => 3
                    };
                    var list = ArrayOf(value, count);
                    Require(list.Count == count);
                    return MessageSerializer.IntArray(id,
                        list.Select(n => Integer(n, entry.Minimum.Value, entry.Maximum.Value)).ToArray());
                default:
                    var content = EncodeStructured(scene, entry, value);
                    return content == null ? MessageSerializer.None(id) : MessageSerializer.String(id, content);
            }
        }

        private static bool CameraMatches(JToken current, JToken requested)
        {
            if (current?["values"] is not JArray pose || pose.Count != 6) return false;
            var target = requested["values"];
            for (var i = 0; i < 6; i++)
            {
                var delta = Math.Abs((double)pose[i] - (double)target[i]);
                if (i >= 3) delta = Math.Abs(Math.IEEERemainder(delta, 360));
                if (delta > 0.001) return false;
            }
            return true;
        }
    }
}
