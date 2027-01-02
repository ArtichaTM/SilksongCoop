using HarmonyLib;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SilksongCoop.Game;
using UnityEngine;
using AffectedState = HeroPerformanceRegion.AffectedState;

namespace SilksongCoop.Patches;

/// <summary>
/// Camera-bounds and Needolin checks only look at the local camera and local hero. When the partner plays or
/// fights off-screen in the same room, extend these checks to a virtual viewport and performance region
/// centered on the partner so owner-run enemies, walkers, traps and Needolin listeners still react.
/// </summary>
[HarmonyPatch]
internal static class SightPatches
{
    private const float GameHalfWidth = 15f;
    private const float GameHalfHeight = 9f;
    private const float WalkerCameraSqrRange = 3600f;
    private const float NoiseBuffer = 6f;

    private static Transform? ActivePartner
    {
        get
        {
            if (Coop.Current is not { InCoop: true } coop || !coop.Rooms.PartnerHere)
            {
                return null;
            }
            return coop.Partner.Downed ? null : coop.Heroes.PartnerTransform;
        }
    }

    private static Transform? PerformingPartner
    {
        get
        {
            if (Coop.Current is not { InCoop: true } coop || !coop.Rooms.PartnerHere)
            {
                return null;
            }
            Partner partner = coop.Partner;
            return !partner.Downed && partner.PerformingNeedolin ? coop.Heroes.PartnerTransform : null;
        }
    }

    private static bool NearPartner(Vector2 at, float halfX, float halfY, float marginX, float marginY)
    {
        if (ActivePartner is not { } partner)
        {
            return false;
        }
        Vector2 delta = at - (Vector2)partner.position;
        return Mathf.Abs(delta.x) <= halfX + marginX && Mathf.Abs(delta.y) <= halfY + marginY;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CheckOutOfCamera), "DoCheck")]
    private static bool CheckOutOfCameraDoCheck(CheckOutOfCamera __instance)
    {
        if (!__instance.targetTransform || !__instance.camTransform || ActivePartner is null)
        {
            return true;
        }
        GameObject owner = __instance.Fsm.GameObject;
        if (owner && owner.GetComponentInParent<HeroController>(true))
        {
            return true;
        }
        Vector2 at = __instance.targetTransform.position;
        Vector2 cam = __instance.camTransform.position;
        float margin = __instance.margin.Value;
        bool inLocal = Mathf.Abs(at.x - cam.x) <= GameHalfWidth + margin
            && Mathf.Abs(at.y - cam.y) <= GameHalfHeight + margin;
        if (inLocal || !NearPartner(at, GameHalfWidth, GameHalfHeight, margin, margin))
        {
            return true;
        }
        if (__instance.insideEvent is not null)
        {
            __instance.Fsm.Event(__instance.insideEvent);
        }
        __instance.outsideBool.Value = false;
        __instance.insideBool.Value = true;
        return false;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(Extensions), nameof(Extensions.IsWithinGameCameraBoundsDistance))]
    private static void WithinCameraBounds(Transform transform, Vector2 margins, ref bool __result)
    {
        if (!__result && transform)
        {
            __result = NearPartner(transform.position, GameHalfWidth, GameHalfHeight, margins.x, margins.y);
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(CameraInfoCache), nameof(CameraInfoCache.IsWithinBounds))]
    private static void CacheWithinBounds(Vector2 position, Vector2 buffer, ref bool __result)
    {
        if (!__result)
        {
            float halfW = CameraInfoCache.HalfWidth > 0f ? CameraInfoCache.HalfWidth : GameHalfWidth;
            float halfH = CameraInfoCache.HalfHeight > 0f ? CameraInfoCache.HalfHeight : GameHalfHeight;
            __result = NearPartner(position, halfW, halfH, buffer.x, buffer.y);
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(
        typeof(ActionHelpers),
        nameof(ActionHelpers.IsVisible),
        [typeof(GameObject), typeof(Camera), typeof(bool)])]
    private static void ActionIsVisible(GameObject go, Camera camera, ref bool __result)
    {
        if (__result || !go || GameCameras.SilentInstance is not { } gc || camera != gc.mainCamera)
        {
            return;
        }
        if (go.GetComponent<Renderer>())
        {
            float halfW = CameraInfoCache.HalfWidth > 0f ? CameraInfoCache.HalfWidth : GameHalfWidth;
            float halfH = CameraInfoCache.HalfHeight > 0f ? CameraInfoCache.HalfHeight : GameHalfHeight;
            __result = NearPartner(go.transform.position, halfW, halfH, 0f, 0f);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(Walker), "UpdateWaitingForConditions")]
    private static void WalkerWaiting(Walker __instance)
    {
        if (ActivePartner is not { } partner)
        {
            return;
        }
        Vector2 partnerPos = partner.position;
        if (!__instance.didFulfilCameraDistanceCondition)
        {
            Vector2 delta = (Vector2)__instance.transform.position - partnerPos;
            if (delta.sqrMagnitude < WalkerCameraSqrRange)
            {
                __instance.didFulfilCameraDistanceCondition = true;
            }
        }
        if (__instance.didFulfilCameraDistanceCondition
            && !__instance.didFulfilHeroXCondition
            && Mathf.Abs(partnerPos.x - __instance.waitHeroX) < 1f)
        {
            __instance.didFulfilHeroXCondition = true;
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(ToolBreakRangeHandler), "Update")]
    private static bool ToolBreakRange(ToolBreakRangeHandler __instance)
    {
        if (__instance.graceTimeLeft > 0f || ActivePartner is not { } partner)
        {
            return true;
        }
        if (Vector2.Distance(partner.position, __instance.transform.position) >= __instance.maxRange)
        {
            return true;
        }
        if (__instance.wasOutsideRange)
        {
            __instance.OnEnterRange.Invoke();
        }
        __instance.OnInsideRange.Invoke();
        __instance.wasOutsideRange = false;
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CheckHeroPerformanceRegionBase), "OnNoiseCreated")]
    private static void NoiseOffscreen(CheckHeroPerformanceRegionBase __instance, ref bool allowOffscreen)
    {
        if (allowOffscreen || __instance.Fsm?.GameObject is not { } go || !go)
        {
            return;
        }
        float halfW = CameraInfoCache.HalfWidth > 0f ? CameraInfoCache.HalfWidth : GameHalfWidth;
        float halfH = CameraInfoCache.HalfHeight > 0f ? CameraInfoCache.HalfHeight : GameHalfHeight;
        if (NearPartner(go.transform.position, halfW, halfH, NoiseBuffer, NoiseBuffer))
        {
            allowOffscreen = true;
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(
        typeof(HeroPerformanceRegion),
        nameof(HeroPerformanceRegion.IsPerforming),
        MethodType.Getter)]
    private static void NeedolinPerforming(ref bool __result)
    {
        if (!__result && PerformingPartner is not null)
        {
            __result = true;
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(HeroPerformanceRegion), nameof(HeroPerformanceRegion.GetAffectedState))]
    private static bool NeedolinAffected(Transform transform, bool ignoreRange, ref AffectedState __result)
    {
        HeroPerformanceRegion? r = HeroPerformanceRegion._instance;
        if (!transform || PerformingPartner is not { } partner || !r)
        {
            return true;
        }
        AffectedState local = r!.isPerforming
            ? r.InternalGetAffectedRange(transform, ignoreRange)
            : AffectedState.None;
        AffectedState fromPartner = PartnerAffected(r, partner.position, transform.position, ignoreRange);
        __result = Stronger(local, fromPartner);
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(HeroPerformanceRegion), nameof(HeroPerformanceRegion.GetAffectedStateWithRadius))]
    private static bool NeedolinAffectedRadius(Transform transform, float radius, ref AffectedState __result)
    {
        HeroPerformanceRegion? r = HeroPerformanceRegion._instance;
        if (!transform || PerformingPartner is not { } partner || !r)
        {
            return true;
        }
        AffectedState local = r!.isPerforming
            ? r.InternalGetAffectedRangeWithRadius(transform, radius)
            : AffectedState.None;
        Vector2 centre = (Vector2)partner.position + r.centreOffset;
        Vector2 pos = HeroPerformanceRegion.GetPosInRadius(centre, transform.position, radius);
        AffectedState fromPartner = AffectedAt(r, centre, pos);
        __result = Stronger(local, fromPartner);
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(HeroPerformanceRegion), nameof(HeroPerformanceRegion.IsPlayingInRange))]
    private static bool NeedolinInRange(Vector2 position, float radius, ref bool __result)
    {
        if (PerformingPartner is not { } partner || HeroPerformanceRegion._instance is not { } r)
        {
            return true;
        }
        bool local = r.isPerforming && r.InternalIsInRange(position, radius);
        Vector2 centre = (Vector2)partner.position + r.centreOffset;
        __result = local || Vector2.Distance(centre, position) <= radius;
        return false;
    }

    private static AffectedState PartnerAffected(
        HeroPerformanceRegion region,
        Vector2 partnerPos,
        Vector2 targetPos,
        bool ignoreRange)
    {
        if (ignoreRange)
        {
            return AffectedState.ActiveInner;
        }
        Vector2 centre = partnerPos + region.centreOffset;
        return AffectedAt(region, centre, targetPos);
    }

    private static AffectedState AffectedAt(HeroPerformanceRegion region, Vector2 centre, Vector2 targetPos)
    {
        if (HeroPerformanceRegion.IsInRange(targetPos, centre, region.innerSize))
        {
            return AffectedState.ActiveInner;
        }
        return HeroPerformanceRegion.IsInRange(targetPos, centre, region.outerSize)
            ? AffectedState.ActiveOuter
            : AffectedState.None;
    }

    private static AffectedState Stronger(AffectedState a, AffectedState b)
    {
        if (a == AffectedState.ActiveInner || b == AffectedState.ActiveInner)
        {
            return AffectedState.ActiveInner;
        }
        return a == AffectedState.ActiveOuter || b == AffectedState.ActiveOuter
            ? AffectedState.ActiveOuter
            : AffectedState.None;
    }
}
