using System;
using System.Collections.Generic;

namespace Baku.VMagicMirror
{
    // Fade the coefficient of the underlying animation as well as the requested
    // value: overriding a blink with zero must work, and release must not pop.
    internal sealed class AgentFace
    {
        private sealed class Channel
        {
            public float Start, Weight, End;
            public float StartMask, Mask, EndMask;
            public float Elapsed, Duration;
            public bool Releasing;

            public void Set(float value, float fade, bool replace, bool release)
            {
                Start = Weight;
                End = value;
                StartMask = Mask;
                EndMask = replace ? 1f : 0f;
                Elapsed = 0f;
                Duration = fade;
                Releasing = release;
            }
        }

        private readonly Dictionary<string, Channel> _channels = new();
        private readonly List<string> _finished = new();

        public void Set(IReadOnlyDictionary<string, float> keys, float fade, bool replace, bool overwrite)
        {
            if (replace || keys.Count == 0)
            {
                foreach (var pair in _channels)
                    if (!keys.ContainsKey(pair.Key)) pair.Value.Set(0, fade, false, true);
            }
            foreach (var pair in keys)
            {
                if (!_channels.TryGetValue(pair.Key, out var c))
                    _channels[pair.Key] = c = new Channel();
                c.Set(pair.Value, fade, overwrite, !overwrite && pair.Value == 0);
            }
        }

        public void Clear() => _channels.Clear();

        public void Tick(float dt)
        {
            _finished.Clear();
            foreach (var pair in _channels)
            {
                var c = pair.Value;
                c.Elapsed += dt;
                var t = c.Duration <= 0 ? 1f : Math.Min(1f, c.Elapsed / c.Duration);
                t *= t * (3f - 2f * t);
                c.Weight = c.Start + (c.End - c.Start) * t;
                c.Mask = c.StartMask + (c.EndMask - c.StartMask) * t;
                if (c.Releasing && t >= 1f) _finished.Add(pair.Key);
            }
            foreach (var key in _finished) _channels.Remove(key);
        }

        public float Delta(string name, float original)
        {
            if (!_channels.TryGetValue(name, out var channel)) return 0;
            return Math.Max(0, Math.Min(1, original * (1f - channel.Mask) + channel.Weight)) - original;
        }
    }
}
