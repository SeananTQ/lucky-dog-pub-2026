#if DEBUG
#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DataTables;
using Godot;
using Steamworks;

namespace LuckyDogRise;

// Replays confirmed Steam grants and stale/full inventory snapshots in memory only.
// No platform service, scene-tree startup, account storage or native Steam API is used.
internal static class BlindBoxInventoryRegressionSmoke
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const int HatId = 2003;
    private const ulong HatInstance = 9001;
    private const int OtherHatId = 2009;

    public static void Run()
    {
        VerifyResultOrdering();
        VerifyEmptyAndUnknownCallbacks();
        VerifyTwoRewardsInOneStack();
        VerifyPersistentQuantityObservations();
        VerifyLegacyDeferredMigration();
        VerifySteamCallbackOrdering();
        foreach (var previousCount in new[] { 0, 1, 3 })
        {
            VerifyPreparedReward(previousCount, deferred: false);
            VerifyPreparedReward(previousCount, deferred: true);
        }
        GD.Print("[BlindBoxInventoryRegressionSmoke] Passed inventory result ordering, stale same-stack snapshots, equipped ownership, deferred/prepared/reveal handoff, reward-state serialization, unrelated recovery and final quantities.");
    }

    private static void Observe(GameData data, PlatformInventoryItem[] items, uint timestamp, double seconds)
    {
        data.GetType().GetProperty(nameof(GameData.TotalPlaySeconds))!.SetValue(data, seconds);
        Call(data, "ReconcileInventorySnapshot", new PlatformInventorySnapshot(
            true, "offline regression", items.Select(x => x.ItemDefId).ToHashSet(), items, timestamp));
    }

    private static void VerifyEmptyAndUnknownCallbacks()
    {
        using var dataScope = new Sandbox(1);
        var data = dataScope.Data;
        Observe(data, Snapshot(1), 100, 0);
        var state = State(data);
        var first = new PendingBlindBoxPreparation { ScheduleId = 1001, BlindBoxId = 1001,
            GeneratorItemDefId = 700101, InventoryQuantitiesBeforeRequest = new() { [HatInstance] = 1 } };
        Call(data, "CompletePreparedReward", state, first, Snapshot(2)[0]);
        Observe(data, Snapshot(1), 201, 1);
        var baseline = (Dictionary<ulong, uint>)Call(data, "BuildBlindBoxInventoryBaseline", (object)Snapshot(1))!;
        Require(baseline[HatInstance] == 2, "next request inherited a rolled-back quantity");
        state.GeneratorActivation = new() { PendingActivation = new() { ScheduleId = 1002,
            BlindBoxId = 1002, GeneratorItemDefId = 700102, InventoryQuantitiesBeforeRequest = baseline } };
        Call(data, "OnPlatformPlaytimeDropCompleted", new PlatformPlaytimeDropResult(700102, true, "empty", []));
        Observe(data, Snapshot(2), 202, 2);
        Require(state.GeneratorActivation.PendingActivation == null && state.GeneratorActivation.DeferredReward == null
                && data.Inventory.GetCount(HatId) == 1 && !data.HasRecoveredItems,
            "successful empty activation stole the previous reward or queued recovery");

        using var emptyScope = new Sandbox(1);

        var empty = emptyScope.Data;
        Observe(empty, Snapshot(1), 100, 0);
        State(empty).PendingPreparation = first;
        Call(empty, "OnPlatformPlaytimeDropCompleted", new PlatformPlaytimeDropResult(700101, true, "empty", []));
        Observe(empty, Snapshot(2), 101, 1);
        Require(State(empty).PreparedReward == null && first.EmptyResultConfirmed
                && empty.Inventory.GetCount(HatId) == 2 && empty.HasRecoveredItems,
            "known empty preparation acquired an unrelated increment instead of recovering it");
        Set(empty, "_blindBoxLocalTestRuntimeState", JsonSerializer.Deserialize<BlindBoxRuntimeState>(
            JsonSerializer.Serialize(State(empty)))!);
        Observe(empty, Snapshot(3), 102, 2);
        Require(State(empty).PreparedReward == null, "empty-outcome guard did not survive restart");
        State(empty).PendingPreparation!.StopRetryAfterFallback = true;
        Observe(empty, Snapshot(3), 103, 3);
        Require(State(empty).PendingPreparation == null, "known-empty fallback blocked subsequent generators");

        using var unknownScope = new Sandbox(1);

        var unknown = unknownScope.Data;
        Observe(unknown, Snapshot(1), 100, 0);
        State(unknown).PendingPreparation = new() { ScheduleId = 1001, BlindBoxId = 1001,
            GeneratorItemDefId = 700101, InventoryQuantitiesBeforeRequest = new() { [HatInstance] = 1 } };
        Call(unknown, "OnPlatformPlaytimeDropCompleted",
            new PlatformPlaytimeDropResult(700101, true, "verification only", [], IsInventoryRecheck: true));
        Observe(unknown, Snapshot(2), 101, 1);
        Require(State(unknown).PreparedReward?.PlatformQuantityAfterGrant == 2
                && unknown.Inventory.GetCount(HatId) == 1 && !unknown.HasRecoveredItems,
            "lost callback could no longer recover its real reward");
        GD.Print("[BlindBoxInventoryRegressionSmoke] Empty callback, stale next baseline, restart and unknown-result checks passed.");
    }

    private static void VerifyTwoRewardsInOneStack()
    {
        using var dataScope = new Sandbox(1);
        var data = dataScope.Data;
        data.GetType().GetProperty(nameof(GameData.Chips))!.SetValue(data, 10000);
        Observe(data, Snapshot(1), 100, 0);
        var state = State(data);
        state.PendingPreparation = new() { ScheduleId = 1001, BlindBoxId = 1001, GeneratorItemDefId = 700101,
            InventoryQuantitiesBeforeRequest = new() { [HatInstance] = 1 } };
        Call(data, "OnPlatformPlaytimeDropCompleted", new PlatformPlaytimeDropResult(700101, true, "grant", Snapshot(2)));
        state.GeneratorActivation = new() { PendingActivation = new() { ScheduleId = 1002, BlindBoxId = 1002,
            GeneratorItemDefId = 700102, InventoryQuantitiesBeforeRequest = new() { [HatInstance] = 2 } } };
        Call(data, "OnPlatformPlaytimeDropCompleted", new PlatformPlaytimeDropResult(700102, true, "grant", Snapshot(3)));
        Observe(data, Snapshot(3), 201, 1);
        Require(data.Inventory.GetCount(HatId) == 1 && !data.HasRecoveredItems,
            "two distinct pending units in one stack were only withheld once");
        for (var scheduleId = 1001; scheduleId <= 1002; scheduleId++)
        {
            var prepared = state.PreparedReward!;
            Require(prepared != null, "second distinct reward did not promote");
            var locked = new LockedBlindBoxPresentation { ScheduleId = scheduleId, BlindBoxId = prepared!.BlindBoxId,
                Kind = LockedBlindBoxPresentationKind.PreparedSteam, PreparedPlatformInstanceId = HatInstance };
            state.LockedPresentation = locked;
            Set(data, "_saveDataMode", SettingsManager.SaveDataMode.DebugAllItems);
            Call(data, "FinalizePreparedBlindBoxOpen", LubanData.Tables.TbBlindBoxSchedule.Get(scheduleId),
                LubanData.Tables.TbBlindBox.Get(prepared.BlindBoxId), locked);
            Require(data.PendingBlindBoxReward?.PlatformQuantityAfterGrant == (uint)(scheduleId - 999),
                "reveal lost its quantity identity");
            data.MarkPendingBlindBoxRewardShown();
            data.ClaimPendingBlindBoxReward();
            data.ClaimPendingBlindBoxReward();
            Set(data, "_saveDataMode", SettingsManager.SaveDataMode.LocalSave);
            Observe(data, Snapshot(3), (uint)scheduleId, scheduleId);
            Require(data.Inventory.GetCount(HatId) == scheduleId - 999 && !data.HasRecoveredItems,
                "a distinct reward was lost, double-counted or recovered during handoff");
        }
        GD.Print("[BlindBoxInventoryRegressionSmoke] Two same-stack rewards each claimed exactly once.");
    }

    private static void VerifyPersistentQuantityObservations()
    {
        using var dataScope = new Sandbox(2);
        var data = dataScope.Data;
        Observe(data, Snapshot(2), 200, 0);
        var saved = JsonSerializer.Serialize(State(data));
        using var restartedScope = new Sandbox(2);
        var restarted = restartedScope.Data;
        Set(restarted, "_blindBoxLocalTestRuntimeState", JsonSerializer.Deserialize<BlindBoxRuntimeState>(saved)!);
        Observe(restarted, Snapshot(1), 201, 1);
        Observe(restarted, Snapshot(1), 201, 40);
        Require(restarted.Inventory.GetCount(HatId) == 2 && !restarted.HasRecoveredItems,
            "repeated cached reduction removed a confirmed item after restart");
        Observe(restarted, Snapshot(2), 202, 41);
        Require(!restarted.HasRecoveredItems, "quantity restoration fabricated recovery");
        Observe(restarted, Snapshot(1), 300, 50);
        Observe(restarted, Snapshot(1), 301, 81);
        Require(restarted.Inventory.GetCount(HatId) == 1, "confirmed real reduction was blocked forever");
        var baseline = (Dictionary<ulong, uint>)Call(restarted, "BuildBlindBoxInventoryBaseline", (object)Snapshot(1))!;
        Require(baseline[HatInstance] == 1, "confirmed reduction did not update the next request baseline");
        Observe(restarted, Snapshot(2), 302, 82);
        Require(restarted.GetRecoveredItemCounts().GetValueOrDefault(HatId) == 1,
            "genuine later gain was suppressed by a permanent quantity high-water mark");
        using var otherAccountScope = new Sandbox(0);
        var otherAccount = otherAccountScope.Data;
        Require(State(otherAccount).InventoryAccounting == null, "new account inherited another account's ledger");
        GD.Print("[BlindBoxInventoryRegressionSmoke] Restart, stale/repeated/fresh snapshots, genuine decrease and recovery passed.");
    }

    private static void VerifyLegacyDeferredMigration()
    {
        var fixtureArg = OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--inventory-regression-save="));
        var original = fixtureArg == null ? new SaveProfile { Chips = 3508, TotalPlaySeconds = 851,
            OwnedItemCounts = new() { [HatId] = 1 }, EquippedItemIdsByType = new() { [nameof(EItemType.Headwear)] = HatId },
            BlindBoxRuntimeState = new() { SequenceProgressInitialized = true, SequenceProgressCheckpoint = 2000,
                SequenceIndex = 2, GeneratorActivation = new() { ActivatedAtTotalPlaySecondsByGenerator = new() { [700104] = 724 },
                    DeferredReward = new() { ScheduleId = 1004, BlindBoxId = 1001, ItemId = HatId,
                        SteamItemDefId = LubanData.Tables.TbItem.Get(HatId).SteamItemDefId, PlatformInstanceId = HatInstance } } } }
            : JsonSerializer.Deserialize<SaveProfile>(System.IO.File.ReadAllText(fixtureArg.Split('=', 2)[1]))!;
        var originalJson = JsonSerializer.Serialize(original);
        Require(!originalJson.Contains("PlatformQuantityAfterGrant") && !originalJson.Contains("InventoryAccounting"),
            "new default fields changed the legacy save's serialized integrity payload");
        foreach (var serverQuantity in new uint[] { 1, 2, 3 })
        {
            var profile = JsonSerializer.Deserialize<SaveProfile>(originalJson)!;
            var legacy = profile.BlindBoxRuntimeState.GeneratorActivation!.DeferredReward!;
            using var dataScope = new Sandbox(0);
            var data = dataScope.Data;
            data.GetType().GetProperty(nameof(GameData.Chips))!.SetValue(data, profile.Chips);
            data.Inventory.LoadState(profile.OwnedItemCounts, profile.EquippedItemIdsByType, profile.NewItemIds ?? [], false);
            Set(data, "_blindBoxLocalTestRuntimeState", profile.BlindBoxRuntimeState);
            var stock = profile.OwnedItemCounts.Where(p => LubanData.Tables.TbItem.GetOrDefault(p.Key)?.SteamItemDefId > 0)
                .Select(p => new PlatformInventoryItem(p.Key == legacy.ItemId ? legacy.PlatformInstanceId : (ulong)p.Key + 10000,
                    LubanData.Tables.TbItem.Get(p.Key).SteamItemDefId, p.Key == legacy.ItemId ? serverQuantity : (uint)p.Value)).ToArray();
            Observe(data, stock, 1000, profile.TotalPlaySeconds);
            Require(State(data).GeneratorActivation!.DeferredReward == null
                    && data.Inventory.GetCount(legacy.ItemId) == serverQuantity
                    && State(data).SequenceProgressCheckpoint == original.BlindBoxRuntimeState.SequenceProgressCheckpoint,
                "legacy ghost reserved an owned item, invented a copy or advanced progress");
            Require(!((Dictionary<int, int>)Field(data, "_expectedPlatformItemIncreaseCounts")).ContainsKey(legacy.ItemId),
                "unused migration allowance could hide a later genuine recovery");
            foreach (var pair in profile.OwnedItemCounts.Where(x => x.Key != legacy.ItemId))
                Require(data.Inventory.GetCount(pair.Key) == pair.Value, "migration changed an unrelated item");
            Require(data.Chips == original.Chips
                    && data.Inventory.GetEquippedIdsByTypeName().OrderBy(p => p.Key)
                        .SequenceEqual(profile.EquippedItemIdsByType.OrderBy(p => p.Key))
                    && State(data).GeneratorActivation!.ActivatedAtTotalPlaySecondsByGenerator.OrderBy(p => p.Key)
                        .SequenceEqual(original.BlindBoxRuntimeState.GeneratorActivation!.ActivatedAtTotalPlaySecondsByGenerator.OrderBy(p => p.Key)),
                "migration changed chips, equipment or existing generator eligibility");
            var stateJson = JsonSerializer.Serialize(State(data));
            Set(data, "_blindBoxLocalTestRuntimeState", JsonSerializer.Deserialize<BlindBoxRuntimeState>(stateJson)!);
            Observe(data, stock, 1001, profile.TotalPlaySeconds + 1);
            Require(data.Inventory.GetCount(legacy.ItemId) == serverQuantity
                    && State(data).GeneratorActivation!.DeferredReward == null,
                "migration/restart duplicated or resurrected the released reservation");
        }
        Require(JsonSerializer.Serialize(original) == originalJson, "regression mutated its source fixture");
        GD.Print($"[BlindBoxInventoryRegressionSmoke] Legacy save {(fixtureArg == null ? "synthetic" : "read-only account backup")} passed with server quantities 1/2/3; no platform write service attached.");
    }

    private static void VerifySteamCallbackOrdering()
    {
        using var dataScope = new Sandbox(1);
        var data = dataScope.Data;
        var serviceType = typeof(SteamGamePlatformService);
        var platform = (SteamGamePlatformService)RuntimeHelpers.GetUninitializedObject(serviceType);
        Set(platform, "_ownedInventoryItemDefIds", new HashSet<int>());
        Set(platform, "_inventoryItems", Array.Empty<PlatformInventoryItem>());
        Set(platform, "_inventoryResultCache", new PlatformInventoryResultCache());
        var requestType = serviceType.GetNestedType("InventoryRequest", BindingFlags.NonPublic)!;
        var kindType = serviceType.GetNestedType("InventoryRequestKind", BindingFlags.NonPublic)!;
        object Request(string kind) => requestType.GetConstructors(Members)
            .Single(ctor => ctor.GetParameters().Length == 4)
            .Invoke([Enum.Parse(kindType, kind), 700101, 0, false]);
        var requestMapType = serviceType.GetField("_inventoryRequests", Members)!.FieldType;
        var requests = (IDictionary)Activator.CreateInstance(requestMapType)!;
        // Keeping a read in flight makes RequestFullInventory return before any native call.
        requests.Add(9009, Request("FullInventory"));
        Set(platform, "_inventoryRequests", requests);

        var publishCount = 0;
        platform.InventorySnapshotChanged += snapshot =>
        {
            publishCount++;
            Call(data, "ReconcilePlatformInventory", snapshot.Items);
        };
        platform.PlaytimeDropCompleted += result => Call(data, "OnPlatformPlaytimeDropCompleted", result);
        SteamItemDetails_t[] Raw(int quantity) => [new()
        {
            m_itemId = (SteamItemInstanceID_t)HatInstance,
            m_iDefinition = (SteamItemDef_t)LubanData.Tables.TbItem.Get(HatId).SteamItemDefId,
            m_unQuantity = (ushort)quantity,
        }];
        Call(platform, "ApplyFullInventory", Raw(1), 100u);
        State(data).PendingPreparation = new PendingBlindBoxPreparation
        {
            ScheduleId = 1001, BlindBoxId = 1001, GeneratorItemDefId = 700101,
            InventoryQuantitiesBeforeRequest = new() { [HatInstance] = 1 },
        };
        Call(platform, "ApplyPlaytimeDropResult", Request("TriggerPlaytimeDrop"), Raw(2), 200u);
        Require(State(data).PreparedReward?.ItemId == HatId && data.Inventory.GetCount(HatId) == 1
                && data.Inventory.IsEquipped(HatId) && !data.HasRecoveredItems,
            "Steam callback published an increment before blind-box attribution reserved it");
        Call(platform, "ApplyFullInventory", Raw(1), 100u);
        Call(platform, "ApplyFullInventory", Raw(2), 200u);
        Require(publishCount == 4 && data.Inventory.GetCount(HatId) == 1 && !data.HasRecoveredItems,
            "raw Steam drop/old/fresh callback sequence changed known ownership or fabricated recovery");
    }

    private static void VerifyResultOrdering()
    {
        var cache = new PlatformInventoryResultCache();
        cache.ApplyFull(Snapshot(1), 100);
        cache.ApplyGrant(Snapshot(2), 200);
        cache.ApplyGrant(Snapshot(2), 200);
        Require(cache.Items.Single().Quantity == 2, "replaying an absolute grant quantity added another copy");
        cache.ApplyFull(Snapshot(1), 100);
        Require(cache.Items.Single().Quantity == 2, "older full snapshot undid a confirmed grant");
        cache.ApplyFull(Snapshot(2), 200);
        cache.ApplyFull(Snapshot(1), 200);
        Require(cache.Items.Single().Quantity == 2, "same-second old full snapshot undid a confirmed grant");

        var unrelated = new PlatformInventoryItem(9002, LubanData.Tables.TbItem.Get(OtherHatId).SteamItemDefId, 1);
        cache.ApplyGrant([unrelated], 201);
        Require(cache.Items.Length == 2 && cache.Items.Single(x => x.InstanceId == HatInstance).Quantity == 2,
            "unrelated Promo result overwrote an existing confirmed blind-box grant");
        cache.ApplyFull(Snapshot(2), 200);
        Require(cache.Items.Any(x => x.InstanceId == unrelated.InstanceId), "old full result removed a newer Promo item");
        var detached = cache.Items;
        detached[0] = default;
        Require(cache.Items.All(x => x.InstanceId > 0), "inventory result escaped by mutable array reference");

        cache.ApplyFull(Snapshot(1, other: true), 202);
        Require(cache.Items.Single(x => x.InstanceId == HatInstance).Quantity == 1,
            "strictly newer full snapshot could not reduce a confirmed item quantity");
        cache.ApplyGrant(Snapshot(2), 200);
        Require(cache.Items.Single(x => x.InstanceId == HatInstance).Quantity == 1,
            "delayed old grant undid a newer authoritative full snapshot");
        cache.ApplyFull([], 203);
        cache.ApplyFull(Snapshot(2, other: true), 202);
        Require(cache.Items.Length == 0, "older full snapshot resurrected removed inventory");

        var sameSecond = new PlatformInventoryResultCache();
        sameSecond.ApplyFull(Snapshot(3), 100);
        sameSecond.ApplyGrant(Snapshot(2), 100);
        Require(sameSecond.Items.Single().Quantity == 3,
            "lower delayed grant replaced a larger full-inventory quantity from the same second");

        var undated = new PlatformInventoryResultCache();
        undated.ApplyGrant(Snapshot(2), 0);
        undated.ApplyFull(Snapshot(1), 0);
        Require(undated.Items.Single().Quantity == 1,
            "undated grant created a permanent minimum quantity without ordering evidence");
        undated.ApplyFull([], 1);
        Require(undated.Items.Length == 0, "newer full inventory could not remove an undated grant");
    }

    private static void VerifyPreparedReward(int previousCount, bool deferred)
    {
        using var dataScope = new Sandbox(previousCount);
        var data = dataScope.Data;
        var state = State(data);
        var hat = LubanData.Tables.TbItem.Get(HatId);
        var confirmed = new PlatformInventoryItem(HatInstance, hat.SteamItemDefId, (uint)previousCount + 1);
        var cache = new PlatformInventoryResultCache();
        cache.ApplyFull(Snapshot(previousCount), 100);
        cache.ApplyGrant([confirmed], 200);
        var baseline = new Dictionary<ulong, uint>();
        if (previousCount > 0) baseline[HatInstance] = (uint)previousCount;
        if (deferred)
        {
            var activation = new PendingPlaytimeGeneratorActivation
            {
                ScheduleId = 1001, BlindBoxId = 1001, GeneratorItemDefId = 700101,
                InventoryQuantitiesBeforeRequest = baseline,
            };
            Call(data, "CompletePlaytimeGeneratorActivation", state, activation, confirmed);
        }
        else
        {
            var preparation = new PendingBlindBoxPreparation
            {
                ScheduleId = 1001, BlindBoxId = 1001, GeneratorItemDefId = 700101,
                InventoryQuantitiesBeforeRequest = baseline,
            };
            Call(data, "CompletePreparedReward", state, preparation, confirmed);
        }

        var label = $"baseline={previousCount}, deferred={deferred}";
        void Reconcile(int count, uint timestamp, bool other = false)
        {
            cache.ApplyFull(Snapshot(count, other), timestamp);
            Call(data, "ReconcilePlatformInventory", (object)cache.Items);
        }
        void ExpectHeld(string phase)
        {
            Require(data.Inventory.GetCount(HatId) == previousCount, $"{label}: {phase} changed existing ownership");
            Require(!data.HasRecoveredItems, $"{label}: {phase} fabricated a recovery");
            if (previousCount > 0)
                Require(data.Inventory.IsEquipped(HatId), $"{label}: {phase} unequipped an already owned hat");
        }

        Reconcile(previousCount, 100);
        ExpectHeld("first stale snapshot");
        Reconcile(previousCount, 100);
        ExpectHeld("repeated stale snapshot");
        Reconcile(previousCount + 1, 200);
        ExpectHeld("fresh snapshot before reveal");
        Reconcile(previousCount, 200);
        ExpectHeld("out-of-order stale snapshot");

        // Round-trip the reward DTOs to verify the existing saved handoff structure stays
        // compatible. The platform cache deliberately remains in this simulated session.
        var persisted = new SaveProfile
        {
            OwnedItemCounts = data.Inventory.GetOwnedItemCounts(),
            EquippedItemIdsByType = data.Inventory.GetEquippedIdsByTypeName(),
            BlindBoxRuntimeState = state,
        };
        persisted = JsonSerializer.Deserialize<SaveProfile>(JsonSerializer.Serialize(persisted))!;
        var restoredState = persisted.BlindBoxRuntimeState;
        Set(data, "_blindBoxLocalTestRuntimeState", restoredState);
        data.Inventory.LoadState(persisted.OwnedItemCounts, persisted.EquippedItemIdsByType, [], false);
        Reconcile(previousCount, 200);
        ExpectHeld("stale snapshot after reward-state reload");
        Reconcile(previousCount + 1, 200);
        ExpectHeld("fresh snapshot after reward-state reload");

        // Genuine unrelated gains must continue to use the recovery UI.
        Reconcile(previousCount + 1, 300, other: true);
        Require(data.GetRecoveredItemCounts().GetValueOrDefault(OtherHatId) == 1,
            $"{label}: unrelated newly discovered inventory did not recover");
        Require(!data.GetRecoveredItemCounts().ContainsKey(HatId), $"{label}: pending reward leaked into recovery");
        data.ConfirmRecoveredItems();
        Require(data.Inventory.GetCount(OtherHatId) == 1, $"{label}: recovery acknowledgement changed ownership");

        if (deferred)
        {
            var blindBoxes = (BlindBoxService)Field(data, "_blindBoxService");
            Require(blindBoxes.TryPromoteDeferredActivationReward(restoredState, out _), $"{label}: deferred reward did not promote");
        }
        var locked = new LockedBlindBoxPresentation
        {
            ScheduleId = 1001, BlindBoxId = 1001,
            Kind = LockedBlindBoxPresentationKind.PreparedSteam,
            PreparedPlatformInstanceId = HatInstance,
        };
        restoredState.LockedPresentation = locked;
        Set(data, "_saveDataMode", SettingsManager.SaveDataMode.DebugAllItems);
        var pending = Call(data, "FinalizePreparedBlindBoxOpen", LubanData.Tables.TbBlindBoxSchedule.Get(1001),
            LubanData.Tables.TbBlindBox.Get(1001), locked);
        Set(data, "_saveDataMode", SettingsManager.SaveDataMode.LocalSave);
        Require(pending is PendingBlindBoxReward, $"{label}: actual reveal handoff failed");
        Reconcile(previousCount, 200, other: true);
        ExpectHeld("stale snapshot during reveal");
        Reconcile(previousCount + 1, 300, other: true);
        ExpectHeld("fresh snapshot during reveal");

        // Skip long-term progress writes for this in-memory fixture; claiming still runs the
        // production reward, ownership and schedule logic, while LocalSave governs reconciliation.
        Set(data, "_saveDataMode", SettingsManager.SaveDataMode.DebugAllItems);
        data.MarkPendingBlindBoxRewardShown();
        data.ClaimPendingBlindBoxReward();
        data.ClaimPendingBlindBoxReward();
        Set(data, "_saveDataMode", SettingsManager.SaveDataMode.LocalSave);
        Require(data.Inventory.GetCount(HatId) == previousCount + 1, $"{label}: reveal did not add exactly one reward");
        Reconcile(previousCount, 200, other: true);
        Require(data.Inventory.GetCount(HatId) == previousCount + 1 && !data.HasRecoveredItems,
            $"{label}: stale post-claim inventory removed the claimed reward");
        Reconcile(previousCount + 1, 300, other: true);
        Reconcile(previousCount + 1, 300, other: true);
        Require(data.Inventory.GetCount(HatId) == previousCount + 1 && !data.HasRecoveredItems,
            $"{label}: post-claim full inventory duplicated ownership/recovery");

        // A temporary pending-reward safeguard must not turn into a permanent inventory floor.
        Reconcile(previousCount, 400, other: true);
        Require(data.Inventory.GetCount(HatId) == previousCount,
            $"{label}: completed reward permanently blocked a genuine inventory decrease");
        GD.Print($"[BlindBoxInventoryRegressionSmoke] {label}: stale/reload/reveal and recovery checks passed.");
    }

    private sealed class Sandbox : IDisposable
    {
        public GameData Data { get; }
        public Sandbox(int previousCount) => Data = CreateSandbox(previousCount);
        public void Dispose() => Data.Free();
    }

    private static GameData CreateSandbox(int previousCount)
    {
        var data = new GameData();
        Set(data, "_blindBoxLocalTestMode", true); // Suppresses FlushSave, not ownership reconciliation.
        Set(data, "_saveDataMode", SettingsManager.SaveDataMode.LocalSave);
        Set(data, "_blindBoxService", new BlindBoxService(data));
        var owned = LubanData.Tables.TbItem.DataList.Where(x => x.AcquisitionType == EAcquisitionType.Initial)
            .ToDictionary(x => x.Id, _ => 1);
        var equipped = new Dictionary<string, int>();
        if (previousCount > 0)
        {
            owned[HatId] = previousCount;
            equipped[nameof(EItemType.Headwear)] = HatId;
        }
        data.Inventory.LoadState(owned, equipped, [], false);
        return data;
    }

    private static PlatformInventoryItem[] Snapshot(int quantity, bool other = false)
    {
        var items = new List<PlatformInventoryItem>();
        if (quantity > 0) items.Add(new(HatInstance, LubanData.Tables.TbItem.Get(HatId).SteamItemDefId, (uint)quantity));
        if (other) items.Add(new(9002, LubanData.Tables.TbItem.Get(OtherHatId).SteamItemDefId, 1));
        return items.ToArray();
    }

    private static BlindBoxRuntimeState State(GameData data) => (BlindBoxRuntimeState)Field(data, "_blindBoxLocalTestRuntimeState");
    private static object Field(object target, string name) => target.GetType().GetField(name, Members)!.GetValue(target)!;
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, Members)!.SetValue(target, value);
    private static object? Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, Members)!.Invoke(target, args);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Blind-box inventory: " + message);
    }
}
#endif
