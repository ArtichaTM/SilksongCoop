using HarmonyLib;

namespace SilksongCoop.Patches;

/// <summary>A hit that pulled a lever (1.4); a lever already pulled takes hits without effect.</summary>
[HarmonyPatch(typeof(Lever_tk2d), nameof(Lever_tk2d.Hit))]
internal static class LeverPatches
{
    private static void Prefix(Lever_tk2d __instance, out bool __state) => __state = __instance.activated;

    private static void Postfix(Lever_tk2d __instance, bool __state)
    {
        if (!__state && __instance.activated && Coop.Current is { InCoop: true } coop)
        {
            coop.Levers.OnLocalPull(__instance);
        }
    }
}

/// <summary>Plain <c>Lever</c>, one-shot and reusable (doesNotActivate: trapdoors, trap bridges).</summary>
[HarmonyPatch(typeof(Lever), nameof(Lever.Hit))]
internal static class PlainLeverPatches
{
    private static void Postfix(Lever __instance, IHitResponder.HitResponse __result)
    {
        if (__result.response != IHitResponder.Response.None
            && !__instance.GetComponentInParent<DialDoorBridge>()
            && Coop.Current is { InCoop: true } coop)
        {
            coop.Levers.OnLocalPull(__instance);
        }
    }
}

/// <summary>Rotating dial bridges (Song_20b): sync the resulting orientation so hits never desync.</summary>
[HarmonyPatch(typeof(DialDoorBridge), "OnLeverHitDelayed")]
internal static class DialDoorBridgePatches
{
    private static void Prefix(DialDoorBridge __instance, out bool __state) =>
        __state = __instance.rotateRoutine == null;

    private static void Postfix(DialDoorBridge __instance, float rotateDirection, bool __state)
    {
        if (__state && __instance.rotateRoutine != null && Coop.Current is { InCoop: true } coop)
        {
            coop.Levers.OnLocalDialDoor(__instance, rotateDirection);
        }
    }
}

/// <summary>Inspectable key locks (Dock_12 diving bell door and 10 more): one unlock opens both.</summary>
[HarmonyPatch(typeof(ItemReceptacle), "AcceptedPrompt")]
internal static class ItemReceptaclePatches
{
    private static bool Prefix(ItemReceptacle __instance) => !__instance.isActivated;

    private static void Postfix(ItemReceptacle __instance)
    {
        if (Coop.Current is { InCoop: true } coop)
        {
            coop.Levers.OnLocalReceptacle(__instance);
        }
    }
}
