using System.Linq;
using GlobalEnums;
using HutongGames.PlayMaker;
using SilksongCoop.Net;
using SilksongCoop.Rules;
using UnityEngine;

namespace SilksongCoop.Game;

/// <summary>
/// Keeps the players together. Walking too far is a closed door (D11, G5's native push-back); anything
/// that moves a player without a walk (fast travel, scripted scene changes, falls through a pit, same-room
/// teleports, an arena locking) brings the partner along (D8, D13, D47), downed or not (D36c).
/// </summary>
internal sealed class Pulls : Module
{
    private const float TeleportJump = 10f;
    private const float SnapWindow = 6f;
    private const float HintCooldown = 1.5f;
    private const float DeathTransitionGuard = 15f;
    private const int TerrainMask = 1 << 8;

    private bool _applying;
    private bool _pullNextGate;
    private Vector3 _lastHero;
    private string? _lastScene;
    private string? _arenaLockedIn;
    private string? _snapScene;
    private float _snapUntil;
    private float _lastHint = -HintCooldown;
    private float _playerDeadUntil = float.NegativeInfinity;
    private bool _joinPending;

    public Pulls(Coop coop)
        : base(coop) => coop.Rooms.Entered += OnEntered;

    public override void Register(Session session)
    {
        session.On(MessageType.Pull, OnPull);
        session.On(MessageType.Teleport, OnTeleport);
    }

    public override void Update()
    {
        if (!Coop.InCoop || GameRefs.Hero is not { } hero || Coop.Rooms.Current is not { } scene)
        {
            _lastScene = null;
            return;
        }
        if (_joinPending && GameRefs.HeroInControl)
        {
            _joinPending = false;
            JoinPartner();
        }
        SnapToPartner(hero, scene);
        Vector3 position = hero.transform.position;
        bool jumped = _lastScene == scene && Vector2.Distance(position, _lastHero) > TeleportJump;
        bool hazard = hero.cState.hazardRespawning || hero.doingHazardRespawn;
        if (jumped && !hazard && !Coop.Downed.IsDown && Coop.Rooms.PartnerHere && GameRefs.HeroReady)
        {
            Session?.Send(MessageType.Teleport, w => w.Float(position.x).Float(position.y));
        }
        _lastHero = position;
        _lastScene = scene;
    }

    public override void Dispose() => Coop.Rooms.Entered -= OnEntered;

    /// <summary>D31: once the friend can move (e.g. got up from the bench), it walks to the host.</summary>
    public void JoinPartnerWhenFree() => _joinPending = true;

    /// <summary>Dev tool: the partner comes to where this hero stands, from this room or any other.</summary>
    public void BringPartner()
    {
        if (Coop.Rooms.Current is { } scene)
        {
            // No gate: the partner enters by its usual door, then snaps to this hero.
            Session?.Send(MessageType.Pull, w => w.String(scene).String("").Bool(true));
        }
    }

    /// <summary>Dev teleport to another scene: this hero goes alone, the partner is not pulled.</summary>
    public void TravelAlone(string scene, string gate)
    {
        if (GameRefs.Manager is { } gm)
        {
            Transition(gm, scene, gate);
        }
    }

    /// <summary>Dev teleport inside the room; the partner does not follow.</summary>
    public void MoveAlone(Vector2 to)
    {
        if (GameRefs.Hero is { } hero)
        {
            MoveHero(hero, to);
        }
    }

    private void JoinPartner()
    {
        Partner partner = Coop.Partner;
        string? scene = partner.Scene ?? partner.Heading;
        if (scene is null || GameRefs.Manager is not { } gm)
        {
            return;
        }
        _snapScene = scene;
        _snapUntil = Time.unscaledTime + SnapWindow;
        if (scene == GameRefs.GameplayScene)
        {
            return;
        }
        Transition(gm, scene, PartnerGate());
    }

    /// <summary>H6: false keeps the hero in the room, pushed back like the native gate does.</summary>
    public bool AllowGate(TransitionPoint point, Collider2D? hero)
    {
        if (!Coop.InCoop || Coop.Rooms.Current is not { } scene || _applying)
        {
            return true;
        }
        TetherVerdict verdict = Tether.Check(scene, point.targetScene, Coop.Partner.TetherRoom);
        // Each game randomizes its own maze doors, so the partner's door list says nothing here.
        MazeController? maze = MazeController.NewestInstance;
        bool inMaze = maze && maze!.gameObject.scene.name == scene;
        if (verdict == TetherVerdict.Allowed || inMaze)
        {
            return true;
        }
        GatePosition side = point.GetGatePosition();
        if (hero is not null && side == GatePosition.bottom)
        {
            // D47: nothing stops a fall; the partner comes along instead.
            _pullNextGate = true;
            return true;
        }
        if (hero is not null)
        {
            PushBack(point, hero, side);
        }
        if (Time.unscaledTime - _lastHint > HintCooldown)
        {
            _lastHint = Time.unscaledTime;
            Coop.Hints.Show(Tether.Hint(verdict));
        }
        return false;
    }

    /// <summary>PlayerDead began: ignore remote pulls until the bench respawn finishes.</summary>
    public void OnPlayerDead() => _playerDeadUntil = Time.unscaledTime + DeathTransitionGuard;

    /// <summary>H7: every scene change starts here (G5).</summary>
    public void OnSceneTransition(GameManager gm, GameManager.SceneLoadInfo info)
    {
        if (gm.RespawningHero)
        {
            _playerDeadUntil = float.NegativeInfinity;
        }
        if (!Coop.InCoop)
        {
            return;
        }
        bool ownWay = Coop.Memories.EndsOnItsOwn(Coop.Rooms.Current) || Coop.BellBeast.TravelsTogether;
        Coop.Rooms.Leaving(info.SceneName);
        bool walked = info.GetType().DeclaringType == typeof(TransitionPoint);
        bool hazard = GameRefs.Hero?.doingHazardRespawn == true;
        bool exempt = _applying || Coop.Downed.RespawningTogether || hazard || Coop.Joining.Loading;
        if (exempt || ownWay || (walked && !_pullNextGate))
        {
            return;
        }
        _pullNextGate = false;
        string scene = info.SceneName;
        string gate = info.EntryGateName ?? "";
        Session?.Send(MessageType.Pull, w => w.String(scene).String(gate).Bool(gate.Length == 0));
    }

    /// <summary>D13 via F6: closing gates pull an outside partner or teleport a walled-out one.</summary>
    public void OnFsmSwitch(Fsm fsm, FsmState toState)
    {
        bool isGate = fsm.Name == "BG Control"
            || (fsm.GameObject && fsm.GameObject.name.Contains("Battle Gate"));
        string? ev = fsm.LastTransition?.EventName;
        bool autoClose = ev == "AUTO CLOSE" && fsm.ActiveStateName == "Opened";
        bool closing = (isGate && ev is "BG CLOSE" or "BG QUICK CLOSE") || autoClose;
        bool exempt = EnemySync.Applying || PartnerWaits.Locking;
        if (!closing || !Coop.InCoop || exempt || Coop.Rooms.Current is not { } scene)
        {
            return;
        }
        if (Coop.Partner.Scene == scene)
        {
            BringWalledOutPartner(autoClose);
            return;
        }
        if (_arenaLockedIn == scene)
        {
            return;
        }
        _arenaLockedIn = scene;
        string gate = GameRefs.Manager?.entryGateName ?? "";
        Session?.Send(MessageType.Pull, w => w.String(scene).String(gate).Bool(true));
    }

    /// <summary>Solid wall children (Splinter Queen thorns) closed: bring a partner left behind.</summary>
    public void OnWallChildrenActivated(ActivateChildrenOnContact trigger, Vector2 heroPos)
    {
        if (!Coop.InCoop || Coop.Rooms.Current is not { } scene)
        {
            return;
        }
        if (Coop.Partner.Scene != scene)
        {
            PullPartnerIntoArena(scene);
            return;
        }
        Vector2 partnerPos = Coop.Partner.Position;
        foreach (Transform child in trigger.transform)
        {
            if (child.gameObject.layer != 8
                || child.GetComponent<Collider2D>() is not { isTrigger: false } col)
            {
                continue;
            }
            float wallX = child.TransformPoint(col.offset).x;
            if ((partnerPos.x - wallX) * Mathf.Sign(heroPos.x - wallX) < 2.5f)
            {
                Session?.Send(MessageType.Teleport, w => w.Float(heroPos.x).Float(heroPos.y));
                return;
            }
        }
    }

    /// <summary>A boss activated solid arena walls directly via ActivateGameObject.</summary>
    public void OnBossWallActivated(GameObject wall)
    {
        if (!Coop.InCoop || EnemySync.Applying || Coop.Rooms.Current is not { } scene)
        {
            return;
        }
        if (Coop.Partner.Scene != scene)
        {
            PullPartnerIntoArena(scene);
            return;
        }
        if (GameRefs.Hero is not { } hero)
        {
            return;
        }
        Vector2 heroPos = hero.transform.position;
        Vector2 partnerPos = Coop.Partner.Position;
        bool blocked = Physics2D.LinecastAll(heroPos, partnerPos, TerrainMask)
            .Any(hit => hit.collider && hit.collider.transform.IsChildOf(wall.transform));
        if (blocked)
        {
            Session?.Send(MessageType.Teleport, w => w.Float(heroPos.x).Float(heroPos.y));
        }
    }

    private void PullPartnerIntoArena(string scene)
    {
        if (_arenaLockedIn == scene)
        {
            return;
        }
        _arenaLockedIn = scene;
        string gate = GameRefs.Manager?.entryGateName ?? "";
        Session?.Send(MessageType.Pull, w => w.String(scene).String(gate).Bool(true));
    }

    private void BringWalledOutPartner(bool climbFloor)
    {
        if (GameRefs.Hero is not { } hero)
        {
            return;
        }
        Vector2 heroPos = hero.transform.position;
        Vector2 partnerPos = Coop.Partner.Position;
        bool lockedOut = climbFloor
            ? partnerPos.y <= heroPos.y - 1.5f
            : IsFenced(heroPos) && !IsFenced(partnerPos);
        if (lockedOut)
        {
            Session?.Send(MessageType.Teleport, w => w.Float(heroPos.x).Float(heroPos.y));
        }
    }

    private static bool IsFenced(Vector2 at)
    {
        float left = float.MaxValue;
        float right = float.MinValue;
        foreach (PlayMakerFSM fsm in PlayMakerFSM.FsmList)
        {
            if (!fsm || !fsm.gameObject.name.StartsWith("Battle Gate"))
            {
                continue;
            }
            Vector3 pos = fsm.transform.position;
            if (Mathf.Abs(pos.y - at.y) < 14f)
            {
                left = Mathf.Min(left, pos.x);
                right = Mathf.Max(right, pos.x);
            }
        }
        return right - left > 8f && at.x > left + 1f && at.x < right - 1f;
    }

    private void OnEntered(string scene)
    {
        _arenaLockedIn = null;
        _lastScene = null;
        _playerDeadUntil = float.NegativeInfinity;
    }

    private void OnPull(PacketReader reader)
    {
        string scene = reader.String();
        string gate = reader.String();
        bool snap = reader.Bool();
        bool dying = Coop.Downed.RespawningTogether
            || (Time.unscaledTime < _playerDeadUntil && GameRefs.Hero is { cState.dead: true });
        if (dying)
        {
            Coop.Log.LogInfo($"ignored pull to {scene} while PlayerDead is active");
            return;
        }
        Coop.Downed.BeforePull();
        if (snap)
        {
            _snapScene = scene;
            _snapUntil = Time.unscaledTime + SnapWindow;
        }
        if (scene == Coop.Rooms.Current || GameRefs.Manager is not { } gm)
        {
            return;
        }
        if (gate.Length == 0)
        {
            gate = PartnerGate();
        }
        Transition(gm, scene, gate);
    }

    /// <summary>The door the partner came in by, if it is a door; a bench or respawn point is not.</summary>
    private string PartnerGate()
    {
        Partner partner = Coop.Partner;
        string fallback = partner.Gates.FirstOrDefault() ?? "";
        return partner.Gates.Contains(partner.EntryGate) ? partner.EntryGate : fallback;
    }

    private void Transition(GameManager gm, string scene, string gate)
    {
        CleanHeroForTransition();
        GameManager.SceneLoadInfo load = new()
        {
            SceneName = scene,
            EntryGateName = gate,
            Visualization = GameManager.SceneLoadVisualizations.Default,
            WaitForSceneTransitionCameraFade = true,
        };
        _applying = true;
        try
        {
            gm.BeginSceneTransition(load);
        }
        finally
        {
            _applying = false;
        }
    }

    /// <summary>Clears swimming or hazard respawn so a pulled hero cannot stick in the next room.</summary>
    private static void CleanHeroForTransition()
    {
        if (GameRefs.Hero is not { } hero)
        {
            return;
        }
        if (hero.GetComponent<HeroWaterController>() is { IsInWater: true } water)
        {
            water.ExitWaterRegion(vibrate: false);
            hero.cState.swimming = false;
        }
        if (hero.doingHazardRespawn || hero.cState.hazardDeath || hero.cState.hazardRespawning)
        {
            hero.doingHazardRespawn = false;
            hero.cState.hazardDeath = false;
            hero.cState.hazardRespawning = false;
            hero.HazardRespawnReset();
        }
    }

    private void OnTeleport(PacketReader reader)
    {
        Vector2 to = new(reader.Float(), reader.Float());
        if (Coop.Rooms.PartnerHere && GameRefs.Hero is { } hero)
        {
            MoveHero(hero, to);
        }
    }

    /// <summary>After a pull without a usable gate: stand where the partner stands.</summary>
    private void SnapToPartner(HeroController hero, string scene)
    {
        bool waiting = _snapScene == scene && Time.unscaledTime < _snapUntil;
        if (waiting && Coop.Partner.Scene == scene && GameRefs.HeroInControl && Coop.Heroes.PartnerTransform)
        {
            _snapScene = null;
            MoveHero(hero, Coop.Partner.Position);
        }
    }

    private void MoveHero(HeroController hero, Vector2 to)
    {
        Coop.Downed.MoveDown(to);
        if (Coop.Downed.IsDown)
        {
            return;
        }
        hero.transform.position = new Vector3(to.x, to.y, hero.transform.position.z);
        hero.rb2d.linearVelocity = Vector2.zero;
        _lastHero = hero.transform.position;
    }

    /// <summary>The same shove TransitionPoint gives a hero who may not pass.</summary>
    private static void PushBack(TransitionPoint point, Collider2D hero, GatePosition side)
    {
        if (hero.TryGetComponent(out Rigidbody2D body))
        {
            // Only the speed into the gate: zeroing the fall too pins the hero sliding along its edge.
            Vector2 speed = body.linearVelocity;
            bool sideways = side is GatePosition.left or GatePosition.right;
            body.linearVelocity = sideways ? new Vector2(0f, speed.y) : new Vector2(speed.x, 0f);
        }
        Bounds gate = point.collider.bounds;
        Bounds self = hero.bounds;
        Vector2 shove = side switch
        {
            GatePosition.right => new Vector2(gate.min.x - self.max.x, 0f),
            GatePosition.left => new Vector2(gate.max.x - self.min.x, 0f),
            GatePosition.top => new Vector2(0f, gate.min.y - self.max.y),
            _ => Vector2.zero,
        };
        hero.transform.Translate(shove, Space.World);
    }
}
