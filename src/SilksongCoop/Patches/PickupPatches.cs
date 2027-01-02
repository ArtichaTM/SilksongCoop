using HarmonyLib;
using UnityEngine;

namespace SilksongCoop.Patches;

/// <summary>Claims what the local hero starts to pick up; the partner's copy goes before the grant.</summary>
[HarmonyPatch]
internal static class PickupPatches
{
    /// <summary>The kneel takes 0.75 s before the item is granted; the claim goes out as it starts.</summary>
    [HarmonyPrefix]
    [HarmonyPatch(typeof(CollectableItemPickup), nameof(CollectableItemPickup.DoPickup))]
    private static void ItemStarted(CollectableItemPickup __instance) => Claim(__instance);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CollectableItemPickup), nameof(CollectableItemPickup.DoPickupInstant))]
    private static void ItemInstant(CollectableItemPickup __instance) => Claim(__instance);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(GenericPickup), nameof(GenericPickup.DoPickup))]
    private static void GenericStarted(GenericPickup __instance)
    {
        if (!__instance.activated)
        {
            Coop.Current?.Pickups.OnLocalGeneric(__instance);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(GenericPickup), nameof(GenericPickup.DoPickupAction))]
    private static bool GenericAction(GenericPickup __instance, ref bool __result)
    {
        if (Coop.Current?.Pickups.ShouldCancelGeneric(__instance) != true)
        {
            return true;
        }
        __result = false;
        return false;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(CorpseItems), nameof(CorpseItems.Start))]
    private static void CorpseStarted(CorpseItems __instance) =>
        Coop.Current?.Pickups.OnCorpseStart(__instance);

    [HarmonyPostfix]
    [HarmonyPatch(typeof(CorpseItems), nameof(CorpseItems.ActivatePickup))]
    private static void CorpseActivated(CorpseItems __instance) =>
        Coop.Current?.Pickups.OnCorpseActivated(__instance);

    /// <summary>A placed (saved) rosary is one-take; dropped ones each player collects.</summary>
    [HarmonyPostfix]
    [HarmonyPatch(typeof(CurrencyObjectBase), nameof(CurrencyObjectBase.Collect))]
    private static void CurrencyTaken(CurrencyObjectBase __instance, bool __result)
    {
        if (__result)
        {
            Coop.Current?.Pickups.OnLocalCurrency(__instance);
        }
    }

    /// <summary>The same checks the game makes before it starts a pickup.</summary>
    private static void Claim(CollectableItemPickup pickup)
    {
        if (!pickup.activatedRead && Time.timeAsDouble >= pickup.canPickupTime)
        {
            Coop.Current?.Pickups.OnLocalItem(pickup);
        }
    }
}

/// <summary>Every rosary or shard spent, for the unsynced-purchase log (user note 1).</summary>
[HarmonyPatch(typeof(CurrencyManager), nameof(CurrencyManager.ChangeCurrency))]
internal static class SpendPatches
{
    private static void Prefix(int amount, CurrencyType type)
    {
        if (amount < 0)
        {
            Coop.Current?.Spending.OnSpent(-amount, type);
        }
    }
}

/// <summary>A purchase closes the partner's open shop (3.4 a).</summary>
[HarmonyPatch(typeof(ShopItem), nameof(ShopItem.SetPurchased))]
internal static class ShopPatches
{
    private static void Postfix() => Coop.Current?.Shops.OnLocalPurchase();
}

/// <summary>Crest unlocks share across players while equipped tools stay per-player.</summary>
[HarmonyPatch(typeof(ToolCrest), nameof(ToolCrest.Unlock))]
internal static class CrestUnlockPatches
{
    private static void Prefix(ToolCrest __instance, out bool __state) => __state = !__instance.IsUnlocked;

    private static void Postfix(ToolCrest __instance, bool __state)
    {
        if (__state)
        {
            Coop.Current?.World.OnLocalCrestUnlocked(__instance.name);
        }
    }
}

/// <summary>Memory Locket crest-slot unlocks share across players without touching equipped tools.</summary>
[HarmonyPatch(typeof(InventoryToolCrestSlot), nameof(InventoryToolCrestSlot.SaveData), MethodType.Setter)]
internal static class CrestSlotUnlockPatches
{
    private static void Prefix(
        InventoryToolCrestSlot __instance,
        ToolCrestsData.SlotData value,
        out bool __state)
    {
        bool normalSlot = __instance.setSavedDataOverride is null && __instance.Crest;
        __state = normalSlot && value.IsUnlocked && !__instance.SaveData.IsUnlocked;
    }

    private static void Postfix(InventoryToolCrestSlot __instance, bool __state)
    {
        if (__state && __instance.Crest)
        {
            Coop.Current?.World.OnLocalCrestSlotUnlocked(__instance.Crest.name, __instance.SlotIndex);
        }
    }
}

/// <summary>Story, temp, and new crest auto-equips sync (deferred while partner is in memory).</summary>
[HarmonyPatch(
    typeof(ToolItemManager),
    nameof(ToolItemManager.AutoEquip),
    [typeof(ToolCrest), typeof(bool), typeof(bool)])]
internal static class CrestAutoEquipPatches
{
    private static void Prefix(ToolCrest? crest, bool markTemp, out (bool Sync, string Name) __state)
    {
        bool sync = crest is null || markTemp || crest.IsHidden || crest.IsBaseVersion;
        __state = (sync, crest is not null ? crest.name : "");
    }

    private static void Postfix(bool markTemp, bool removeTools, (bool Sync, string Name) __state)
    {
        if (__state.Sync)
        {
            Coop.Current?.World.OnLocalCrestAutoEquipped(__state.Name, markTemp, removeTools);
        }
    }
}

/// <summary>Tool replacements and removals apply to both players' local loadouts.</summary>
[HarmonyPatch]
internal static class ToolEquipUpdatePatches
{
    [HarmonyPostfix]
    [HarmonyPatch(
        typeof(ToolItemManager),
        nameof(ToolItemManager.ReplaceToolEquips),
        [typeof(ToolItem), typeof(ToolItem)])]
    private static void Replaced(ToolItem? oldTool, ToolItem? newTool)
    {
        if (oldTool)
        {
            Coop.Current?.World.OnLocalToolEquipUpdated(oldTool!.name, newTool ? newTool!.name : "");
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(ToolItemManager), nameof(ToolItemManager.RemoveToolFromAllCrests))]
    private static void Removed(ToolItem? tool)
    {
        if (tool)
        {
            Coop.Current?.World.OnLocalToolEquipUpdated(tool!.name, "");
        }
    }
}

/// <summary>Timed delivery parcels keep one host clock and do not break when the friend joins.</summary>
[HarmonyPatch]
internal static class DeliveryQuestPatches
{
    [HarmonyPrefix]
    [HarmonyPatch(typeof(DeliveryQuestItem), nameof(DeliveryQuestItem.BreakTimedNoEffects))]
    private static bool SkipBreakOnFriendJoin() => Coop.Current?.IsFriend != true;

    [HarmonyPrefix]
    [HarmonyPatch(typeof(HeroController), "TickDeliveryItems")]
    private static bool HostOnlyClock() => Coop.Current is not { InCoop: true, IsHost: false };
}
