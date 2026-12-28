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
