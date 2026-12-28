using System;
using VMagicMirror.SpeechPlugin;

internal static class IdleChecks
{
    private static void Require(bool ok, string check)
    {
        if (!ok) throw new InvalidOperationException("Speech idle: " + check);
    }

    internal static void Run()
    {
        var mono = new SpeechIdle();
        var stereo = new SpeechIdle();
        var split = new SpeechIdle();
        var noSpeech = new SpeechIdle();
        var voiced = new float[15];
        voiced[10] = .83f;
        var pcm = new float[1024];
        var both = new float[2048];
        var part = new float[256];
        var max = new float[8];
        for (int n = 0; n < 960; ++n)
        {
            // Non-periodic changes in level, short interruptions and vowel activity.
            voiced[10] = n % 57 < 24 ? .84f : .08f;
            foreach (var idle in new[] { mono, stereo, split }) idle.Mouth(voiced);
            for (int i = 0; i < pcm.Length; i++)
            {
                int k = n * pcm.Length + i;
                double scale = n % 89 < 12 ? 0 : ((n * 17 / 113) % 5 + 1) * .046;
                pcm[i] = (float)(scale * (Math.Sin(k * .033) + Math.Sin(k * .23) * .3));
                both[2 * i] = both[2 * i + 1] = pcm[i];
            }
            mono.Push(pcm, 1);
            stereo.Push(both, 2);
            noSpeech.Push(pcm, 1);
            for (int offset = 0; offset < pcm.Length; offset += part.Length)
            {
                Array.Copy(pcm, offset, part, 0, part.Length);
                split.Push(part, 1);
            }
            for (int i = 0; i < max.Length; i++)
            {
                float x = mono.Pose[i];
                Require(float.IsFinite(x) && Math.Abs(x) < 12, "bounds");
                Require(x == stereo.Pose[i] && x == split.Pose[i], "buffer size and channel count");
                Require(noSpeech.Pose[i] == 0, "no OVR speech");
                max[i] = Math.Max(max[i], Math.Abs(x));
            }
        }

        Require(Array.TrueForAll(max, x => x > .1f), "head, spine and both shoulders respond");
        mono.Mouth(null);
        mono.Push(null, 1);
        mono.Push(pcm, 6);
        mono.Push(new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity }, 1);
        mono.Push(new float[48000 * 6], 1);
        Require(Array.TrueForAll(mono.Pose, x => Math.Abs(x) < .001f), "return to rest");
        // False-positive OVR activity plus 80 ms of loud noise or continuous quiet
        // room sound must not launch an accent, even with high lip sync sensitivity.
        var noise = new SpeechIdle();
        var frame = new float[SpeechIdle.Block];
        voiced[10] = .9f;
        noise.Mouth(voiced);
        for (int i = 0; i < 800; i++)
        {
            Array.Fill(frame, (i % 100 < 8 ? .4f : .002f) * 8f);
            noise.Push(frame, 1, .125f);
            Require(noise.Speech == 0 && Array.TrueForAll(noise.Pose, x => x == 0), "isolated noise");
        }

        foreach (int hz in new[] { 30, 60, 120 })
        {
            var render = new RenderPose();
            var step = new SpeechIdle();
            float dt = 1f / hz;
            for (int tick = 0; tick < hz * 3; tick++)
            {
                float previous = render.Angles[SpeechIdle.SpineYaw];
                if (tick % 3 == 0) step.Pose[SpeechIdle.SpineYaw] = tick < hz ? 5 : -5;
                render.Step(step, dt);
                Require(Math.Abs(render.Angles[SpeechIdle.SpineYaw] - previous) < 10.01f * dt, "body slew");
            }
            Require(render.Angles[SpeechIdle.SpineYaw] < -4.9f, "pose was not frozen");
            for (int i = 0; i < hz; i++) render.Step(null, dt);
            Require(!render.Moving, "device disconnected");
        }
        Console.WriteLine("Passed: voice motion, mono/stereo, chunking, OVR gate, eight channels, bounds, release");
        Console.WriteLine("Passed: isolated noise and gain, render slew at 30/60/120 Hz, disconnect");
    }
}
