using System.Collections.Generic;
using HutongGames.PlayMaker;
using SilksongCoop.Net;
using UnityEngine;

namespace SilksongCoop.Game;

/// <summary>
/// Thrown tools run for real on both games (D45): the thrower sends which tool left the hand and how, the
/// partner spawns the same prefab from the game's pool, so its FSM, particles, explosion and materials are
/// the game's own. The copy, and everything it spawns, does no damage there; only the thrower's tool hits.
/// </summary>
internal sealed class ToolReplicas : Module
{
    private const string ToolPrefix = "Tool ";
    private const string ToolFsm = "Tool Attacks";

    // Copies of the partner's tools and what they spawned: harmless here.
    private static readonly HashSet<GameObject> Replicas = [];
    private static readonly Dictionary<GameObject, int> ReplicaThrowNums = [];
    private static readonly Dictionary<GameObject, int> ReplicaRemoteSeqs = [];

    // This player's tools and what they spawned: shown on the partner's side by its own copy.
    private static readonly HashSet<GameObject> Own = [];
    private static readonly List<(GameObject Tool, string Prefab, int ThrowSeq)> Thrown = [];
    private static bool _inThrow;
    private static bool _spawningReplica;
    private static int? _spawnThrowNum;
    private readonly Dictionary<(ToolItem Tool, int RemoteSeq), int> _remoteThrowNums = [];
    private readonly HashSet<string> _logged = [];

    public ToolReplicas(Coop coop)
        : base(coop) => coop.Rooms.Entered += OnRoomEntered;

    public override void Dispose() => Coop.Rooms.Entered -= OnRoomEntered;

    private void OnRoomEntered(string scene) => _remoteThrowNums.Clear();

    public override void Register(Session session) => session.On(MessageType.ToolThrown, OnThrown);

    /// <summary>Sent a frame after the spawn, once the game has set the tool's velocity and scale.</summary>
    public override void LateUpdate()
    {
        foreach ((GameObject tool, string prefab, int throwSeq) in Thrown)
        {
            if (tool && tool.activeInHierarchy && Coop.Rooms.PartnerHere)
            {
                Send(tool, prefab, throwSeq);
            }
        }
        Thrown.Clear();
        Replicas.RemoveWhere(go => !go || !go.activeInHierarchy);
        Own.RemoveWhere(go => !go || !go.activeInHierarchy);
        foreach (GameObject dead in ReplicaThrowNums.Keys)
        {
            if (!dead || !dead.activeInHierarchy)
            {
                _deadThrows.Add(dead!);
            }
        }
        if (_deadThrows.Count > 0)
        {
            _deadThrows.ForEach(dead => ReplicaThrowNums.Remove(dead));
            _deadThrows.Clear();
        }
        foreach (GameObject dead in ReplicaRemoteSeqs.Keys)
        {
            if (!dead || !dead.activeInHierarchy)
            {
                _deadThrows.Add(dead!);
            }
        }
        if (_deadThrows.Count > 0)
        {
            _deadThrows.ForEach(dead => ReplicaRemoteSeqs.Remove(dead));
            _deadThrows.Clear();
        }
    }

    private readonly List<GameObject> _deadThrows = [];

    public override void OnLeft()
    {
        Thrown.Clear();
        _remoteThrowNums.Clear();
    }

    public static void BeginThrow() => _inThrow = true;

    public static void EndThrow() => _inThrow = false;

    /// <summary>Pool spawns: replicas inherit harmlessness and throw number, own tools report.</summary>
    public static void OnSpawned(GameObject prefab, GameObject spawned)
    {
        if (_spawningReplica)
        {
            Replicas.Add(spawned);
            if (_spawnThrowNum is { } num)
            {
                ReplicaThrowNums[spawned] = num;
            }
            return;
        }
        if (Running() is { } runner && InTree(Replicas, runner))
        {
            Replicas.Add(spawned);
            int? parentNum = ThrowNumOf(runner);
            if (parentNum is null
                && RemoteSeqOf(runner) is { } remoteSeq
                && Coop.Current?.Tools.ReserveSharedLimit(prefab, remoteSeq) is { } reserved)
            {
                parentNum = reserved;
                ReplicaThrowNums[runner] = reserved;
            }
            if (parentNum is { } num)
            {
                ReplicaThrowNums[spawned] = num;
                StampThrowNum(spawned, num);
            }
            return;
        }
        if (InTree(Own, Running()))
        {
            Own.Add(spawned);
            return;
        }
        if (prefab.name.StartsWith(ToolPrefix) && (_inThrow || HeroToolFsmRunning()))
        {
            Own.Add(spawned);
            Thrown.Add((spawned, prefab.name, ToolItemLimiter._lastThrowNum));
        }
    }

    public static void OnRecycled(GameObject go)
    {
        Replicas.Remove(go);
        ReplicaThrowNums.Remove(go);
        ReplicaRemoteSeqs.Remove(go);
        Own.Remove(go);
    }

    public static bool IsReplica(Component component) => InTree(Replicas, component.gameObject);

    /// <summary>Part of this player's tool: the partner's own copy shows and sounds it.</summary>
    public static bool IsOwnTool(GameObject? go) => InTree(Own, go);

    private static int? ThrowNumOf(GameObject go)
    {
        for (Transform? at = go.transform; at != null; at = at.parent)
        {
            if (ReplicaThrowNums.TryGetValue(at.gameObject, out int num))
            {
                return num;
            }
        }
        return null;
    }

    private static int? RemoteSeqOf(GameObject go)
    {
        for (Transform? at = go.transform; at != null; at = at.parent)
        {
            if (ReplicaRemoteSeqs.TryGetValue(at.gameObject, out int seq))
            {
                return seq;
            }
        }
        return null;
    }

    private static void StampThrowNum(GameObject go, int throwNum)
    {
        foreach (ToolItemLimiter limiter in go.GetComponentsInChildren<ToolItemLimiter>(true))
        {
            limiter.throwNum = throwNum;
        }
    }

    private static GameObject? Running() => FsmExecutionStack.ExecutingFsm?.GameObject;

    private static bool HeroToolFsmRunning()
    {
        Fsm? fsm = FsmExecutionStack.ExecutingFsm;
        bool tools = fsm is not null && fsm.Name == ToolFsm;
        return tools && GameRefs.Hero is { } hero && fsm!.GameObject == hero.gameObject;
    }

    private static bool InTree(HashSet<GameObject> roots, GameObject? go)
    {
        if (roots.Count == 0 || go is null || !go)
        {
            return false;
        }
        for (Transform? at = go.transform; at != null; at = at.parent)
        {
            if (roots.Contains(at.gameObject))
            {
                return true;
            }
        }
        return false;
    }

    private void Send(GameObject tool, string prefab, int throwSeq)
    {
        if (_logged.Add("send " + prefab))
        {
            Coop.Log.LogInfo($"tool copy sent: {prefab}");
        }
        Transform transform = tool.transform;
        Vector2 velocity = tool.TryGetComponent(out Rigidbody2D body) ? body.linearVelocity : Vector2.zero;
        Vector3 scale = transform.localScale;
        Session?.Send(MessageType.ToolThrown, w => w
            .String(prefab)
            .Float(transform.position.x)
            .Float(transform.position.y)
            .Float(transform.position.z)
            .Float(transform.eulerAngles.z)
            .Float(scale.x)
            .Float(scale.y)
            .Float(velocity.x)
            .Float(velocity.y)
            .Int(throwSeq));
    }

    private void OnThrown(PacketReader reader)
    {
        string name = reader.String();
        Vector3 position = new(reader.Float(), reader.Float(), reader.Float());
        float angle = reader.Float();
        Vector2 scale = new(reader.Float(), reader.Float());
        Vector2 velocity = new(reader.Float(), reader.Float());
        int remoteThrowSeq = reader.Int();
        if (!Coop.Rooms.PartnerHere)
        {
            return;
        }
        if (Coop.Preload.Prefab(name) is not { } prefab)
        {
            Coop.Log.LogWarning($"partner threw {name}, which is not loaded here");
            return;
        }
        int? assignedThrowNum = ReserveSharedLimit(prefab, remoteThrowSeq);
        int savedLastThrow = ToolItemLimiter._lastThrowNum;
        GameObject copy;
        _spawningReplica = true;
        _spawnThrowNum = assignedThrowNum;
        if (assignedThrowNum is { } targetNum)
        {
            ToolItemLimiter._lastThrowNum = targetNum;
        }
        try
        {
            copy = ObjectPool.Spawn(prefab, null, position, Quaternion.Euler(0f, 0f, angle), false);
        }
        finally
        {
            _spawningReplica = false;
            _spawnThrowNum = null;
            ToolItemLimiter._lastThrowNum = Mathf.Max(savedLastThrow, ToolItemLimiter._lastThrowNum);
        }
        if (!copy)
        {
            return;
        }
        Replicas.Add(copy);
        ReplicaRemoteSeqs[copy] = remoteThrowSeq;
        if (assignedThrowNum is { } num)
        {
            ReplicaThrowNums[copy] = num;
        }
        if (_logged.Add("spawn " + name))
        {
            Coop.Log.LogInfo($"tool copy spawned: {name}");
        }
        copy.transform.localScale = new Vector3(scale.x, scale.y, copy.transform.localScale.z);
        if (copy.TryGetComponent(out Rigidbody2D body))
        {
            body.linearVelocity = velocity;
        }
    }

    /// <summary>Shares MaxActive across players: partner throws advance the cap and break oldest.</summary>
    private int? ReserveSharedLimit(GameObject prefab, int remoteThrowSeq)
    {
        ToolItemLimiter? limiter = prefab.GetComponentInChildren<ToolItemLimiter>(true);
        if (!limiter || !limiter.representingTool)
        {
            return null;
        }
        (ToolItem, int) key = (limiter.representingTool, remoteThrowSeq);
        if (!_remoteThrowNums.TryGetValue(key, out int localNum))
        {
            ToolItemLimiter.ReportToolUsed(limiter.representingTool);
            localNum = ToolItemLimiter._lastThrowNum;
            _remoteThrowNums[key] = localNum;
        }
        return localNum;
    }
}
