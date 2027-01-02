using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SilksongCoop.Net;
using SilksongCoop.Rules;
using UnityEngine;
using Mutator = SceneData.PersistentMutatorTypes;

namespace SilksongCoop.Game;

/// <summary>
/// One shared world in the host's save (D6, D21, D36a, D36b, D42). Both games diff their
/// <c>PlayerData</c> and <c>SceneData</c> twice a second and send what changed. The host merges the
/// friend's edits (integer counters as deltas, so rosaries and ammo add up) and sends back the result;
/// the friend adopts what the host sends. Loadout and per-player fields stay local (D20).
/// </summary>
internal sealed class WorldSync : Module
{
    private const float Interval = 0.5f;
    private const int FloodLimit = 200;
    private const float InventoryCheckInterval = 5f;

    private readonly Dictionary<string, FieldInfo> _fields = SyncedFields();
    private readonly Dictionary<string, Dictionary<string, JToken>> _baseline = [];
    private readonly Dictionary<SceneKey, SceneValue> _sceneBaseline = [];
    private readonly Queue<Action> _early = new();
    private readonly HashSet<string> _inventoryMismatch = [];
    private float _next;
    private float _nextInventoryCheck;
    private PlayerData? _playerData;
    private SceneData? _sceneData;
    private int _friendChangesThisTick;
    private bool _flooded;
    private bool _flushingSave;
    private bool _partnerSaving;
    private bool _applyingCrest;
    private (string Crest, bool MarkTemp, bool RemoveTools)? _pendingAutoEquip;

    public WorldSync(Coop coop)
        : base(coop) => coop.Rooms.Entered += OnRoomEntered;

    private enum SceneKind : byte
    {
        Bools,
        Ints,
        GeoRocks,
    }

    /// <summary>A baseline exists and diffs are being sent.</summary>
    public bool Running { get; private set; }

    private static JsonSerializer Json
    {
        get
        {
            SaveDataUtility.CreateJsonObjects();
            return SaveDataUtility._serializer;
        }
    }

    public override void Register(Session session)
    {
        session.On(MessageType.FieldChange, OnFieldChange);
        session.On(MessageType.SceneDataChange, OnSceneDataChange);
        session.On(MessageType.InventoryCheck, OnInventoryCheck);
        session.On(MessageType.SaveRequest, reader => OnSaveRequest(reader.Bool()));
        session.On(MessageType.TimePasses, _ => OnTimePasses());
        session.On(MessageType.CrestUnlocked, OnCrestUnlocked);
        session.On(MessageType.CrestSlotUnlocked, OnCrestSlotUnlocked);
        session.On(MessageType.CrestAutoEquipped, OnCrestAutoEquipped);
        session.On(MessageType.ToolEquipUpdated, OnToolEquipUpdated);
    }

    public override void Dispose() => Coop.Rooms.Entered -= OnRoomEntered;

    private bool DeferCrestSwitch
    {
        get
        {
            return Coop.Memories.InMemory
                || GameRefs.Manager is { } gm && gm.IsMemoryScene()
                || !GameRefs.HeroInControl;
        }
    }

    /// <summary>Any crest unlocked here unlocks for both players while equipped tools stay local.</summary>
    public void OnLocalCrestUnlocked(string crestName)
    {
        if (!_applyingCrest && Running && Coop.InCoop)
        {
            Session?.Send(MessageType.CrestUnlocked, w => w.String(crestName));
        }
    }

    /// <summary>Opening a crest slot (Memory Locket) unlocks the same slot for both players.</summary>
    public void OnLocalCrestSlotUnlocked(string crestName, int slotIndex)
    {
        if (!_applyingCrest && Running && Coop.InCoop)
        {
            Session?.Send(MessageType.CrestSlotUnlocked, w => w.String(crestName).Int(slotIndex));
        }
    }

    /// <summary>Forced, story, or newly acquired crests equip for the partner once out of a memory.</summary>
    public void OnLocalCrestAutoEquipped(string crestName, bool markTemp, bool removeTools)
    {
        if (_pendingAutoEquip is { } pending && pending.Crest == crestName)
        {
            _pendingAutoEquip = null;
        }
        if (!_applyingCrest && Running && Coop.InCoop)
        {
            Session?.Send(MessageType.CrestAutoEquipped, w =>
                w.String(crestName).Bool(markTemp).Bool(removeTools));
        }
    }

    public void OnLocalToolEquipUpdated(string oldTool, string newTool)
    {
        if (!_applyingCrest && Running && Coop.InCoop)
        {
            Session?.Send(MessageType.ToolEquipUpdated, w => w.String(oldTool).String(newTool));
        }
    }

    private void OnCrestUnlocked(PacketReader reader)
    {
        string crestName = reader.String();
        Deliver(() => UnlockCrest(crestName));
    }

    private void OnCrestSlotUnlocked(PacketReader reader)
    {
        string crestName = reader.String();
        int slotIndex = reader.Int();
        Deliver(() => UnlockCrestSlot(crestName, slotIndex));
    }

    private void OnCrestAutoEquipped(PacketReader reader)
    {
        string crestName = reader.String();
        bool markTemp = reader.Bool();
        bool removeTools = reader.Bool();
        Deliver(() => HandleCrestAutoEquipped(crestName, markTemp, removeTools));
    }

    private void OnToolEquipUpdated(PacketReader reader)
    {
        string oldTool = reader.String();
        string newTool = reader.String();
        Deliver(() => ApplyToolEquipUpdate(oldTool, newTool));
    }

    private void OnRoomEntered(string scene) => TryFlushPendingAutoEquip();

    private void TryFlushPendingAutoEquip()
    {
        if (_pendingAutoEquip is { } pending && !DeferCrestSwitch)
        {
            _pendingAutoEquip = null;
            ApplyAutoEquip(pending.Crest, pending.MarkTemp, pending.RemoveTools);
        }
    }

    private void UnlockCrest(string crestName)
    {
        if (!SameSave() || ToolItemManager.GetCrestByName(crestName) is not { IsUnlocked: false } crest)
        {
            return;
        }
        _applyingCrest = true;
        try
        {
            crest.Unlock();
        }
        finally
        {
            _applyingCrest = false;
        }
    }

    private void UnlockCrestSlot(string crestName, int slotIndex)
    {
        if (!SameSave() || slotIndex < 0)
        {
            return;
        }
        ToolCrestsData equips = PlayerData.instance.ToolEquips;
        ToolCrestsData.Data data = equips.GetData(crestName);
        data.Slots ??= [];
        while (data.Slots.Count <= slotIndex)
        {
            data.Slots.Add(default);
        }
        ToolCrestsData.SlotData slot = data.Slots[slotIndex];
        if (slot.IsUnlocked)
        {
            return;
        }
        slot.IsUnlocked = true;
        data.Slots[slotIndex] = slot;
        equips.SetData(crestName, data);
        ToolItemManager.IncrementVersion();
    }

    private void HandleCrestAutoEquipped(string crestName, bool markTemp, bool removeTools)
    {
        if (!SameSave())
        {
            return;
        }
        // Defer forced crest switches while this player is in a memory or mid-cutscene.
        if (DeferCrestSwitch)
        {
            _pendingAutoEquip = (crestName, markTemp, removeTools);
            Coop.Log.LogInfo($"deferred crest switch to '{crestName}' until free from memory/cutscene");
            return;
        }
        ApplyAutoEquip(crestName, markTemp, removeTools);
    }

    private void ApplyAutoEquip(string crestName, bool markTemp, bool removeTools)
    {
        if (!SameSave())
        {
            return;
        }
        PlayerData data = PlayerData.instance;
        if (string.IsNullOrEmpty(crestName))
        {
            bool forced = data.IsCurrentCrestTemp || IsHiddenCrest(data.CurrentCrestID);
            if (!forced)
            {
                return;
            }
            RunCrestChange(() => ToolItemManager.AutoEquip(null, false, false));
            return;
        }
        if (ToolItemManager.GetCrestByName(crestName) is not { } crest)
        {
            return;
        }
        if (WearingOrUpgraded(data.CurrentCrestID, crest))
        {
            return;
        }
        RunCrestChange(() =>
        {
            if (!crest.IsUnlocked)
            {
                crest.Unlock();
            }
            ToolItemManager.AutoEquip(crest, markTemp, removeTools);
        });
    }

    private void ApplyToolEquipUpdate(string oldToolName, string newToolName)
    {
        if (!SameSave() || ToolItemManager.GetToolByName(oldToolName) is not { } oldTool)
        {
            return;
        }
        RunCrestChange(() =>
        {
            if (string.IsNullOrEmpty(newToolName))
            {
                ToolItemManager.RemoveToolFromAllCrests(oldTool);
            }
            else if (ToolItemManager.GetToolByName(newToolName) is { } newTool)
            {
                ToolItemManager.ReplaceToolEquips(oldTool, newTool);
            }
        });
    }

    private void RunCrestChange(Action change)
    {
        _applyingCrest = true;
        try
        {
            change();
        }
        finally
        {
            _applyingCrest = false;
        }
    }

    private static bool IsHiddenCrest(string? crestId) =>
        !string.IsNullOrEmpty(crestId) && ToolItemManager.GetCrestByName(crestId) is { IsHidden: true };

    private static bool WearingOrUpgraded(string? currentId, ToolCrest target)
    {
        for (ToolCrest? c = target; c != null; c = c.upgradedVersion)
        {
            if (c.name == currentId)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 7.5 a: time passes (a death, a quit, the mist maze) in the host's game only, so the host's random
    /// rolls (Skull King invasion, crowds, pilgrim groups) are the shared ones. The friend asks for it.
    /// </summary>
    public bool RunsTimePasses()
    {
        if (!Running || !Coop.InCoop || Coop.IsHost)
        {
            return true;
        }
        Session?.Send(MessageType.TimePasses);
        return false;
    }

    private void OnTimePasses()
    {
        if (Coop.IsHost && Running && GameRefs.GameplayScene is not null && GameRefs.Manager is { } gm)
        {
            Coop.Log.LogInfo($"time passes for {Coop.Partner.Name}");
            gm.TimePasses();
        }
    }

    /// <summary>
    /// Friend side, 10.09: its game saved (a bench), which writes nothing here. Its edits go out first, so
    /// the host's save holds them, the bench's respawn point included, from any room (12.1 b).
    /// </summary>
    public void RequestHostSave()
    {
        if (!Running || !Coop.InCoop || Coop.IsHost || !SameSave())
        {
            return;
        }
        // 12.1 b: a save is a bench sit, and the last bench either player sat on is the shared respawn.
        Session?.Send(MessageType.SaveRequest, w => w.Bool(true));
        _flushingSave = true;
        try
        {
            foreach (string name in _fields.Keys)
            {
                SendFieldChanges(name);
            }
        }
        finally
        {
            _flushingSave = false;
        }
        SendSceneChanges();
        Session?.Send(MessageType.SaveRequest, w => w.Bool(false));
    }

    /// <summary>Host side: the edits between the two messages are the save's, from any room.</summary>
    private void OnSaveRequest(bool starts)
    {
        _partnerSaving = starts && Coop.IsHost;
        if (starts || !Coop.IsHost || GameRefs.GameplayScene is null || GameRefs.Manager is not { } gm)
        {
            return;
        }
        Coop.Log.LogInfo($"{Coop.Partner.Name} saved: saving the shared game");
        gm.SaveGame(null);
    }

    /// <summary>Takes the current save as the common starting point: the host at the save hand-off, the
    /// friend once the host's save is loaded.</summary>
    public void Begin()
    {
        _playerData = PlayerData.instance;
        _sceneData = SceneData.instance;
        _flooded = false;
        _baseline.Clear();
        foreach ((string name, FieldInfo field) in _fields)
        {
            _baseline[name] = Leaves(name, field);
        }
        _sceneBaseline.Clear();
        foreach ((SceneKey key, SceneValue value) in SceneEntries())
        {
            _sceneBaseline[key] = value;
        }
        Running = true;
        _next = Time.unscaledTime + Interval;
        while (_early.Count > 0)
        {
            _early.Dequeue()();
        }
    }

    public override void Update()
    {
        TryFlushPendingAutoEquip();
        if (!Running || !Coop.InCoop || Time.unscaledTime < _next)
        {
            return;
        }
        _next = Time.unscaledTime + Interval;
        _friendChangesThisTick = 0;
        if (!SameSave())
        {
            return;
        }
        if (GameRefs.GameplayScene is null)
        {
            // Menus and quit screens hold placeholder data; nothing there is progress.
            return;
        }
        foreach (string name in _fields.Keys)
        {
            SendFieldChanges(name);
        }
        SendSceneChanges();
        if (!Coop.IsHost && Time.unscaledTime >= _nextInventoryCheck)
        {
            _nextInventoryCheck = Time.unscaledTime + InventoryCheckInterval;
            SendInventoryCheck();
        }
    }

    /// <summary>Friend side: hashes of what it carries, so the host can catch a copy that drifted.</summary>
    private void SendInventoryCheck()
    {
        List<string> names = FieldRules.Inventory.Where(_fields.ContainsKey).ToList();
        Session?.Send(MessageType.InventoryCheck, w =>
        {
            w.Int(names.Count);
            foreach (string name in names)
            {
                w.String(name).Int(InventoryHash(name));
            }
        });
    }

    /// <summary>
    /// Host side: a field that differs on two checks in a row is not an edit still in flight; the host
    /// sends its whole value and the friend adopts it.
    /// </summary>
    private void OnInventoryCheck(PacketReader reader)
    {
        int count = reader.Int();
        for (int i = 0; i < count; i++)
        {
            string name = reader.String();
            int friendHash = reader.Int();
            bool differs = Running && _fields.ContainsKey(name) && InventoryHash(name) != friendHash;
            if (!differs)
            {
                _inventoryMismatch.Remove(name);
            }
            else if (!_inventoryMismatch.Add(name))
            {
                _inventoryMismatch.Remove(name);
                Coop.Log.LogWarning($"friend's {name} drifted from the host's; resending it whole");
                string whole = InventoryJson(name);
                Session?.Send(MessageType.FieldChange, w => w.String(name).String("").String(whole));
            }
        }
    }

    private int InventoryHash(string name) => Fnv.Hash(InventoryJson(name));

    private string InventoryJson(string name)
    {
        object? value = _fields[name].GetValue(PlayerData.instance);
        return value is null ? "" : JToken.FromObject(value, Json).ToString(Formatting.None);
    }

    public override void OnLeft()
    {
        Running = false;
        _early.Clear();
        _pendingAutoEquip = null;
    }

    /// <summary>
    /// The game replaces its save objects when it quits to the menu or loads another save. From then on
    /// nothing here is the shared world any more, and diffing it would report a full reset as edits.
    /// </summary>
    private bool SameSave()
    {
        bool same = ReferenceEquals(PlayerData._instance, _playerData)
            && ReferenceEquals(SceneData._instance, _sceneData);
        if (!same && Running)
        {
            Running = false;
            Coop.Log.LogWarning("save data was replaced; world sync stopped");
        }
        return same;
    }

    private static Dictionary<string, FieldInfo> SyncedFields()
    {
        const BindingFlags Instance = BindingFlags.Public | BindingFlags.Instance;
        return typeof(PlayerData).GetFields(Instance)
            .Where(field => !field.IsNotSerialized)
            .Where(field => FieldRules.Of(field.Name) is FieldScope.Shared or FieldScope.HostOwned)
            .ToDictionary(field => field.Name);
    }

    private static Dictionary<string, JToken> Leaves(string name, FieldInfo field)
    {
        object? value = field.GetValue(PlayerData.instance);
        JToken token = value is null ? JValue.CreateNull() : JToken.FromObject(value, Json);
        return JsonLeaves.Flatten(name, token);
    }

    private void SendFieldChanges(string name)
    {
        FieldInfo field = _fields[name];
        Dictionary<string, JToken> now = Leaves(name, field);
        List<LeafChange> changes = JsonLeaves.Diff(_baseline[name], now);
        if (changes.Count == 0)
        {
            return;
        }
        FieldScope scope = FieldRules.Of(name);
        bool together = Coop.Rooms.Together || _flushingSave;
        bool sends = Coop.IsHost ? FieldRules.HostSends(scope) : FieldRules.FriendSends(scope, together);
        if (!sends && scope == FieldScope.HostOwned && PlayerData.instance.atBench)
        {
            // The bench set its respawn and saves next; that save sends it (12.1 b).
            return;
        }
        bool hostGrants = !Coop.IsHost && Coop.Memories.HostGrants && ProgressGuard.IsGrowingNumber(name);
        if (!sends || hostGrants)
        {
            // D42: the friend's game alone never moves the host's respawn point; put the host's value back.
            // A shared memory's reward runs in both games: the host's Silk Heart is the one that counts.
            Restore(field, _baseline[name]);
            return;
        }
        _baseline[name] = now;
        foreach (LeafChange change in changes)
        {
            Session?.Send(MessageType.FieldChange, w => w
                .String(change.Path)
                .String(change.Old?.ToString(Formatting.None))
                .String(change.New?.ToString(Formatting.None)));
        }
    }

    private void OnFieldChange(PacketReader reader)
    {
        LeafChange change = new(reader.String(), Parse(reader.String()), Parse(reader.String()));
        if (Coop.IsHost && Flooded())
        {
            return;
        }
        Deliver(() => ApplyField(change));
    }

    /// <summary>Hundreds of edits at once are a reset, not play; the host stops listening.</summary>
    private bool Flooded()
    {
        if (!_flooded && ++_friendChangesThisTick > FloodLimit)
        {
            _flooded = true;
            Coop.Log.LogError("friend sent a burst of save changes; ignoring its changes this session");
            Coop.Hints.Show("Partner's save changes ignored (looked like a reset)", 8f);
        }
        return _flooded;
    }

    /// <summary>The friend keeps what the host sent while its copy of the save was still loading.</summary>
    private void Deliver(Action apply)
    {
        if (Running)
        {
            apply();
        }
        else if (!Coop.IsHost)
        {
            _early.Enqueue(apply);
        }
    }

    private void ApplyField(LeafChange change)
    {
        string path = change.Path;
        string name = JsonLeaves.RootOf(path);
        if (!SameSave() || !_fields.TryGetValue(name, out FieldInfo? field))
        {
            return;
        }
        FieldScope scope = FieldRules.Of(name);
        if (Coop.IsHost && !FieldRules.FriendSends(scope, Coop.Rooms.Together || _partnerSaving))
        {
            return;
        }
        if (!Coop.IsHost)
        {
            // Our own unsent edit of this field goes out first, so the host can merge it.
            SendFieldChanges(name);
        }
        if (path == name && change.New is null)
        {
            return;
        }
        object? current = field.GetValue(PlayerData.instance);
        JToken? token = current is null ? null : JToken.FromObject(current, Json);
        bool wholeField = path == name;
        if (Coop.IsHost && wholeField && !ProgressGuard.Allows(name, token, change.New))
        {
            Coop.Log.LogWarning($"ignored friend change that undoes progress: {name} -> {change.New}");
            return;
        }
        if (Coop.IsHost && wholeField)
        {
            change = change with { New = ProgressGuard.Merge(name, token, change.New!) };
        }
        JToken? merged = JsonLeaves.Apply(token, change, additive: Coop.IsHost);
        field.SetValue(PlayerData.instance, merged?.ToObject(field.FieldType, Json));
        if (name == nameof(PlayerData.HasBoundCrestUpgrader) && PlayerData.instance.HasBoundCrestUpgrader)
        {
            UnlockCrest("Hunter_v2");
            UnlockCrest("Hunter_v3");
        }
        if (name == nameof(PlayerData.Collectables))
        {
            GameRefs.Hero?.SetupDeliveryItems();
            EventRegister.SendEvent(EventRegisterEvents.DeliveryHudRefresh);
        }
        RefreshInventory();
        ShowCurrency(name, field);
        if (!Coop.IsHost)
        {
            // The host's value is the agreed one; the host itself re-sends its merged result instead.
            _baseline[name] = Leaves(name, field);
        }
    }

    /// <summary>The HUD counter only learns of the game's own pickups; it shows the partner's too.</summary>
    /// <summary>The inventory panes cache their lists and rebuild only when these versions move.</summary>
    private static void RefreshInventory()
    {
        CollectableItemManager.IncrementVersion();
        ToolItemManager.IncrementVersion();
        QuestManager.IncrementVersion();
    }

    private static void ShowCurrency(string name, FieldInfo field)
    {
        CurrencyType? type = name switch
        {
            nameof(PlayerData.geo) => CurrencyType.Money,
            nameof(PlayerData.ShellShards) => CurrencyType.Shard,
            _ => null,
        };
        if (type is { } currency && field.GetValue(PlayerData.instance) is int amount)
        {
            CurrencyCounter.ToValue(amount, currency);
        }
    }

    private static void Restore(FieldInfo field, Dictionary<string, JToken> leaves)
    {
        if (leaves.TryGetValue(field.Name, out JToken? whole))
        {
            field.SetValue(PlayerData.instance, whole.ToObject(field.FieldType, Json));
        }
    }

    private static JToken? Parse(string json) => json.Length == 0 ? null : JToken.Parse(json);

    private void SendSceneChanges()
    {
        foreach ((SceneKey key, SceneValue value) in SceneEntries())
        {
            if (_sceneBaseline.TryGetValue(key, out SceneValue known) && known.Equals(value))
            {
                continue;
            }
            _sceneBaseline[key] = value;
            Session?.Send(MessageType.SceneDataChange, w => w
                .Byte((byte)key.Kind)
                .String(key.Scene)
                .String(key.Id)
                .Int(value.Value)
                .Bool(value.SemiPersistent)
                .Byte((byte)value.Mutator));
        }
    }

    private void OnSceneDataChange(PacketReader reader)
    {
        SceneKey key = new((SceneKind)reader.Byte(), reader.String(), reader.String());
        SceneValue value = new(reader.Int(), reader.Bool(), (Mutator)reader.Byte());
        Deliver(() => ApplySceneData(key, value));
    }

    private void ApplySceneData(SceneKey key, SceneValue value)
    {
        if (!SameSave())
        {
            return;
        }
        _sceneBaseline[key] = value;
        SceneData data = SceneData.instance;
        if (key.Kind == SceneKind.Bools)
        {
            data.persistentBools.SetValue(Item(key, value.Value != 0, value));
        }
        else
        {
            SceneData.PersistentIntCollection ints = data.persistentInts;
            if (key.Kind == SceneKind.GeoRocks)
            {
                ints = data.geoRocks;
            }
            ints.SetValue(Item(key, value.Value, value));
        }
    }

    private static PersistentItemData<T> Item<T>(SceneKey key, T stored, SceneValue value)
    {
        return new PersistentItemData<T>
        {
            SceneName = key.Scene,
            ID = key.Id,
            Value = stored,
            IsSemiPersistent = value.SemiPersistent,
            Mutator = value.Mutator,
        };
    }

    private static IEnumerable<(SceneKey Key, SceneValue Value)> SceneEntries()
    {
        SceneData data = SceneData.instance;
        foreach (var entry in Entries(SceneKind.Bools, data.persistentBools.scenes, value => value ? 1 : 0))
        {
            yield return entry;
        }
        foreach (var entry in Entries(SceneKind.Ints, data.persistentInts.scenes, value => value))
        {
            yield return entry;
        }
        foreach (var entry in Entries(SceneKind.GeoRocks, data.geoRocks.scenes, value => value))
        {
            yield return entry;
        }
    }

    private static IEnumerable<(SceneKey Key, SceneValue Value)> Entries<T>(
        SceneKind kind,
        Dictionary<string, Dictionary<string, PersistentItemData<T>>> scenes,
        Func<T, int> number
    )
    {
        foreach (KeyValuePair<string, Dictionary<string, PersistentItemData<T>>> scene in scenes)
        {
            foreach (KeyValuePair<string, PersistentItemData<T>> item in scene.Value)
            {
                PersistentItemData<T> data = item.Value;
                SceneValue value = new(number(data.Value), data.IsSemiPersistent, data.Mutator);
                yield return (new SceneKey(kind, scene.Key, item.Key), value);
            }
        }
    }

    private readonly record struct SceneKey(SceneKind Kind, string Scene, string Id);

    private readonly record struct SceneValue(int Value, bool SemiPersistent, Mutator Mutator);
}
