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
    private static int _localDepth;

    /// <summary>Inside a locally synced HitResponse.Hit, so nested TimedActivator calls skip echo.</summary>
    public static bool InLocalHit => _localDepth > 0;

    private static void Prefix(HitResponse __instance, out (double Time, bool Tracked) __state)
    {
        bool tracked = !HitResponseSync.Applying
            && Coop.Current is { InCoop: true } coop
            && coop.HitResponses.IsSyncedHitResponse(__instance);
        if (tracked)
        {
            _localDepth++;
        }
        __state = (__instance.lastHitTime, tracked);
    }

    private static void Postfix(
        HitResponse __instance,
        HitInstance damageInstance,
        (double Time, bool Tracked) __state)
    {
        if (__instance.lastHitTime != __state.Time && Coop.Current is { InCoop: true } coop)
        {
            coop.HitResponses.OnLocalHit(__instance, damageInstance);
        }
    }

    private static void Finalizer((double Time, bool Tracked) __state)
    {
        if (__state.Tracked)
        {
            _localDepth--;
        }
    }
}

/// <summary>Caches, cocoons, spinners, swinging bodies, plants, holders, tree plats: sync hits.</summary>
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
        yield return AccessTools.Method(typeof(ActivatorPlatform), nameof(ActivatorPlatform.Hit));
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

/// <summary>Timed activators triggered outside a synced HitResponse (harpoon hooks, bounce pods).</summary>
[HarmonyPatch(typeof(TimedActivator), nameof(TimedActivator.StartActiveTimer))]
internal static class TimedActivatorPatches
{
    private static void Postfix(TimedActivator __instance)
    {
        if (!HitResponseSync.Applying
            && !HitResponsePatches.InLocalHit
            && Coop.Current is { InCoop: true } coop)
        {
            coop.HitResponses.OnLocalTimedActivator(__instance);
        }
    }
}

/// <summary>Bell-puzzle pod sequences (Song_26, Library_16, Arborium_10): sync hit progress.</summary>
[HarmonyPatch(typeof(BouncePodSequence), "PodHitSuccess")]
internal static class PodSequenceSuccessPatches
{
    private static void Prefix(BouncePodSequence __instance, out (int Seq, int Pod) __state) =>
        __state = (__instance.currentSequenceIndex, __instance.targetPodIndex);

    private static void Postfix(BouncePodSequence __instance, (int Seq, int Pod) __state)
    {
        if (!HitResponseSync.Applying && Coop.Current is { InCoop: true } coop)
        {
            coop.HitResponses.OnLocalPodSequenceStep(__instance, true, __state.Seq, __state.Pod);
        }
    }
}

/// <summary>Wrong-pod resets on a bounce-pod sequence fail in both games together.</summary>
[HarmonyPatch(typeof(BouncePodSequence), "ResetSequence")]
internal static class PodSequenceResetPatches
{
    private static void Postfix(BouncePodSequence __instance, bool isInstant, bool autoStartNextSequence)
    {
        if (!HitResponseSync.Applying
            && !isInstant
            && !autoStartNextSequence
            && Coop.Current is { InCoop: true } coop)
        {
            coop.HitResponses.OnLocalPodSequenceStep(__instance, false, __instance.currentSequenceIndex, -1);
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
