using System.Collections;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;

namespace SilksongCoop.Patches;

/// <summary>H1, H2, H5: death becomes "down", nothing hurts the downed, Bind on a cocoon revives.</summary>
[HarmonyPatch(typeof(HeroController))]
internal static class HeroPatches
{
    private static bool IsDown => Coop.Current?.Downed.IsDown == true;

    [HarmonyPrefix]
    [HarmonyPatch(nameof(HeroController.Die))]
    private static bool Die(
        HeroController __instance,
        bool nonLethal,
        bool frostDeath,
        ref IEnumerator? __result
    )
    {
        Game.DownedState? downed = Coop.Current?.Downed;
        if (downed?.TryGoDown(__instance, nonLethal, frostDeath, out IEnumerator? routine) != true)
        {
            return true;
        }
        __result = routine!;
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(HeroController.CheckDeathCatch))]
    private static bool CheckDeathCatch() => !IsDown;

    [HarmonyPrefix]
    [HarmonyPatch(nameof(HeroController.AddHealth))]
    private static bool AddHealth(HeroController __instance, int amount) =>
        Coop.Current?.Downed.OnAddHealth(__instance, amount) ?? true;

    [HarmonyPostfix]
    [HarmonyPatch(nameof(HeroController.CocoonBroken), [typeof(bool), typeof(bool)])]
    private static void CocoonBroken() => Coop.Current?.Downed.OnCocoonBroken();

    [HarmonyPostfix]
    [HarmonyPatch(nameof(HeroController.SetHazardRespawn), [typeof(Vector3), typeof(bool)])]
    private static void HazardRespawnMoved(HeroController __instance, Vector3 position) =>
        Coop.Current?.Downed.OnHazardRespawnMoved(__instance, position);
}

/// <summary>Matches TakeDamage with or without the trailing playWoundAudio parameter.</summary>
[HarmonyPatch]
internal static class HeroTakeDamagePatch
{
    private static MethodBase? TargetMethod()
    {
        return AccessTools.Method(
            typeof(HeroController),
            nameof(HeroController.TakeDamage),
            [
                typeof(GameObject), typeof(CollisionSide), typeof(int),
                typeof(HazardType), typeof(DamagePropertyFlags), typeof(bool),
            ]
        )
        ?? AccessTools.Method(
            typeof(HeroController),
            nameof(HeroController.TakeDamage),
            [
                typeof(GameObject), typeof(CollisionSide), typeof(int),
                typeof(HazardType), typeof(DamagePropertyFlags),
            ]
        );
    }

    private static bool Prefix() => Coop.Current?.Downed.IsDown != true;
}
