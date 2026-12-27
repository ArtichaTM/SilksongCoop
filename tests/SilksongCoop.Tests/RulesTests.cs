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
    [InlineData("Control Lever", "Detect Hit", false)]
    public void UnrelayedBlocksMirrorTimersAndSummoners(string obj, string fsm, bool expected) =>
        Assert.Equal(expected, SyncedObjects.IsUnrelayed(obj, fsm));

    [Theory]
    [InlineData("Stick Insect Flyer (1)", "Control", "SUMMON", true)]
    [InlineData("Stick Insect Flyer (1)", "Control", "ALERT", false)]
    [InlineData("Shellwood Wasp (2)", "Control", "SPAWN BG", true)]
    [InlineData("Shellwood Wasp (2)", "Control", "SPAWN SHOOT", true)]
    [InlineData("Shellwood Wasp (2)", "Control", "ALERT", false)]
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
    [InlineData("BattleStart Inspect Region", "Control", "Idle", false)]
    public void ReplayedStatesCoverOneShotTriggers(string obj, string fsm, string state, bool expected) =>
        Assert.Equal(expected, SyncedObjects.IsReplayed(obj, fsm, state));

    [Fact]
    public void LocalOnlyCoversCameraAndShieldControl()
    {
        Assert.True(SyncedObjects.IsLocalOnly("Camera Control"));
        Assert.True(SyncedObjects.IsLocalOnly("Shield Collider"));
        Assert.False(SyncedObjects.IsLocalOnly("Control"));
    }
}
