using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Baku.VMagicMirror.Installer;
using Baku.VMagicMirror.InterProcess;
using Baku.VMagicMirror.WordToMotion;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using Zenject;

namespace Baku.VMagicMirror
{
    [BepInPlugin(Id, "VMagicMirror Avatar Agent (5.4.0)", "1.0.0")]
    [BepInProcess("VMagicMirror.exe")]
    public sealed class PlayerPlugin : BaseUnityPlugin
    {
        private const string Id = "org.vmagicmirror.fork.avataragent";
        private const string Module = "fe624d10-4f20-4741-a1ca-1f8e420e2f86";
        private Harmony _patches;

        private void Awake()
        {
            var args = Environment.GetCommandLineArgs();
            if (!args.Contains("--avatar-agent") && !args.Contains("--avatar-agent-inspect") &&
                !args.Contains("--avatar-agent-full")) return;
            if (typeof(HandIKIntegrator).Module.ModuleVersionId.ToString() != Module)
            {
                Logger.LogWarning("Avatar agent disabled: not the supported stock 5.4.0 managed build.");
                return;
            }
            _patches = new Harmony(Id);
            try
            {
                _patches.PatchAll(typeof(PlayerPlugin).Assembly);
                Logger.LogInfo("Opt-in agent installed for stock 5.4.0.");
            }
            catch
            {
                OnDestroy();
                throw;
            }
        }

        private void OnDestroy()
        {
            _patches?.UnpatchSelf();
            _patches = null;
            PlayerHooks.Reset();
        }
    }

    [HarmonyPatch]
    internal static class PlayerHooks
    {
        private static AgentGestures _gestures;
        private static MotionRequest _lastClip;
        private static float _expires;
        private static AgentRegistry _registry;
        private static IpcMessageDispatcher _dispatcher;

        internal static void Reset()
        {
            _registry = null;
            _dispatcher = null;
            _gestures = null;
            _lastClip = null;
        }

        internal static IpcMessageDispatcher LocalDispatcher(this MmfBasedMessageIo io)
            => Traverse.Create(io).Field("_dispatcher").GetValue<IpcMessageDispatcher>();

        internal static AgentRegistry AttachAgent(this IpcMessageDispatcher dispatcher, bool full,
            Func<string[]> embedded, Func<float?> fov)
        {
            var fields = Traverse.Create(dispatcher);
            var commands = fields.Field("_commandHandlers").GetValue<Dictionary<ushort, Action<ReceivedCommand>>>();
            var queries = fields.Field("_queryHandlers").GetValue<Dictionary<ushort, Action<ReceivedQuery>>>();
            if (commands == null || queries == null) throw new InvalidOperationException("No IPC handler tables.");
            _dispatcher = dispatcher;
            return _registry = new AgentRegistry(commands, queries, full, embedded, fov);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(IpcMessageDispatcher), "ProcessCommand")]
        private static void Observe(IpcMessageDispatcher __instance, ReceivedCommand command,
            Dictionary<ushort, Action<ReceivedCommand>> ____commandHandlers)
        {
            if (ReferenceEquals(_dispatcher, __instance) && ____commandHandlers.ContainsKey((ushort)command.Command))
                _registry?.Observe(command);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(InterProcessCommunicationInstaller), "Install")]
        private static void Install(DiContainer container)
        {
            // The stock installer does not have AvatarAgent.Install(). Use its
            // existing scene container, dependencies and lifecycle, not a second scene.
            _gestures = new AgentGestures();
            container.BindInstance(_gestures);
            container.BindInterfacesTo<AvatarAgent>().AsSingle();
        }

        [HarmonyPostfix, HarmonyPatch(typeof(HandIKIntegrator), "UpdateRightHand")]
        private static void Hands(Transform ____leftHandTarget, Transform ____rightHandTarget)
            => _gestures?.ApplyHands(____leftHandTarget, ____rightHandTarget);

        [HarmonyPostfix, HarmonyPatch(typeof(BodyMotionManager), "Update")]
        private static void Body(bool ____isVrmLoaded, bool ____isGameInputMode,
            Transform ____bodyIk, Transform ____vrmRoot)
        {
            if (____isVrmLoaded && !____isGameInputMode)
                _gestures?.ApplyBody(____bodyIk, ____vrmRoot);
        }

        [HarmonyPrefix, HarmonyPatch(typeof(FingerController), "LimitThumbBendAngle")]
        private static void Bend(ref float angle, int fingerNumber)
            => angle = _gestures?.Finger(fingerNumber) ?? angle;

        [HarmonyPrefix, HarmonyPatch(typeof(HeadIkIntegrator), "Update")]
        private static void RememberTarget(Transform ____lookAtTarget, out Vector3 __state)
            => __state = ____lookAtTarget ? ____lookAtTarget.localPosition : Vector3.zero;

        [HarmonyPostfix, HarmonyPatch(typeof(HeadIkIntegrator), "Update")]
        private static void Look(Vector3 __state, Transform ____lookAtTarget, Transform ____camera,
            bool ____hasModel, float ___lookAtSpeedFactor)
        {
            if (!____hasModel || !____lookAtTarget || !____camera || _gestures == null) return;
            var target = _gestures.LookAt(____camera, Vector3.positiveInfinity);
            if (!float.IsInfinity(target.x))
                ____lookAtTarget.localPosition = Vector3.Lerp(__state, target, ___lookAtSpeedFactor * Time.deltaTime);
        }

        [HarmonyPrefix, HarmonyPatch(typeof(WordToMotionRunner), "Run")]
        private static void BeforeRun(CancellationTokenSource ____motionResetCts,
            out CancellationTokenSource __state) => __state = ____motionResetCts;

        [HarmonyPostfix, HarmonyPatch(typeof(WordToMotionRunner), "Run")]
        private static void AfterRun(MotionRequest request, CancellationTokenSource ____motionResetCts,
            CancellationTokenSource __state)
        {
            // A rejected request keeps the previous reset timer.
            if (!ReferenceEquals(__state, ____motionResetCts)) _lastClip = request;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(WordToMotionRunner), "NotifyStarted")]
        private static void Started(MotionRequest request, float duration)
        {
            // Stock Stop also resets expressions and accessories. Never call it
            // after a newer request (even one with only an expression), or expiry.
            if (!ReferenceEquals(request, _lastClip)) _lastClip = null;
            _expires = duration < 0 ? float.PositiveInfinity : Time.time + duration;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(WordToMotionRunner), "CancelMotionReset")]
        private static void EndClip() => _lastClip = null;

        internal static void StopAgentMotion(this WordToMotionRunner runner, MotionRequest request)
        {
            if (!ReferenceEquals(_lastClip, request) || Time.time >= _expires) return;
            var fields = Traverse.Create(runner);
            if (fields.Field("_previewIsActive").GetValue<bool>()) return;
            fields.Method("Stop").GetValue();
        }
    }
}
