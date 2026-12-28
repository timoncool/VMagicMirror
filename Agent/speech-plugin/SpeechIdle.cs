using System;

namespace VMagicMirror.SpeechPlugin
{
    // Selected conversational mix. The only clock here is mono frames of 48 kHz PCM.
    // All angles are additive degrees, not absolute targets for a particular skeleton.
    internal sealed class SpeechIdle
    {
        internal const int Block = 480;
        internal const int HeadPitch = 0, HeadYaw = 1, HeadRoll = 2, SpinePitch = 3,
            SpineYaw = 4, SpineRoll = 5, LeftShoulder = 6, RightShoulder = 7;
        internal readonly float[] Pose = new float[8];
        private readonly float[] first = new float[8];
        internal float Speech { get; private set; }
        private static float Clip(float x) => Math.Min(1f, Math.Max(-1f, x));
        private static float Unit(float x) => Math.Min(1f, Math.Max(0f, x));
        private static float Ease(float x)
        {
            float t = Unit(x);
            return t * t * (3 - 2 * t);
        }

        private static float Follow(ref float x, float target, float seconds)
        {
            x += (target - x) * (.01f / (seconds + .01f));
            return x;
        }

        private struct Impulse
        {
            public float Age, Side;
            private float strength;
            private bool active;
            public void Tick() => Age = Math.Min(60, Age + .01f);
            public bool Fire(bool when, float cooldown, float magnitude, float side = 1)
            {
                if (!when || (active && Age < cooldown)) return false;
                active = true;
                Age = 0;
                Side = side;
                strength = Unit(magnitude);
                return true;
            }

            public float Pulse(float delay, float rise, float fall)
            {
                float t = Age - delay;
                return strength * (t < rise ? Ease(t / rise) : 1 - Ease((t - rise) / fall));
            }
        }

        private int samples;
        private static readonly float Band1 = 1 - (float)Math.Exp(-2 * Math.PI * 740 / 48000);
        private static readonly float Band2 = 1 - (float)Math.Exp(-2 * Math.PI * 2850 / 48000);
        private float low, mid, power, bandPower, highPower;
        private float peak, reference, fast, mean, gate, midMean, highMean, emphasis, shape, vowelInput;
        private float quiet = 5, run, density, pace, oldPace, shift, goal, load, lean, body, articulation, side = 1;
        private bool armed = true, spoken;
        private float evidence, vowelHold, silence, floor = .0004f;
        private bool confirmed;
        private float visemeSpeech, activity, foreground, contrast;
        private Impulse beat, focus, group, vowel, release, entry, syllable, posture, accentGroup;

        // The frame is from the current OVR update; it influences subsequent audio only.
        internal void Mouth(float[] weights)
        {
            float amount = 0, active = 0;
            if (weights != null && weights.Length >= 15)
            {
                for (int j = 1; j < 15; j++)
                {
                    if (weights[j] > active) active = weights[j];
                    if (j >= 10 && weights[j] > amount) amount = weights[j];
                }
            }
            float sil = weights != null && weights.Length >= 15 ? weights[0] : 1;
            visemeSpeech = sil < .66f ? Unit((active - .12f) * 7f) : 0;
            vowelInput = Unit(amount);
        }

        // Keep the partial window across calls. The host supplies mono or interleaved stereo.
        internal void Push(float[] data, int channels, float inverseGain = 1f)
        {
            if (data == null || (channels != 1 && channels != 2)) return;
            for (int i = 0; i <= data.Length - channels; i += channels)
            {
                float x = channels == 2 ? (data[i] + data[i + 1]) * .5f : data[i];
                if (float.IsNaN(x) || float.IsInfinity(x)) x = 0;
                x = Math.Min(2, Math.Max(-2, x * inverseGain));
                low += Band1 * (x - low);
                mid += Band2 * (x - mid);
                float high = x - mid;
                power += x * x;
                bandPower += (mid - low) * (mid - low);
                highPower += high * high;
                if (++samples == Block)
                {
                    Advance((float)Math.Sqrt(power / samples), (float)Math.Sqrt(bandPower / samples),
                        (float)Math.Sqrt(highPower / samples));
                    power = bandPower = highPower = 0;
                    samples = 0;
                }
            }
        }

        private void Channel(int i, float value, float tau)
        {
            float target = Follow(ref first[i], value * Speech, tau);
            Follow(ref Pose[i], target, tau);
        }

        private void Advance(float rms, float middle, float high)
        {
            // Adaptive reference and a fast/slow envelope pair. A burst alone cannot
            // drive motion without non-silence evidence from the existing lip sync.
            peak = Math.Max(peak * .997f, rms);
            // VMM already applied user gain. Use pre-gain RMS for motion only so that
            // turning up the lip sync does not turn a fan or click into a body accent.
            if (visemeSpeech < .2f)
                Follow(ref floor, Math.Min(.012f, rms), rms < floor ? .08f : 1.5f);
            bool audible = rms > Math.Max(.0032f, 2.8f * floor) && rms > .052f * peak;
            if (vowelInput > .13f && visemeSpeech > .4f) vowelHold = .19f;
            else vowelHold = Math.Max(0, vowelHold - .01f);

            // Several voiced windows including vowel evidence to enter; bridge
            // consonants and brief gaps. A click cannot open the gate on its own.
            bool voiced = audible && visemeSpeech > .4f && vowelHold > 0;
            evidence = Math.Clamp(evidence + (voiced ? .01f : -.006f), 0, .16f);
            silence = voiced ? 0 : Math.Min(1, silence + .01f);
            if (evidence >= .115f) confirmed = true;
            if (silence > .34f) confirmed = false;
            audible &= confirmed;
            if (audible)
            {
                if (reference < .0001f) reference = Math.Max(rms, .001f);
                Follow(ref reference, rms, rms > peak * .5f ? .54f : 1.5f);
            }
            float scale = Math.Max(Math.Max(reference, peak * .24f), .001f);
            float level = Math.Min(3, rms / scale), previous = fast;
            Follow(ref fast, level, level > fast ? .023f : .054f);
            Follow(ref mean, level, .32f);
            float delta = fast - mean;
            float flux = Math.Max(0, (middle / scale - midMean) * 1.1f + (high / scale - highMean) * .45f);
            Follow(ref midMean, middle / scale, .09f);
            Follow(ref highMean, high / scale, .09f);
            Follow(ref gate, audible ? 1 : 0, audible ? .055f : .22f);
            Follow(ref activity, confirmed ? visemeSpeech : 0f, visemeSpeech > activity ? .048f : .26f);
            Speech = Follow(ref foreground, Unit(activity * 2.6f) * Unit(gate * 2.2f), .135f);

            accentGroup.Tick();
            beat.Tick();
            focus.Tick();
            group.Tick();
            vowel.Tick();
            release.Tick();
            entry.Tick();
            syllable.Tick();
            posture.Tick();
            if (audible)
            {
                if (quiet > .26f)
                {
                    entry.Fire(true, .68f, .5f + .6f * quiet);
                    run = 0;
                }
                quiet = 0;
                run = Math.Min(40, run + .01f);
            }
            else
            {
                quiet = Math.Min(20, quiet + .01f);
                if (quiet > .18f && spoken)
                {
                    release.Fire(true, .70f, run * 1.3f + .32f);
                    spoken = false;
                }
            }
            if (audible && gate > .4f) spoken = true;

            // Local peaks estimate rhythmic density. They are not words or semantic stresses.
            if (delta < -.04f || fast < .26f) armed = true;
            bool syll = syllable.Fire(audible && armed && delta > .135f && fast > .42f && fast > previous, .125f, fast);
            density *= .982f;
            if (syll)
            {
                armed = false;
                density += 1.8f;
            }
            Follow(ref pace, density, .32f);
            Follow(ref oldPace, pace, 1.8f);
            float change = Clip((pace - oldPace) * .67f), tempo = Clip((pace - 3.1f) * .50f);
            float up = fast - previous;
            bool accent = audible && delta > .33f && fast > .77f && up > .036f;
            float direction = highMean > .18f || change < -.23f ? -1 : 1;
            bool hit = beat.Fire(accent, .69f, 1);

            // Faster speech spaces the marked nods further apart, instead of bobbing per peak.
            Follow(ref contrast, Math.Abs(delta), .78f);
            bool striking = delta > Math.Max(.36f, contrast * 1.87f);
            accentGroup.Fire(accent && striking && activity > .29f &&
                (Math.Abs(change) > .38f || delta > .66f || entry.Age < .38f),
                1.15f + .33f * Unit(density * .2f), .46f + .53f * delta, direction);
            focus.Fire(audible && flux > .43f && middle > high * .53f && gate > .30f,
                1.09f, .40f + flux * .56f, direction);
            float oldShape = shape;
            Follow(ref shape, vowelInput, .057f);
            vowel.Fire(audible && shape > .34f && oldShape <= .34f, .97f, .53f + .7f * shape);
            Follow(ref articulation, shape, .20f);
            Follow(ref emphasis, Clip((fast - .77f) * 1.15f), .137f);
            if (syll && group.Age > 1.13f && (Math.Abs(change) > .22f || group.Age > 2.2f))
            {
                side = side * direction > 0 && group.Age > 1.8f ? -direction : direction;
                group.Fire(true, 1.13f, .55f + .40f * Math.Abs(change), side);
            }
            if ((hit || syll) && posture.Age > 2.1f && (Math.Abs(change) > .27f || posture.Age > 3.6f))
            {
                goal = (change > .15f ? 1 : change < -.15f ? -1 : direction) * (.54f + .46f * Unit(fast * .6f));
                posture.Fire(true, 2, 1);
            }

            float env = Follow(ref lean, Clip((mean - .66f) * 2.05f), .27f) * gate;
            Follow(ref body, (.70f * change + .46f * tempo + .38f * env) * gate, .33f);
            Follow(ref load, (.48f * emphasis + .80f * env + .60f * articulation) * gate, .52f);
            Follow(ref shift, goal * gate, .46f);

            float turn = focus.Side * focus.Pulse(0, .199f, .454f);
            float swing = group.Pulse(0, .364f, .85f) * group.Side;
            float open = vowel.Pulse(0, .23f, .50f);
            float settle = release.Pulse(0, .33f, .71f), start = entry.Pulse(0, .32f, .74f);
            float marked = accentGroup.Pulse(0, .17f, .35f) - .19f * accentGroup.Pulse(.33f, .23f, .32f);
            float transfer = accentGroup.Pulse(.08f, .27f, .65f);
            Channel(HeadPitch, 4.95f * marked - 1.75f * open - 1.3f * load + 2.4f * settle, .052f);
            Channel(HeadYaw, 2.55f * turn + 2 * swing - 1.3f * shift, .052f);
            Channel(HeadRoll, 1.55f * shift - 1.65f * marked * accentGroup.Side - 1.65f * swing, .052f);
            Channel(SpinePitch, 2.3f * load + 1.35f * body + 1.3f * start - 1.5f * settle, .099f);
            Channel(SpineYaw, 4.4f * shift + 1.7f * swing, .099f);
            Channel(SpineRoll, -2.3f * shift - swing, .099f);
            Channel(LeftShoulder, 1.25f * start + 1.7f * transfer + 1.45f * swing, .075f);
            Channel(RightShoulder, 1.25f * start + 1.7f * transfer - 1.45f * swing, .075f);
        }
    }
}
