using System;
using System.Runtime.CompilerServices;
using Baku.VMagicMirror;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace VMagicMirror.SpeechPlugin
{
    [BepInPlugin(Id, "VMagicMirror Connected Speech", "1.1.2")]
    [BepInProcess("VMagicMirror.exe")]
    public sealed class SpeechPlugin : BaseUnityPlugin
    {
        private const string Id = "vmagicmirror.connected-speech";
        private Harmony _patch, _idle;

        private void Awake()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--avatar-speech") < 0) return;
            // A player built from the fork already runs the envelope natively.
            var target = typeof(AnimMorphEasedTarget);
            if (target.GetField("_connectedSpeech", System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance) != null) return;
            if (target.Module.ModuleVersionId.ToString() != "fe624d10-4f20-4741-a1ca-1f8e420e2f86")
            {
                Logger.LogWarning("Unsupported player. Keeping original lip sync.");
                return;
            }
            try
            {
                _patch = new Harmony(Id);
                _patch.PatchAll(typeof(VoiceUpdate));
                Logger.LogInfo("Connected speech active on OVR lip sync");
            }
            catch (Exception e)
            {
                _patch?.UnpatchSelf();
                Logger.LogError(e);
                return;
            }

            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--stock-voice-idle") >= 0) return;
            try
            {
                _idle = new Harmony(Id + ".idle");
                _idle.PatchAll(typeof(CadenceAdapter));
                Logger.LogInfo("Native voice motion with connected vowel cadence active");
            }
            catch (Exception e)
            {
                _idle?.UnpatchSelf();
                Logger.LogError(e);
            }
        }

        private void OnDestroy()
        {
            _idle?.UnpatchSelf();
            _patch?.UnpatchSelf();
        }

        // VMM gates CalculateAngles on voice motion and absence of face tracking.
        // Read the same OVR frame as the original detector. Never write the
        // speech switch, blend, resting generator, gaze or bone transforms.
        [HarmonyPatch(typeof(NonImageBasedMotion), "CalculateAngles")]
        private static class CadenceAdapter
        {
            private static readonly ConditionalWeakTable<Jitter, SpeechCadence> Timings =
                new ConditionalWeakTable<Jitter, SpeechCadence>();
            private static readonly AccessTools.FieldRef<Jitter, float> Clock =
                AccessTools.FieldRefAccess<Jitter, float>("_count");
            private static readonly AccessTools.FieldRef<VoiceOnOffParser, VmmLipSyncContextBase> Source =
                AccessTools.FieldRefAccess<VoiceOnOffParser, VmmLipSyncContextBase>("_lipSync");

            [HarmonyPrefix]
            private static void Before(Jitter ____activeJitter, VoiceOnOffParser ____voiceOnOffParser,
                bool ____rawUseActiveJitter, float ____actionBlendWeight, out float __state)
            {
                var parser = ____voiceOnOffParser;
                var input = Source(parser);
                bool connected = ____rawUseActiveJitter && parser.IsTalking.CurrentValue &&
                    ____actionBlendWeight >= 1f && input != null && input.enabled;
                var weights = connected ? input.GetCurrentPhonemeFrame()?.Visemes : null;
                ref float clock = ref Clock(____activeJitter);
                __state = Timings.GetOrCreateValue(____activeJitter).Advance(clock,
                    ____activeJitter.ChangeTimeMin, Time.deltaTime, connected, weights,
                    (int)OVRLipSync.Viseme.aa, parser.VisemeThreshold);
                if (__state > 0) clock = 0;
            }

            [HarmonyPostfix]
            private static void After(Jitter ____activeJitter, float __state)
            {
                if (__state > 0) Clock(____activeJitter) += __state;
            }
        }

        [HarmonyPatch(typeof(AnimMorphEasedTarget), "Update")]
        private static class VoiceUpdate
        {
            private static readonly ConditionalWeakTable<AnimMorphEasedTarget, ConnectedSpeech> States =
                new ConditionalWeakTable<AnimMorphEasedTarget, ConnectedSpeech>();

            [HarmonyPostfix]
            private static void After(AnimMorphEasedTarget __instance, VmmLipSyncContextBase ____context,
                bool ____adjustLipSyncByVolume)
            {
                if (!(__instance.LipSyncSource is RecordLipSyncSource dst)) return;
                var speech = States.GetOrCreateValue(__instance);
                if (!__instance.ShouldReceiveData || ____context == null || !____context.enabled ||
                    !(____context.GetCurrentPhonemeFrame() is OVRLipSync.Frame frame))
                {
                    speech.Reset();
                }
                else
                {
                    int level = ____context.CurrentVolumeLevel;
                    float volume = !____adjustLipSyncByVolume ? 1f :
                        level > 10 ? Mathf.Clamp((level - 10) / 20f, .30f, 1f) : 0f;
                    speech.Update(frame.Visemes, (int)OVRLipSync.Viseme.aa,
                        __instance.weightThreshold * .01f, volume, Time.deltaTime);
                }
                dst.A = speech[0];
                dst.E = speech[1];
                dst.I = speech[2];
                dst.O = speech[3];
                dst.U = speech[4];
            }
        }
    }
}
