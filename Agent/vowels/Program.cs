using System;
using Baku.VMagicMirror;
var env = new VowelEnvelope();
var v = new float[15];
void Check(bool ok) { if (!ok) throw new InvalidOperationException("Envelope regression"); }
void Advance(int fps, int count) {
    for (var f=0;f<count;f++) {
        env.Update(v, 10, .02f, 1f, 1f/fps);
        float total=0;
        for(var i=0;i<5;i++) { Check(env[i]>=0); total+=env[i]; }
        Check(total<=1.000001f);
    }
}
v[10]=.65f;
Advance(30,3);var a=env[0];env.Reset();
Advance(120,12);Check(Math.Abs(env[0]-a)<.0001f && a>.8f);
v[10]=.30f;v[13]=.29f;
Advance(60,18);Check(env[3]>.35f && env[0]>.35f);
v[1]=1; Advance(60,9);Check(env[0]<.01f && env[3]<.01f);
env.Reset();Array.Clear(v);v[11]=.015f;Advance(60,60);Check(env[1]==0);
env.Update(null,10,0,1,.1f);Check(env[3]==0);
Console.WriteLine("Passed: attack, FPS invariance, vowel blend, bilabial closure, silence, bounds, reset");

foreach (var rate in new[] {30, 60, 120})
{
    var speech = new ConnectedSpeech();
    var raw = new float[15];
    void Run(int ticks)
    {
        for (int tick=0; tick<ticks; tick++)
        {
            speech.Update(raw, 10, .02f, 1, 1f/rate);
            float sum=0;
            for (int i=0;i<5;i++)
            {
                Check(float.IsFinite(speech[i]) && speech[i]>=0);
                sum+=speech[i];
            }
            Check(sum<=1.00001f);
        }
    }
    raw[10]=.98f;
    Run(rate/2); Check(speech[0]>.99f);
    raw[10]=.4f; raw[13]=.4f;
    Run(rate/2); Check(speech[0]>.49f && speech[3]>.49f);
    raw[1]=.84f;
    Run((int)Math.Ceiling(rate*.05)); Check(speech[0]+speech[3]<.03f);
    raw[1]=0; raw[10]=0; raw[13]=.89f;
    Run(rate/2); Check(speech[3]>.99f);
    raw[0]=1;
    Run(rate/2); Check(speech[3]==0);
    raw[0]=0; raw[12]=float.NaN;
    Run(rate/2); speech.Reset(); Check(speech[3]==0);
    Run(rate/2); speech.Update(null,10,0,1,.02f); Check(speech[3]==0);
}
Console.WriteLine("Passed: connected speech 30/60/120 Hz, blend, closure over remaining vowels, release, quiet, invalid input, reset");
IdleChecks.Run();

foreach (int fps in new[] { 30, 60, 120 })
{
    var cadence = new VMagicMirror.SpeechPlugin.SpeechCadence();
    var input = new float[15];
    float dt = 1f / fps;
    const float min = .5f;
    float Tick(float vowel, float timer, bool speaking = true, float silence = 0)
    {
        input[0] = silence;
        input[10] = vowel;
        return cadence.Advance(timer, min, dt, speaking, input, 10, .2f);
    }

    // No response to starting, stopping, repeated noise, or a sustained vowel.
    for (int i = 0; i < fps; i++) Check(Tick(.6f, .18f, false) == 0);
    for (int i = 0; i < fps; i++) Check(Tick(.6f, .18f) == 0);
    for (int i = 0; i < fps; i++)
    {
        Check(Tick(0, .18f, true, .9f) == 0);
        Check(Tick(.6f, .18f) == 0);
        Check(Tick(0, .18f, false) == 0);
        Check(Tick(.6f, .18f) == 0);
    }
    Check(Tick(0, .5f) == 0 && Tick(.6f, .5f) == 0);
    Check(Tick(0, .18f) == 0);
    float credit = Tick(.6f, .18f);
    Check(credit > 0 && credit <= .18f && credit + dt > .18f);
    Check(Tick(.7f, .18f) == 0);
    Check(Tick(0, .15f) == 0 && Tick(.5f, .11f) == 0); // too early
    for (int i = 0; i < fps; ++i) Check(Tick(0, .5f) == 0);
    Check(Tick(.5f, .4f * dt) == 0); // already due
    Check(Tick(0, .11f) == 0 && Tick(.6f, .08f) == 0);
    Check(cadence.Advance(.2f, min, dt, true, null, 10, .2f) == 0);
    Check(Tick(float.NaN, .2f) == 0 && Tick(.6f, .2f) == 0);

    // Same native draw stream, with and without alignment. Verify that
    // advancing one event never becomes a systematic increase in frequency.
    var rng = new Random(101);
    var durations = new float[512];
    for (int i = 0; i < durations.Length; ++i)
        durations[i] = min + (float)rng.NextDouble() * 1.5f;
    float aTime = 0, bTime = 0;
    int aIndex = 0, bIndex = 0, aligned = 0, last = -fps;
    for (int frame = 0; frame < 180 * fps; ++frame)
    {
        bool active = frame % (7 * fps) >= fps;
        float vowel = (frame * 5 / fps) % 2 == 0 ? .75f : .03f;
        float borrowed = Tick(vowel, bTime, active);
        if (borrowed > 0)
        {
            Check(active && frame % (7 * fps) != fps && vowel > .2f && borrowed <= min / 2);
            bTime = 0;
            ++aligned;
        }
        if ((aTime -= dt) < 0) aTime = durations[aIndex++];
        if ((bTime -= dt) < 0)
        {
            Check(frame - last >= fps / 2);
            last = frame;
            bTime = durations[bIndex++] + borrowed;
        }
        Check(bIndex == aIndex || bIndex == aIndex + 1);
    }
    Check(aligned > 0);
}
Console.WriteLine("Passed: native cadence, start/stop, short gaps, no extra events, invalid input at 30/60/120 Hz");
