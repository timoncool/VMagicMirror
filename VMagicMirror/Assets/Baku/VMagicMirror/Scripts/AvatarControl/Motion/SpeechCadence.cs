using System;

namespace VMagicMirror.SpeechPlugin
{
    // Adjust only the time of an already upcoming active target. No pose output.
    internal sealed class SpeechCadence
    {
        private bool seenVowel, inVowel;
        private float sinceTarget;

        internal float Advance(float remaining, float minimum, float dt, bool connected,
            float[] weights, int firstVowel, float threshold)
        {
            if (!(dt > 0) || !(minimum > dt) || !(threshold > 0) ||
                !(remaining >= 0) || dt > minimum * .5f)
            {
                seenVowel = inVowel = false;
                sinceTarget = 0;
                return 0;
            }

            // Jitter.Update subtracts dt and chooses its next target only below zero.
            bool due = remaining < dt;
            sinceTarget = due ? 0 : Math.Min(minimum, sinceTarget + dt);
            if (!connected || weights == null || firstVowel < 1 ||
                firstVowel > weights.Length - 5 || !(weights[0] < .5f))
            {
                seenVowel = inVowel = false;
                return 0;
            }

            float peak = 0;
            for (int i = firstVowel; i < firstVowel + 5; ++i)
                peak = Math.Max(peak, weights[i]);
            if (!(peak >= 0 && peak <= 1))
            {
                seenVowel = inVowel = false;
                return 0;
            }

            // One edge per vowel. The first vowel following silence just primes
            // the detector, even if VMM is still at full blend in a short gap.
            if (peak <= threshold * .5f) inVowel = false;
            if (inVowel || peak <= threshold || peak <= weights[0]) return 0;
            inVowel = true;
            bool interior = seenVowel;
            seenVowel = true;
            if (!interior || due || sinceTarget < minimum || remaining > minimum * .5f)
                return 0;

            // Return the borrowed whole frames to the following interval. No
            // accumulating speed-up, and no reaction queued for a trailing pause.
            sinceTarget = 0;
            return (float)Math.Floor(remaining / dt) * dt;
        }
    }
}
