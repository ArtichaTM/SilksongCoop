using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SilksongCoop.Game;
using UnityEngine;

namespace SilksongCoop.Patches;

/// <summary>Hits on room objects (1.3 a): a hit the game took stamps its time, a filtered one not.</summary>
[HarmonyPatch(typeof(HitResponse), nameof(HitResponse.Hit))]
internal static class HitResponsePatches
{
    private static void Prefix(HitResponse __instance, out double __state) =>
        __state = __instance.lastHitTime;

    private static void Postfix(HitResponse __instance, HitInstance damageInstance, double __state)
    {
        if (__instance.lastHitTime != __state && Coop.Current is { InCoop: true } coop)
        {
            coop.HitResponses.OnLocalHit(__instance, damageInstance);
        }
    }
}

/// <summary>Caches, cocoons, spinners, swinging bodies, plants, holders: hits go to the partner.</summary>
[HarmonyPatch]
internal static class ResponderHitPatches
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(RosaryCache), nameof(RosaryCache.Hit));
        yield return AccessTools.Method(typeof(HealthCocoon), nameof(HealthCocoon.Hit));
        yield return AccessTools.Method(typeof(ThreadSpinner), nameof(ThreadSpinner.Hit));
        yield return AccessTools.Method(typeof(HitRigidbody2D), nameof(HitRigidbody2D.Hit));
        yield return AccessTools.Method(typeof(SilkcatcherPlant), nameof(SilkcatcherPlant.Hit));
        yield return AccessTools.Method(typeof(BreakableHolder), nameof(BreakableHolder.Hit));
    }

    private static void Postfix(
        MonoBehaviour __instance,
        HitInstance damageInstance,
        IHitResponder.HitResponse __result)
    {
        if (__result.response != IHitResponder.Response.None && Coop.Current is { InCoop: true } coop)
        {
            coop.HitResponses.OnLocalHit(__instance, damageInstance);
        }
    }
}

/// <summary>An extracted pustule (5.32) withers the partner's vines too.</summary>
[HarmonyPatch(typeof(LifebloodPustule), nameof(LifebloodPustule.Break))]
internal static class PustuleBreakPatches
{
    private static void Postfix(LifebloodPustule __instance, bool isExtracted)
    {
        if (isExtracted && Coop.Current is { InCoop: true } coop)
        {
            coop.HitResponses.OnLocalExtract(__instance);
        }
    }
}

/// <summary>A pogo off a bounce pod: the partner's pod plays it too.</summary>
[HarmonyPatch(typeof(BouncePod), nameof(BouncePod.DoBounce))]
internal static class PodBouncePatches
{
    private static void Postfix(BouncePod __instance)
    {
        if (Coop.Current is { InCoop: true } coop && GameRefs.Hero is { } hero)
        {
            coop.HitResponses.OnLocalPodHit(__instance, true, hero.cState.facingRight ? -1f : 1f);
        }
    }
}

/// <summary>A side hit on a bounce pod: the partner's pod plays it too.</summary>
[HarmonyPatch(typeof(BouncePod), nameof(BouncePod.SendInertHit))]
internal static class PodInertHitPatches
{
    private static void Postfix(BouncePod __instance, float hitSign)
    {
        if (Coop.Current is { InCoop: true } coop)
        {
            coop.HitResponses.OnLocalPodHit(__instance, false, hitSign);
        }
    }
}

/// <summary>A replayed spinner hit gives no silk: one shared spool, silk to the hitter (4.23 a).</summary>
[HarmonyPatch(typeof(ThreadSpinner), nameof(ThreadSpinner.AddSilkDelayed))]
internal static class SpinnerSilkPatches
{
    private static bool Prefix(ref IEnumerator __result)
    {
        if (!HitResponseSync.Applying)
        {
            return true;
        }
        __result = Enumerable.Empty<object>().GetEnumerator();
        return false;
    }
}

/// <summary>A replayed plant hit gives no silk or shake, yet marks it destroyed (7.025).</summary>
[HarmonyPatch(typeof(SilkcatcherPlant), "Destroy")]
internal static class PlantSilkPatches
{
    private static void Prefix(ref bool giveSilk, out bool __state)
    {
        __state = giveSilk;
        if (HitResponseSync.Applying)
        {
            giveSilk = false;
        }
    }

    private static void Postfix(SilkcatcherPlant __instance, bool __state)
    {
        if (HitResponseSync.Applying && __state)
        {
            __instance.destroyed = true;
        }
    }
}

/// <summary>A replayed hit (silk grub cocoon) gives silk only to the hitter.</summary>
[HarmonyPatch(typeof(HeroController), nameof(HeroController.SilkGain), [])]
internal static class ReplaySilkGainPatches
{
    private static bool Prefix() => !HitResponseSync.Applying;
}

/// <summary>A broken silk grub cocoon breaks the partner's copy even after earlier hits.</summary>
[HarmonyPatch(typeof(SilkGrubCocoon), nameof(SilkGrubCocoon.WasHit))]
internal static class SilkCocoonPatches
{
    private static void Prefix(SilkGrubCocoon __instance, out bool __state) => __state = __instance.isBroken;

    private static void Postfix(SilkGrubCocoon __instance, bool __state)
    {
        bool broke = !__state && __instance.isBroken && !HitResponseSync.Applying;
        if (broke && Coop.Current is { InCoop: true } coop)
        {
            coop.HitResponses.OnLocalCocoonBreak(__instance);
        }
    }
}

/// <summary>A replayed hit (bouncy object, lever) must not knock the local hero back.</summary>
[HarmonyPatch]
internal static class ReplayRecoilPatches
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(HeroController), nameof(HeroController.RecoilLeft));
        yield return AccessTools.Method(typeof(HeroController), nameof(HeroController.RecoilRight));
        yield return AccessTools.Method(typeof(HeroController), nameof(HeroController.RecoilDown));
    }

    private static bool Prefix() => !HitResponseSync.Applying && !LeverSync.Applying;
}
