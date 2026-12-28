using System;

namespace Baku.VMagicMirror
{
    // Streaming OVR response for connected speech. OVR order: sil, PP, FF, ... aa, E, ih, oh, ou.
    // The previous direction survives through brief consonants; no timers restart on a new winner.
    internal sealed class ConnectedSpeech
    {
        private readonly float[] _lead = new float[5];
        private readonly float[] _out = new float[5];
        private readonly float[] _mix = new float[5];
        private float _seal;
        public float this[int i] => _out[i];
        public void Reset()
        {
            Array.Clear(_lead,0,5);
            Array.Clear(_out,0,5);
            _seal = 0;
        }
        private static float Unit(float x) => x > 0 ? (x < 1 ? x : 1) : 0;
        private static float Curve(float x)
        {
            float t=Unit(x);
            return t*t*(3-2*t);
        }
        private static float Rate(float dt,float seconds) => 1-(float)Math.Exp(-dt/seconds);
        public void Update(float[] raw,int firstVowel,float threshold,float volume,float dt)
        {
            if (raw == null || firstVowel<2 || raw.Length-firstVowel<5 || !(dt>0))
            {
                Reset();
                return;
            }
            dt=Unit(dt);
            float pp = Curve((Unit(raw[1])-.30f)/.34f);
            float quiet = Curve((Unit(raw[0])-.35f)/.51f);
            _seal += (pp-_seal)*Rate(dt,pp>_seal ? .011f : .025f);
            float energy=0, total=0;
            for (int i=0;i<5;i++)
            {
                float v=Unit(Unit(raw[firstVowel+i])-Unit(threshold)*.5f);
                energy+=v;
                total+=_mix[i]=v*(.72f+.28f*v);
            }
            float voice=Unit(volume)*(1-quiet);
            float support=Unit(energy/.42f);
            float gain=voice*(.36f+.64f*support);
            float onset=Rate(dt,.023f);
            float follow=Rate(dt,.027f);
            // Quiet vowels do not instantly turn into full-strength new mouth shapes.
            float trust=Curve(energy/.18f);
            float hold=1-Rate(dt,.064f);
            for (int i=0;i<5;i++)
            {
                float wanted=total>0 ? gain*_mix[i]/total : 0;
                float target=wanted*trust + (1-trust)*_lead[i]*hold*voice;
                _lead[i]+=(target-_lead[i])*onset;
                float next=_out[i]+(_lead[i]-_out[i])*follow;
                // Fast closure, but keep the next vowel available when pressure is released.
                next=Math.Min(next,1-_seal);
                _out[i]=next<.0001f ? 0 : next;
            }
        }
    }
}
