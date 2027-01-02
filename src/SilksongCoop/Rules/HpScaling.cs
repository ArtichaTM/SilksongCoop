using System;

namespace SilksongCoop.Rules;

/// <summary>D22, D41, D50: enemy HP multipliers while a friend is connected.</summary>
internal static class HpScaling
{
    private const int InstantKillFloor = 1000;

    public static int Scale(int hp, float factor) => Math.Max(1, (int)Math.Round(hp * factor));

    /// <summary>Swaps an applied factor for another, e.g. regular to boss at the boss title.</summary>
    public static int Rescale(int hp, float applied, float wanted) => Scale(hp, wanted / applied);

    /// <summary>
    /// Scales damage down instead of raising HP, keeping boss phase thresholds and AddHP exact.
    /// Fractional damage carries over in <paramref name="remainder"/> so total damage matches the multiplier.
    /// </summary>
    public static int Soften(int damage, float factor, ref float remainder)
    {
        if (factor <= 0f || factor == 1f || damage <= 0 || damage >= InstantKillFloor)
        {
            return damage;
        }
        remainder += damage / factor;
        int dealt = (int)Math.Floor(remainder + 0.001f);
        remainder -= dealt;
        return dealt;
    }

    /// <summary>Fallback for bosses that never show a title: they are all tanky.</summary>
    public static bool LooksLikeBoss(int baseHp, int threshold) => threshold > 0 && baseHp >= threshold;
}
