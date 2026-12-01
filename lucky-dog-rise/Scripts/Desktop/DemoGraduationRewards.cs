using DataTables;
using System;
using System.Collections.Generic;
using System.Linq;

namespace LuckyDogRise;

/// <summary>Demo graduation rewards and the one-time replacement of the old combined outfit.</summary>
internal static class DemoGraduationRewards
{
    public const string EventId = "demo-next-fest-2026";
    public const int LegacyCombinedItemId = 2034;
    public const int HeadwearItemId = 2035;
    public const int PawAccessoryItemId = 13001;

    // Called only after SaveManager has verified and normalized the account's local save.
    // Removing the legacy item is the migration receipt: subsequent loads cannot grant again.
    public static bool MigrateLegacyOutfit(SaveProfile profile)
    {
        if (!BuildCapabilities.CollectionEvents
            || !profile.OwnedItemCounts.TryGetValue(LegacyCombinedItemId, out var legacyCount)
            || legacyCount <= 0)
            return false;

        ValidateReplacementItems();

        var headwearCount = profile.OwnedItemCounts.GetValueOrDefault(HeadwearItemId);
        var pawAccessoryCount = profile.OwnedItemCounts.GetValueOrDefault(PawAccessoryItemId);
        // Resolve both counts before changing the profile; never persist a partial replacement.
        var nextHeadwearCount = checked(headwearCount + 1);
        var nextPawAccessoryCount = checked(pawAccessoryCount + 1);
        var wasEquipped = profile.EquippedItemIdsByType.GetValueOrDefault(nameof(EItemType.Headwear))
            == LegacyCombinedItemId;

        profile.OwnedItemCounts.Remove(LegacyCombinedItemId);
        profile.OwnedItemCounts[HeadwearItemId] = nextHeadwearCount;
        profile.OwnedItemCounts[PawAccessoryItemId] = nextPawAccessoryCount;
        profile.OwnedItemIds = profile.OwnedItemCounts.Keys.OrderBy(id => id).ToList();
        profile.NewItemIds.RemoveAll(id => id == LegacyCombinedItemId);
        if (headwearCount == 0 && !profile.NewItemIds.Contains(HeadwearItemId))
            profile.NewItemIds.Add(HeadwearItemId);
        if (pawAccessoryCount == 0 && !profile.NewItemIds.Contains(PawAccessoryItemId))
            profile.NewItemIds.Add(PawAccessoryItemId);
        profile.RecoveredItemCounts?.Remove(LegacyCombinedItemId);
        profile.ExpectedPlatformItemIncreaseCounts?.Remove(LegacyCombinedItemId);

        foreach (var slot in profile.EquippedItemIdsByType
                     .Where(pair => pair.Value == LegacyCombinedItemId).Select(pair => pair.Key).ToArray())
            profile.EquippedItemIdsByType.Remove(slot);
        if (wasEquipped)
        {
            profile.EquippedItemIdsByType[nameof(EItemType.Headwear)] = HeadwearItemId;
            profile.EquippedItemIdsByType[nameof(EItemType.PawAccessory)] = PawAccessoryItemId;
        }
        return true;
    }

    // Presets live in a separate file and may outlast the inventory migration.
    // Repair references on load even when the player no longer owns the legacy item.
    public static bool MigrateLegacyOutfitPresets(OutfitPresetCloudDocument document)
    {
        if (!BuildCapabilities.CollectionEvents)
            return false;

        var slots = document.Slots.Values
            .Where(slot => !slot.Deleted
                && slot.EquippedItemIdsByType.GetValueOrDefault(nameof(EItemType.Headwear))
                    == LegacyCombinedItemId)
            .ToArray();
        if (slots.Length == 0)
            return false;

        ValidateReplacementItems();
        var updatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var slot in slots)
        {
            slot.EquippedItemIdsByType[nameof(EItemType.Headwear)] = HeadwearItemId;
            if (slot.EquippedItemIdsByType.GetValueOrDefault(nameof(EItemType.PawAccessory)) <= 0)
                slot.EquippedItemIdsByType[nameof(EItemType.PawAccessory)] = PawAccessoryItemId;
            slot.UpdatedAtUnixMilliseconds = Math.Max(slot.UpdatedAtUnixMilliseconds, updatedAt);
        }
        return true;
    }

    private static void ValidateReplacementItems()
    {
        if (LubanData.Tables.TbItem.GetOrDefault(HeadwearItemId)?.ItemType != EItemType.Headwear
            || LubanData.Tables.TbItem.GetOrDefault(PawAccessoryItemId)?.ItemType != EItemType.PawAccessory)
            throw new InvalidOperationException("Demo graduation replacement items are missing or have invalid types.");
    }
}
