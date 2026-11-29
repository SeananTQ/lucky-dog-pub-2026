#if DEBUG
using Godot;
using DataTables;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace LuckyDogRise;

public partial class CollectionVictoryRewardSmoke
{
    private static SaveLoadResult LoadGraduationProfile() =>
        (SaveLoadResult)typeof(GameData).GetMethod("LoadProfileWithDemoGraduationMigration",
            BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;

    private static void VerifyDemoGraduationMigration()
    {
        var previousChannel = BuildInfo.SelectedDebugGameplayChannel;
        try
        {
            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Demo);
            // Midway players do not receive graduation outfits or lose their current progress.
            var midway = SaveManager.CreateDefaultProfile();
            midway.Chips = 8123;
            midway.CollectionEventRevealedItemIdsByEvent = new() { [DemoGraduationRewards.EventId] = [2003] };
            SaveManager.Save(midway);
            var untouched = LoadGraduationProfile().Profile;
            Require(untouched.Chips == 8123 && !untouched.OwnedItemCounts.ContainsKey(2035)
                && !untouched.OwnedItemCounts.ContainsKey(13001)
                && untouched.CollectionEventVictoryRewardClaimedEventIds?.Count is not > 0,
                "An unfinished Demo save must not graduate during migration.");

            foreach (var equipment in new[] { "legacy", "other", "empty" })
            foreach (var alreadyOwned in new[] { false, true })
            {
                var profile = SaveManager.CreateDefaultProfile();
                profile.Chips = 8123;
                profile.TotalPlaySeconds = 456;
                profile.OwnedItemCounts[2034] = 3; // Even anomalous duplicate legacy copies yield one pair.
                profile.OwnedItemCounts[2001] = 2;
                profile.OwnedItemCounts[13002] = 1;
                profile.OwnedItemCounts[9004] = 11;
                profile.NewItemIds = [2034, 2001];
                profile.CollectionEventVictoryRewardClaimedEventIds = [DemoGraduationRewards.EventId];
                profile.CollectionEventVictoryCompletedAtUnixSecondsByEvent = new() { [DemoGraduationRewards.EventId] = 1700000000 };
                profile.CollectionEventRevealedItemIdsByEvent = new() { [DemoGraduationRewards.EventId] = [2003, 2009] };
                profile.CollectionEventFirstDogCallToActionShownEventIds = [DemoGraduationRewards.EventId];
                profile.WishlistCallToActionPageOpened = true;
                if (alreadyOwned)
                {
                    profile.OwnedItemCounts[2035] = 2;
                    profile.OwnedItemCounts[13001] = 4;
                }
                if (equipment != "empty")
                {
                    profile.EquippedItemIdsByType[nameof(EItemType.Headwear)] = equipment == "legacy" ? 2034 : 2001;
                    profile.EquippedItemIdsByType[nameof(EItemType.PawAccessory)] = 13002;
                }
                SaveManager.Save(profile);
                var before = SaveManager.LoadOrCreateDetailed().Profile;
                Require(SaveIntegrity.Verify(before), "Fixture save must have a valid signature.");
                var migrated = LoadGraduationProfile().Profile;
                var expectedHatCount = alreadyOwned ? 3 : 1;
                var expectedBottleCount = alreadyOwned ? 5 : 1;
                Require(!migrated.OwnedItemCounts.ContainsKey(2034) && !migrated.OwnedItemIds.Contains(2034)
                    && !migrated.NewItemIds.Contains(2034) && !migrated.EquippedItemIdsByType.Values.Contains(2034)
                    && migrated.OwnedItemCounts[2035] == expectedHatCount
                    && migrated.OwnedItemCounts[13001] == expectedBottleCount,
                    "Legacy inventory was not replaced by exactly one cap and one bottle.");
                Require(migrated.NewItemIds.Contains(2001)
                    && migrated.NewItemIds.Contains(2035) == !alreadyOwned
                    && migrated.NewItemIds.Contains(13001) == !alreadyOwned,
                    "Migration must preserve unrelated New flags and only mark first acquisitions.");
                Require(migrated.Chips == before.Chips && migrated.TotalPlaySeconds == before.TotalPlaySeconds
                    && migrated.OwnedItemCounts[9004] == 11
                    && migrated.OwnedItemCounts[2001] == 2
                    && JsonSerializer.Serialize(migrated.BlindBoxRuntimeState) == JsonSerializer.Serialize(before.BlindBoxRuntimeState)
                    && migrated.CollectionEventVictoryRewardClaimedEventIds!.SequenceEqual(before.CollectionEventVictoryRewardClaimedEventIds!)
                    && migrated.CollectionEventVictoryCompletedAtUnixSecondsByEvent![DemoGraduationRewards.EventId] == 1700000000
                    && migrated.CollectionEventRevealedItemIdsByEvent![DemoGraduationRewards.EventId].SequenceEqual([2003, 2009])
                    && migrated.WishlistCallToActionPageOpened,
                    "Migration changed progression, consumables, or the original graduation record.");
                var inventory = new PlayerInventory();
                inventory.LoadState(migrated.OwnedItemCounts, migrated.EquippedItemIdsByType, migrated.NewItemIds);
                Require(inventory.GetEquipped(EItemType.Headwear)?.Id == (equipment == "legacy" ? 2035 : equipment == "other" ? 2001 : (int?)null)
                    && inventory.GetEquipped(EItemType.PawAccessory)?.Id == (equipment == "legacy" ? 13001 : equipment == "other" ? 13002 : (int?)null),
                    "Only a worn legacy outfit should change the equipped cap/bottle.");

                var savePath = SaveManager.AbsoluteSavePath;
                var backup = JsonSerializer.Deserialize<SaveProfile>(File.ReadAllText(
                    Path.Combine(Path.GetDirectoryName(savePath)!, "profile_0.backup.json")))!;
                Require(backup.OwnedItemCounts.ContainsKey(2034) && SaveIntegrity.Verify(backup),
                    "Migration must preserve the signed pre-migration backup.");
                var persistedBytes = File.ReadAllBytes(savePath);
                var reloaded = LoadGraduationProfile();
                Require(reloaded.Disposition == SaveLoadDisposition.Primary && SaveIntegrity.Verify(reloaded.Profile)
                    && reloaded.Profile.OwnedItemCounts[2035] == expectedHatCount
                    && reloaded.Profile.OwnedItemCounts[13001] == expectedBottleCount
                    && File.ReadAllBytes(savePath).SequenceEqual(persistedBytes),
                    "Reload must accept the new signature without granting or rewriting the migration again.");
            }

            // A Release/Playtest inventory can still contain the old Steam item; it is not a Demo migration.
            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Standard);
            var nonDemo = SaveManager.CreateDefaultProfile();
            nonDemo.OwnedItemCounts[2034] = 1;
            SaveManager.Save(nonDemo);
            var nonDemoLoaded = LoadGraduationProfile().Profile;
            Require(nonDemoLoaded.OwnedItemCounts.ContainsKey(2034)
                && !nonDemoLoaded.OwnedItemCounts.ContainsKey(2035)
                && !nonDemoLoaded.OwnedItemCounts.ContainsKey(13001),
                "Non-Demo inventory must not be migrated.");
        }
        finally
        {
            BuildInfo.ConfigureDebugGameplayChannel(previousChannel);
        }
        GD.Print("[DemoGraduationMigration] PASS: signed save/backup, worn/other/empty slots, existing rewards, repeat load and channel isolation.");
    }

    private void VerifyGraduationPageRewards()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var previousChannel = BuildInfo.SelectedDebugGameplayChannel;
        BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Demo);
        SettingsManager.SaveAutoEquipNewOutfits(false);
        using var data = new GameData();
        SaveManager.Save(SaveManager.CreateDefaultProfile());
        typeof(GameData).GetField("_saveDataMode", flags)!.SetValue(data, SettingsManager.SaveDataMode.LocalSave);
        ResetInventory(data.Inventory);
        var panel = GD.Load<PackedScene>("res://Scenes/App/SystemPanel.tscn").Instantiate<SystemPanelController>();
        try
        {
            AddChild(panel);
            typeof(SystemPanelController).GetField("_gameData", flags)!.SetValue(panel, data);
            typeof(SystemPanelController).GetMethod("ConfigureCollectionEventPage", flags)!.Invoke(panel, null);
            var page = (CollectionEventPageController)typeof(SystemPanelController).GetField("_collectionEventContent", flags)!.GetValue(panel)!;
            var observedInventoryChanges = 0;
            data.Inventory.InventoryChanged += () =>
            {
                // Mirror GameData's normal event forwarding without its platform startup.
                data.EmitSignal(GameData.SignalName.InventoryChanged);
                observedInventoryChanges++;
                var duringGrant = JsonSerializer.Deserialize<SaveProfile>(File.ReadAllText(SaveManager.AbsoluteSavePath))!;
                Require(duringGrant.CollectionEventVictoryRewardClaimedEventIds?.Contains(DemoGraduationRewards.EventId) != true,
                    "Page refresh must not persist a claimed event while the reward bundle is incomplete.");
            };
            Require(page.CompleteVictoryRewardClaim() && data.Inventory.IsEquipped(2035)
                && data.Inventory.IsEquipped(13001) && data.Inventory.GetCount(9004) == 7
                && !data.Inventory.Owns(2034),
                "Real celebration page must pass both new outfit IDs to the grant path.");
            var persisted = SaveManager.LoadOrCreateDetailed().Profile;
            Require(observedInventoryChanges >= 3 && SaveIntegrity.Verify(persisted)
                && persisted.CollectionEventVictoryRewardClaimedEventIds!.Contains(DemoGraduationRewards.EventId)
                && persisted.OwnedItemCounts[2035] == 1 && persisted.OwnedItemCounts[13001] == 1
                && persisted.OwnedItemCounts[9004] == 7
                && persisted.EquippedItemIdsByType[nameof(EItemType.Headwear)] == 2035
                && persisted.EquippedItemIdsByType[nameof(EItemType.PawAccessory)] == 13001,
                "The final signed save must contain the entire reward, equipment and claim receipt together.");
        }
        finally
        {
            panel.Free();
            data.Free();
            BuildInfo.ConfigureDebugGameplayChannel(previousChannel);
        }
        GD.Print("[DemoGraduationPage] PASS: real page definition and completion callback grant/equip both items.");
    }
}
#endif
