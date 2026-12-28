using System;
using System.Runtime.CompilerServices;
using Baku.VMagicMirror;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace VMagicMirror.SpeechPlugin
{
    [BepInPlugin(Id, "VMagicMirror Connected Speech", "1.1.1")]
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
                _idle.PatchAll(typeof(VoicePauseGuard));
                Logger.LogInfo("Stock voice motion with short-pause guard active");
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

        // VMM itself gates this method on voice motion and no face tracking.
        // Leave its two motion generators, gaze, IK and lip sync untouched.
        [HarmonyPatch(typeof(NonImageBasedMotion), "CalculateAngles")]
        private static class VoicePauseGuard
        {
            [HarmonyPostfix]
            private static void Hold(bool ____rawUseActiveJitter, float ____actionBlendWeight,
                ref float ____activeSwitchCountDown, float ___activeSwitchCoolDownDuration)
            {
                ____activeSwitchCountDown = VoicePause.Hold(____rawUseActiveJitter,
                    ____actionBlendWeight, ____activeSwitchCountDown, ___activeSwitchCoolDownDuration);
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
