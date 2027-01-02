using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using SilksongCoop.Net;
using UnityEngine;

namespace SilksongCoop.Game;

/// <summary>
/// Pressure plates, carriages (<c>ManualLift</c>) and multi-stop lifts (<c>LiftControl</c>): plates and
/// inside triggers only feel the local hero. A plate pressed in either game drops in the partner's too, a
/// carriage button counts while either player stands on it, and a lift's stop and unlock stay matched
/// without hijacking the partner's camera.
/// </summary>
internal sealed class PlateSync : Module
{
    private const float ReindexCooldown = 1f;
    private const float GlideAcceleration = 60f;
    private const float GlideMaxSpeed = 25f;

    private static readonly ConditionalWeakTable<LiftControl, StrongBox<(float Y, int Frame)>> CallOrigins =
        new();

    private readonly Dictionary<int, PressurePlateBase> _plates = [];
    private readonly Dictionary<int, LiftControl> _lifts = [];
    private readonly HashSet<int> _remoteDrops = [];
    private readonly List<Carriage> _carriages = [];
    private float _lastIndex = -ReindexCooldown;
    private bool _applyingLift;

    public PlateSync(Coop coop)
        : base(coop) => coop.Rooms.Entered += OnEntered;

    public override void Register(Session session)
    {
        session.On(MessageType.PlatePressed, OnPlatePressed);
        session.On(MessageType.LiftButton, OnLiftButton);
        session.On(MessageType.LiftMove, OnLiftMove);
    }

    public override void Update()
    {
        if (!Coop.Rooms.PartnerHere)
        {
            _carriages.ForEach(carriage => carriage.ReleasePartner());
        }
    }

    public override void Dispose()
    {
        Coop.Rooms.Entered -= OnEntered;
        Unhook();
    }

    /// <summary>A plate finished dropping here; one the partner pressed is not sent back.</summary>
    public void OnLocalPress(PressurePlateBase plate)
    {
        int id = EnemySync.IdOf(plate.gameObject);
        if (_remoteDrops.Remove(id) || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(plate.gameObject.scene))
        {
            return;
        }
        Session?.Send(MessageType.PlatePressed, w => w.Int(Coop.Rooms.CurrentHash).Int(id));
    }

    public void OnLocalLiftMove(LiftControl lift, int stopIndex, bool fromCallPlate)
    {
        if (_applyingLift || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(lift.gameObject.scene))
        {
            return;
        }
        SendLifts(true, [(EnemySync.IdOf(lift.gameObject), lift.isUnlocked, stopIndex, fromCallPlate)]);
    }

    public void OnLocalLiftUnlock(LiftControl lift)
    {
        if (_applyingLift || !Coop.Rooms.PartnerHere || !Coop.Rooms.Holds(lift.gameObject.scene))
        {
            return;
        }
        SendLifts(true, [(EnemySync.IdOf(lift.gameObject), true, lift.currentStop, false)]);
    }

    /// <summary>Called by the game that was in the room first when the partner arrives.</summary>
    public void SendSnapshot()
    {
        Reindex(force: true);
        List<(int Id, bool Unlocked, int Stop, bool FromCall)> lifts = _lifts
            .Where(pair => pair.Value)
            .Select(pair => (pair.Key, pair.Value.isUnlocked, pair.Value.currentStop, false))
            .ToList();
        if (lifts.Count > 0)
        {
            SendLifts(false, lifts);
        }
    }

    private void SendLifts(bool live, List<(int Id, bool Unlocked, int Stop, bool FromCall)> lifts)
    {
        int room = Coop.Rooms.CurrentHash;
        Session?.Send(MessageType.LiftMove, w =>
        {
            w.Int(room).Bool(live).Int(lifts.Count);
            foreach ((int id, bool unlocked, int stop, bool fromCall) in lifts)
            {
                w.Int(id).Bool(unlocked).Int(stop).Bool(fromCall);
            }
        });
    }

    private void OnPlatePressed(PacketReader reader)
    {
        bool forThisRoom = reader.Int() == Coop.Rooms.CurrentHash;
        int id = reader.Int();
        if (forThisRoom && Find(id) is { } plate && plate.col.enabled)
        {
            _remoteDrops.Add(id);
            plate.StartDrop(force: true);
        }
    }

    private void OnLiftButton(PacketReader reader)
    {
        bool forThisRoom = reader.Int() == Coop.Rooms.CurrentHash;
        int id = reader.Int();
        bool right = reader.Bool();
        bool pressed = reader.Bool();
        Carriage? carriage = _carriages.Find(each => each.Id == id);
        if (forThisRoom && carriage is not null)
        {
            carriage.SetPartner(right, pressed);
        }
    }

    private void OnLiftMove(PacketReader reader)
    {
        bool forThisRoom = reader.Int() == Coop.Rooms.CurrentHash;
        bool live = reader.Bool();
        int count = reader.Int();
        for (int i = 0; i < count; i++)
        {
            int id = reader.Int();
            bool unlocked = reader.Bool();
            int stop = reader.Int();
            bool fromCall = reader.Bool();
            if (forThisRoom && FindLift(id) is { } lift)
            {
                ApplyLift(lift, live, unlocked, stop, fromCall);
            }
        }
    }

    private void ApplyLift(LiftControl lift, bool live, bool unlocked, int stop, bool fromCall)
    {
        _applyingLift = true;
        try
        {
            bool validStop = lift.stops is not null && stop >= 0 && stop < lift.stops.Length;
            if (!live)
            {
                if (unlocked && !lift.isUnlocked)
                {
                    lift.SetUnlocked(true);
                }
                if (validStop && lift.currentStop != stop)
                {
                    lift.StopMoving();
                    lift.overridingDefaultStop = false;
                    lift.currentStop = stop;
                    lift.SetInitialPos();
                }
                return;
            }
            if (unlocked && !lift.isUnlocked)
            {
                lift.Unlock();
            }
            if (validStop && lift.currentStop != stop)
            {
                if (fromCall && lift.stops![stop].CallTeleportPoint.IsEnabled)
                {
                    RecordLiftOrigin(lift);
                    lift.transform.SetPositionY(lift.stops[stop].CallTeleportPoint.Value);
                }
                lift.MoveToStop(stop, isControllingCamera: false);
            }
        }
        finally
        {
            _applyingLift = false;
        }
    }

    /// <summary>Captures a lift's Y before a call plate snaps it to CallTeleportPoint.</summary>
    public static void RecordLiftOrigin(LiftControl lift) =>
        CallOrigins.GetOrCreateValue(lift).Value = (lift.transform.position.y, Time.frameCount);

    /// <summary>Replaces a call-plate snap with a fast smooth glide so riders stay on the lift.</summary>
    public static IEnumerator SmoothCallGlide(LiftControl lift, IEnumerator then)
    {
        if (!CallOrigins.TryGetValue(lift, out StrongBox<(float Y, int Frame)>? origin)
            || origin.Value.Frame != Time.frameCount)
        {
            return then;
        }
        float fromY = origin.Value.Y;
        float toY = lift.transform.position.y;
        return Mathf.Abs(toY - fromY) > 0.1f ? GlideThenMove(lift, fromY, toY, then) : then;
    }

    private static IEnumerator GlideThenMove(LiftControl lift, float fromY, float toY, IEnumerator then)
    {
        Transform body = lift.transform;
        body.SetPositionY(fromY);
        float speed = 0f;
        while (lift && !Mathf.Approximately(body.position.y, toY))
        {
            speed = Mathf.Min(speed + GlideAcceleration * Time.deltaTime, GlideMaxSpeed);
            body.SetPositionY(Mathf.MoveTowards(body.position.y, toY, speed * Time.deltaTime));
            lift.PositionUpdated();
            yield return null;
        }
        while (then.MoveNext())
        {
            yield return then.Current;
        }
    }

    private void OnEntered(string scene)
    {
        _plates.Clear();
        _lifts.Clear();
        _remoteDrops.Clear();
        _lastIndex = -ReindexCooldown;
        Unhook();
        var lifts = UnityEngine.Object.FindObjectsByType<ManualLift>(FindObjectsSortMode.None);
        foreach (ManualLift lift in lifts)
        {
            if (Coop.Rooms.Holds(lift.gameObject.scene))
            {
                _carriages.Add(new Carriage(lift, SendButton));
            }
        }
    }

    private void SendButton(Carriage carriage, bool right, bool pressed)
    {
        if (Coop.Rooms.PartnerHere)
        {
            int room = Coop.Rooms.CurrentHash;
            int id = carriage.Id;
            Session?.Send(MessageType.LiftButton, w => w.Int(room).Int(id).Bool(right).Bool(pressed));
        }
    }

    private void Unhook()
    {
        _carriages.ForEach(carriage => carriage.Unhook());
        _carriages.Clear();
    }

    private PressurePlateBase? Find(int id)
    {
        if (!_plates.TryGetValue(id, out PressurePlateBase? plate) || !plate)
        {
            Reindex(force: false);
            _plates.TryGetValue(id, out plate);
        }
        return plate ? plate : null;
    }

    private LiftControl? FindLift(int id)
    {
        if (!_lifts.TryGetValue(id, out LiftControl? lift) || !lift)
        {
            Reindex(force: false);
            _lifts.TryGetValue(id, out lift);
        }
        return lift ? lift : null;
    }

    private void Reindex(bool force)
    {
        if ((!force && Time.unscaledTime - _lastIndex < ReindexCooldown) || Coop.Rooms.Current is null)
        {
            return;
        }
        _lastIndex = Time.unscaledTime;
        var plates = UnityEngine.Object.FindObjectsByType<PressurePlateBase>(FindObjectsSortMode.None);
        foreach (PressurePlateBase plate in plates)
        {
            if (Coop.Rooms.Holds(plate.gameObject.scene))
            {
                _plates[EnemySync.IdOf(plate.gameObject)] = plate;
            }
        }
        var lifts = UnityEngine.Object.FindObjectsByType<LiftControl>(FindObjectsSortMode.None);
        foreach (LiftControl lift in lifts)
        {
            if (Coop.Rooms.Holds(lift.gameObject.scene))
            {
                _lifts[EnemySync.IdOf(lift.gameObject)] = lift;
            }
        }
    }

    /// <summary>One carriage: its buttons count as pressed while either player stands on them.</summary>
    private sealed class Carriage
    {
        private readonly ManualLift _lift;
        private readonly Action<bool> _onLeft;
        private readonly Action<bool> _onRight;
        private bool _partnerLeft;
        private bool _partnerRight;

        public Carriage(ManualLift lift, Action<Carriage, bool, bool> send)
        {
            _lift = lift;
            Id = EnemySync.IdOf(lift.gameObject);
            // Added after the lift's own handlers, so these run last and see the local press already set.
            _onLeft = pressed =>
            {
                send(this, false, pressed);
                Apply();
            };
            _onRight = pressed =>
            {
                send(this, true, pressed);
                Apply();
            };
            if (lift.buttonLeft)
            {
                lift.buttonLeft.DepressedChange += _onLeft;
            }
            if (lift.buttonRight)
            {
                lift.buttonRight.DepressedChange += _onRight;
            }
        }

        public int Id { get; }

        public void SetPartner(bool right, bool pressed)
        {
            if (right)
            {
                _partnerRight = pressed;
            }
            else
            {
                _partnerLeft = pressed;
            }
            Apply();
        }

        public void ReleasePartner()
        {
            if (_partnerLeft || _partnerRight)
            {
                _partnerLeft = _partnerRight = false;
                Apply();
            }
        }

        public void Unhook()
        {
            if (_lift && _lift.buttonLeft)
            {
                _lift.buttonLeft.DepressedChange -= _onLeft;
            }
            if (_lift && _lift.buttonRight)
            {
                _lift.buttonRight.DepressedChange -= _onRight;
            }
        }

        private void Apply()
        {
            if (!_lift)
            {
                return;
            }
            _lift.isLeftPressed = _partnerLeft || (_lift.buttonLeft && _lift.buttonLeft.IsDepressed);
            _lift.isRightPressed = _partnerRight || (_lift.buttonRight && _lift.buttonRight.IsDepressed);
            _lift.UpdateDirection(overrideCall: true);
        }
    }
}
