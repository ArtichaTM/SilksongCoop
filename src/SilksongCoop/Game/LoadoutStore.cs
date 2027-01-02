using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SilksongCoop.Rules;

namespace SilksongCoop.Game;

/// <summary>D20, D28: the friend's crest, tools and skills, one file per host on the friend's PC.</summary>
internal static class LoadoutStore
{
    private static string Folder => Path.Combine(Paths.ConfigPath, "SilksongCoop");

    public static string FileFor(string host, int port)
    {
        string safe = string.Concat($"{host}_{port}".Split(Path.GetInvalidFileNameChars()));
        return Path.Combine(Folder, $"loadout_{safe}.json");
    }

    public static void Save(string file, PlayerData data)
    {
        JsonSerializer json = Serializer();
        JObject loadout = [];
        foreach (string name in FieldRules.Loadout)
        {
            object? value = Field(name).GetValue(data);
            loadout[name] = value is null ? JValue.CreateNull() : JToken.FromObject(value, json);
        }
        Directory.CreateDirectory(Folder);
        File.WriteAllText(file, loadout.ToString(Formatting.Indented));
    }

    /// <summary>
    /// Puts the stored loadout into a save before it loads; false when there is none yet. Keeps the host's
    /// unlock flags intact and strips only unavailable tools or crests instead of discarding the whole file.
    /// </summary>
    public static bool Restore(string file, PlayerData data, out string? adjusted)
    {
        adjusted = null;
        if (!File.Exists(file))
        {
            return false;
        }
        JsonSerializer json = Serializer();
        JObject loadout = JObject.Parse(File.ReadAllText(file));
        T? Read<T>(string name) where T : class => loadout[name]?.ToObject<T>(json);
        string? current = Read<string>(nameof(PlayerData.CurrentCrestID));
        string? previous = Read<string>(nameof(PlayerData.PreviousCrestID));
        ToolCrestsData equips = Read<ToolCrestsData>(nameof(PlayerData.ToolEquips)) ?? new();
        FloatingCrestSlotsData extra = Read<FloatingCrestSlotsData>(nameof(PlayerData.ExtraToolEquips))
            ?? new();
        List<string> notes = [];
        RestoreCrestChoice(data, current, previous, notes);
        EquipCrests(data, equips, notes);
        EquipExtra(data, extra, notes);
        if (notes.Count > 0)
        {
            adjusted = string.Join(", ", notes);
        }
        return true;
    }

    private static void RestoreCrestChoice(
        PlayerData host,
        string? storedCurrent,
        string? storedPrevious,
        List<string> notes)
    {
        bool hostForced = host.IsCurrentCrestTemp || IsHidden(host.CurrentCrestID);
        if (hostForced)
        {
            if (UsableCrest(host, storedCurrent))
            {
                host.PreviousCrestID = PromoteUpgraded(host, storedCurrent!);
            }
            return;
        }
        if (UsableCrest(host, storedCurrent) && !IsHidden(storedCurrent))
        {
            host.CurrentCrestID = PromoteUpgraded(host, storedCurrent!);
        }
        else if (!string.IsNullOrEmpty(storedCurrent))
        {
            notes.Add($"crest {storedCurrent} unavailable");
        }
        if (UsableCrest(host, storedPrevious))
        {
            host.PreviousCrestID = PromoteUpgraded(host, storedPrevious!);
        }
    }

    private static bool UsableCrest(PlayerData host, string? crest) =>
        !string.IsNullOrEmpty(crest) && host.ToolEquips.GetData(crest!).IsUnlocked;

    private static bool IsHidden(string? crest) =>
        !string.IsNullOrEmpty(crest) && ToolItemManager.GetCrestByName(crest!) is { IsHidden: true };

    private static string PromoteUpgraded(PlayerData host, string crestId)
    {
        ToolCrest? crest = ToolItemManager.GetCrestByName(crestId);
        while (crest?.upgradedVersion is { } next && host.ToolEquips.GetData(next.name).IsUnlocked)
        {
            crest = next;
        }
        return crest ? crest!.name : crestId;
    }

    private static bool UsableTool(PlayerData host, string? tool)
    {
        if (string.IsNullOrEmpty(tool))
        {
            return false;
        }
        ToolItemsData.Data saved = host.Tools.GetData(tool!);
        return saved.IsUnlocked && !saved.IsHidden;
    }

    /// <summary>Moves equipped tools into unlocked host slots while keeping the host's unlocks.</summary>
    private static void EquipCrests(PlayerData host, ToolCrestsData equips, List<string> notes)
    {
        foreach (string crest in equips.GetValidNames())
        {
            if (!host.ToolEquips.GetData(crest).IsUnlocked)
            {
                continue;
            }
            List<ToolCrestsData.SlotData>? stored = equips.GetData(crest).Slots;
            ToolCrestsData.Data hosts = host.ToolEquips.GetData(crest);
            if (stored is null || hosts.Slots is null)
            {
                continue;
            }
            for (int i = 0; i < hosts.Slots.Count; i++)
            {
                ToolCrestsData.SlotData slot = hosts.Slots[i];
                string wanted = i < stored.Count ? stored[i].EquippedTool : "";
                if (!slot.IsUnlocked || string.IsNullOrEmpty(wanted))
                {
                    slot.EquippedTool = "";
                }
                else if (UsableTool(host, wanted))
                {
                    slot.EquippedTool = wanted;
                }
                else
                {
                    slot.EquippedTool = "";
                    notes.Add($"stripped locked tool {wanted}");
                }
                hosts.Slots[i] = slot;
            }
            host.ToolEquips.SetData(crest, hosts);
        }
    }

    private static void EquipExtra(PlayerData host, FloatingCrestSlotsData extra, List<string> notes)
    {
        foreach (string name in extra.GetValidNames())
        {
            ToolCrestsData.SlotData hosts = host.ExtraToolEquips.GetData(name);
            string wanted = extra.GetData(name).EquippedTool;
            if (string.IsNullOrEmpty(wanted) || UsableTool(host, wanted))
            {
                hosts.EquippedTool = wanted;
            }
            else
            {
                hosts.EquippedTool = "";
                notes.Add($"stripped locked tool {wanted}");
            }
            host.ExtraToolEquips.SetData(name, hosts);
        }
    }

    private static FieldInfo Field(string name)
    {
        FieldInfo? field = typeof(PlayerData).GetField(name, BindingFlags.Public | BindingFlags.Instance);
        return field ?? throw new MissingFieldException(nameof(PlayerData), name);
    }

    private static JsonSerializer Serializer()
    {
        SaveDataUtility.CreateJsonObjects();
        return SaveDataUtility._serializer;
    }
}
