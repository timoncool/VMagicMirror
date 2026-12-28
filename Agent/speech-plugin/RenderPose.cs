using System;

namespace VMagicMirror.SpeechPlugin
{
    // NAudio and rendering run on different clocks. A single Update can deliver zero,
    // one or several PCM chunks. Consume targets once per displayed frame, not per chunk.
    internal sealed class RenderPose
    {
        internal readonly float[] Angles = new float[8];
        private readonly float[] velocity = new float[8];
        private float blend, blendVelocity;
        internal float Blend => blend;
        internal bool Moving { get; private set; }

        internal void Step(SpeechIdle target, float seconds)
        {
            // Don't replay an entire backlog after a suspended frame.
            float dt = Math.Min(.05f, Math.Max(0, seconds));
            Follow(ref blend, ref blendVelocity, target?.Speech ?? 0, dt, 24, 5);
            Moving = Math.Abs(blend) > .0001f;
            for (int i = 0; i < Angles.Length; ++i)
            {
                bool head = i <= SpeechIdle.HeadRoll;
                Follow(ref Angles[i], ref velocity[i], target == null ? 0 : target.Pose[i],
                    dt, head ? 32 : 23, head ? 23 : 10);
                Moving |= Math.Abs(Angles[i]) > .0001f;
            }
        }

        // Exact critically damped response to a held target with bounded slew.
        private static void Follow(ref float value, ref float speed, float target, float dt, float omega, float limit)
        {
            float d = value - target, slope = speed + omega * d;
            float decay = (float)Math.Exp(-omega * dt);
            float next = target + (d + dt * slope) * decay;
            speed = Math.Clamp((speed - omega * dt * slope) * decay, -limit, limit);
            value += Math.Clamp(next - value, -limit * dt, limit * dt);
        }
    }
}
