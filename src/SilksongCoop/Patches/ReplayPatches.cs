using HarmonyLib;

namespace SilksongCoop.Patches;

/// <summary>A cut platform's final cut (7.1): the partner's copy drops too.</summary>
[HarmonyPatch(typeof(SuspendedPlatformCut), nameof(SuspendedPlatformCut.Cut))]
internal static class ReplayPatches
{
    private static void Postfix(SuspendedPlatformCut __instance)
    {
        if (Coop.Current is { InCoop: true } coop)
        {
            coop.Replays.OnLocalCut(__instance);
        }
    }
}

/// <summary>A crank platform's climb completed or started returning for a hero below.</summary>
[HarmonyPatch(typeof(CrankPlat))]
internal static class CrankPatches
{
    [HarmonyPostfix]
    [HarmonyPatch(nameof(CrankPlat.SetComplete))]
    private static void Completed(CrankPlat __instance)
    {
        if (__instance.hitRoutine != null && Coop.Current is { InCoop: true } coop)
        {
            coop.Replays.OnLocalCrank(__instance, returning: false);
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch("SetCrankEnabled")]
    private static void Returned(CrankPlat __instance, bool value)
    {
        if (value && __instance.returnOnHeroBelow && Coop.Current is { InCoop: true } coop)
        {
            coop.Replays.OnLocalCrank(__instance, returning: true);
        }
    }
}

/// <summary>Root timed tickers (MetronomePlat, 13.37): owner drives ticks in phase.</summary>
[HarmonyPatch(typeof(TimedTicker))]
internal static class TimedTickerPatches
{
    [HarmonyPrefix]
    [HarmonyPatch("UpdateTickTimed")]
    private static bool UpdatePrefix(TimedTicker __instance) =>
        Coop.Current is not { InCoop: true } coop || !coop.Replays.BlocksLocalTicker(__instance);

    [HarmonyPostfix]
    [HarmonyPatch("Tick")]
    private static void TickPostfix(TimedTicker __instance)
    {
        if (Coop.Current is { InCoop: true } coop)
        {
            coop.Replays.OnOwnerTicker(__instance);
        }
    }
}

/// <summary>HitSequence completion (Target Sequence, 7.086): both players see the reward NPC.</summary>
[HarmonyPatch(typeof(HitSequence), "CompleteDelayed")]
internal static class HitSequencePatches
{
    private static void Prefix(HitSequence __instance)
    {
        if (Coop.Current is { InCoop: true } coop)
        {
            coop.Replays.OnLocalSequenceComplete(__instance);
        }
    }
}

/// <summary>MemoryOrb trail (6.43, 8.40): either player collecting an orb advances the trail.</summary>
[HarmonyPatch(typeof(MemoryOrb), "Collect")]
internal static class MemoryOrbPatches
{
    private static void Prefix(MemoryOrb __instance, out bool __state) => __state = __instance.collected;

    private static void Postfix(MemoryOrb __instance, bool __state)
    {
        if (!__state && __instance.collected && Coop.Current is { InCoop: true } coop)
        {
            coop.Replays.OnLocalMemoryOrb(__instance);
        }
    }
}

/// <summary>Silk ration machine (13.52): sync stock and jam live, drop ration for payer only.</summary>
[HarmonyPatch(typeof(SilkRationMachine), nameof(SilkRationMachine.TryDropRation))]
internal static class SilkRationPatches
{
    private static void Postfix(SilkRationMachine __instance)
    {
        if (Coop.Current is { InCoop: true } coop)
        {
            coop.Replays.OnLocalSilkRation(__instance);
        }
    }
}
