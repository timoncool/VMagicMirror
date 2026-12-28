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
