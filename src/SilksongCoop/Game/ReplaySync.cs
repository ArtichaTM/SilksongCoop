using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using SilksongCoop.Net;
using SilksongCoop.Rules;
using UnityEngine;

namespace SilksongCoop.Game;

/// <summary>
/// Room objects each game runs itself (explode walls, trap wires), 7.6: the state a hit or touch leads to
/// is replayed on the partner's copy, which plays the rest on its own. Their triggers need a hero nearby
/// or a camera check, so the partner's copy jumps past them. Each state plays once per room visit. A cut
/// platform's final cut (Vine Platform, 7.1) is replayed the same way. A crank platform that reaches its
/// end in one game is driven there in the other: each game runs its own climb, so a borderline hit differs.
/// </summary>
internal sealed class ReplaySync : Module
{
    private readonly HashSet<(int Id, string Fsm, string State)> _entered = [];
    private readonly HashSet<CrankPlat> _forced = [];
    private readonly HashSet<CrankPlat> _forcedReturn = [];
    private bool _applying;

    public ReplaySync(Coop coop)
        : base(coop) => coop.Rooms.Entered += OnEntered;

    public override void Register(Session session)
    {
        session.On(MessageType.StateReplayed, OnReplayed);
        session.On(MessageType.PlatformCut, OnPartnerCut);
        session.On(MessageType.CrankCompleted, OnPartnerCrank);
        session.On(MessageType.TickerTick, OnTickerTick);
        session.On(MessageType.SequenceCompleted, OnSequenceCompleted);
        session.On(MessageType.MemoryOrbCollected, OnMemoryOrbCollected);
        session.On(MessageType.SilkRationBought, OnSilkRationBought);
    }

    public override void Dispose() => Coop.Rooms.Entered -= OnEntered;

    public void OnSwitch(Fsm fsm, FsmState toState)
    {
        GameObject go = fsm.GameObject;
        if (_applying || !go
            || SyncedObjects.ReplayedPartnerState(go.name, fsm.Name, toState.Name) is not { } partnerState)
        {
            return;
        }
        (int Id, string Fsm, string State) key = (EnemySync.IdOf(go), fsm.Name, partnerState);
        if (!_entered.Add(key) || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(go.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        (int id, string fsmName, string state) = key;
        Session?.Send(MessageType.StateReplayed, w => w.Int(room).Int(id).String(fsmName).String(state));
    }

    public void OnLocalCut(SuspendedPlatformCut cut)
    {
        if (_applying || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(cut.gameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(cut.gameObject);
        Session?.Send(MessageType.PlatformCut, w => w.Int(room).Int(id));
    }

    /// <summary>A crank platform reached its end or began returning for a player below.</summary>
    public void OnLocalCrank(CrankPlat plat, bool returning = false)
    {
        HashSet<CrankPlat> guard = returning ? _forcedReturn : _forced;
        if (guard.Remove(plat) || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(plat.gameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(plat.gameObject);
        Session?.Send(MessageType.CrankCompleted, w => w.Int(room).Int(id).Bool(returning));
    }

    public bool BlocksLocalTicker(TimedTicker ticker)
    {
        bool mirror = !ticker.parentTicker && Coop.Rooms.PartnerHere && !Coop.Rooms.LocalOwns;
        return mirror && Coop.Rooms.Holds(ticker.gameObject.scene);
    }

    public void OnOwnerTicker(TimedTicker ticker)
    {
        if (_applying || ticker.parentTicker || !Coop.Rooms.LocalOwns
            || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(ticker.gameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(ticker.gameObject);
        Session?.Send(MessageType.TickerTick, w => w.Int(room).Int(id));
    }

    public void OnLocalSequenceComplete(HitSequence sequence)
    {
        if (_applying || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(sequence.gameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(sequence.gameObject);
        Session?.Send(MessageType.SequenceCompleted, w => w.Int(room).Int(id));
    }

    public void OnLocalMemoryOrb(MemoryOrb orb)
    {
        if (_applying || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(orb.gameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(orb.gameObject);
        Session?.Send(MessageType.MemoryOrbCollected, w => w.Int(room).Int(id));
    }

    public void OnLocalSilkRation(SilkRationMachine machine)
    {
        if (_applying || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(machine.gameObject.scene))
        {
            return;
        }
        int room = Coop.Rooms.CurrentHash;
        int id = EnemySync.IdOf(machine.gameObject);
        int count = machine.purchasedRationsCount;
        bool jammed = machine.isJammed;
        Session?.Send(MessageType.SilkRationBought, w => w.Int(room).Int(id).Int(count).Bool(jammed));
    }

    private void OnEntered(string scene)
    {
        _entered.Clear();
        _forced.Clear();
        _forcedReturn.Clear();
    }

    private void OnPartnerCut(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        SuspendedPlatformCut? cut = Object.FindObjectsByType<SuspendedPlatformCut>(FindObjectsSortMode.None)
            .FirstOrDefault(found => !found.activated && EnemySync.IdOf(found.gameObject) == id);
        if (room != Coop.Rooms.CurrentHash || cut is null)
        {
            return;
        }
        _applying = true;
        try
        {
            cut.Cut();
        }
        finally
        {
            _applying = false;
        }
    }

    private void OnPartnerCrank(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        bool returning = reader.Bool();
        CrankPlat? plat = Object.FindObjectsByType<CrankPlat>(FindObjectsSortMode.None)
            .FirstOrDefault(found => EnemySync.IdOf(found.gameObject) == id);
        if (room != Coop.Rooms.CurrentHash || plat is null)
        {
            return;
        }
        if (returning)
        {
            if (!plat.isComplete || !plat.returnOnHeroBelow)
            {
                return;
            }
            if (plat.hitRoutine != null)
            {
                plat.StopCoroutine(plat.hitRoutine);
            }
            plat.posT = Mathf.Min(plat.posT, 0.99f);
            plat.isComplete = false;
            _forcedReturn.Add(plat);
            plat.SetCrankEnabled(true);
            plat.hitRoutine = plat.StartCoroutine(plat.HitRoutine());
            return;
        }
        if (plat.isComplete)
        {
            return;
        }
        // Its own climb finishes at the end point on the next frame: end audio, completion, re-arm below.
        _forced.Add(plat);
        plat.posT = 1f;
        plat.speed = Mathf.Max(plat.speed, plat.hitForce);
        plat.hitRoutine ??= plat.StartCoroutine(plat.HitRoutine());
    }

    private void OnReplayed(PacketReader reader)
    {
        int room = reader.Int();
        (int Id, string Fsm, string State) key = (reader.Int(), reader.String(), reader.String());
        if (room != Coop.Rooms.CurrentHash || !_entered.Add(key))
        {
            return;
        }
        PlayMakerFSM? target = Object.FindObjectsByType<PlayMakerFSM>(FindObjectsSortMode.None)
            .FirstOrDefault(fsm => fsm.FsmName == key.Fsm && EnemySync.IdOf(fsm.gameObject) == key.Id);
        if (target is null || !target.Fsm.HasState(key.State))
        {
            // Already gone here (the wall exploded on an earlier visit).
            Coop.Log.LogInfo($"partner replayed {key.Fsm}/{key.State} ({key.Id:x8}); no copy here");
            return;
        }
        if (target.TryGetComponent(out PlayMakerNPC activeNpc) && activeNpc.IsRunningDialogue)
        {
            // Leave an active local conversation to finish; jumping out would strand EndDialogue.
            return;
        }
        _applying = true;
        try
        {
            target.SetState(key.State);
            if (target.TryGetComponent(out PlayMakerNPC npc) && !npc.IsRunningDialogue)
            {
                npc.Deactivate(allowQueueing: false);
            }
        }
        finally
        {
            _applying = false;
        }
    }

    private void OnTickerTick(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        if (room != Coop.Rooms.CurrentHash || Coop.Rooms.LocalOwns)
        {
            return;
        }
        TimedTicker? ticker = Object.FindObjectsByType<TimedTicker>(FindObjectsSortMode.None)
            .FirstOrDefault(t => !t.parentTicker && EnemySync.IdOf(t.gameObject) == id);
        if (ticker is null)
        {
            return;
        }
        _applying = true;
        try
        {
            ticker.Tick();
        }
        finally
        {
            _applying = false;
        }
    }

    private void OnSequenceCompleted(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        HitSequence? seq = Object.FindObjectsByType<HitSequence>(FindObjectsSortMode.None)
            .FirstOrDefault(s => !s.isComplete && EnemySync.IdOf(s.gameObject) == id);
        if (room != Coop.Rooms.CurrentHash || seq is null)
        {
            return;
        }
        _applying = true;
        try
        {
            seq.isComplete = true;
            seq.StartCoroutine(seq.CompleteDelayed());
        }
        finally
        {
            _applying = false;
        }
    }

    private void OnMemoryOrbCollected(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        MemoryOrb? orb = Object.FindObjectsByType<MemoryOrb>(FindObjectsSortMode.None)
            .FirstOrDefault(o => !o.collected && EnemySync.IdOf(o.gameObject) == id);
        if (room != Coop.Rooms.CurrentHash || orb is null)
        {
            return;
        }
        _applying = true;
        try
        {
            orb.active = true;
            orb.collectableTime = 0;
            orb.Collect();
        }
        finally
        {
            _applying = false;
        }
    }

    private void OnSilkRationBought(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        int count = reader.Int();
        bool jammed = reader.Bool();
        SilkRationMachine? machine = Object.FindObjectsByType<SilkRationMachine>(FindObjectsSortMode.None)
            .FirstOrDefault(m => EnemySync.IdOf(m.gameObject) == id);
        if (room != Coop.Rooms.CurrentHash || machine is null)
        {
            return;
        }
        machine.purchasedRationsCount = count;
        int remain = Mathf.Max(0, machine.startCount - count);
        for (int i = machine.startCount - 1; i >= remain && i < machine.rationObjects.Count; i++)
        {
            machine.rationObjects[i].gameObject.SetActive(false);
        }
        if (jammed && !machine.isJammed)
        {
            machine.isJammed = true;
            if (machine.jammedBreakable)
            {
                machine.jammedBreakable.SetActive(true);
            }
        }
    }
}
