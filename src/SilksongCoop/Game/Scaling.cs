using System.Runtime.CompilerServices;
using SilksongCoop.Rules;
using UnityEngine;

namespace SilksongCoop.Game;

/// <summary>
/// D22, D41, D50: keeps enemies' vanilla HP so hardcoded boss phase thresholds and mid-fight AddHP stay
/// exact, scaling incoming damage down on the room owner with a fractional remainder instead.
/// </summary>
internal static class Scaling
{
    private const int InstantKillFloor = 1000;
    private static readonly ConditionalWeakTable<HealthManager, State> States = new();

    /// <summary>Exact raw damage a local hit computed on a mirrored enemy before clamping.</summary>
    public static int LastMirrorDamage { get; set; } = -1;

    /// <summary>Set when TakeDamage applied a softened hit on the owner so OnHit skips fallback.</summary>
    public static bool TookDamage { get; set; }

    public static void OnSpawn(HealthManager health, CoopConfig config)
    {
        HealthManager actual = TargetOf(health);
        if (!States.TryGetValue(actual, out _))
        {
            bool boss = HpScaling.LooksLikeBoss(actual.hp, config.BossHpThreshold.Value);
            States.Add(actual, new State { Boss = boss });
        }
    }

    public static void OnBossTitle(HealthManager health, CoopConfig config)
    {
        HealthManager actual = TargetOf(health);
        State state = StateOf(actual, config);
        state.Boss = true;
    }

    public static int Soften(HealthManager health, int damage, CoopConfig config)
    {
        HealthManager actual = TargetOf(health);
        State state = StateOf(actual, config);
        float factor = state.Boss ? config.BossHp.Value : config.EnemyHp.Value;
        return HpScaling.Soften(damage, factor, ref state.Remainder);
    }

    /// <summary>Replaces <c>hp - damage</c> inside HealthManager.TakeDamage and ApplyExtraDamage.</summary>
    public static int ApplyHit(int hp, int damage, HealthManager enemy)
    {
        if (Coop.Current is not { InCoop: true } coop)
        {
            return hp - damage;
        }
        HealthManager actual = TargetOf(enemy);
        if (coop.Enemies.IsMirrored(actual))
        {
            LastMirrorDamage = damage;
            float factor = FactorOf(actual, coop.Config);
            bool holdKill = factor > 1f && damage > 0 && damage < InstantKillFloor && hp - damage <= 0;
            return holdKill ? 1 : hp - damage;
        }
        TookDamage = true;
        return hp - Soften(actual, damage, coop.Config);
    }

    private static HealthManager TargetOf(HealthManager health) =>
        health.sendDamageTo ? health.sendDamageTo : health;

    private static float FactorOf(HealthManager actual, CoopConfig config) =>
        StateOf(actual, config).Boss ? config.BossHp.Value : config.EnemyHp.Value;

    private static State StateOf(HealthManager actual, CoopConfig config)
    {
        if (!States.TryGetValue(actual, out State? state))
        {
            int baseHp = Mathf.Max(actual.initHp, actual.hp);
            state = new State { Boss = HpScaling.LooksLikeBoss(baseHp, config.BossHpThreshold.Value) };
            States.Add(actual, state);
        }
        return state;
    }

    private sealed class State
    {
        public bool Boss;
        public float Remainder;
    }
}
