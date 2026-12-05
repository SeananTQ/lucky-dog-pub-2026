#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DataTables;
using Godot;
using Luban.SimpleJSON;

namespace LuckyDogRise;

internal static class ItemAvailabilityRegressionSmoke
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Item availability: " + message);
    }

    public static void Run()
    {
        var previousChannel = BuildInfo.SelectedDebugGameplayChannel;
        try
        {
            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Standard);
            VerifyInventoryAndPresets(EAcquisitionType.Retired);
            VerifyInventoryAndPresets(EAcquisitionType.Disabled);
            VerifyDefinitionValidation();
            VerifySharedDogSkins();
            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Demo);
            VerifyGraduationMigration();
            GD.Print("[ItemAvailabilityRegressionSmoke] Passed retired/disabled inventory, presets, Steam definition checks, shared skins and Demo migration.");
        }
        finally { BuildInfo.ConfigureDebugGameplayChannel(previousChannel); }
    }

    private static void VerifyInventoryAndPresets(EAcquisitionType state)
    {
        const int hat = 2031;
        using var fixture = OverrideItem(hat, state, hidden: false);
        var item = LubanData.Tables.TbItem.Get(hat);
        var usable = state == EAcquisitionType.Retired;
        var inventory = new PlayerInventory();
        var equipped = new Dictionary<string, int> { [nameof(EItemType.Headwear)] = hat };
        var owned = InitialItems();
        owned[hat] = 3;
        inventory.LoadState(owned, equipped, [hat], false);
        Require(inventory.GetCount(hat) == 3, "historic ownership must survive both states");
        Require(inventory.IsEquipped(hat) == usable, "load must only remove disabled equipment");
        Require(inventory.GetOwnedOfType(EItemType.Headwear).Any(x => x.Id == hat) == usable,
            "disabled items must not appear in bag candidates even without a hidden flag");
        Require(inventory.IsNew(hat) == usable, "disabled items must not retain inaccessible New markers");
        inventory.Equip(hat);
        Require(inventory.IsEquipped(hat) == usable, "direct equip must honor status");
        inventory.ToggleEquip(hat);
        inventory.ToggleEquip(hat);
        Require(inventory.GetEquipped(EItemType.Headwear)?.Id != hat || usable, "toggle must not equip disabled items");
        Require(inventory.TryApplyEquipmentPreset(equipped, out _), "old presets should still be applicable");
        Require(inventory.IsEquipped(hat) == usable, "preset application must skip disabled slots");
        Require(inventory.GetOutfitPresetEquippedIdsByTypeName().Values.Contains(hat) == usable,
            "new presets must not save disabled items");
        Require(!ItemAvailability.CanAcquire(item), "neither stopped state can be a new reward");

        var normalized = SaveManager.CreateNormalizedDetachedSnapshotForTesting(new SaveProfile
        {
            OwnedItemCounts = new() { [1001] = 1, [hat] = 3 },
            EquippedItemIdsByType = equipped,
            NewItemIds = [hat],
            RecoveredItemCounts = new() { [hat] = 1 },
        });
        Require(normalized.OwnedItemCounts[hat] == 3, "save normalization must preserve ownership");
        Require(normalized.EquippedItemIdsByType.ContainsValue(hat) == usable, "save equipment normalization");
        Require(normalized.NewItemIds.Contains(hat) == usable, "save New marker cleanup");
        Require((normalized.RecoveredItemCounts?.ContainsKey(hat) == true) == usable, "save recovered-item cleanup");

        var document = new OutfitPresetCloudDocument { Slots = new()
        {
            [0] = new() { SlotIndex = 0, UpdatedAtUnixMilliseconds = 100,
                EquippedItemIdsByType = new() { [nameof(EItemType.Dog)] = 1001, [nameof(EItemType.Headwear)] = hat } },
            [1] = new() { SlotIndex = 1, UpdatedAtUnixMilliseconds = 100, EquippedItemIdsByType = new(equipped) },
        } };
        Require(OutfitPresetCloudSynchronizer.RepairUnavailableItems(document) == !usable, "cloud repair scope");
        Require(document.Slots[0].EquippedItemIdsByType.ContainsValue(1001), "repair must preserve unrelated slots");
        Require(document.Slots[0].EquippedItemIdsByType.ContainsValue(hat) == usable, "cloud repair item status");
        Require(document.Slots[1].Deleted == !usable, "an emptied preset must become a tombstone");
        Require(!OutfitPresetCloudSynchronizer.RepairUnavailableItems(document), "preset cleanup must be idempotent");

        inventory.ResetToDebugAllItems(false);
        Require(inventory.Owns(hat) == usable, "debug all-items must exclude disabled items");
        inventory.SetDebugPreviewEquipment(new Dictionary<EItemType, int?> { [EItemType.Headwear] = hat });
        Require((inventory.GetEquipped(EItemType.Headwear)?.Id == hat) == usable, "debug preview must honor status");

        var data = new GameData();
        try
        {
            typeof(GameData).GetField("_blindBoxLocalTestMode", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(data, true);
            data.Inventory.LoadState(InitialItems(), new Dictionary<string, int>(), emitChanged: false);
            data.AddItem(hat, source: PlayerProgressSource.Debug);
            Require(!data.Inventory.Owns(hat), "local and debug grants must not produce stopped items");
        }
        finally
        {
            data.Free();
        }
    }

    private static Dictionary<int, int> InitialItems() => LubanData.Tables.TbItem.DataList
        .Where(item => item.AcquisitionType == EAcquisitionType.Initial)
        .ToDictionary(item => item.Id, _ => 1);

    private static void VerifyDefinitionValidation()
    {
        using (OverrideItem(2031, EAcquisitionType.Retired, steamHidden: false))
            Require(ItemAvailability.RequiresSteamDefinition(LubanData.Tables.TbItem.Get(2031)), "retired IDs still require definitions");
        using (OverrideItem(2031, EAcquisitionType.Disabled, steamHidden: false))
            Require(ItemAvailability.RequiresSteamDefinition(LubanData.Tables.TbItem.Get(2031)), "visible disabled IDs still require definitions");
        using (OverrideItem(2031, EAcquisitionType.Disabled, steamHidden: true))
            Require(!ItemAvailability.RequiresSteamDefinition(LubanData.Tables.TbItem.Get(2031)), "hidden IDs may be absent from Steam enumeration");
    }

    private static void VerifySharedDogSkins()
    {
        var skin = LubanData.Tables.TbItem.Get(51001).SkinId;
        using var disabledVariant = OverrideItem(51001, EAcquisitionType.Disabled);
        Require(ItemAvailability.CanDisplayDogSkin(skin), "a disabled special variant must not remove its ordinary shared skin");
    }

    private static void VerifyGraduationMigration()
    {
        using var legacy = OverrideItem(2034, EAcquisitionType.Disabled);
        var original = new SaveProfile
        {
            Chips = 12345, TotalPlaySeconds = 6789,
            OwnedItemCounts = new() { [1001] = 1, [2034] = 1 },
            EquippedItemIdsByType = new() { [nameof(EItemType.Dog)] = 1001, [nameof(EItemType.Headwear)] = 2034 },
        };
        var migrated = SaveManager.CreateNormalizedDetachedSnapshotForTesting(original);
        Require(original.OwnedItemCounts.ContainsKey(2034), "normalization must not mutate its input snapshot");
        Require(migrated.DemoGraduationOutfitMigrated && !migrated.OwnedItemCounts.ContainsKey(2034), "legacy replacement must precede disabled cleanup");
        Require(migrated.OwnedItemCounts[2035] == 1 && migrated.OwnedItemCounts[13001] == 1, "graduation replacement grants once");
        Require(migrated.EquippedItemIdsByType[nameof(EItemType.Headwear)] == 2035
            && migrated.EquippedItemIdsByType[nameof(EItemType.PawAccessory)] == 13001, "migration preserves automatic replacement equipment");
        Require(migrated.Chips == 12345 && migrated.TotalPlaySeconds == 6789, "unrelated progress must be unchanged");
        var again = SaveManager.CreateNormalizedDetachedSnapshotForTesting(migrated);
        Require(!again.DemoGraduationOutfitMigrated && again.OwnedItemCounts[2035] == 1 && again.OwnedItemCounts[13001] == 1,
            "repeated load must not grant replacements twice");
        var document = new OutfitPresetCloudDocument { Slots = new()
        {
            [0] = new() { SlotIndex = 0, EquippedItemIdsByType = new() { [nameof(EItemType.Headwear)] = 2034 } },
            [1] = new() { SlotIndex = 1, EquippedItemIdsByType = new()
                { [nameof(EItemType.Headwear)] = 2034, [nameof(EItemType.PawAccessory)] = 13002 } },
        } };
        Require(OutfitPresetCloudSynchronizer.RepairUnavailableItems(document), "legacy presets are migrated");
        Require(document.Slots[0].EquippedItemIdsByType[nameof(EItemType.Headwear)] == 2035
            && document.Slots[0].EquippedItemIdsByType[nameof(EItemType.PawAccessory)] == 13001, "legacy preset replacement");
        Require(document.Slots[1].EquippedItemIdsByType[nameof(EItemType.PawAccessory)] == 13002, "preserve an independently selected paw accessory");
    }

    private static IDisposable OverrideItem(int id, EAcquisitionType state, bool hidden = false, bool steamHidden = false)
    {
        var table = LubanData.Tables.TbItem;
        var map = (Dictionary<int, Item>)table.DataMap;
        var list = (List<Item>)table.DataList;
        var original = map[id];
        var index = list.IndexOf(original);
        var node = JSONNode.Parse(Godot.FileAccess.GetFileAsString("res://Data/Json/tbitem.json"))
            .Children.Single(row => row["Id"].AsInt == id);
        node["AcquisitionType"] = (int)state;
        node["IsHiddenInBag"] = hidden;
        node["SteamHidden"] = steamHidden;
        map[id] = list[index] = Item.DeserializeItem(node);
        return new Restore(() => { map[id] = list[index] = original; });
    }

    private sealed class Restore(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
#endif
