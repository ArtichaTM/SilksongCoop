using System.Collections;
using HarmonyLib;
using SilksongCoop.Game;

namespace SilksongCoop.Patches;

/// <summary>A pressure plate that just activated (1.5 a); each kind keeps its own flag.</summary>
[HarmonyPatch]
internal static class PlatePatches
{
    [HarmonyPrefix]
    [HarmonyPatch(typeof(TempPressurePlate), "Activate")]
    private static void TempBefore(TempPressurePlate __instance, out bool __state) =>
        __state = __instance.isActivated;

    [HarmonyPostfix]
    [HarmonyPatch(typeof(TempPressurePlate), "Activate")]
    private static void TempAfter(TempPressurePlate __instance, bool __state)
    {
        if (!__state && __instance.isActivated)
        {
            Coop.Current?.Plates.OnLocalPress(__instance);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(PersistentPressurePlate), "Activate")]
    private static void PersistentBefore(PersistentPressurePlate __instance, out bool __state) =>
        __state = __instance.activated;

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PersistentPressurePlate), "Activate")]
    private static void PersistentAfter(PersistentPressurePlate __instance, bool __state)
    {
        if (!__state)
        {
            Coop.Current?.Plates.OnLocalPress(__instance);
        }
    }

    /// <summary>Hooks call plates before LiftControl.Awake to capture Y before CallTeleportPoint.</summary>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(LiftControl), "Awake")]
    private static void LiftAwake(LiftControl __instance)
    {
        __instance.OnValidate();
        if (__instance.stops is null)
        {
            return;
        }
        foreach (LiftControl.LiftStop stop in __instance.stops)
        {
            if (stop.CallPlates is null)
            {
                continue;
            }
            foreach (TempPressurePlate plate in stop.CallPlates)
            {
                if (plate)
                {
                    plate.Activated += () => PlateSync.RecordLiftOrigin(__instance);
                }
            }
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(LiftControl), "MoveRoutine")]
    private static void LiftMoveRoutine(LiftControl __instance, ref IEnumerator __result)
    {
        if (Coop.Current is { InCoop: true, Rooms.PartnerHere: true })
        {
            __result = PlateSync.SmoothCallGlide(__instance, __result);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(LiftControl), nameof(LiftControl.MoveToStop))]
    private static void LiftMoveBefore(LiftControl __instance, out (int Stop, bool Moving) __state) =>
        __state = (__instance.currentStop, __instance.moveRoutine != null);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(LiftControl), nameof(LiftControl.MoveToStop))]
    private static void LiftMoveAfter(
        LiftControl __instance,
        int stopIndex,
        bool isControllingCamera,
        (int Stop, bool Moving) __state)
    {
        bool moved = __instance.currentStop != __state.Stop
            || (!__state.Moving && __instance.moveRoutine != null);
        if (moved)
        {
            Coop.Current?.Plates.OnLocalLiftMove(__instance, stopIndex, !isControllingCamera);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(LiftControl), nameof(LiftControl.Unlock))]
    private static void LiftUnlockBefore(LiftControl __instance, out bool __state) =>
        __state = __instance.isUnlocked;

    [HarmonyPostfix]
    [HarmonyPatch(typeof(LiftControl), nameof(LiftControl.Unlock))]
    private static void LiftUnlockAfter(LiftControl __instance, bool __state)
    {
        if (!__state && __instance.isUnlocked)
        {
            Coop.Current?.Plates.OnLocalLiftUnlock(__instance);
        }
    }
}
