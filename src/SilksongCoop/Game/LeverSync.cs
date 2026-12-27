using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SilksongCoop.Net;
using UnityEngine;

namespace SilksongCoop.Game;

/// <summary>
/// Levers (<c>Lever_tk2d</c>: Great Bone Gate, Bone Gate, Chain Plat; <c>Lever</c>: one-shot and reusable
/// trapdoor/trap-bridge levers) and inspectable key locks (<c>ItemReceptacle</c>), 1.4: neither an FSM nor a
/// <c>HitResponse</c>, and their save flag is written only on leaving the room. A pull or unlock in either
/// game runs the partner's copy, gates and all; a player arriving in a room gets the ones already triggered.
/// </summary>
internal sealed class LeverSync : Module
{
    private const float ReindexCooldown = 1f;

    private static readonly int UnlockAnim = Animator.StringToHash("Unlock");

    private static readonly FieldInfo SetSaveState =
        AccessTools.Field(typeof(PersistentItem<bool>), "OnSetSaveState");

    private static readonly AccessTools.FieldRef<ItemReceptacle, Action?> ReceptacleUnlockedEvent =
        AccessTools.FieldRefAccess<ItemReceptacle, Action?>(nameof(ItemReceptacle.Unlocked));

    private readonly Dictionary<int, Lever_tk2d> _levers = [];
    private readonly Dictionary<int, Lever> _plainLevers = [];
    private readonly Dictionary<int, ItemReceptacle> _receptacles = [];
    private float _lastIndex = -ReindexCooldown;

    public LeverSync(Coop coop)
        : base(coop) => coop.Rooms.Entered += OnEntered;

    /// <summary>Pulling a lever because the partner did; the patch must not echo it back.</summary>
    public static bool Applying { get; private set; }

    public override void Register(Session session)
    {
        session.On(MessageType.LeverPulled, OnPulled);
        session.On(MessageType.ReceptacleUnlocked, OnReceptacleUnlocked);
        session.On(MessageType.DialDoorRotated, OnDialDoorRotated);
    }

    public override void Dispose() => Coop.Rooms.Entered -= OnEntered;

    public void OnLocalPull(Component lever)
    {
        if (!Applying && Coop.Rooms.PartnerHere && Coop.Rooms.Holds(lever.gameObject.scene))
        {
            Send(MessageType.LeverPulled, true, [EnemySync.IdOf(lever.gameObject)]);
        }
    }

    public void OnLocalReceptacle(ItemReceptacle receptacle)
    {
        if (!Applying && Coop.Rooms.PartnerHere && Coop.Rooms.Holds(receptacle.gameObject.scene))
        {
            Send(MessageType.ReceptacleUnlocked, true, [EnemySync.IdOf(receptacle.gameObject)]);
        }
    }

    /// <summary>A rotating dial door started turning; partner turns to the same orientation.</summary>
    public void OnLocalDialDoor(DialDoorBridge bridge, float direction)
    {
        if (Applying || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(bridge.gameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(bridge.gameObject);
        bool target = bridge.isRotated;
        Session?.Send(MessageType.DialDoorRotated, w => w.Int(room).Int(id).Float(direction).Bool(target));
    }

    /// <summary>Called by the game that was in the room first when the partner arrives.</summary>
    public void SendSnapshot()
    {
        Reindex(force: true);
        List<int> pulled = _levers.Where(pair => pair.Value && pair.Value.activated)
            .Select(pair => pair.Key)
            .Concat(_plainLevers.Where(pair => pair.Value && pair.Value.activated).Select(pair => pair.Key))
            .ToList();
        if (pulled.Count > 0)
        {
            Send(MessageType.LeverPulled, false, pulled);
        }
        List<int> unlocked = _receptacles.Where(pair => pair.Value && pair.Value.isActivated)
            .Select(pair => pair.Key)
            .ToList();
        if (unlocked.Count > 0)
        {
            Send(MessageType.ReceptacleUnlocked, false, unlocked);
        }
    }

    private void Send(MessageType type, bool live, List<int> ids)
    {
        int room = Coop.Rooms.CurrentHash;
        Session?.Send(type, w =>
        {
            w.Int(room).Bool(live).Int(ids.Count);
            ids.ForEach(id => w.Int(id));
        });
    }

    private void OnEntered(string scene)
    {
        _levers.Clear();
        _plainLevers.Clear();
        _receptacles.Clear();
        _lastIndex = -ReindexCooldown;
    }

    private void OnPulled(PacketReader reader)
    {
        bool forThisRoom = reader.Int() == Coop.Rooms.CurrentHash;
        bool live = reader.Bool();
        int count = reader.Int();
        for (int i = 0; i < count; i++)
        {
            int id = reader.Int();
            if (!forThisRoom)
            {
                continue;
            }
            if (Find(id) is { activated: false } lever)
            {
                Pull(lever, live);
            }
            else if (FindPlain(id) is { activated: false } plain)
            {
                Pull(plain, live);
            }
        }
    }

    private void OnDialDoorRotated(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        float direction = reader.Float();
        bool target = reader.Bool();
        DialDoorBridge? bridge = UnityEngine.Object
            .FindObjectsByType<DialDoorBridge>(FindObjectsSortMode.None)
            .FirstOrDefault(found => EnemySync.IdOf(found.gameObject) == id);
        if (room != Coop.Rooms.CurrentHash || bridge is null || bridge.isRotated == target)
        {
            return;
        }
        Applying = true;
        try
        {
            if (bridge.rotateRoutine != null)
            {
                bridge.moveRumble.CancelShake();
                bridge.StopCoroutine(bridge.rotateRoutine);
                bridge.rotateRoutine = null;
                bridge.SetInitialRotation(!target);
            }
            bridge.isRotated = target;
            bridge.rotateRoutine = bridge.StartCoroutine(bridge.MoveRotate(direction));
        }
        finally
        {
            Applying = false;
        }
    }

    private void OnReceptacleUnlocked(PacketReader reader)
    {
        bool forThisRoom = reader.Int() == Coop.Rooms.CurrentHash;
        bool live = reader.Bool();
        int count = reader.Int();
        for (int i = 0; i < count; i++)
        {
            int id = reader.Int();
            if (!forThisRoom || FindReceptacle(id) is not { isActivated: false } receptacle)
            {
                continue;
            }
            if (!live || !receptacle.isActiveAndEnabled)
            {
                receptacle.isActivated = true;
                receptacle.StartedActivated();
            }
            else
            {
                receptacle.StartCoroutine(UnlockRemote(receptacle));
            }
        }
    }

    /// <summary>Replays lock visuals and door open without touching hero control or inventory.</summary>
    private static IEnumerator UnlockRemote(ItemReceptacle receptacle)
    {
        receptacle.isActivated = true;
        receptacle.Deactivate(allowQueueing: false);
        yield return new WaitForSeconds(0.75f);
        if (receptacle.unlockEffectPrefab)
        {
            Transform point = receptacle.unlockEffectPoint
                ? receptacle.unlockEffectPoint
                : receptacle.transform;
            receptacle.unlockEffectPrefab.Spawn(point.position);
        }
        receptacle.unlockSound.SpawnAndPlayOneShot(receptacle.transform.position);
        receptacle.onUnlockEffect.Invoke();
        yield return new WaitForSeconds(0.5f + receptacle.unlockDelay);
        receptacle.onPreUnlock.Invoke();
        if (receptacle.animator)
        {
            receptacle.animator.enabled = true;
            receptacle.animator.Play(UnlockAnim, 0, 0f);
            yield return null;
            yield return new WaitForSeconds(receptacle.animator.GetCurrentAnimatorStateInfo(0).length);
        }
        yield return new WaitForSeconds(receptacle.unlockEventDelay);
        receptacle.onUnlock.Invoke();
        if (receptacle.unlock)
        {
            receptacle.unlock.Open();
        }
        ReceptacleUnlockedEvent(receptacle)?.Invoke();
    }

    /// <summary>A live pull plays out with its gate opening; an earlier one loads as saved pulled.</summary>
    private static void Pull(Lever_tk2d lever, bool live)
    {
        Applying = true;
        try
        {
            if (!live && LoadedPulled(lever) is { } loaded)
            {
                loaded(true);
                return;
            }
            // The lever checks that the local hero stands where it can be hit; the partner stood there.
            TrackTriggerObjects range = lever.canHitTrigger;
            lever.canHitTrigger = null;
            try
            {
                GameObject? source = GameRefs.Hero?.gameObject;
                lever.Hit(new HitInstance { AttackType = AttackTypes.Nail, Source = source });
            }
            finally
            {
                lever.canHitTrigger = range;
            }
        }
        finally
        {
            Applying = false;
        }
    }

    private static readonly Dictionary<TrapBridgeFlip, float> RemoteFlipUntil = [];

    /// <summary>Partner hit this flip bridge's lever recently: orient flip from partner's side.</summary>
    public static bool UsePartnerFlipSide(TrapBridgeFlip bridge) =>
        RemoteFlipUntil.TryGetValue(bridge, out float until) && Time.unscaledTime < until;

    private static void Pull(Lever lever, bool live)
    {
        Applying = true;
        try
        {
            if (live && lever.GetComponentInParent<TrapBridgeFlip>(true) is { } flip)
            {
                RemoteFlipUntil[flip] = Time.unscaledTime + 1.5f;
            }
            if (!live)
            {
                lever.SetActivated(fromStart: true);
                return;
            }
            TrackTriggerObjects range = lever.canHitTrigger;
            lever.canHitTrigger = null;
            try
            {
                GameObject? source = GameRefs.Hero?.gameObject;
                HitInstance nail = new() { AttackType = AttackTypes.Nail, IsFirstHit = true };
                nail.Source = source;
                lever.Hit(nail);
            }
            finally
            {
                lever.canHitTrigger = range;
            }
        }
        finally
        {
            Applying = false;
        }
    }

    /// <summary>What a room load runs for a saved lever: pulled pose, gates open; null if unsaved.</summary>
    private static PersistentItem<bool>.SetValueEvent? LoadedPulled(Lever_tk2d lever)
    {
        bool saved = lever.TryGetComponent(out PersistentBoolItem item);
        return saved ? SetSaveState.GetValue(item) as PersistentItem<bool>.SetValueEvent : null;
    }

    private Lever_tk2d? Find(int id)
    {
        if (!_levers.TryGetValue(id, out Lever_tk2d? lever) || !lever)
        {
            Reindex(force: false);
            _levers.TryGetValue(id, out lever);
        }
        return lever ? lever : null;
    }

    private Lever? FindPlain(int id)
    {
        if (!_plainLevers.TryGetValue(id, out Lever? lever) || !lever)
        {
            Reindex(force: false);
            _plainLevers.TryGetValue(id, out lever);
        }
        return lever ? lever : null;
    }

    private ItemReceptacle? FindReceptacle(int id)
    {
        if (!_receptacles.TryGetValue(id, out ItemReceptacle? receptacle) || !receptacle)
        {
            Reindex(force: false);
            _receptacles.TryGetValue(id, out receptacle);
        }
        return receptacle ? receptacle : null;
    }

    private void Reindex(bool force)
    {
        if ((!force && Time.unscaledTime - _lastIndex < ReindexCooldown) || Coop.Rooms.Current is null)
        {
            return;
        }
        _lastIndex = Time.unscaledTime;
        var tk2dLevers = UnityEngine.Object.FindObjectsByType<Lever_tk2d>(FindObjectsSortMode.None);
        foreach (Lever_tk2d lever in tk2dLevers)
        {
            if (Coop.Rooms.Holds(lever.gameObject.scene))
            {
                _levers[EnemySync.IdOf(lever.gameObject)] = lever;
            }
        }
        foreach (Lever lever in UnityEngine.Object.FindObjectsByType<Lever>(FindObjectsSortMode.None))
        {
            if (Coop.Rooms.Holds(lever.gameObject.scene))
            {
                _plainLevers[EnemySync.IdOf(lever.gameObject)] = lever;
            }
        }
        var receptacles = UnityEngine.Object.FindObjectsByType<ItemReceptacle>(FindObjectsSortMode.None);
        foreach (ItemReceptacle receptacle in receptacles)
        {
            if (Coop.Rooms.Holds(receptacle.gameObject.scene))
            {
                _receptacles[EnemySync.IdOf(receptacle.gameObject)] = receptacle;
            }
        }
    }
}
