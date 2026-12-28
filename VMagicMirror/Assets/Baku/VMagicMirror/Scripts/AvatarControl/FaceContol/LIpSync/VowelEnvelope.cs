using System;

namespace Baku.VMagicMirror
{
    // Independent of Unity and input devices. Order is OVR: aa, E, ih, oh, ou.
    internal sealed class VowelEnvelope
    {
        private readonly float[] _weights = new float[5];
        private readonly float[] _target = new float[5];
        public float this[int i] => _weights[i];
        public void Reset() => Array.Clear(_weights, 0, _weights.Length);
        private static float Unit(float x) => float.IsNaN(x) ? 0f : Math.Clamp(x, 0f, 1f);

        public void Update(float[] source, int firstVowel, float threshold, float volume, float dt)
        {
            if (source == null || firstVowel < 0 || firstVowel > source.Length - 5)
            {
                Reset();
                return;
            }
            // No winner-takes-all switch. Ignore the noise floor, give small
            // simultaneous vowel scores a softer transition than the dominant one.
            float sum = 0, energy = 0;
            for (int i = 0; i < 5; i++)
            {
                float v = Unit(Unit(source[firstVowel + i]) - Unit(threshold));
                energy += v;
                sum += _target[i] = v * v;
            }
            float closed = firstVowel >= 2 ? Unit(Math.Max(source[0], source[1])) : 0f;
            float gain = Unit(volume) * Unit(energy * 1.65f) * (1 - closed);
            float alpha = 1f - (float)Math.Exp(-Unit(dt) / (gain < 0.01f || closed > 0.5f ? 0.030 : 0.050));
            for (int i = 0; i < 5; ++i)
            {
                float target = sum > 0f ? gain * _target[i] / sum : 0f;
                float w = _weights[i] + alpha * (target - _weights[i]);
                _weights[i] = w < 0.0001f ? 0f : w;
            }
        }
    }
}
