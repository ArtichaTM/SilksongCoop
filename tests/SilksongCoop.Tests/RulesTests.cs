using SilksongCoop.Net;
using SilksongCoop.Rules;

namespace SilksongCoop.Tests;

public class RulesTests
{
    private static readonly PartnerRoom PartnerInB = new("B", ["A", "C"], Downed: false);

    [Theory]
    [InlineData("A", "B", TetherVerdict.Allowed)]
    [InlineData("A", "C", TetherVerdict.Allowed)]
    [InlineData("B", "D", TetherVerdict.PartnerTooFar)]
    [InlineData("A", "A", TetherVerdict.Allowed)]
    public void TetherKeepsPlayersWithinOneRoom(string from, string to, object expected) =>
        Assert.Equal((TetherVerdict)expected, Tether.Check(from, to, PartnerInB));

    [Fact]
    public void NobodyLeavesADownedPartner()
    {
        PartnerRoom downedHere = new("A", ["B"], Downed: true);
        Assert.Equal(TetherVerdict.PartnerDown, Tether.Check("A", "B", downedHere));
    }

    [Fact]
    public void NoPartnerNoTether() => Assert.Equal(TetherVerdict.Allowed, Tether.Check("A", "Z", null));

    [Fact]
    public void BossTitleSwapsRegularFactorForBossFactor()
    {
        int regular = HpScaling.Scale(100, 1.2f);
        Assert.Equal(120, regular);
        Assert.Equal(150, HpScaling.Rescale(regular, 1.2f, 1.5f));
    }

    [Fact]
    public void ScalingNeverKills() => Assert.Equal(1, HpScaling.Scale(1, 0.1f));

    [Fact]
    public void SoftenCarriesFractionalDamageExactly()
    {
        float remainder = 0f;
        int total = 0;
        for (int i = 0; i < 3; i++)
        {
            total += HpScaling.Soften(5, 1.5f, ref remainder);
        }
        Assert.Equal(10, total);
        Assert.InRange(remainder, -0.01f, 0.01f);
    }

    [Fact]
    public void SoftenSkipsInstantKillsAndUnitFactor()
    {
        float remainder = 0f;
        Assert.Equal(9999, HpScaling.Soften(9999, 2f, ref remainder));
        Assert.Equal(7, HpScaling.Soften(7, 1f, ref remainder));
        Assert.Equal(0f, remainder);
    }

    [Fact]
    public void ThresholdZeroDisablesTheBossFallback() => Assert.False(HpScaling.LooksLikeBoss(5000, 0));

    [Theory]
    [InlineData("geo", FieldScope.Shared)]
    [InlineData("health", FieldScope.PerPlayer)]
    [InlineData("respawnScene", FieldScope.HostOwned)]
    [InlineData("ToolEquips", FieldScope.Loadout)]
    public void FieldScopes(string field, object scope) =>
        Assert.Equal((FieldScope)scope, FieldRules.Of(field));

    [Fact]
    public void OnlyTheHostSendsHostOwnedFields()
    {
        Assert.True(FieldRules.HostSends(FieldScope.HostOwned));
        Assert.False(FieldRules.FriendSends(FieldScope.HostOwned, sameRoom: false));
        Assert.False(FieldRules.HostSends(FieldScope.Loadout));
    }

    [Fact]
    public void FriendSendsHostOwnedFieldsInTheHostsRoom()
    {
        Assert.True(FieldRules.FriendSends(FieldScope.HostOwned, sameRoom: true));
        Assert.False(FieldRules.FriendSends(FieldScope.PerPlayer, sameRoom: true));
    }

    [Fact]
    public void FnvIsStable() => Assert.Equal(unchecked((int)0x811C9DC5), Fnv.Hash(""));

    [Fact]
    public void PacketRoundTrip()
    {
        byte[] data = new PacketWriter().Int(-5).String("héllo").Float(1.5f).Bool(true).ToArray();
        PacketReader reader = new(data);
        Assert.Equal(-5, reader.Int());
        Assert.Equal("héllo", reader.String());
        Assert.Equal(1.5f, reader.Float());
        Assert.True(reader.Bool());
        Assert.True(reader.AtEnd);
    }

    [Theory]
    [InlineData("RelinquishControl", true)]
    [InlineData("RegainControl", true)]
    [InlineData("StartAnimationControlToIdle", true)]
    [InlineData("FlipSprite", false)]
    [InlineData(null, false)]
    public void CutscenesAreKnownByHeroControlCalls(string? method, bool expected) =>
        Assert.Equal(expected, HeroControl.IsControlCall(method));

    [Theory]
    [InlineData("Heart Piece", "Heart Container Control", "Shift Up?", "Heart Piece")]
    [InlineData("Heart Piece (1)", "Heart Container Control", "Shift Up?", "Heart Piece")]
    [InlineData("Needolin Memory", "Control", "UI Msg", "Needolin Memory")]
    [InlineData("Nectar Pickup", "Control", "Collect", "Nectar Pickup")]
    [InlineData("Heart Piece", "Heart Container Control", "Idle", null)]
    [InlineData("Nectar Pickup", "Control", "Ground", null)]
    public void FsmPickupsMatchHeartPieceAndNeedolinMemory(
        string name,
        string fsm,
        string state,
        string? expected) =>
        Assert.Equal(expected, SyncedObjects.FsmPickupTaken(name, fsm, state));

    [Fact]
    public void Slice06SyncedObjectRulesMatchExpectedFsms()
    {
        Assert.True(SyncedObjects.IsEitherTriggers("Harpoon Ring Pull Switch", "Pull Control"));
        Assert.True(SyncedObjects.IsReplayed("Flea Rescue Sleeping", "Call Out", "Rescue 1"));
        Assert.True(SyncedObjects.IsReplayedFsm("Flea Rescue Sleeping", "Call Out"));
        Assert.True(SyncedObjects.IsFsmPickupFsm("Needolin Memory", "Control"));
        Assert.True(SyncedObjects.IsLocalUiFsm("Needolin Memory", "Needolin Msg"));
    }

    [Theory]
    [InlineData("Boss Scene", "Control", "Meet Ready", "ENTER", true)]
    [InlineData("Boss Scene", "Control", "Remeet Ready", "ENTER", true)]
    [InlineData("Bone Flyer Giant", "Control", "Rematch Ready", "BATTLE START", true)]
    [InlineData("Vampire Gnat Boss Scene", "Control", "Idle", "ENTER", true)]
    [InlineData("Vampire Gnat Scene", "Control", "Idle", "ENTER", true)]
    [InlineData("Mapper NPC", "Ring Shout", "Ready", "ALERT", true)]
    [InlineData("Boss Scene", "Battle Control", "Idle", "ENTER", true)]
    [InlineData("Boss Scene", "Battle Control", "Start Tension", "ENTER", true)]
    [InlineData("Boss Scene", "Control", "Encountered", "NEXT", true)]
    [InlineData("Boss Scene", "Control", "Speak Ready", "SPOKEN", true)]
    [InlineData("Zap Core Enemy", "Control", "Dormant", "ALERT", true)]
    [InlineData("Coral Warrior Grey", "Control", "Sleep", "WAKE", true)]
    [InlineData("Lace NPC Blasted Bridge", "Control", "Dormant", "ENTER", true)]
    [InlineData("Wake Scene", "Control", "Idle", "ENTER", true)]
    [InlineData("Lace NPC Citadel Meet", "Control", "Dormant", "ENTER", true)]
    [InlineData("Boss Scene", "Control", "Encountered", "ENTER", false)]
    [InlineData("Boss Scene", "Control", "Idle", "ENTER", false)]
    [InlineData("Vampire Gnat Scene", "Control", "Check", "APPEAR", false)]
    public void WaitPointsHoldBossAndCutsceneStarts(
        string obj,
        string fsm,
        string state,
        string evt,
        bool expected) =>
        Assert.Equal(expected, WaitPoints.Waits(obj, fsm, state, evt));

    [Theory]
    [InlineData("hornet_multi_wounder", true)]
    [InlineData("Multihitter", true)]
    [InlineData("Multihit", true)]
    [InlineData("multi wounder", true)]
    [InlineData("multi_wounder", true)]
    [InlineData("fornet_multi_wounder", true)]
    [InlineData("Control", false)]
    public void HeroWoundersMatchMultiHitTemplates(string fsm, bool expected) =>
        Assert.Equal(expected, SyncedObjects.IsHeroWounder(fsm));

    [Theory]
    [InlineData("SG Lava Rock (2)", "Control", true)]
    [InlineData("Trapper Barb Trap Landmine (1)", "Control", true)]
    [InlineData("Vampire Gnat Boss Scene", "Control", true)]
    [InlineData("Vampire Gnat Scene", "Control", true)]
    [InlineData("Shakra Fighter", "Control", true)]
    [InlineData("Garmond Fighter", "Control", true)]
    [InlineData("Quest Bell Dropper (3)", "Control", true)]
    [InlineData("Spinner BellShot 1", "Control", true)]
    [InlineData("Charge Drillers", "Control", true)]
    [InlineData("Zap Worm Lightning (2)", "Control", true)]
    [InlineData("Corpse Coral Warrior Grey(Clone)", "Control", true)]
    [InlineData("Kitchen Pipe Gong", "Gong Hit Reaction", true)]
    [InlineData("Dustroach Pollywog Spawner (1)", "Control", true)]
    [InlineData("Boss Summon Crew", "Control", true)]
    [InlineData("stake_trap_swing_repeater", "Control", true)]
    [InlineData("Auto Slide Gate (1)", "Control", true)]
    [InlineData("March Group Control", "Control", true)]
    [InlineData("March Groups", "Control", true)]
    [InlineData("Spear", "Control", true)]
    [InlineData("Vampire Gnat", "Control", false)]
    public void OwnerRunCoversBossControllersAndAllies(string obj, string fsm, bool expected) =>
        Assert.Equal(expected, SyncedObjects.IsOwnerRun(obj, fsm));

    [Theory]
    [InlineData("Rocks L", "FSM", true)]
    [InlineData("Summon Enemies", "Control", true)]
    [InlineData("propeller (1)", "Control", true)]
    [InlineData("understore propeller", "Control", true)]
    [InlineData("Spike Balls", "Control", true)]
    [InlineData("Spike Balls P1", "Control", true)]
    [InlineData("Splinter Queen", "Control", true)]
    [InlineData("HarpShots", "Control", true)]
    [InlineData("Boss Scene", "Boss AI", true)]
    [InlineData("Coral Conch Driller Giant Mourn", "Control", true)]
    [InlineData("Charge Drillers", "Control", true)]
    [InlineData("Coral Conch Driller Roar (2)", "Control", true)]
    [InlineData("Corpse Coral Warrior Grey(Clone)", "Control", true)]
    [InlineData("Stals B", "FSM", true)]
    [InlineData("Kitchen Pipe Gong", "Gong Hit Reaction", true)]
    [InlineData("Dustroach Pollywog Spawner", "Control", true)]
    [InlineData("Boss Summon Crew", "Control", true)]
    [InlineData("stake_trap_swing_repeater", "Control", true)]
    [InlineData("Auto Slide Gate (1)", "Control", true)]
    [InlineData("Control Lever", "Detect Hit", false)]
    public void UnrelayedBlocksMirrorTimersAndSummoners(string obj, string fsm, bool expected) =>
        Assert.Equal(expected, SyncedObjects.IsUnrelayed(obj, fsm));

    [Theory]
    [InlineData("Stick Insect Flyer (1)", "Control", "SUMMON", true)]
    [InlineData("Stick Insect Flyer (1)", "Control", "ALERT", false)]
    [InlineData("Shellwood Wasp (2)", "Control", "SPAWN BG", true)]
    [InlineData("Shellwood Wasp (2)", "Control", "SPAWN SHOOT", true)]
    [InlineData("Shellwood Wasp (2)", "Control", "ALERT", false)]
    [InlineData("Quest Bell Dropper (2)", "Control", "NEXT", true)]
    [InlineData("Quest Bell Dropper (2)", "Control", "TIME OUT", true)]
    [InlineData("Quest Bell Dropper (2)", "Control", "PICKED UP", false)]
    [InlineData("Wisp Pyre Effigy", "Summon Control", "RETRY", true)]
    [InlineData("Wisp Pyre Effigy", "Summon Control", "END", true)]
    [InlineData("Wisp Pyre Effigy", "Summon Control", "ENTER", false)]
    [InlineData("Driller A", "Control", "ATTACK H", true)]
    [InlineData("Driller B", "Control", "CHARGE L", true)]
    [InlineData("Driller A", "Control", "KILL HIT", false)]
    [InlineData("Bolt 3", "Control", "ATTACK", true)]
    [InlineData("Zap Worm Lightning Control", "Control", "ATTACK", true)]
    [InlineData("Zap Core Enemy", "Control", "RETRY", true)]
    [InlineData("Zap Core Enemy", "Control", "ALERT", false)]
    [InlineData("Spear", "Control", "FIRE", true)]
    [InlineData("Spear", "Control", "COLLIDE", true)]
    [InlineData("Spear", "Control", "DAMAGED HERO", false)]
    public void UnrelayedEventsBlockBossAndHiveRandomSpawns(
        string obj,
        string fsm,
        string evt,
        bool expected) =>
        Assert.Equal(expected, SyncedObjects.IsUnrelayedEvent(obj, fsm, evt));

    [Theory]
    [InlineData("Caravan Lech Strung Up", "Control", true)]
    [InlineData("Battle Scene Init", "Start Control", true)]
    [InlineData("Hunter Sickle Trap", "Control", true)]
    [InlineData("Hunter Sickle Trap (2)", "Control", false)]
    [InlineData("Bell Wall Tall (5)", "Control", true)]
    [InlineData("Initial Servitor Scene", "Control", true)]
    [InlineData("kitchen_gong", "Tink Hit Force", true)]
    public void EitherTriggersMatchExactRoomObjects(string obj, string fsm, bool expected) =>
        Assert.Equal(expected, SyncedObjects.IsEitherTriggers(obj, fsm));

    [Theory]
    [InlineData("Song Trapdoor", "Control", "Alt Open?", true)]
    [InlineData("Vampire Gnat Roosting", "Control", "Leave Pause", true)]
    [InlineData("Vampire Gnat Swoop", "Control", "Swoop Pause", true)]
    [InlineData("Scene Folder", "Enemy Group Activation", "Start Fight", true)]
    [InlineData("cellar trapdoor set", "Trapdoor", "Open", true)]
    [InlineData("BattleStart Inspect Region", "Control", "Hornet Reach", true)]
    [InlineData("BattleStart Inspect Region", "Control", "Enable Exit", true)]
    [InlineData("Ambush Scene", "Control", "Ambush Pause", true)]
    [InlineData("court_door", "Door", "Open", true)]
    [InlineData("Battle Start", "Battle Start", "Enter", true)]
    [InlineData("Crawbell (1)", "Control", "Get Currency", true)]
    [InlineData("Crawbell", "Control", "Reach Out", true)]
    [InlineData("Webshot Scene", "Repair webshot", "Look Up End", true)]
    [InlineData("Song_Gate_set", "Control", "Crack", true)]
    [InlineData("Lace NPC Blasted Bridge", "Control", "Take Control", true)]
    [InlineData("Courier Tall", "Cower", "Fly Antic", true)]
    [InlineData("Courier Short", "Cower", "Fly Antic", true)]
    [InlineData("Plat Collider", "Detect Landing", "Break Antic", true)]
    [InlineData("Plat Collider", "Detect Landing", "Down", false)]
    [InlineData("Dust Trap Spike Dropper (2)", "Control", "Fall Antic", true)]
    [InlineData("Dust Trap Spike Plate (5)", "Control", "Step", true)]
    [InlineData("Swamp Trap Wire (1)", "Control", "Snap", true)]
    [InlineData("Flea Rescue Scared", "Control", "Rescue 1", true)]
    [InlineData("Grindle Chest Thief", "Control", "Rummaging", true)]
    [InlineData("Grindle Chest Thief", "Control", "RummageToLeave", true)]
    [InlineData("Lace NPC Citadel Meet", "Control", "Take Control", true)]
    [InlineData("Vine", "Vine Cut", "Destroy", true)]
    [InlineData("song_tower_right_gate", "Control", "Open", true)]
    [InlineData("BattleStart Inspect Region", "Control", "Idle", false)]
    public void ReplayedStatesCoverOneShotTriggers(string obj, string fsm, string state, bool expected) =>
        Assert.Equal(expected, SyncedObjects.IsReplayed(obj, fsm, state));

    [Theory]
    [InlineData("Crawbell (1)", "Control", "Get Currency", "Inactive")]
    [InlineData("Crawbell", "Control", "Reach Out", "Inert")]
    [InlineData("Webshot Scene", "Repair webshot", "Look Up End", "No Silkshot")]
    [InlineData("court_door", "Door", "Open", "Open")]
    [InlineData("Crawbell (1)", "Control", "Installed", null)]
    public void ReplayedPartnerStateMapsAlternatePartnerStates(
        string obj,
        string fsm,
        string state,
        string? expected) =>
        Assert.Equal(expected, SyncedObjects.ReplayedPartnerState(obj, fsm, state));

    [Fact]
    public void LocalOnlyCoversCameraAndShieldControl()
    {
        Assert.True(SyncedObjects.IsLocalOnly("Camera Control"));
        Assert.True(SyncedObjects.IsLocalOnly("Shield Collider"));
        Assert.True(SyncedObjects.IsLocalOnly("Suck Objects"));
        Assert.False(SyncedObjects.IsLocalOnly("Control"));
    }

    [Theory]
    [InlineData("Bone Worm (1)", true)]
    [InlineData("Dustroach Pollywog (3)", true)]
    [InlineData("Dustroach (1)", false)]
    public void ShortLivedSkipsArrivalSnapshotsForPooledEnemies(string obj, bool expected) =>
        Assert.Equal(expected, SyncedObjects.IsShortLived(obj));

    [Theory]
    [InlineData("Arm", "Control", "Scales Plat (2)", true)]
    [InlineData("Arm", "Control", "Scales Plat L (1)", true)]
    [InlineData("Arm", "Control", "Ant Queen BG NPC", false)]
    [InlineData("Arm", "Control", null, false)]
    public void ScalesArmMatchesOnlyUnderScalesPlatParents(
        string obj,
        string fsm,
        string? parent,
        bool expected) =>
        Assert.Equal(expected, SyncedObjects.IsEitherTriggers(obj, fsm, parent));

    [Theory]
    [InlineData("March Group Control", "Control", "March L", true)]
    [InlineData("March Group Control", "Control", "March R", true)]
    [InlineData("March Group Control", "Control", "Handmaiden", true)]
    [InlineData("March Group Control", "Control", "None", true)]
    [InlineData("March Group Control", "Control", "Init", false)]
    [InlineData("March Groups", "Control", "State 1", true)]
    [InlineData("March Groups", "Control", "March L", true)]
    [InlineData("March Groups", "Control", "March R", true)]
    [InlineData("March Groups", "Control", "State 3", false)]
    public void ArrivalStatesMatchNonHpRoomSetupFsms(string obj, string fsm, string state, bool expected) =>
        Assert.Equal(expected, SyncedObjects.IsArrivalState(obj, fsm, state));

    [Fact]
    public void FinalizedDesignRulesMatchExpectedObjectsAndFields()
    {
        Assert.Equal(FieldScope.PerPlayer, FieldRules.Of("FisherWalkerTimer"));
        Assert.Equal(FieldScope.PerPlayer, FieldRules.Of("CorrectMazeDoorsEntered"));
        Assert.Equal(FieldScope.PerPlayer, FieldRules.Of("PreviousMazeScene"));
        Assert.True(SyncedObjects.IsOwnerRun("Zaza Beckon NPC", "Control"));
        Assert.True(SyncedObjects.IsOwnerRun("Lava_Waterfall Set (1)", "Control"));
        Assert.True(SyncedObjects.IsOwnerRun("Exhaust Column Timer", "Control"));
        Assert.True(SyncedObjects.IsOwnerRun("Steam Column Timer", "Control"));
        Assert.True(SyncedObjects.IsOwnerRun("steam_vent (1)", "Control"));
        Assert.True(SyncedObjects.IsOwnerRun("pontoon", "bobbing_platform"));
        Assert.True(SyncedObjects.IsOwnerRun("DF Lava Rock", "Control"));
        Assert.True(SyncedObjects.IsLocalOnly("Silk Suck"));
        Assert.True(SyncedObjects.IsLocalOnly("Take Silk"));
        Assert.True(SyncedObjects.IsLocalUiFsm("TrapBench", "Control"));
        Assert.True(SyncedObjects.IsLocalUiFsm("Challenge Region", "Challenge"));
        Assert.True(SyncedObjects.IsReplayed("Dock Bomber Ambush", "Control", "Explode"));
        string? partner = SyncedObjects.ReplayedPartnerState("Fake Bench Collapser", "Control", "Break");
        Assert.Equal("Activate", partner);
        Assert.True(SyncedObjects.IsReplayed("Weaver Speed Challenge", "Completion", "Completed"));
        Assert.True(SyncedObjects.IsReplayed("Gourmand Servant", "Dialogue", "Gourmand Scene Start"));
        Assert.True(WaitPoints.Waits("thread_memory", "FSM", "Burst? Hold.", "TRUE"));
        Assert.True(WaitPoints.Waits("Mapper Spar NPC", "Dialogue", "Ask", "YES"));
        Assert.True(WaitPoints.Waits("door_cutsceneEndLaceTower", "Travel Control", "Pause", "FINISHED"));
    }
}
