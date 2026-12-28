using Baku.VMagicMirror;
using Baku.VMagicMirror.WordToMotion;
using BepInEx;
using HarmonyLib;
using R3;

namespace VMagicMirror.Keys
{
    [BepInPlugin(Id, "VMagicMirror motion keys", "1.0.0")]
    [BepInProcess("VMagicMirror.exe")]
    public sealed class MotionKeys : BaseUnityPlugin
    {
        private const string Id = "vmagicmirror.motion-keys";
        private Harmony _patch;

        private void Awake()
        {
            if (!MotionKeyBank.Enabled) return;
            if (typeof(SingleKeyInputRequestSource).Module.ModuleVersionId.ToString() !=
                "fe624d10-4f20-4741-a1ca-1f8e420e2f86") return;
            _patch = new Harmony(Id);
            _patch.PatchAll(typeof(KeysPatch));
            Logger.LogInfo("Shift + digit selects Word to Motion slots 10-19");
        }

        private void OnDestroy() => _patch?.UnpatchSelf();

        [HarmonyPatch(typeof(SingleKeyInputRequestSource), "Initialize")]
        private static class KeysPatch
        {
            private static readonly AccessTools.FieldRef<SingleKeyInputRequestSource, bool> Active =
                AccessTools.FieldRefAccess<SingleKeyInputRequestSource, bool>("_isActive");

            [HarmonyPrefix]
            private static bool Before(SingleKeyInputRequestSource __instance,
                IKeyMouseEventSource ____keyMouseEventSource, Subject<int> ____runMotionRequested)
            {
                MotionKeyBank.Attach(__instance, ____keyMouseEventSource,
                    () => Active(__instance), ____runMotionRequested.OnNext);
                return false;
            }
        }
    }
}
