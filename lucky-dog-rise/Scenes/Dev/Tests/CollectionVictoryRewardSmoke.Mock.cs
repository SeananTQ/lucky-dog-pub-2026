#if DEBUG
using Godot;
using DataTables;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace LuckyDogRise;

public partial class CollectionVictoryRewardSmoke
{
    private async Task VerifyMockCollectionCompletion()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        const string eventId = DemoGraduationRewards.EventId;
        const string baselineEvent = "existing-collection";
        var previousChannel = BuildInfo.SelectedDebugGameplayChannel;
        BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Demo);
        BlindBoxService.ConfigureDebugScheduleChannel(DebugGameplayChannel.Demo);
        try
        {
            foreach (var steamMock in new[] { true, false })
            {
                using var data = new GameData();
                ResetInventory(data.Inventory);
                data.Inventory.AddItem(2001, markNew: false, autoEquipNewOutfit: false);
                typeof(GameData).GetField("_saveDataMode", flags)!.SetValue(data, SettingsManager.SaveDataMode.LocalSave);
                typeof(GameData).GetField("_blindBoxService", flags)!.SetValue(data, new BlindBoxService(data));
                typeof(GameData).GetProperty(nameof(GameData.PlayerProgress))!.SetValue(data,
                    new PlayerProgress(AccountStorageContext.ForDevelopment("new-outfit-smoke")));
                typeof(GameData).GetProperty(nameof(GameData.Chips))!.SetValue(data, 50000);
                typeof(GameData).GetMethod("LoadCollectionEventState", flags)!.Invoke(data, [new SaveProfile
                {
                    CollectionEventRevealedItemIdsByEvent = new() { [baselineEvent] = [2001] },
                    CollectionEventVictoryRewardClaimedEventIds = [baselineEvent],
                    CollectionEventVictoryCompletedAtUnixSecondsByEvent = new() { [baselineEvent] = 1700000000 },
                    CollectionEventFirstDogCallToActionShownEventIds = [baselineEvent],
                    CollectionEventPendingFirstDogItemIdsByEvent = new() { ["pending-baseline"] = 1008 },
                    WishlistExitCallToActionSuppressed = true,
                    WishlistCallToActionPageOpened = true,
                }]);
                data.MarkWishlistCallToActionShown();
                var baselineCooldown = data.WishlistCallToActionLastShownAtUnixSeconds;
                data.SaveImmediatelyIfUsingLocalSave();
                var diskBefore = File.ReadAllBytes(SaveManager.AbsoluteSavePath);
                var inventoryBefore = data.Inventory.GetOwnedItemCounts();
                data.SetSteamMockProgressMode(DebugBlindBoxProgressMode.BeginnerSequence);
                Require(steamMock ? data.SetSteamMockSimulationActive(true) : data.SetBlindBoxLocalTestMode(true),
                    "Collection regression must enter the real sandbox lifecycle.");

                var panel = GD.Load<PackedScene>("res://Scenes/App/SystemPanel.tscn").Instantiate<SystemPanelController>();
                try
                {
                    AddChild(panel);
                    typeof(SystemPanelController).GetField("_gameData", flags)!.SetValue(panel, data);
                    typeof(SystemPanelController).GetMethod("ConfigureCollectionEventPage", flags)!.Invoke(panel, null);
                    var page = (CollectionEventPageController)typeof(SystemPanelController)
                        .GetField("_collectionEventContent", flags)!.GetValue(panel)!;
                    var definition = (CollectionEventDefinition)typeof(CollectionEventPageController)
                        .GetField("_definition", flags)!.GetValue(page)!;
                    var allRewards = definition.GrandPrizeItemIds.Concat(definition.CollectionItemIds).Distinct().ToArray();
                    var claimButton = (Button)typeof(CollectionEventPageController)
                        .GetField("_victoryRewardButton", flags)!.GetValue(page)!;
                    data.Inventory.InventoryChanged += () => data.EmitSignal(GameData.SignalName.InventoryChanged);

                    if (steamMock)
                    {
                        // Same advance/open/claim path as the Debug panel; Demo rewards are local.
                        foreach (var schedule in BlindBoxService.GetSequenceSchedules())
                        {
                            Require(data.AdvanceBlindBoxLocalTestPresentation(), "Mock advance must succeed.");
                            var reward = data.TryOpenBlindBox();
                            Require(reward != null && reward.ScheduleId == schedule.Id, "Mock must open the next configured reward.");
                            reward.RewardShown = true;
                            data.ClaimPendingBlindBoxReward();
                        }
                    }
                    else
                    {
                        foreach (var itemId in allRewards)
                            data.AddItem(itemId);
                    }
                    Require(page.AreAllRewardItemsOwned(), "All collection items must be owned before testing the nameplate.");
                    panel.ShowCollectionEventPage();
                    await ToSignal(GetTree().CreateTimer(1.3), SceneTreeTimer.SignalName.Timeout);
                    Require(allRewards.All(page.IsItemRevealed) && !claimButton.Disabled,
                        $"Completed reveal must unlock the nameplate in the sandbox; steamMock={steamMock}.");

                    var claimed = 0;
                    page.VictoryRewardClaimed += () => claimed++;
                    claimButton.EmitSignal(Button.SignalName.Pressed);
                    await ToSignal(GetTree().CreateTimer(0.6), SceneTreeTimer.SignalName.Timeout);
                    Require(claimed == 1 && page.IsVictoryRewardClaimed()
                        && data.Inventory.IsEquipped(2035) && data.Inventory.IsEquipped(13001)
                        && data.Inventory.GetCount(9004) == 7,
                        "Real nameplate click must grant and equip the complete graduation reward.");
                    claimButton.EmitSignal(Button.SignalName.Pressed);
                    Require(claimed == 1, "Claimed nameplate must not grant twice.");
                    data.SetWishlistExitCallToActionSuppressed(false);
                    data.SetWishlistCallToActionPageOpened(false);
                    data.BeginStoreVisit(StoreCallToActionPurpose.Purchase, Error.Ok);
                    data.CompleteStoreVisitsAfterExternalClick();
                    Require(data.PurchaseCallToActionVisited, "Purchase visits must work inside the sandbox.");
                    Require(File.ReadAllBytes(SaveManager.AbsoluteSavePath).SequenceEqual(diskBefore),
                        "Mock graduation must never write the real profile.");

                    void CheckRestored()
                    {
                        Require(!data.IsCollectionEventVictoryRewardClaimed(eventId)
                            && data.GetCollectionEventRevealedItemIds(eventId).Count == 0
                            && data.IsCollectionEventVictoryRewardClaimed(baselineEvent)
                            && data.GetCollectionEventRevealedItemIds(baselineEvent).SetEquals([2001])
                            && data.GetOrCreateCollectionEventVictoryCompletedAtUnixSeconds(baselineEvent) == 1700000000
                            && data.GetPendingCollectionEventFirstDogItemId("pending-baseline") == 1008
                            && data.WishlistCallToActionPageOpened && data.WishlistExitCallToActionSuppressed
                            && !data.PurchaseCallToActionVisited
                            && data.WishlistCallToActionLastShownAtUnixSeconds == baselineCooldown
                            && inventoryBefore.OrderBy(x => x.Key).SequenceEqual(data.Inventory.GetOwnedItemCounts().OrderBy(x => x.Key))
                            && !page.IsVictoryRewardClaimed() && claimButton.Disabled,
                            "Reset/exit must restore both collection state and inventory, including the nameplate UI.");
                    }
                    if (steamMock)
                    {
                        Require(data.ResetSteamMockSimulation(), "Mock reset must succeed after graduation.");
                        CheckRestored();
                        // A second sandbox graduation must be possible after reset.
                        foreach (var itemId in allRewards)
                            data.AddItem(itemId);
                        panel.ShowCollectionEventPage();
                        await ToSignal(GetTree().CreateTimer(1.3), SceneTreeTimer.SignalName.Timeout);
                        Require(!claimButton.Disabled, "Reset must permit a fresh reveal and graduation.");
                        claimButton.EmitSignal(Button.SignalName.Pressed);
                        await ToSignal(GetTree().CreateTimer(0.6), SceneTreeTimer.SignalName.Timeout);
                        Require(claimed == 2, "The second sandbox run must award graduation exactly once.");
                        Require(data.ResetSteamMockSimulation(), "Prepare an interrupted-reveal run.");
                        foreach (var resetWhilePending in new[] { true, false })
                        {
                            var prepare = page.PreparePendingRevealAsync;
                            var gate = new TaskCompletionSource();
                            var revealNotifications = 0;
                            void OnRevealed(IReadOnlyList<int> _) => revealNotifications++;
                            page.RewardsRevealed += OnRevealed;
                            page.PreparePendingRevealAsync = () => gate.Task;
                            foreach (var itemId in allRewards)
                                data.AddItem(itemId);
                            page.NotifyPageEntered();
                            Require(resetWhilePending ? data.ResetSteamMockSimulation() : data.SetSteamMockSimulationActive(false),
                                "Reset/exit must work while a reveal is awaiting page preparation.");
                            gate.SetResult();
                            await ToSignal(GetTree().CreateTimer(1.2), SceneTreeTimer.SignalName.Timeout);
                            Require(revealNotifications == 0, "An old sandbox reveal must not complete after reset/exit.");
                            CheckRestored();
                            page.PreparePendingRevealAsync = prepare;
                            page.RewardsRevealed -= OnRevealed;
                        }
                    }
                    else
                        Require(data.SetBlindBoxLocalTestMode(false), "Local test exit must succeed.");
                    CheckRestored();
                    data.SaveImmediatelyIfUsingLocalSave();
                    var saved = JsonSerializer.Deserialize<SaveProfile>(File.ReadAllText(SaveManager.AbsoluteSavePath))!;
                    Require(saved.CollectionEventVictoryRewardClaimedEventIds!.SequenceEqual([baselineEvent])
                        && saved.CollectionEventRevealedItemIdsByEvent!.Count == 1
                        && saved.CollectionEventFirstDogCallToActionShownEventIds!.SequenceEqual([baselineEvent])
                        && !saved.PurchaseCallToActionVisited
                        && !saved.OwnedItemCounts.ContainsKey(2035) && !saved.OwnedItemCounts.ContainsKey(13001),
                        "A later real save must not leak sandbox graduation state or rewards.");
                }
                finally
                {
                    panel.Free();
                    if (steamMock)
                        data.SetSteamMockSimulationActive(false);
                    else
                        data.SetBlindBoxLocalTestMode(false);
                }
            }
        }
        finally
        {
            BuildInfo.ConfigureDebugGameplayChannel(previousChannel);
            BlindBoxService.ConfigureDebugScheduleChannel(previousChannel);
        }
        GD.Print("[CollectionMockSmoke] PASS: 15 advances/claims, real reveal/nameplate click, reset/reclaim, interrupted reveals, local test and save isolation.");
    }
}
#endif
