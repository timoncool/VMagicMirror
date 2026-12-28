using Baku.VMagicMirror;
using HarmonyLib;
using UniVRM10;
using UnityEngine;

namespace VMagicMirror.SpeechPlugin
{
    // The player has one main avatar. Buddy models do not use VRM10InstanceUpdater.
    // Both stock recording backends feed OVR on the Unity thread in Update.
    internal static class VoiceMotion
    {
        private static VmmLipSyncContextBase source;
        private static AnimMorphEasedTarget mouth;
        private static SpeechIdle mix;
        private static float lastAudio;
        private static int sensitivity = int.MinValue;
        private static float inverseGain;
        private static RenderPose render = new RenderPose();
        private static int enabledFrame = -1;
        private static Quaternion stockHead;
        private static Rig rig;

        [HarmonyPatch(typeof(VmmLipSyncContextBase), "ApplySensitivityToProcessBuffer")]
        internal static class Audio
        {
            [HarmonyPostfix]
            private static void Receive(VmmLipSyncContextBase __instance, float[] __0)
            {
                if (source != __instance)
                {
                    source = __instance;
                    mouth = source.GetComponent<AnimMorphEasedTarget>();
                    mix = null;
                }
                if (!mouth || !mouth.ShouldReceiveData) return;
                if (mix == null) mix = new SpeechIdle();
                lastAudio = Time.unscaledTime;
                if (sensitivity != source.Sensitivity)
                {
                    sensitivity = source.Sensitivity;
                    inverseGain = Mathf.Pow(10f, -.05f * sensitivity);
                }
                mix.Push(__0, source is NAudioLipSyncContext ? 2 : 1, inverseGain);
            }
        }

        // VMM calls this only when the voice motion option is on and face tracking is off.
        [HarmonyPatch(typeof(NonImageBasedMotion), "CalculateAngles")]
        internal static class VoiceGate
        {
            [HarmonyPostfix]
            private static void Mark(NonImageBasedMotion __instance)
            {
                enabledFrame = Time.frameCount;
                stockHead = __instance.HeadRotation;
            }
        }

        [HarmonyPatch(typeof(VRM10InstanceUpdater), "LateUpdate")]
        internal static class AfterSolve
        {
            [HarmonyPostfix]
            private static void Apply(Vrm10Instance ____instance)
            {
                if (!____instance || (rig != null && rig.Owner != ____instance)) rig = null;
                if (mix == null && !render.Moving) return;
                float elapsed = Time.unscaledTime - lastAudio;
                if (!source || !source.enabled || !mouth || !mouth.ShouldReceiveData || elapsed > .45f)
                    mix = null;
                if (mix != null) mix.Mouth(source.GetCurrentPhonemeFrame()?.Visemes);

                bool enabled = ____instance && enabledFrame == Time.frameCount;
                render.Step(enabled && elapsed < .14f ? mix : null, Time.unscaledDeltaTime);
                if (!enabled || !render.Moving) return;
                if (rig == null) rig = new Rig(____instance);
                if (rig.Ready) rig.Apply(render, stockHead);
            }
        }

        // Remove just our previous contribution before the next solve. Don't replace
        // a transform already written by animation, another plugin or a new model.
        internal static void Restore() => rig?.Restore();

        internal static void Clear()
        {
            Restore();
            rig = null;
            mix = null;
            render = new RenderPose();
            source = null;
            mouth = null;
            enabledFrame = -1;
        }

        private sealed class Rig
        {
            public readonly Vrm10Instance Owner;
            public readonly bool Ready;

            private readonly Transform[] bones = new Transform[5];
            private readonly Quaternion[] before = new Quaternion[5], after = new Quaternion[5];
            private bool applied;

            public Rig(Vrm10Instance owner)
            {
                Owner = owner;
                // Use the original VRM transforms, not the Animator's control proxy.
                var h = owner.GetComponent<UniHumanoid.Humanoid>();
                if (!h) return;
                bones[0] = h.GetBoneTransform(HumanBodyBones.Spine);
                bones[1] = h.GetBoneTransform(HumanBodyBones.LeftShoulder);
                bones[2] = h.GetBoneTransform(HumanBodyBones.RightShoulder);
                bones[3] = h.GetBoneTransform(HumanBodyBones.Neck);
                bones[4] = h.GetBoneTransform(HumanBodyBones.Head);
                Ready = bones[0] && bones[4];
            }

            private void Rotate(int i, Quaternion rotation)
            {
                var bone = bones[i];
                if (!bone) return;
                before[i] = bone.localRotation;
                bone.rotation = rotation * bone.rotation;
                after[i] = bone.localRotation;
            }

            public void Apply(RenderPose a, Quaternion original)
            {
                var p = a.Angles;
                Rotate(0, Quaternion.Euler(p[3], p[4], p[5]));
                Rotate(1, Quaternion.Euler(0, 0, -p[6]));
                Rotate(2, Quaternion.Euler(0, 0, p[7]));
                var q = Quaternion.Euler(p[0], p[1], p[2]) *
                    Quaternion.Slerp(Quaternion.identity, Quaternion.Inverse(original), a.Blend * .59f);
                if (bones[3])
                {
                    Rotate(3, Quaternion.Slerp(Quaternion.identity, q, .41f));
                    Rotate(4, Quaternion.Slerp(Quaternion.identity, q, .59f));
                }
                else Rotate(4, q);
                applied = true;
            }

            public void Restore()
            {
                if (!applied) return;
                for (int i = 0; i < bones.Length; i++)
                {
                    if (bones[i] && bones[i].localRotation.Equals(after[i]))
                        bones[i].localRotation = before[i];
                }
                applied = false;
            }
        }
    }
}
