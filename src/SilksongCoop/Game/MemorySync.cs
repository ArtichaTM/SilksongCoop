using System.Linq;
using HutongGames.PlayMaker;
using SilksongCoop.Net;
using UnityEngine;

namespace SilksongCoop.Game;

/// <summary>
/// Memories with two players (3.1 a): touching the orb starts its sequence in both games, and each game
/// leaves by its own ending instead of a pull, so both run the whole reward. Both games grant the same Silk
/// Heart, so meanwhile the friend takes the host's growing numbers instead of adding its own. A Silk Heart
/// (3.24) starts the same way and leads into its memory; one in a boss arena already follows its owner.
/// </summary>
internal sealed class MemorySync : Module
{
    private const string OrbPrefix = "memory_orb";
    private const string HeartName = "Silk Heart";
    private const string OrbFsm = "Control";
    private const string TakeState = "Take Control";
    private const string TouchEvent = "TOUCH";
    private const string InteractEvent = "INTERACT";
    private const float GrantGrace = 3f;

    private string? _orbScene;
    private float _grantUntil;
    private bool _applying;

    public MemorySync(Coop coop)
        : base(coop) => coop.Rooms.Entered += OnEntered;

    /// <summary>Friend side: a memory reward runs here and in the host's game; the host's counts.</summary>
    public bool HostGrants => _orbScene is not null || Time.unscaledTime < _grantUntil;

    /// <summary>This player is inside a memory orb sequence right now.</summary>
    public bool InMemory => _orbScene is not null;

    public override void Register(Session session) => session.On(MessageType.MemoryOrbTaken, OnOrbTaken);

    public override void Dispose() => Coop.Rooms.Entered -= OnEntered;

    /// <summary>Called before any FSM switches state.</summary>
    public void OnSwitch(Fsm fsm, FsmState toState)
    {
        if (!IsOrb(fsm) || !Touchable(fsm) || toState.Name != TakeState)
        {
            return;
        }
        _orbScene = Coop.Rooms.Current;
        if (!_applying && Coop.Rooms.PartnerHere && Coop.Enemies.ModeOf(fsm) == FsmMode.None)
        {
            Session?.Send(MessageType.MemoryOrbTaken, w => w.String(fsm.GameObject.name));
        }
    }

    /// <summary>Leaving the memory whose orb was taken while the partner is still in it: no pull.</summary>
    public bool EndsOnItsOwn(string? scene) => _orbScene is not null && scene == _orbScene && PartnerInMemory;

    private bool PartnerInMemory => Coop.Partner.Scene == _orbScene;

    private void OnEntered(string scene)
    {
        if (_orbScene is not null && scene != _orbScene)
        {
            _orbScene = null;
            _grantUntil = Time.unscaledTime + GrantGrace;
        }
    }

    private void OnOrbTaken(PacketReader reader)
    {
        string name = reader.String();
        if (!Coop.Rooms.PartnerHere)
        {
            return;
        }
        foreach (PlayMakerFSM component in Object.FindObjectsByType<PlayMakerFSM>(FindObjectsSortMode.None))
        {
            bool waiting = IsOrb(component.Fsm) && Touchable(component.Fsm);
            if (waiting && component.gameObject.name == name)
            {
                Touch(component);
                return;
            }
        }
    }

    private void Touch(PlayMakerFSM orb)
    {
        string ev = orb.Fsm.ActiveState?.Transitions.Any(t => t.EventName == InteractEvent) == true
            ? InteractEvent
            : TouchEvent;
        _applying = true;
        try
        {
            orb.SendEvent(ev);
        }
        finally
        {
            _applying = false;
        }
    }

    /// <summary>A memory orb takes TOUCH or INTERACT (memory_orb_inspect, 10.29), Silk Heart TOUCH.</summary>
    private static bool Touchable(Fsm fsm) => fsm.ActiveState?.Transitions.Any(IsTouch) == true;

    private static bool IsTouch(FsmTransition transition)
    {
        bool trigger = transition.EventName == TouchEvent || transition.EventName == InteractEvent;
        return trigger && transition.ToState == TakeState;
    }

    private bool IsOrb(Fsm fsm)
    {
        GameObject go = fsm.GameObject;
        if (fsm.Name != OrbFsm || !go)
        {
            return false;
        }
        return (go.name.StartsWith(OrbPrefix) || go.name == HeartName) && Coop.Rooms.Holds(go.scene);
    }
}
