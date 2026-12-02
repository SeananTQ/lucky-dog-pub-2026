#if DEBUG
using Godot;
using DataTables;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace LuckyDogRise;

public partial class CollectionVictoryRewardSmoke
{
    private static SaveProfile CopyPoolProfile(SaveProfile profile) =>
        JsonSerializer.Deserialize<SaveProfile>(JsonSerializer.Serialize(profile))!;

    private static int[] DemoPoolItems(int boxId) => LubanData.Tables.TbBlindBoxItemWeight.DataList
        .Where(row => row.IsEnabled && row.Weight > 0 && row.BlindBoxId == boxId)
        .Select(row => row.ItemId).Distinct().OrderBy(id => id).ToArray();

    private static void VerifyDemoExhaustedPoolRecovery()
    {
        var previousChannel = BuildInfo.SelectedDebugGameplayChannel;
        try
        {
            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Demo);
            BlindBoxService.ConfigureDebugScheduleChannel(DebugGameplayChannel.Demo);
            var stranded = SaveManager.CreateDefaultProfile();
            stranded.Chips = 1976;
            stranded.BlindBoxRuntimeState = new BlindBoxRuntimeState
            {
                SequenceIndex = 14, SequenceProgressCheckpoint = 14000, SequenceProgressInitialized = true,
                ScheduleSeconds = 900, LastClaimSeconds = 400,
                LockedPresentation = new() { ScheduleId = 3015, BlindBoxId = 2002 },
                DrawnItemIdsByBlindBoxId = new()
                {
                    [2002] = DemoPoolItems(2002).ToList(),
                    [2003] = DemoPoolItems(2003).Where(id => id != 1013).ToList(),
                },
            };
            foreach (var id in stranded.BlindBoxRuntimeState.DrawnItemIdsByBlindBoxId.Values.SelectMany(ids => ids))
                stranded.OwnedItemCounts[id] = 1;
            VerifyPoolProfileToGraduation(stranded, "locked", newSave: false);

            var waiting = CopyPoolProfile(stranded);
            waiting.BlindBoxRuntimeState.LockedPresentation = null;
            waiting.BlindBoxRuntimeState.ScheduleSeconds = BlindBoxService.GetSequencePresentationReadyAtSeconds(
                waiting.BlindBoxRuntimeState, LubanData.Tables.TbBlindBoxSchedule.GetOrDefault(3015)) - 2;
            VerifyPoolProfileToGraduation(waiting, "waiting", newSave: false);

            foreach (var variable in new[] { "LUCKYDOG_DEMO_BOX_FIXTURE", "LUCKYDOG_DEMO_BOX_BASELINE" })
            {
                var fixturePath = System.Environment.GetEnvironmentVariable(variable);
                if (string.IsNullOrWhiteSpace(fixturePath))
                    continue;
                var original = File.ReadAllBytes(fixturePath);
                VerifyPoolProfileToGraduation(JsonSerializer.Deserialize<SaveProfile>(original)!, variable, newSave: false);
                Require(original.SequenceEqual(File.ReadAllBytes(fixturePath)), "Real source save must remain byte-identical.");
            }

            var fresh = SaveManager.CreateDefaultProfile();
            fresh.Chips = 50000;
            VerifyPoolProfileToGraduation(fresh, "new-save", newSave: true);
            VerifyDemoPoolRecoveryBoundaries(stranded);
        }
        finally
        {
            BuildInfo.ConfigureDebugGameplayChannel(previousChannel);
            BlindBoxService.ConfigureDebugScheduleChannel(previousChannel);
            SaveManager.Configure(AccountStorageContext.ForDevelopment("new-outfit-smoke"));
        }
        GD.Print("[DemoPoolRecovery] PASS: waiting/locked legacy saves, persisted replacement, interrupted reveal, graduation, fresh 15-box sequence and channel boundaries.");
    }

    private static GameData LoadPoolTestData(AccountStorageContext context)
    {
        var data = new GameData();
        data.ConfigureStorage(context);
        data._Ready(); // Real load/subscriptions, with no platform binding or live player storage.
        return data;
    }

    private static void VerifyPoolProfileToGraduation(SaveProfile source, string label, bool newSave)
    {
        // SaveManager deliberately binds one account per process. The parent smoke already
        // placed this account under a fresh isolated user directory for this run.
        var context = AccountStorageContext.ForDevelopment("new-outfit-smoke");
        SaveManager.Configure(context);
        SaveManager.Save(CopyPoolProfile(source)); // Re-sign only this isolated copy for the test account.
        var originalCounts = SaveManager.LoadOrCreate().OwnedItemCounts;
        var data = LoadPoolTestData(context);
        var opened = new List<int>();
        try
        {
            for (var step = source.BlindBoxRuntimeState.SequenceIndex; step < 15; step++)
            {
                var schedule = BlindBoxService.GetSequenceSchedules()[step];
                var chipsBefore = data.Chips;
                var beforeWaiting = SaveManager.LoadOrCreate().BlindBoxRuntimeState;
                var hint = data.GetBlindBoxHintState();
                // Exercise ordinary elapsed-time processing, not the Debug advance shortcut.
                var ticks = 0;
                while (hint.Status == BlindBoxHintStatus.Waiting && ticks++ < 4000)
                {
                    data._Process(1.0);
                    hint = data.GetBlindBoxHintState();
                }
                Require(hint.Status == BlindBoxHintStatus.Ready, $"{label}: clock did not reach Ready.");
                if (newSave)
                    Require(hint.Box!.Id == schedule.BlindBoxId, "Fresh save must keep every configured pool.");
                if (!newSave && schedule.Id == 3015)
                    Require(hint.Box!.Id == 2003, "Exhausted last normal box must use the remaining celebration pool.");
                var cost = hint.Cost;
                Require(data.Chips == chipsBefore, "Waiting/repair must not charge chips.");

                // Save the repaired lock, restart, and ensure it is stable before opening.
                data.SaveImmediatelyIfUsingLocalSave();
                var beforeReload = SaveManager.LoadOrCreate();
                Require(Math.Abs(beforeReload.BlindBoxRuntimeState.ScheduleSeconds - beforeWaiting.ScheduleSeconds - ticks) < 0.001
                    && beforeReload.BlindBoxRuntimeState.LastClaimSeconds == beforeWaiting.LastClaimSeconds
                    && beforeReload.BlindBoxRuntimeState.SequenceProgressCheckpoint == beforeWaiting.SequenceProgressCheckpoint,
                    "Pool repair must not reset the clock, wait interval, or completed progress.");
                var stableState = JsonSerializer.Serialize(beforeReload.BlindBoxRuntimeState);
                data.Free();
                data = LoadPoolTestData(context);
                Require(data.GetBlindBoxHintState().Box!.Id == hint.Box!.Id
                    && JsonSerializer.Serialize(SaveManager.LoadOrCreate().BlindBoxRuntimeState) == stableState,
                    "Restart changed the repaired lock or its progress.");
                var reward = data.TryOpenBlindBox();
                Require(reward != null && reward.ScheduleId == schedule.Id && reward.BlindBoxId == hint.Box.Id
                    && data.Chips == chipsBefore - cost && !data.Inventory.Owns(reward.ItemId),
                    $"{label}: open must charge the original price exactly once and choose an unowned item.");
                opened.Add(reward.ItemId);
                Require(data.TryOpenBlindBox() == reward && data.Chips == chipsBefore - cost,
                    "A repeated open must not charge again or select another reward.");

                // Simulate restart during the reveal before its final claim.
                data.Free();
                data = LoadPoolTestData(context);
                // Existing startup recovery can settle an interrupted reveal immediately.
                Require(data.PendingBlindBoxReward?.ItemId == reward.ItemId || data.Inventory.GetCount(reward.ItemId) == 1,
                    "Unfinished reveal was neither restored nor recovered on restart.");
                if (data.PendingBlindBoxReward != null)
                    data.PendingBlindBoxReward.RewardShown = true;
                data.ClaimPendingBlindBoxReward();
                data.ClaimPendingBlindBoxReward();
                var claimed = SaveManager.LoadOrCreate();
                Require(data.Inventory.GetCount(reward.ItemId) == 1 && SaveIntegrity.Verify(claimed)
                    && claimed.BlindBoxRuntimeState.SequenceProgressCheckpoint == schedule.ProgressCheckpoint
                    && claimed.BlindBoxRuntimeState.DrawnItemIdsByBlindBoxId![reward.BlindBoxId].Contains(reward.ItemId),
                    "Claim must persist the correct pool history/checkpoint and not duplicate rewards.");
            }
            Require(opened.Distinct().Count() == opened.Count
                && DemoPoolItems(2002).Concat(DemoPoolItems(2003)).All(data.Inventory.Owns)
                && data.GetBlindBoxHintState().Status == BlindBoxHintStatus.Completed,
                $"{label}: all 15 collection items must be obtainable without repetition.");
            Require(originalCounts.All(pair => data.Inventory.GetCount(pair.Key) == pair.Value),
                "Original inventory counts changed during recovery.");

            var definition = (CollectionEventDefinition)typeof(SystemPanelController)
                .GetMethod("CreateCurrentCollectionEventDefinition", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, null)!;
            var beforeGlass = data.Inventory.GetCount(definition.VictoryRewardItemId);
            Require(data.TryClaimCollectionEventVictoryReward(definition.EventId, definition.VictoryRewardItemId,
                definition.VictoryRewardQuantity, definition.VictoryHeadwearItemId, definition.VictoryPawAccessoryItemId),
                "Recovered collection must allow graduation.");
            data.Free();
            data = LoadPoolTestData(context);
            Require(data.Inventory.IsEquipped(2035) && data.Inventory.IsEquipped(13001)
                && data.Inventory.GetCount(9004) == beforeGlass + 7
                && !data.TryClaimCollectionEventVictoryReward(definition.EventId, 9004, 7, 2035, 13001),
                "Graduation outfit/glasses must survive restart without repeated rewards.");
            GD.Print($"[DemoPoolRecovery] {label}: PASS ({opened.Count} remaining claims).");
        }
        finally { data.Free(); }
    }

    private static void VerifyDemoPoolRecoveryBoundaries(SaveProfile stranded)
    {
        var service = new BlindBoxService(123);
        foreach (var channel in new[] { DebugGameplayChannel.Standard, DebugGameplayChannel.Recording })
        {
            BuildInfo.ConfigureDebugGameplayChannel(channel);
            BlindBoxService.ConfigureDebugScheduleChannel(channel);
            var state = CopyPoolProfile(stranded).BlindBoxRuntimeState;
            service.MaintainPresentation(state);
            Require(state.LockedPresentation?.BlindBoxId != 2003, "Non-Demo must not receive a Demo pool replacement.");
        }
        BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Demo);
        BlindBoxService.ConfigureDebugScheduleChannel(DebugGameplayChannel.Demo);
        var reverse = CopyPoolProfile(stranded).BlindBoxRuntimeState;
        reverse.SequenceIndex = 13;
        reverse.SequenceProgressCheckpoint = 13000;
        reverse.LockedPresentation = new() { ScheduleId = 3014, BlindBoxId = 2003 };
        reverse.DrawnItemIdsByBlindBoxId![2003] = DemoPoolItems(2003).ToList();
        reverse.DrawnItemIdsByBlindBoxId[2002].RemoveAt(0);
        Require(service.MaintainPresentation(reverse) && reverse.LockedPresentation.BlindBoxId == 2002,
            "An exhausted good pool must also be able to use remaining normal collection rewards.");

        // Distinct prices prove that the substituted pool cannot change the advertised cost.
        var priceNode = Luban.SimpleJSON.JSON.Parse(Godot.FileAccess.GetFileAsString("res://Data/Json/tbblindbox.json"))
            .Children.First(node => node["Id"].AsInt == 2003);
        priceNode["CostChips"] = 777;
        var differentlyPricedPool = new BlindBox(priceNode);
        var lastSchedule = LubanData.Tables.TbBlindBoxSchedule.GetOrDefault(3015);
        var originalPrice = service.ResolvePrice(lastSchedule, LubanData.Tables.TbBlindBox.GetOrDefault(2002), true);
        Require(service.ResolvePrice(lastSchedule, differentlyPricedPool, true) == originalPrice
            && service.ResolvePrice(lastSchedule, differentlyPricedPool, false) != originalPrice,
            "Replacement must retain the original presentation's price, even if pool prices differ.");

        var empty = CopyPoolProfile(stranded).BlindBoxRuntimeState;
        empty.DrawnItemIdsByBlindBoxId![2003] = DemoPoolItems(2003).ToList();
        Require(!service.MaintainPresentation(empty) && empty.LockedPresentation!.BlindBoxId == 2002,
            "Exhausting every pool must not erase history or manufacture a reward.");
        var steam = CopyPoolProfile(stranded).BlindBoxRuntimeState;
        steam.LockedPresentation!.Kind = LockedBlindBoxPresentationKind.PreparedSteam;
        Require(!service.MaintainPresentation(steam) && steam.LockedPresentation.BlindBoxId == 2002,
            "A platform reward must never be changed by local Demo compatibility.");
    }
}
#endif
