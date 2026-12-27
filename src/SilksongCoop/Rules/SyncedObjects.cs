using System.Collections.Generic;
using System.Linq;

namespace SilksongCoop.Rules;

/// <summary>
/// Room FSMs that <c>EnemySync.Classify</c> misses: a plain <c>Control</c> FSM without a persistent item.
/// </summary>
internal static class SyncedObjects
{
    /// <summary>
    /// Owner-run objects without HP (name prefix): a boss's hazards (the owner's random X falls), boulders
    /// either hero walks under (3.32) and corpses that release a creature (it comes out where the owner's
    /// corpse landed, 2.37).
    /// </summary>
    private static readonly (string Prefix, string Fsm)[] OwnerRun =
    [
        ("Mossbone Stalactite", "Control"),
        ("Bone_Boulder", "Control"),
        ("Corpse Shellwood Goomba Flyer", "Custom Corpse"),
        ("Bone Worm Nest", "FSM"),
        ("SG Lava Rock", "Control"),
        ("Trapper Barb Trap Landmine", "Control"),
        ("Vampire Gnat Boss Scene", "Control"),
        ("Vampire Gnat Scene", "Control"),
        ("Shakra Fighter", "Control"),
        ("Garmond Fighter", "Control"),
    ];

    /// <summary>
    /// Owner-run objects whose blocked events stay in the mirror: their own timers (a nest's spawn pause,
    /// a propeller's decay) or random child picks (boss rock/enemy spawners, 7.024, 7.031) would otherwise
    /// reach the owner and double its rate (5.29).
    /// </summary>
    private static readonly (string Prefix, string Fsm)[] Unrelayed =
    [
        ("Bone Worm Nest", "FSM"),
        ("Rocks L", "FSM"),
        ("Rocks M", "FSM"),
        ("Rocks R", "FSM"),
        ("Summon Enemies", "Control"),
        ("propeller", "Control"),
        ("understore propeller", "Control"),
        ("Spike Balls", "Control"),
        ("Splinter Queen", "Control"),
    ];

    /// <summary>
    /// Events only sent by an owner's random-child boss/hive spawner (including delayed sends like
    /// Splinter Queen's 0.5 s SUMMON, 9.21): a mirror's own random pick must not relay them back.
    /// </summary>
    private static readonly (string Prefix, string Fsm, string Event)[] UnrelayedEvents =
    [
        ("Stick Insect Flyer", "Control", "SUMMON"),
        ("Shellwood Wasp", "Control", "SPAWN BG"),
        ("Shellwood Wasp", "Control", "SPAWN SHOOT"),
    ];

    /// <summary>Owner-run objects that go once per room visit, and the FSM bool set as they go.</summary>
    private static readonly (string Prefix, string Fsm, string Flag)[] OnceOnly =
    [
        ("Bone_Boulder", "Control", "Activated"),
    ];

    /// <summary>Either player triggers them: impacts add up, or a switch lacks persistence.</summary>
    private static readonly HashSet<(string Object, string Fsm)> EitherTriggers =
    [
        ("Fixer Bridge Bottom", "Control"),
        ("Harpoon Ring Pull Switch", "Pull Control"),
        ("Caravan Lech Strung Up", "Control"),
        ("Battle Scene Init", "Start Control"),
        ("Hunter Sickle Trap", "Control"),
    ];

    /// <summary>Each game runs them (name prefix); the state a trigger leads to is replayed (7.6).</summary>
    private static readonly StateEntry[] Replayed =
    [
        new("explode_wall", "Control", "Strike"),
        new("Pilgrim Trap Wire", "Control", "Snap"),
        new("Bell Centipede Bellway Scene", "Control", "Appear 1"),
        new("Mite Trap", "Control", "Antic"),
        new("Flea Rescue Sleeping", "Call Out", "Rescue 1"),
        new("Song Trapdoor", "Control", "Alt Open?"),
        new("Vampire Gnat Roosting", "Control", "Leave Pause"),
        new("Vampire Gnat Swoop", "Control", "Swoop Pause"),
        new("Scene Folder", "Enemy Group Activation", "Start Fight"),
        new("cellar trapdoor set", "Trapdoor", "Open"),
        new("BattleStart Inspect Region", "Control", "Hornet Reach"),
        new("BattleStart Inspect Region", "Control", "Enable Exit"),
        new("Ambush Scene", "Control", "Ambush Pause"),
        new("court_door", "Door", "Open"),
        new("Battle Start", "Battle Start", "Enter"),
    ];

    /// <summary>FSM pickups (name prefix) and the state a take enters: one take per world (7.3).</summary>
    private static readonly StateEntry[] FsmPickups =
    [
        new("Mossberry Pickup", "Control", "PD Bool"),
        new("Silk Spool", "Control", "Set PD"),
        new("Ladybug Craft Pickup", "FSM", "Wait"),
        new("Heart Piece", "Heart Container Control", "Shift Up?"),
        new("Needolin Memory", "Control", "UI Msg"),
        new("Nectar Pickup", "Control", "Collect"),
    ];

    /// <summary>Local display FSMs on persistent pickup objects; each game runs its own UI.</summary>
    private static readonly (string Prefix, string Fsm)[] LocalUiFsms =
    [
        ("Needolin Memory", "Needolin Msg"),
    ];

    /// <summary>
    /// Enemy parts that wound the hero touching them (FSM name): each game runs its own, or a hit on the
    /// owner's hero replays on the mirror and wounds/grabs the hero there too (5.30, 7.060, 8.24).
    /// </summary>
    private static readonly HashSet<string> HeroWounders =
    [
        "hornet_multi_wounder",
        "Multihitter",
        "Multihit",
        "multi wounder",
        "multi_wounder",
        "fornet_multi_wounder",
    ];

    /// <summary>
    /// FSMs that stay local to each player: camera controllers (Song Golem, 7.022) and facing-gated front
    /// shield colliders (Seth, Coral Judge, Song Automaton Shield, 9.25) so flanking players hit the back.
    /// </summary>
    private static readonly HashSet<string> LocalOnly = ["Camera Control", "Shield Collider"];

    public static bool IsHeroWounder(string fsm) => HeroWounders.Contains(fsm);

    public static bool IsLocalOnly(string fsm) => LocalOnly.Contains(fsm);

    /// <summary>
    /// Pooled enemies that come and go each second (name prefix): an arrival snapshot of them is stale on
    /// arrival and leaves the copy stuck, so they only follow live state switches (5.29).
    /// </summary>
    private static readonly string[] ShortLived = ["Bone Worm"];

    public static bool IsShortLived(string objectName) =>
        ShortLived.Any(objectName.StartsWith);

    public static bool IsOwnerRun(string objectName, string fsm) =>
        OwnerRun.Any(entry => entry.Fsm == fsm && objectName.StartsWith(entry.Prefix));

    public static bool IsUnrelayed(string objectName, string fsm) =>
        Unrelayed.Any(entry => entry.Fsm == fsm && objectName.StartsWith(entry.Prefix));

    public static bool IsUnrelayedEvent(string objectName, string fsm, string fsmEvent) =>
        UnrelayedEvents.Any(e => e.Fsm == fsm && e.Event == fsmEvent && objectName.StartsWith(e.Prefix));

    /// <summary>The FSM bool that is true once this object went, else null.</summary>
    public static string? SpentFlag(string objectName, string fsm) =>
        OnceOnly.FirstOrDefault(entry => entry.Fsm == fsm && objectName.StartsWith(entry.Prefix)).Flag;

    public static bool IsEitherTriggers(string objectName, string fsm) =>
        EitherTriggers.Contains((objectName, fsm));

    public static bool IsReplayed(string objectName, string fsm, string state) =>
        Replayed.Any(entry => entry.Matches(objectName, fsm, state));

    public static bool IsReplayedFsm(string objectName, string fsm) =>
        Replayed.Any(entry => entry.Fsm == fsm && objectName.StartsWith(entry.Prefix));

    /// <summary>The pickup's name prefix when this state takes it, else null.</summary>
    public static string? FsmPickupTaken(string objectName, string fsm, string state) =>
        FsmPickups.FirstOrDefault(entry => entry.Matches(objectName, fsm, state))?.Prefix;

    public static bool IsFsmPickup(string objectName, string fsm, string prefix) =>
        FsmPickups.Any(entry => entry.Prefix == prefix && entry.Fsm == fsm && objectName.StartsWith(prefix));

    public static bool IsFsmPickupFsm(string objectName, string fsm) =>
        FsmPickups.Any(entry => entry.Fsm == fsm && objectName.StartsWith(entry.Prefix));

    public static bool IsLocalUiFsm(string objectName, string fsm) =>
        LocalUiFsms.Any(entry => entry.Fsm == fsm && objectName.StartsWith(entry.Prefix));

    /// <summary>An FSM state on objects whose name starts with <see cref="Prefix"/>.</summary>
    private sealed record StateEntry(string Prefix, string Fsm, string State)
    {
        public bool Matches(string objectName, string fsm, string state) =>
            (Fsm, State) == (fsm, state) && objectName.StartsWith(Prefix);
    }
}
