using System;

namespace VMagicMirror.SpeechPlugin
{
    internal static class VoicePause
    {
        // Reuse VMM's clock. Bridge short gaps between phrases without moving
        // the avatar or changing the mouth. Never refresh the switch timer
        // in silence, at startup or during a return to rest.
        private const float PhraseGapSeconds = .80f;
        internal static float Hold(bool talking, float activeWeight, float remaining, float switchCooldown)
            => talking && activeWeight >= 1f ? Math.Max(remaining, Math.Min(PhraseGapSeconds, switchCooldown)) : remaining;
    }
}
