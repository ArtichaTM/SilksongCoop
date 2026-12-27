using SilksongCoop.Rules;

namespace SilksongCoop.Tests;

public class ReformingPlatformTests
{
    /// <summary>Memory_Silk_Heart_BellBeast memory_ground_plat [Control].</summary>
    private static readonly Dictionary<string, IReadOnlyList<FsmLink>> MemoryPlat = new()
    {
        ["Init"] = [new("FINISHED", "Idle")],
        ["Idle"] = [new("TILT PLAT LANDED", "Break Antic")],
        ["Break Antic"] = [new("FINISHED", "Break")],
        ["Break"] = [new("FINISHED", "Reform")],
        ["Reform"] = [new("FINISHED", "Reactivate")],
        ["Reactivate"] = [new("FINISHED", "Idle")],
    };

    /// <summary>Bone_06 bone_plat_01_crumble [bone_crumble_plat], the touch check inside the FSM.</summary>
    private static readonly Dictionary<string, IReadOnlyList<FsmLink>> CrumblePlat = new()
    {
        ["Init"] = [new("FINISHED", "Idle")],
        ["Idle"] =
        [
            new("COLLIDE", "Check Collision"), new("BONK", "Break"), new("CRUMBLE", "Crumble Antic"),
            new("DAMAGED", "Crumble Antic"),
        ],
        ["Check Collision"] =
        [
            new("CRUMBLE", "Crumble Antic"), new("CANCEL", "Idle"), new("H CRUMBLE", "Check Collision 2"),
        ],
        ["Check Collision 2"] = [new("CRUMBLE", "Crumble Antic"), new("CANCEL", "Idle")],
        ["Crumble Antic"] =
        [
            new("FINISHED", "Break"), new("BONK", "Break"), new("HAZARD RESPAWNED", "Hazard Respawn Reset"),
        ],
        ["Break"] = [new("FINISHED", "Core Antic"), new("HAZARD RESPAWNED", "Hazard Respawn Reset")],
        ["Core Antic"] = [new("FINISHED", "Rebuild")],
        ["Rebuild"] = [new("FINISHED", "Shake?")],
        ["Shake?"] = [new("FINISHED", "Reform")],
        ["Reform"] = [new("FINISHED", "Idle")],
        ["Hazard Respawn Reset"] = [new("FINISHED", "Idle")],
    };

    [Theory]
    [InlineData("Idle", "Break Antic", true)]
    [InlineData("Break Antic", "Break", false)]
    [InlineData("Reactivate", "Idle", false)]
    public void MemoryPlatformBreaksFromIdle(string from, string to, bool starts) =>
        Assert.Equal(starts, ReformingPlatform.Of(MemoryPlat)!.Starts(from, to));

    [Theory]
    [InlineData("Idle", "Check Collision", false)]
    [InlineData("Check Collision", "Crumble Antic", true)]
    [InlineData("Idle", "Break", true)]
    [InlineData("Crumble Antic", "Break", false)]
    [InlineData("Reform", "Idle", false)]
    public void CrumblePlatformBreaksAfterItsOwnTouchCheck(string from, string to, bool starts) =>
        Assert.Equal(starts, ReformingPlatform.Of(CrumblePlat)!.Starts(from, to));

    [Fact]
    public void ABreakingPlatformTakesNoSecondStart()
    {
        ReformingPlatform platform = ReformingPlatform.Of(CrumblePlat)!;
        Assert.True(platform.Rests("Check Collision"));
        Assert.False(platform.Rests("Init"));
        Assert.False(platform.Rests("Core Antic"));
        Assert.False(platform.IsTrigger("Core Antic"));
    }

    /// <summary>Dock_02 lava_crumble_plat and Wisp_07 moss_crumble_plat [Control].</summary>
    private static readonly Dictionary<string, IReadOnlyList<FsmLink>> LavaCrumblePlat = new()
    {
        ["Init"] = [new("FINISHED", "Idle")],
        ["Idle"] = [new("COLLIDE", "Drop Antic"), new("AWAY", "Drop Antic")],
        ["Drop Antic"] = [new("FINISHED", "Drop"), new("HAZARD RESPAWNED", "Hazard Reset")],
        ["Drop"] = [new("FINISHED", "Return Antic"), new("HAZARD RESPAWNED", "Hazard Reset")],
        ["Return Antic"] =
        [
            new("FINISHED", "Return"), new("AWAY", "State 1"), new("HAZARD RESPAWNED", "Hazard Reset"),
        ],
        ["Return"] = [new("FINISHED", "Idle")],
        ["Bubble Up"] = [new("FINISHED", "Return")],
        ["State 1"] = [],
        ["Hazard Reset"] = [new("FINISHED", "Idle")],
    };

    /// <summary>Dock_02b Song Golem Floor [Control]: breaks through Beastfly Target Unset.</summary>
    private static readonly Dictionary<string, IReadOnlyList<FsmLink>> SongGolemFloor = new()
    {
        ["Init"] = [new("FINISHED", "Beastfly Target Init")],
        ["Beastfly Target Init"] = [new("FINISHED", "Idle")],
        ["Idle"] =
        [
            new("STEP", "Step"), new("BOB", "Bob"), new("PLAT BREAK", "Beastfly Target Unset"),
            new("BIG BOMB EXPLOSION", "Beastfly Target Unset"),
        ],
        ["Step"] = [new("FINISHED", "Idle"), new("PLAT BREAK", "Beastfly Target Unset")],
        ["Bob"] = [new("FINISHED", "Idle"), new("PLAT BREAK", "Beastfly Target Unset")],
        ["Beastfly Target Unset"] = [new("FINISHED", "Break")],
        ["Break"] = [new("FINISHED", "Reform Antic")],
        ["Reform Antic"] = [new("FINISHED", "Beastfly Target Set")],
        ["Beastfly Target Set"] = [new("FINISHED", "Reform")],
        ["Reform"] = [new("FINISHED", "Idle"), new("PLAT BREAK", "Beastfly Target Unset")],
    };

    [Theory]
    [InlineData("Idle", "Drop Antic", true)]
    [InlineData("Drop Antic", "Drop", false)]
    [InlineData("Drop", "Return Antic", false)]
    [InlineData("Return", "Idle", false)]
    public void LavaCrumblePlatformDropsFromIdle(string from, string to, bool starts) =>
        Assert.Equal(starts, ReformingPlatform.Of(LavaCrumblePlat)!.Starts(from, to));

    [Theory]
    [InlineData("Idle", "Beastfly Target Unset", true)]
    [InlineData("Step", "Beastfly Target Unset", true)]
    [InlineData("Beastfly Target Unset", "Break", false)]
    [InlineData("Idle", "Step", false)]
    public void SongGolemFloorBreaksThroughTargetUnset(string from, string to, bool starts) =>
        Assert.Equal(starts, ReformingPlatform.Of(SongGolemFloor)!.Starts(from, to));

    [Fact]
    public void DropAndReturnWithoutAnticIsNoPlatform()
    {
        Dictionary<string, IReadOnlyList<FsmLink>> blade = new()
        {
            ["Idle"] = [new("ATTACK", "Drop")],
            ["Drop"] = [new("FINISHED", "Return")],
            ["Return"] = [new("FINISHED", "Idle")],
        };
        Assert.Null(ReformingPlatform.Of(blade));
    }

    [Fact]
    public void ABreakThatNeverReformsIsNoPlatform()
    {
        Dictionary<string, IReadOnlyList<FsmLink>> bridge = new()
        {
            ["Idle"] = [new("HIT", "Break")],
            ["Break"] = [],
        };
        Assert.Null(ReformingPlatform.Of(bridge));
    }

    /// <summary>Peak_02..06 Float Crystal [Destroy]: shatters on hit and reforms.</summary>
    private static readonly Dictionary<string, IReadOnlyList<FsmLink>> FloatCrystal = new()
    {
        ["Init"] = [new("FINISHED", "Idle")],
        ["Idle"] = [new("DAMAGED", "Destroy")],
        ["Destroy"] = [new("FINISHED", "Reform Antic")],
        ["Reform Antic"] = [new("FINISHED", "Reform")],
        ["Reform"] = [new("FINISHED", "Idle")],
    };

    [Theory]
    [InlineData("Idle", "Destroy", true)]
    [InlineData("Destroy", "Reform Antic", false)]
    [InlineData("Reform Antic", "Reform", false)]
    [InlineData("Reform", "Idle", false)]
    public void FloatCrystalDestroysFromIdle(string from, string to, bool starts) =>
        Assert.Equal(starts, ReformingPlatform.Of(FloatCrystal)!.Starts(from, to));

    [Fact]
    public void FloatCrystalOnlyRestsInIdle()
    {
        ReformingPlatform platform = ReformingPlatform.Of(FloatCrystal)!;
        Assert.True(platform.Rests("Idle"));
        Assert.False(platform.Rests("Reform Antic"));
        Assert.True(platform.IsTrigger("Destroy"));
    }
}
