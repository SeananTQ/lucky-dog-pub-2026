#if DEBUG
using Godot;
using DataTables;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace LuckyDogRise;

public partial class CollectionVictoryRewardSmoke
{
    private static void VerifyDemoGraduationPresetMigration()
    {
        var previousChannel = BuildInfo.SelectedDebugGameplayChannel;
        try
        {
            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Demo);
            var fixture = new OutfitPresetCloudDocument();
            AddPreset(0, 2034);          // Old combination, no independent paw slot.
            AddPreset(1, 2032);          // Unrelated outfit must stay untouched.
            AddPreset(2, 2034, 13002);   // Keep a separately selected paw accessory.
            AddPreset(3, 2034, deleted: true);
            AddPreset(4, 2034, 0);       // Explicitly empty paw slot.
            AddPreset(5, 2035);          // A new cap alone must not gain a bottle.
            VerifyPresetDocumentMigration(fixture, "cases");

            // Optional real baseline is read only; all writes stay in the isolated user directory.
            var realFixturePath = System.Environment.GetEnvironmentVariable("LUCKYDOG_DEMO_PRESET_FIXTURE");
            if (!string.IsNullOrWhiteSpace(realFixturePath))
            {
                var bytes = File.ReadAllBytes(realFixturePath);
                VerifyPresetDocumentMigration(JsonSerializer.Deserialize<OutfitPresetCloudDocument>(bytes)!, "real-baseline");
                Require(bytes.SequenceEqual(File.ReadAllBytes(realFixturePath)), "Real preset baseline was modified.");
                GD.Print("[DemoPresetMigration] Real baseline copy: PASS.");
            }

            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Standard);
            var nonDemoContext = AccountStorageContext.ForDevelopment("preset-standard-" + Guid.NewGuid().ToString("N"));
            var nonDemoPath = ProjectSettings.GlobalizePath(nonDemoContext.OutfitPresetCloudLocalPath);
            Directory.CreateDirectory(Path.GetDirectoryName(nonDemoPath)!);
            File.WriteAllText(nonDemoPath, JsonSerializer.Serialize(fixture));
            var originalBytes = File.ReadAllBytes(nonDemoPath);
            using (var standard = new OutfitPresetCloudSynchronizer(null, nonDemoContext, new PlayerInventory()))
            {
                Require(standard.GetSlots()[0].EquippedItemIdsByType[nameof(EItemType.Headwear)] == 2034
                    && originalBytes.SequenceEqual(File.ReadAllBytes(nonDemoPath)),
                    "Non-Demo presets must not be migrated or rewritten.");
            }

            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Demo);
            var emptyContext = AccountStorageContext.ForDevelopment("preset-empty-" + Guid.NewGuid().ToString("N"));
            using var empty = new OutfitPresetCloudSynchronizer(null, emptyContext, new PlayerInventory());
            Require(empty.GetSlots().All(slot => !slot.IsOccupied)
                && !File.Exists(ProjectSettings.GlobalizePath(emptyContext.OutfitPresetCloudLocalPath)),
                "Loading an account without presets must not create a preset file.");

            void AddPreset(int index, int hat, int? paw = null, bool deleted = false)
            {
                var equipment = new Dictionary<string, int>
                {
                    [nameof(EItemType.Dog)] = 1013,
                    [nameof(EItemType.Headwear)] = hat,
                    [nameof(EItemType.Table)] = 6008,
                };
                if (paw.HasValue)
                    equipment[nameof(EItemType.PawAccessory)] = paw.Value;
                fixture.Slots[index] = new OutfitPresetSlotRecord
                {
                    SlotIndex = index,
                    UpdatedAtUnixMilliseconds = 1700000000000 + index,
                    Deleted = deleted,
                    EquippedItemIdsByType = equipment,
                };
            }
        }
        finally
        {
            BuildInfo.ConfigureDebugGameplayChannel(previousChannel);
        }
        GD.Print("[DemoPresetMigration] PASS: persisted repair, existing paw accessory, tombstones, migrated inventory, apply, repeat load and channel isolation.");
    }

    private static void VerifyPresetDocumentMigration(OutfitPresetCloudDocument original, string label)
    {
        var context = AccountStorageContext.ForDevelopment("preset-" + label + "-" + Guid.NewGuid().ToString("N"));
        var path = ProjectSettings.GlobalizePath(context.OutfitPresetCloudLocalPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(original));

        // Reproduce the already-migrated inventory: the legacy item is no longer owned.
        var profile = SaveManager.CreateDefaultProfile();
        foreach (var id in original.Slots.Values.SelectMany(slot => slot.EquippedItemIdsByType.Values)
                     .Where(id => id > 0 && id != 2034).Append(2035).Append(13001))
            profile.OwnedItemCounts[id] = 1;
        profile.OwnedItemCounts.Remove(2034);
        var inventory = new PlayerInventory();
        inventory.LoadState(profile.OwnedItemCounts, profile.EquippedItemIdsByType, profile.NewItemIds);
        var ownedBefore = JsonSerializer.Serialize(inventory.GetOwnedItemCounts());
        var equippedBefore = JsonSerializer.Serialize(inventory.GetEquippedIdsByTypeName());
        var newBefore = inventory.GetNewItemIds().ToArray();

        using (var synchronizer = new OutfitPresetCloudSynchronizer(null, context, inventory))
        {
            Require(ownedBefore == JsonSerializer.Serialize(inventory.GetOwnedItemCounts())
                && equippedBefore == JsonSerializer.Serialize(inventory.GetEquippedIdsByTypeName())
                && newBefore.SequenceEqual(inventory.GetNewItemIds()),
                "Preset repair must not grant items, equip anything, or change New flags.");
            var persisted = JsonSerializer.Deserialize<OutfitPresetCloudDocument>(File.ReadAllText(path))!;
            Require(persisted.Slots.Count == original.Slots.Count, "Preset slots were lost or created.");
            foreach (var (index, oldSlot) in original.Slots)
            {
                var slot = persisted.Slots[index];
                var migrated = !oldSlot.Deleted
                    && oldSlot.EquippedItemIdsByType.GetValueOrDefault(nameof(EItemType.Headwear)) == 2034;
                var expected = oldSlot.Deleted ? new Dictionary<string, int>()
                    : new Dictionary<string, int>(oldSlot.EquippedItemIdsByType);
                if (migrated)
                {
                    expected[nameof(EItemType.Headwear)] = 2035;
                    if (expected.GetValueOrDefault(nameof(EItemType.PawAccessory)) <= 0)
                        expected[nameof(EItemType.PawAccessory)] = 13001;
                }
                Require(slot.Deleted == oldSlot.Deleted && slot.SlotIndex == oldSlot.SlotIndex
                    && slot.EquippedItemIdsByType.Count == expected.Count
                    && expected.All(pair => slot.EquippedItemIdsByType.GetValueOrDefault(pair.Key) == pair.Value)
                    && (migrated ? slot.UpdatedAtUnixMilliseconds >= oldSlot.UpdatedAtUnixMilliseconds
                        : slot.UpdatedAtUnixMilliseconds == oldSlot.UpdatedAtUnixMilliseconds),
                    $"Preset {index} did not preserve its unrelated equipment or metadata.");
                if (oldSlot.Deleted)
                    Require(!synchronizer.GetSlots()[index].IsOccupied, "Deleted preset was resurrected.");
                else
                {
                    Require(synchronizer.TryApplySlot(index, out var message), $"Repaired preset cannot apply: {message}");
                    if (migrated)
                        Require(inventory.IsEquipped(2035)
                            && inventory.IsEquipped(expected[nameof(EItemType.PawAccessory)]),
                            "Repaired preset did not equip the new cap and expected paw accessory.");
                }
            }
        }
        var persistedBytes = File.ReadAllBytes(path);
        var writeTime = File.GetLastWriteTimeUtc(path);
        using var reloaded = new OutfitPresetCloudSynchronizer(null, context, inventory);
        Require(persistedBytes.SequenceEqual(File.ReadAllBytes(path)) && writeTime == File.GetLastWriteTimeUtc(path)
            && ownedBefore == JsonSerializer.Serialize(inventory.GetOwnedItemCounts()) && !inventory.Owns(2034),
            "Repeated preset load must not rewrite the file or grant any items.");
    }
}
#endif
