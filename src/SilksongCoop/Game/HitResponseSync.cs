using System;
using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using SilksongCoop.Net;
using UnityEngine;

namespace SilksongCoop.Game;

/// <summary>
/// Room objects a hit drives (crank platforms, switches, anything with a <c>HitResponse</c>), 1.3 a: a hit
/// the game took is replayed on the partner's copy, so its events and effects run there too. Enemies,
/// breakables and FSMs that <see cref="EnemySync"/> already syncs are left to their own sync. Rosary caches
/// and health cocoons (2.22, 2.44) take hits the same way: each game flings its own loot, and each player
/// collects their own copy. A thread spinner shrinks in both games, but its silk goes to the hitter only.
/// Geo rocks (3.12) take hits in their FSM, so the hit state is replayed instead, loot per player too.
/// Swinging bodies (hanging sacks, chains) get the same push, so a pogo target hangs where both see it.
/// An extracted lifeblood pustule (5.32) withers its vines in both games; its lifeblood stays the taker's.
/// A bounce pod's bounce or side hit plays its animation and recoil on the partner's copy, but not its short
/// inert time, which would stop the partner's own pogo. A silkcatcher plant (7.025) breaks and saves as
/// harvested in both games, while its silk goes to the hitter only. Coral crust tree activators and breakable
/// tree platforms (11.20, 11.19) grow and break together in both games, including harpoon-only triggers.
/// </summary>
internal sealed class HitResponseSync : Module
{
    private const float ReindexCooldown = 1f;
    private const string GeoRockFsm = "Geo Rock";
    private const string HitsVar = "Hits";
    private const string DirectionVar = "Attack Direction";
    private const string ControlLever = "Control Lever";
    private const string DetectHitFsm = "Detect Hit";
    private const string SendState = "Send";
    private const string MagnitudeVar = "Magnitude Multiplier";

    private static readonly string[] ActiveLeverStates = ["Idle", "Range Check", SendState];

    /// <summary>Every hit a geo rock takes enters one of these: they count hits down and fling geo.</summary>
    private static readonly string[] GeoRockHits = ["Hit", "Heavy Break"];

    /// <summary>The hit responders replayed here; the index is the kind byte on the wire.</summary>
    private static readonly Type[] Kinds =
    [
        typeof(HitResponse), typeof(RosaryCache), typeof(HealthCocoon), typeof(ThreadSpinner),
        typeof(HitRigidbody2D), typeof(SilkcatcherPlant), typeof(BreakableHolder),
        typeof(ActivatorPlatform),
    ];

    private readonly Dictionary<(int Id, byte Kind), MonoBehaviour> _targets = [];
    private float _lastIndex = -ReindexCooldown;

    public HitResponseSync(Coop coop)
        : base(coop) => coop.Rooms.Entered += OnEntered;

    /// <summary>Replaying a partner's hit: no echo back, and no recoil for the local hero.</summary>
    public static bool Applying { get; private set; }

    public override void Register(Session session)
    {
        session.On(MessageType.ObjectHit, OnPartnerHit);
        session.On(MessageType.GeoRockHit, OnPartnerGeoRockHit);
        session.On(MessageType.PustuleExtracted, OnPartnerExtract);
        session.On(MessageType.BouncePodHit, OnPartnerPodHit);
        session.On(MessageType.SilkCocoonBroken, OnPartnerCocoonBreak);
        session.On(MessageType.PropellerHit, OnPartnerPropellerHit);
        session.On(MessageType.TimedActivatorStarted, OnPartnerTimedActivator);
        session.On(MessageType.PodSequenceStep, OnPartnerPodSequenceStep);
    }

    public override void Dispose() => Coop.Rooms.Entered -= OnEntered;

    /// <summary>The game took this hit: it passed every filter and its effects ran.</summary>
    public void OnLocalHit(MonoBehaviour target, HitInstance hit)
    {
        if (Applying || !Coop.Rooms.PartnerHere || !Synced(target))
        {
            return;
        }
        int id = EnemySync.IdOf(target.gameObject);
        byte kind = KindOf(target);
        AttackTypes attack = target is SilkcatcherPlant && hit.IsNailDamage
            ? AttackTypes.Nail
            : hit.AttackType;
        float direction = target is ActivatorPlatform
            ? hit.GetActualDirection(target.transform, HitInstance.TargetType.Regular)
            : hit.Direction;
        Session?.Send(MessageType.ObjectHit, w => w
            .Int(id)
            .Byte(kind)
            .Int((int)attack)
            .Int((int)hit.SpecialType)
            .Int((int)hit.HitEffectsType)
            .Float(direction)
            .Float(hit.MagnitudeMultiplier)
            .Bool(hit.IsHeroDamage)
            .Bool(hit.IsFirstHit));
    }

    /// <summary>Called before any FSM switches state.</summary>
    public void OnSwitch(Fsm fsm, FsmState toState)
    {
        GameObject go = fsm.GameObject;
        if (Applying || !go || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(go.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(go);
        if (fsm.Name == GeoRockFsm && GeoRockHits.Contains(toState.Name))
        {
            float direction = fsm.Variables.GetFsmFloat(DirectionVar).Value;
            Session?.Send(MessageType.GeoRockHit, w => w
                .Int(room)
                .Int(id)
                .String(toState.Name)
                .Float(direction));
        }
        else if (fsm.Name == DetectHitFsm && go.name == ControlLever && toState.Name == SendState)
        {
            float raw = fsm.Variables.FindFsmFloat(MagnitudeVar)?.Value ?? 1f;
            float magnitude = Mathf.Clamp(raw, 1f, 2f);
            Session?.Send(MessageType.PropellerHit, w => w.Int(room).Int(id).Float(magnitude));
        }
    }

    /// <summary>The local hero extracted this pustule: it broke for good.</summary>
    public void OnLocalExtract(LifebloodPustule pustule)
    {
        if (Applying || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(pustule.gameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(pustule.gameObject);
        Session?.Send(MessageType.PustuleExtracted, w => w.Int(room).Int(id));
    }

    /// <param name="bounce">A pogo off it, else a side hit.</param>
    /// <param name="push">Sign of the pod's recoil on X.</param>
    public void OnLocalPodHit(BouncePod pod, bool bounce, float push)
    {
        if (!Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(pod.gameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(pod.gameObject);
        Session?.Send(MessageType.BouncePodHit, w => w.Int(room).Int(id).Bool(bounce).Float(push));
    }

    /// <summary>The local hero broke a silk grub cocoon; break the partner's copy too.</summary>
    public void OnLocalCocoonBreak(SilkGrubCocoon cocoon)
    {
        if (Applying || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(cocoon.gameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(cocoon.gameObject);
        Session?.Send(MessageType.SilkCocoonBroken, w => w.Int(room).Int(id));
    }

    /// <summary>True when this HitResponse is replayed, so nested TimedActivator skips echo.</summary>
    public bool IsSyncedHitResponse(HitResponse response) => Synced(response);

    /// <summary>A TimedActivator started without a synced HitResponse (harpoon hook, bounce pod).</summary>
    public void OnLocalTimedActivator(TimedActivator activator)
    {
        if (Applying || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(activator.gameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(activator.gameObject);
        Session?.Send(MessageType.TimedActivatorStarted, w => w.Int(room).Int(id));
    }

    /// <summary>A bell-puzzle pod hit succeeded or failed; advance or reset partner's puzzle.</summary>
    public void OnLocalPodSequenceStep(BouncePodSequence sequence, bool success, int seqIndex, int podIndex)
    {
        if (Applying || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(sequence.gameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(sequence.gameObject);
        Session?.Send(MessageType.PodSequenceStep, w => w
            .Int(room)
            .Int(id)
            .Bool(success)
            .Int(seqIndex)
            .Int(podIndex));
    }

    private bool Synced(MonoBehaviour target)
    {
        GameObject go = target.gameObject;
        if (!Coop.Rooms.Holds(go.scene))
        {
            return false;
        }
        if (target is HitRigidbody2D)
        {
            return !go.GetComponentInParent<HealthManager>(true);
        }
        if (target is not HitResponse response)
        {
            return true;
        }
        bool ownSync = go.GetComponentInParent<HealthManager>(true) || response.passHitToBreakable;
        PlayMakerFSM? fsm = response.fsmTarget;
        return !ownSync && (!fsm || Coop.Enemies.ModeOf(fsm!.Fsm) == FsmMode.None);
    }

    private bool InRoom(MonoBehaviour target) => Coop.Rooms.Holds(target.gameObject.scene);

    private static byte KindOf(MonoBehaviour target) =>
        (byte)Array.FindIndex(Kinds, kind => kind.IsInstanceOfType(target));

    private void OnEntered(string scene)
    {
        _targets.Clear();
        _lastIndex = -ReindexCooldown;
    }

    private void OnPartnerHit(PacketReader reader)
    {
        int id = reader.Int();
        byte kind = reader.Byte();
        HitInstance hit = new()
        {
            AttackType = (AttackTypes)reader.Int(),
            SpecialType = (SpecialTypes)reader.Int(),
            HitEffectsType = (EnemyHitEffectsProfile.EffectsTypes)reader.Int(),
            Direction = reader.Float(),
            MagnitudeMultiplier = reader.Float(),
            IsHeroDamage = reader.Bool(),
            IsFirstHit = reader.Bool(),
        };
        IHitResponder? target = Find(id, kind) as IHitResponder;
        if (!Coop.Rooms.PartnerHere || target is null || GameRefs.Hero is not { } hero)
        {
            return;
        }
        if (target is SilkcatcherPlant { destroyed: true })
        {
            return;
        }
        Transform? partner = Coop.Heroes.PartnerTransform;
        hit.Source = partner ? partner!.gameObject : hero.gameObject;
        Applying = true;
        try
        {
            if (target is BreakableHolder holder)
            {
                // Simultaneous hits from both players must both count on the holder's hit counter.
                holder.lastHitTime = 0;
            }
            target.Hit(hit);
        }
        finally
        {
            Applying = false;
        }
    }

    private void OnPartnerGeoRockHit(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        string state = reader.String();
        float direction = reader.Float();
        PlayMakerFSM? fsm = UnityEngine.Object.FindObjectsByType<GeoRock>(FindObjectsSortMode.None)
            .Where(rock => EnemySync.IdOf(rock.gameObject) == id)
            .Select(rock => rock.GetComponent<PlayMakerFSM>())
            .FirstOrDefault(found => found && found.FsmName == GeoRockFsm);
        // A rock already broken here (an earlier visit, or the hits crossed) takes no more.
        if (room != Coop.Rooms.CurrentHash || fsm is null || fsm.FsmVariables.GetFsmInt(HitsVar).Value <= 0)
        {
            return;
        }
        fsm.FsmVariables.GetFsmFloat(DirectionVar).Value = direction;
        Applying = true;
        try
        {
            fsm.SetState(state);
        }
        finally
        {
            Applying = false;
        }
    }

    /// <summary>Breaks the copy as an extract does, without the hero pin and the lifeblood.</summary>
    private void OnPartnerExtract(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        LifebloodPustule? pustule = UnityEngine.Object
            .FindObjectsByType<LifebloodPustule>(FindObjectsSortMode.None)
            .FirstOrDefault(found => !found.isExtracted && EnemySync.IdOf(found.gameObject) == id);
        if (room != Coop.Rooms.CurrentHash || pustule is null)
        {
            return;
        }
        Applying = true;
        try
        {
            pustule.isExtracting = false;
            pustule.isExtracted = true;
            pustule.Break(pustule.EffectSpawnTransform, isExtracted: true);
        }
        finally
        {
            Applying = false;
        }
    }

    private void OnPartnerPodHit(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        bool bounce = reader.Bool();
        float push = reader.Float();
        BouncePod? pod = UnityEngine.Object.FindObjectsByType<BouncePod>(FindObjectsSortMode.None)
            .FirstOrDefault(found => !found.isBroken && EnemySync.IdOf(found.gameObject) == id);
        if (room != Coop.Rooms.CurrentHash || pod is null)
        {
            return;
        }
        pod.PlayAnim(bounce ? pod.bounceAnim : pod.hitAnim);
        pod.SpawnHitEffects();
        if (pod.bounceReactBody)
        {
            Vector2 velocity = bounce ? pod.bounceReactVelocity : pod.hitReactVelocity;
            velocity.x *= push;
            pod.bounceReactBody.linearVelocity = velocity;
        }
    }

    private void OnPartnerCocoonBreak(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        SilkGrubCocoon? cocoon = UnityEngine.Object
            .FindObjectsByType<SilkGrubCocoon>(FindObjectsSortMode.None)
            .FirstOrDefault(found => !found.isBroken && EnemySync.IdOf(found.gameObject) == id);
        if (room != Coop.Rooms.CurrentHash || cocoon is null)
        {
            return;
        }
        Applying = true;
        try
        {
            cocoon.hitsLeft = 1;
            cocoon.WasHit();
        }
        finally
        {
            Applying = false;
        }
    }

    private void OnPartnerPropellerHit(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        float magnitude = reader.Float();
        PlayMakerFSM? lever = UnityEngine.Object.FindObjectsByType<PlayMakerFSM>(FindObjectsSortMode.None)
            .FirstOrDefault(fsm => fsm.FsmName == DetectHitFsm && fsm.name == ControlLever
                && EnemySync.IdOf(fsm.gameObject) == id);
        if (room != Coop.Rooms.CurrentHash || lever is null
            || !ActiveLeverStates.Contains(lever.ActiveStateName))
        {
            return;
        }
        if (lever.FsmVariables.FindFsmFloat(MagnitudeVar) is { } variable)
        {
            variable.Value = magnitude;
        }
        Applying = true;
        try
        {
            lever.SetState(SendState);
        }
        finally
        {
            Applying = false;
        }
    }

    private void OnPartnerTimedActivator(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        TimedActivator? activator = UnityEngine.Object
            .FindObjectsByType<TimedActivator>(FindObjectsSortMode.None)
            .FirstOrDefault(found => EnemySync.IdOf(found.gameObject) == id);
        if (room != Coop.Rooms.CurrentHash || activator is null)
        {
            return;
        }
        Applying = true;
        try
        {
            activator.StartActiveTimer();
        }
        finally
        {
            Applying = false;
        }
    }

    private void OnPartnerPodSequenceStep(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        bool success = reader.Bool();
        int seqIndex = reader.Int();
        int podIndex = reader.Int();
        BouncePodSequence? sequence = UnityEngine.Object
            .FindObjectsByType<BouncePodSequence>(FindObjectsSortMode.None)
            .FirstOrDefault(found => !found.isComplete && EnemySync.IdOf(found.gameObject) == id);
        if (room != Coop.Rooms.CurrentHash || sequence is null)
        {
            return;
        }
        if (success)
        {
            ApplyPodSequenceSuccess(sequence, seqIndex, podIndex);
            return;
        }
        bool active = sequence.targetPodIndex >= 0 || sequence.playSequenceRoutine != null;
        if (sequence.currentSequenceIndex != seqIndex || !active)
        {
            return;
        }
        StopPodSequencePlayback(sequence);
        Applying = true;
        try
        {
            sequence.ResetSequence(isInstant: false, autoStartNextSequence: false);
        }
        finally
        {
            Applying = false;
        }
    }

    private static void ApplyPodSequenceSuccess(BouncePodSequence sequence, int seqIndex, int podIndex)
    {
        bool alreadyPast = sequence.currentSequenceIndex > seqIndex
            || (sequence.currentSequenceIndex == seqIndex && sequence.targetPodIndex > podIndex);
        if (alreadyPast || sequence.sequences is null || seqIndex < 0 || seqIndex >= sequence.sequences.Count)
        {
            return;
        }
        StopPodSequencePlayback(sequence);
        foreach (AnimatorActivatingStates holder in sequence.podHolders ?? [])
        {
            if (holder)
            {
                holder.SetActive(true);
            }
        }
        sequence.currentSequenceIndex = seqIndex;
        sequence.targetPodIndex = podIndex;
        Applying = true;
        try
        {
            sequence.PodHitSuccess();
        }
        finally
        {
            Applying = false;
        }
    }

    private static void StopPodSequencePlayback(BouncePodSequence sequence)
    {
        if (sequence.playSequenceRoutine != null)
        {
            sequence.StopCoroutine(sequence.playSequenceRoutine);
            sequence.playSequenceRoutine = null;
            sequence.SetCogsRotating(false);
        }
    }

    private MonoBehaviour? Find(int id, byte kind)
    {
        if (!_targets.TryGetValue((id, kind), out MonoBehaviour? target) || !target)
        {
            Reindex();
            _targets.TryGetValue((id, kind), out target);
        }
        return target ? target : null;
    }

    private void Reindex()
    {
        if (Time.unscaledTime - _lastIndex < ReindexCooldown || Coop.Rooms.Current is null)
        {
            return;
        }
        _lastIndex = Time.unscaledTime;
        IEnumerable<MonoBehaviour> responders = Kinds
            .SelectMany(kind => UnityEngine.Object.FindObjectsByType(kind, FindObjectsSortMode.None))
            .OfType<MonoBehaviour>();
        foreach (MonoBehaviour target in responders.Where(InRoom))
        {
            _targets[(EnemySync.IdOf(target.gameObject), KindOf(target))] = target;
        }
    }
}
