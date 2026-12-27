using System.Collections.Generic;
using System.Linq;
using GlobalSettings;
using HutongGames.PlayMaker;
using SilksongCoop.Net;
using SilksongCoop.Rules;
using UnityEngine;

namespace SilksongCoop.Game;

/// <summary>
/// One pickup per world (9.2): a drop or placed item exists in both games, and whoever takes it first
/// removes the partner's nearest copy. Drops fly out randomly in each game, so copies match by item and
/// distance, not by exact position. Dropped rosaries and shards are not matched: they land differently in
/// each game, so each player collects their own (doubled loot, accepted). Placed ones (saved) stay one-take.
/// </summary>
internal sealed class PickupSync : Module
{
    private const float MatchRadius = 8f;

    /// <summary>FSM pickups the local hero took: a partner's claim must not cut the cutscene.</summary>
    private readonly HashSet<Fsm> _taken = [];

    private readonly HashSet<GenericPickup> _kneelingGeneric = [];
    private readonly HashSet<GenericPickup> _cancelledGeneric = [];
    private readonly HashSet<string> _takenGeneric = [];
    private readonly Dictionary<int, CorpseItems> _mirrorCorpses = [];
    private readonly Dictionary<int, List<(int Group, int Drop)>> _pendingLoot = [];
    private readonly HashSet<int> _activatedCorpses = [];

    public PickupSync(Coop coop)
        : base(coop) => coop.Rooms.Entered += OnEntered;

    private enum Kind : byte
    {
        Item,
        Fsm,
        PlacedCurrency,
        Generic,
    }

    public override void Register(Session session)
    {
        session.On(MessageType.PickupTaken, OnTaken);
        session.On(MessageType.CorpseLoot, OnCorpseLoot);
    }

    public override void Dispose() => Coop.Rooms.Entered -= OnEntered;

    public void OnLocalItem(CollectableItemPickup pickup) =>
        Report(Kind.Item, ItemKey(pickup), pickup.transform.position);

    public void OnLocalGeneric(GenericPickup pickup)
    {
        _kneelingGeneric.Add(pickup);
        Report(Kind.Generic, GenericKey(pickup), pickup.transform.position);
    }

    public bool ShouldCancelGeneric(GenericPickup pickup)
    {
        _kneelingGeneric.Remove(pickup);
        return _cancelledGeneric.Remove(pickup);
    }

    public void OnCorpseStart(CorpseItems corpse)
    {
        if (!Coop.InCoop || !Coop.Rooms.Holds(corpse.gameObject.scene)
            || corpse.itemPickupGroups is not { Count: > 0 })
        {
            return;
        }
        int id = EnemySync.IdOf(corpse.gameObject);
        if (Coop.Rooms.LocalOwns)
        {
            if (!Coop.Rooms.PartnerHere)
            {
                return;
            }
            List<(int Group, int Drop)> entries = LootIndices(corpse);
            int room = Coop.Rooms.CurrentHash;
            Session?.Send(MessageType.CorpseLoot, w =>
            {
                w.Int(room).Int(id).Int(entries.Count);
                entries.ForEach(entry => w.Int(entry.Group).Int(entry.Drop));
            });
            return;
        }
        _mirrorCorpses[id] = corpse;
        if (_pendingLoot.Remove(id, out List<(int Group, int Drop)>? pending))
        {
            ApplyCorpseLoot(corpse, id, pending);
        }
    }

    public void OnCorpseActivated(CorpseItems corpse)
    {
        if (Coop.InCoop && !Coop.Rooms.LocalOwns && corpse.itemPickupGroups is { Count: > 0 })
        {
            _activatedCorpses.Add(EnemySync.IdOf(corpse.gameObject));
        }
    }

    public void OnLocalCurrency(CurrencyObjectBase currency)
    {
        if (currency.persistent)
        {
            Report(Kind.PlacedCurrency, PlacedKey(currency), currency.transform.position);
        }
    }

    /// <summary>An FSM pickup (Mossberry, silk spool) was taken here; the shared save gives both.</summary>
    public void OnSwitch(Fsm fsm, FsmState toState)
    {
        GameObject go = fsm.GameObject;
        if (go && SyncedObjects.FsmPickupTaken(go.name, fsm.Name, toState.Name) is { } key)
        {
            _taken.Add(fsm);
            Report(Kind.Fsm, key, go.transform.position);
        }
    }

    private void OnEntered(string scene)
    {
        _taken.Clear();
        _kneelingGeneric.Clear();
        _cancelledGeneric.Clear();
        _takenGeneric.Clear();
        _mirrorCorpses.Clear();
        _pendingLoot.Clear();
        _activatedCorpses.Clear();
    }

    private void Report(Kind kind, string key, Vector2 at)
    {
        if (Coop.Rooms.PartnerHere && Coop.Rooms.Current is { } scene)
        {
            Session?.Send(MessageType.PickupTaken, w => w
                .Byte((byte)kind)
                .String(scene)
                .String(key)
                .Float(at.x)
                .Float(at.y));
        }
    }

    private void OnTaken(PacketReader reader)
    {
        Kind kind = (Kind)reader.Byte();
        string scene = reader.String();
        string key = reader.String();
        Vector2 at = new(reader.Float(), reader.Float());
        if (scene != Coop.Rooms.Current)
        {
            return;
        }
        if (kind == Kind.Item)
        {
            CollectableItemPickup? copy = Nearest<CollectableItemPickup>(
                at, p => !p.activatedRead && ItemKey(p) == key);
            RemoveItem(copy, key);
        }
        else if (kind == Kind.PlacedCurrency)
        {
            Object.FindObjectsByType<CurrencyObjectBase>(FindObjectsSortMode.None)
                .FirstOrDefault(c => c.persistent && !c.activated && PlacedKey(c) == key)
                ?.Disable(0f);
        }
        else if (kind == Kind.Generic)
        {
            _takenGeneric.Add(key);
            GenericPickup? copy = Object.FindObjectsByType<GenericPickup>(FindObjectsSortMode.None)
                .FirstOrDefault(p => !p.activated && GenericKey(p) == key);
            RemoveGeneric(copy, key);
        }
        else if (kind == Kind.Fsm
            && Nearest<PlayMakerFSM>(at, f => SyncedObjects.IsFsmPickup(f.name, f.FsmName, key)) is { } fsm
            && !_taken.Contains(fsm.Fsm))
        {
            if (fsm.GetComponent<PersistentBoolItem>() is { } saved)
            {
                PersistentSync.Set(saved, true);
            }
            fsm.gameObject.SetActive(false);
            Coop.Log.LogInfo($"partner took {key}; removed our copy");
        }
    }

    /// <summary>Both kneeling for one item at once: the host keeps it, the friend's pickup stops.</summary>
    private void RemoveItem(CollectableItemPickup? pickup, string key)
    {
        if (pickup is null)
        {
            return;
        }
        if (pickup.pickupRoutine != null)
        {
            if (Coop.IsHost)
            {
                return;
            }
            pickup.CancelPickup();
        }
        pickup.activatedRead = true;
        pickup.gameObject.SetActive(false);
        Coop.Log.LogInfo($"partner took {key}; removed our copy");
    }

    private static T? Nearest<T>(Vector2 at, System.Func<T, bool> matches)
        where T : MonoBehaviour
    {
        return Object.FindObjectsByType<T>(FindObjectsSortMode.None)
            .Where(found => found.isActiveAndEnabled && matches(found))
            .Select(found => (Found: found, Distance: Vector2.Distance(at, found.transform.position)))
            .Where(entry => entry.Distance <= MatchRadius)
            .OrderBy(entry => entry.Distance)
            .Select(entry => entry.Found)
            .FirstOrDefault();
    }

    private static string ItemKey(CollectableItemPickup pickup)
    {
        if (pickup.item)
        {
            return pickup.item.name;
        }
        return string.IsNullOrEmpty(pickup.playerDataBool) ? pickup.name : pickup.playerDataBool;
    }

    private static string PlacedKey(CurrencyObjectBase coin) => EnemySync.IdOf(coin.gameObject).ToString();

    private static string GenericKey(GenericPickup pickup)
    {
        CorpseItems? corpse = pickup.GetComponentInParent<CorpseItems>();
        GameObject target = corpse ? corpse!.gameObject : pickup.gameObject;
        return EnemySync.IdOf(target).ToString();
    }

    /// <summary>Both kneeling for one generic pickup: host keeps it, friend finishes without grant.</summary>
    private void RemoveGeneric(GenericPickup? pickup, string key)
    {
        if (pickup is null)
        {
            return;
        }
        if (_kneelingGeneric.Contains(pickup))
        {
            if (Coop.IsHost)
            {
                return;
            }
            _cancelledGeneric.Add(pickup);
        }
        pickup.SetActive(false, isInstant: true);
        pickup.activated = true;
        if (pickup.GetComponentInParent<QuestRewardHolder>() is { } holder)
        {
            if (holder.animator)
            {
                holder.animator.Play(QuestRewardHolder._emptyAnim);
            }
            holder.disableOnPickup.SetAllActive(false);
        }
        Coop.Log.LogInfo($"partner took {key}; removed our copy");
    }

    private void OnCorpseLoot(PacketReader reader)
    {
        int room = reader.Int();
        int id = reader.Int();
        int count = reader.Int();
        List<(int Group, int Drop)> entries = [];
        for (int i = 0; i < count; i++)
        {
            entries.Add((reader.Int(), reader.Int()));
        }
        if (room != Coop.Rooms.CurrentHash || Coop.Rooms.LocalOwns)
        {
            return;
        }
        if (_mirrorCorpses.TryGetValue(id, out CorpseItems? corpse) && corpse)
        {
            ApplyCorpseLoot(corpse, id, entries);
        }
        else
        {
            _pendingLoot[id] = entries;
        }
    }

    private void ApplyCorpseLoot(CorpseItems corpse, int id, List<(int Group, int Drop)> entries)
    {
        if (corpse.pickupObject && corpse.pickupObject.activated)
        {
            return;
        }
        List<CorpseItems.ItemPickupSingle> rebuilt = [];
        if (!_takenGeneric.Contains(id.ToString()))
        {
            foreach ((int groupIndex, int dropIndex) in entries)
            {
                if (groupIndex < 0 || groupIndex >= corpse.itemPickupGroups.Count)
                {
                    continue;
                }
                List<CorpseItems.ItemPickupProbability> drops = corpse.itemPickupGroups[groupIndex].Drops;
                if (dropIndex < 0 || dropIndex >= drops.Count || !drops[dropIndex].Item)
                {
                    continue;
                }
                rebuilt.Add(new CorpseItems.ItemPickupSingle
                {
                    Item = drops[dropIndex].Item,
                    PlayAnimOnPickup = drops[dropIndex].PlayAnimOnPickup,
                });
            }
        }
        corpse.pickupItems = rebuilt;
        if (rebuilt.Count == 0)
        {
            if (corpse.pickupObject)
            {
                corpse.pickupObject.SetActive(false, isInstant: true);
                Object.Destroy(corpse.pickupObject.gameObject);
                corpse.pickupObject = null;
            }
            if (corpse.pickupEffect)
            {
                Object.Destroy(corpse.pickupEffect);
                corpse.pickupEffect = null;
            }
            return;
        }
        if (!corpse.pickupObject)
        {
            corpse.pickupObject = Object.Instantiate(Gameplay.GenericPickupPrefab, corpse.transform);
            corpse.pickupObject.transform.localPosition = corpse.genericPickupOffset;
            corpse.pickupObject.SetActive(false, isInstant: true);
            corpse.pickupObject.PickupAction += corpse.DoPickupItems;
            if (corpse.extraPickupEffectPrefab && !corpse.pickupEffect)
            {
                corpse.pickupEffect = Object.Instantiate(corpse.extraPickupEffectPrefab, corpse.transform);
                corpse.pickupEffect.transform.localPosition = corpse.genericPickupOffset;
                corpse.pickupEffect.SetActive(false);
            }
        }
        if (_activatedCorpses.Contains(id))
        {
            corpse.ActivatePickup();
        }
    }

    private static List<(int Group, int Drop)> LootIndices(CorpseItems corpse)
    {
        List<(int Group, int Drop)> indices = [];
        if (corpse.pickupItems is not { Count: > 0 })
        {
            return indices;
        }
        foreach (CorpseItems.ItemPickupSingle single in corpse.pickupItems)
        {
            if (FindDrop(corpse, single) is { } found)
            {
                indices.Add(found);
            }
        }
        return indices;
    }

    private static (int Group, int Drop)? FindDrop(
        CorpseItems corpse,
        CorpseItems.ItemPickupSingle single)
    {
        for (int g = 0; g < corpse.itemPickupGroups.Count; g++)
        {
            List<CorpseItems.ItemPickupProbability> drops = corpse.itemPickupGroups[g].Drops;
            for (int d = 0; d < drops.Count; d++)
            {
                if (drops[d].Item == single.Item && drops[d].PlayAnimOnPickup == single.PlayAnimOnPickup)
                {
                    return (g, d);
                }
            }
        }
        return null;
    }
}
