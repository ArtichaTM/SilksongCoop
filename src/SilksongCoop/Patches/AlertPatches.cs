using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using SilksongCoop.Game;
using UnityEngine;

namespace SilksongCoop.Patches;

/// <summary>
/// H14 for senses: an enemy's alert range and line of sight only track the local hero. In both games they
/// also notice the partner, so enemies wake for and react to either player. The mirror senses both too:
/// sensing only its own player, it relayed "out of range" while the owner's player stood in range, and the
/// enemy flipped between two states every frame (Skarr hunters, Bone Circler).
/// </summary>
[HarmonyPatch]
internal static class AlertPatches
{
    private const int Terrain = 256;
    private const float BodyRadius = 0.7f;

    private const float TrustFor = 1f;
    private const float RangeScanCooldown = 1f;

    private static readonly Dictionary<int, bool> EnemyRanges = [];
    private static readonly Dictionary<int, bool> HoldOpenTriggers = [];
    private static readonly Dictionary<int, float> Trusted = [];
    private static readonly Dictionary<ActivationRange, RangeState> ActivationStates = [];
    private static float _lastRangeScan = -RangeScanCooldown;

    /// <summary>The partner's Hornet when it shares the room and enemies may notice it.</summary>
    private static Transform? Partner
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

    [HarmonyPostfix]
    [HarmonyPatch(typeof(AlertRange), nameof(AlertRange.IsHeroInRange))]
    private static void InRange(AlertRange __instance, ref bool __result)
    {
        if (!__result && Partner is { } partner && IsEnemys(__instance))
        {
            __result = Senses(__instance, partner.position) || IsTrusted(__instance);
        }
    }

    /// <summary>
    /// The partner's game just saw its hero in this enemy's range (a relayed event). The partner's drawn
    /// position here lags by the ping, so the enemy's next range check believes it for a moment instead of
    /// dropping the chase it just started (10.05: the Bone Hunter Tiny never kept chasing the partner).
    /// </summary>
    public static void TrustPartner(GameObject enemy)
    {
        float until = Time.time + TrustFor;
        foreach (AlertRange range in enemy.GetComponentsInChildren<AlertRange>(true))
        {
            Trusted[range.GetInstanceID()] = until;
        }
    }

    private static bool IsTrusted(AlertRange range) =>
        Trusted.TryGetValue(range.GetInstanceID(), out float until) && Time.time < until;

    [HarmonyPostfix]
    [HarmonyPatch(typeof(LineOfSightDetector), "Update")]
    private static void Sight(LineOfSightDetector __instance)
    {
        if (__instance.canSeeHero || Partner is not { } partner)
        {
            return;
        }
        Vector2 from = __instance.transform.position;
        Vector2 to = partner.position;
        bool sensed = __instance.alertRanges.Length == 0;
        foreach (AlertRange range in __instance.alertRanges)
        {
            sensed |= range && Senses(range, to);
        }
        __instance.canSeeHero = sensed && !Helper.LineCast2DHit(from, to, Terrain, out _);
    }

    /// <summary>
    /// Inside one of the range's triggers, and seen from where the range looks. The partner's game senses
    /// its whole body, not a point: judged by the point alone, an edge the mirror relays as "in range" reads
    /// "out" here, and the enemy flips between chase and walk every frame (marks 11-12).
    /// </summary>
    private static bool Senses(AlertRange range, Vector2 at)
    {
        bool inside = false;
        foreach (Collider2D trigger in range.GetComponents<Collider2D>())
        {
            if (trigger && trigger.enabled)
            {
                inside |= Vector2.Distance(trigger.ClosestPoint(at), at) <= BodyRadius;
            }
        }
        if (!inside || !range.ChecksLineOfSight)
        {
            return inside;
        }
        Transform eye = range.lineOfSight == AlertRange.LineOfSightChecks.Self
            ? range.transform
            : range.transform.parent ? range.transform.parent : range.initialParent;
        return eye && !Helper.LineCast2DHit(eye.position, at, Terrain, out _);
    }

    /// <summary>
    /// Alert ranges also drive the hero's own things (the magnet tool pulling rosaries to it); only enemies
    /// and synced room objects (a flea barrel's rescue range, 3.3) sense the partner. An enemy may detach its
    /// range on start (Bone Hunter's unalert range), so the range's first parent decides.
    /// </summary>
    private static bool IsEnemys(AlertRange range)
    {
        int key = range.GetInstanceID();
        if (!EnemyRanges.TryGetValue(key, out bool enemy))
        {
            Transform owner = range.initialParent ? range.initialParent : range.transform;
            enemy = owner.GetComponentInParent<HealthManager>(true) || IsSyncedObject(owner);
            EnemyRanges[key] = enemy;
        }
        return enemy;
    }

    private static bool IsSyncedObject(Transform owner)
    {
        PlayMakerFSM[] fsms = owner.GetComponentsInParent<PlayMakerFSM>(true);
        return Coop.Current is { } coop && fsms.Any(fsm => coop.Enemies.ModeOf(fsm.Fsm) != FsmMode.None);
    }

    /// <summary>Resets tracked gameplay <c>ActivationRange</c> volumes on room change.</summary>
    public static void ClearActivationRanges()
    {
        ActivationStates.Clear();
        HoldOpenTriggers.Clear();
        _lastRangeScan = -RangeScanCooldown;
    }

    /// <summary>
    /// Hold-open triggers on trap bridges, trapdoors and temp gates (6.10, 6.22, 6.30, 13.22) also sense
    /// the remote partner so bridges and doors stay open while the partner crosses.
    /// </summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(TrackTriggerObjects), nameof(TrackTriggerObjects.IsInside), MethodType.Getter)]
    private static void HoldOpenInside(TrackTriggerObjects __instance, ref bool __result)
    {
        if (!__result && Partner is { } partner && IsHoldOpenTrigger(__instance))
        {
            __result = Overlaps(__instance, partner.position);
        }
    }

    private static bool IsHoldOpenTrigger(TrackTriggerObjects trigger)
    {
        int id = trigger.GetInstanceID();
        if (!HoldOpenTriggers.TryGetValue(id, out bool holdOpen))
        {
            holdOpen = (trigger.GetComponentInParent<TrapBridge>(true) is { } bridge
                    && bridge.insideTracker == trigger)
                || (trigger.GetComponentInParent<Trapdoor>(true) is { } door
                    && door.cannotCloseTrigger == trigger)
                || (trigger.GetComponentInParent<TempGate>(true) is { } gate
                    && gate.keepOpenRange == trigger);
            HoldOpenTriggers[id] = holdOpen;
        }
        return holdOpen;
    }

    /// <summary>
    /// Enemy/gameplay <c>ActivationRange</c> volumes (Dock_02b Enemy Bool Setter Control, Coral Tower) stay
    /// active while either player is inside, while audio-only ranges remain local.
    /// </summary>
    public static void TickActivationRanges(Coop coop)
    {
        if (Time.unscaledTime - _lastRangeScan >= RangeScanCooldown)
        {
            _lastRangeScan = Time.unscaledTime;
            ScanActivationRanges(coop);
        }
        Transform? partner = Partner;
        foreach (KeyValuePair<ActivationRange, RangeState> entry in ActivationStates)
        {
            ActivationRange range = entry.Key;
            RangeState state = entry.Value;
            if (!range || !range.isActiveAndEnabled)
            {
                continue;
            }
            bool partnerIn = partner && Overlaps(range, partner!.position);
            if (partnerIn == state.PartnerInside)
            {
                continue;
            }
            bool wasAny = state.LocalCount > 0 || state.PartnerInside;
            state.PartnerInside = partnerIn;
            bool nowAny = state.LocalCount > 0 || state.PartnerInside;
            if (wasAny == nowAny)
            {
                continue;
            }
            bool activate = nowAny ^ range.reverseActivation;
            if (activate)
            {
                range.ActivateChildren();
            }
            else
            {
                range.DeactivateChildren();
            }
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(ActivationRange), "OnTriggerEnter2D")]
    private static void ActivationEntered(ActivationRange __instance)
    {
        if (EnsureActivationRange(__instance) is { } state)
        {
            state.LocalCount++;
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(ActivationRange), "OnTriggerExit2D")]
    private static bool ActivationExited(ActivationRange __instance)
    {
        if (!ActivationStates.TryGetValue(__instance, out RangeState? state))
        {
            return true;
        }
        if (state.LocalCount > 0)
        {
            state.LocalCount--;
        }
        return !state.PartnerInside;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(ActivationRange), "OnDestroy")]
    private static void ActivationDestroyed(ActivationRange __instance) =>
        ActivationStates.Remove(__instance);

    private static RangeState? EnsureActivationRange(ActivationRange range)
    {
        if (ActivationStates.TryGetValue(range, out RangeState? state))
        {
            return state;
        }
        bool tracked = Coop.Current is { Rooms.Current: not null } coop
            && coop.Rooms.Holds(range.gameObject.scene)
            && IsGameplayActivationRange(range);
        if (!tracked)
        {
            return null;
        }
        state = new RangeState();
        ActivationStates[range] = state;
        return state;
    }

    private static void ScanActivationRanges(Coop coop)
    {
        ActivationRange[] ranges =
            UnityEngine.Object.FindObjectsByType<ActivationRange>(FindObjectsSortMode.None);
        foreach (ActivationRange range in ranges)
        {
            if (coop.Rooms.Holds(range.gameObject.scene)
                && !ActivationStates.ContainsKey(range)
                && IsGameplayActivationRange(range))
            {
                ActivationStates[range] = new RangeState();
            }
        }
    }

    private static bool IsGameplayActivationRange(ActivationRange range)
    {
        if (range.transform.childCount == 0)
        {
            return false;
        }
        if (range.GetComponentInChildren<HealthManager>(true)
            || range.GetComponentInChildren<SendEnemyMessageTrigger>(true))
        {
            return true;
        }
        return range.GetComponentInChildren<PlayMakerFSM>(true)
            && !range.GetComponentInChildren<AudioSource>(true);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(CheckTrackTriggerCount), nameof(CheckTrackTriggerCount.CheckCount))]
    private static void TrackTriggerCount(CheckTrackTriggerCount __instance, ref bool __result)
    {
        if (__instance.track is not { } track)
        {
            return;
        }
        var test = (global::Extensions.IntTest)(object)__instance.test.Value;
        ApplyTrackTriggerCount(__instance.Fsm, track, test, __instance.count.Value, ref __result);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(CheckTrackTriggerCountV2), nameof(CheckTrackTriggerCountV2.CheckCount))]
    private static void TrackTriggerCountV2(CheckTrackTriggerCountV2 __instance, ref bool __result)
    {
        if (__instance.track is not { } track)
        {
            return;
        }
        var test = (global::Extensions.IntTest)(object)__instance.Test.Value;
        ApplyTrackTriggerCount(__instance.Fsm, track, test, __instance.Count.Value, ref __result);
    }

    private static void ApplyTrackTriggerCount(
        Fsm? fsm,
        TrackTriggerObjects track,
        global::Extensions.IntTest test,
        int expected,
        ref bool result)
    {
        if (fsm is not null && fsm.Name.StartsWith("breakable_wall"))
        {
            // One-way breakable walls: only the striker's side counts, never a partner on the other side.
            if (!EnemySync.Relaying)
            {
                return;
            }
            int strikerCount = Partner is { } partner && Overlaps(track, partner.position) ? 1 : 0;
            result = strikerCount.Test(test, expected);
            return;
        }
        if (CountsPartner(fsm, track))
        {
            result = (track.InsideCount + 1).Test(test, expected);
        }
    }

    /// <summary>
    /// Synced room objects (Big Flower Breakable Range, breakable_wall_v2, Mines Lift Reset Range) gate hits
    /// or resets on TrackTriggerObjects; count the partner too, while enemy grab hitboxes stay local.
    /// </summary>
    private static bool CountsPartner(Fsm? fsm, TrackTriggerObjects track)
    {
        if (fsm?.GameObject is not { } go || Coop.Current is not { InCoop: true } coop)
        {
            return false;
        }
        if (Partner is not { } partner || GameRefs.Hero is not { } hero)
        {
            return false;
        }
        bool syncedProp = coop.Enemies.ModeOf(fsm) != FsmMode.None
            && !go.GetComponentInParent<HealthManager>(true);
        return syncedProp && TracksHero(track, hero.gameObject) && Overlaps(track, partner.position);
    }

    private static bool TracksHero(TrackTriggerObjects track, GameObject hero)
    {
        int mask = track.layerMask >= 0
            ? track.layerMask
            : Helper.GetCollidingLayerMaskForLayer(track.gameObject.layer);
        if ((mask & (1 << hero.layer)) == 0 || track.IsIgnored(hero))
        {
            return false;
        }
        if (track.tagIncludeList is { Count: > 0 } include && !include.Any(hero.CompareTag))
        {
            return false;
        }
        if (track.tagExcludeList is { Count: > 0 } exclude && exclude.Any(hero.CompareTag))
        {
            return false;
        }
        return track.IsCounted(hero);
    }

    private static bool Overlaps(Component range, Vector2 at)
    {
        foreach (Collider2D trigger in range.GetComponents<Collider2D>())
        {
            if (trigger && trigger.enabled && Vector2.Distance(trigger.ClosestPoint(at), at) <= BodyRadius)
            {
                return true;
            }
        }
        return false;
    }

    private sealed class RangeState
    {
        public int LocalCount { get; set; }

        public bool PartnerInside { get; set; }
    }
}

/// <summary>Act 3 BlackThreadState coroutines check distance to the nearer player on the owner.</summary>
[HarmonyPatch]
internal static class BlackThreadPatches
{
    private static readonly Dictionary<Type, (FieldInfo? Self, FieldInfo? Hero)> Fields = [];

    private static IEnumerable<MethodBase> TargetMethods()
    {
        string[] routines = ["WaitForInRange", "ThreadAttackTest"];
        foreach (string name in routines)
        {
            if (AccessTools.Method(typeof(BlackThreadState), name) is { } method
                && AccessTools.EnumeratorMoveNext(method) is { } moveNext)
            {
                yield return moveNext;
            }
        }
    }

    private static void Prefix(object __instance, out (FieldInfo? Field, Transform? Hero) __state)
    {
        __state = default;
        if (Coop.Current is not { InCoop: true, Rooms.LocalOwns: true, Rooms.PartnerHere: true } coop)
        {
            return;
        }
        if (coop.Partner.Downed || GameRefs.Hero is not { } hero
            || coop.Heroes.PartnerTransform is not { } partner)
        {
            return;
        }
        (FieldInfo? selfField, FieldInfo? heroField) = CachedFields(__instance.GetType());
        if (selfField?.GetValue(__instance) is not BlackThreadState state || !state || heroField is null)
        {
            return;
        }
        if (heroField.GetValue(__instance) is not Transform current || current != hero.transform)
        {
            return;
        }
        Vector2 at = state.transform.position;
        if (Vector2.Distance(at, partner.position) < Vector2.Distance(at, hero.transform.position))
        {
            __state = (heroField, hero.transform);
            heroField.SetValue(__instance, partner);
        }
    }

    private static void Finalizer(object __instance, (FieldInfo? Field, Transform? Hero) __state)
    {
        if (__state.Field is { } field)
        {
            field.SetValue(__instance, __state.Hero);
        }
    }

    private static (FieldInfo? Self, FieldInfo? Hero) CachedFields(Type type)
    {
        if (!Fields.TryGetValue(type, out (FieldInfo? Self, FieldInfo? Hero) cached))
        {
            FieldInfo? self = AccessTools.Field(type, "<>4__this");
            FieldInfo? hero = AccessTools.GetDeclaredFields(type)
                .FirstOrDefault(f => f.FieldType == typeof(Transform) && f.Name.Contains("hero"));
            cached = (self, hero);
            Fields[type] = cached;
        }
        return cached;
    }
}
