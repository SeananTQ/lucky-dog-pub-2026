using System;
using System.Collections.Generic;
using System.Linq;

namespace LuckyDogRise;

public partial class GameData
{
    private void RecoverUnopenedRewardsOnStartup()
    {
        var state = ActiveBlindBoxRuntimeState;
        if (state.PendingPreparation is { } preparation)
            preparation.RecoverOnConfirmation = true;
        if (state.GeneratorActivation?.PendingActivation is { } activation)
            activation.RecoverOnConfirmation = true;
        if (state.PreparedReward is { } prepared)
        {
            ReleaseUnopenedReward(state, prepared);
            state.PreparedReward = null;
        }
        if (state.GeneratorActivation?.DeferredReward is { } deferred)
        {
            ReleaseUnopenedReward(state, deferred);
            state.GeneratorActivation.DeferredReward = null;
        }
    }

    private void ReleaseUnopenedReward(BlindBoxRuntimeState state, PreparedBlindBoxReward reward)
    {
        // Only release the reservation. Trusted inventory reconciliation owns the count
        // and recovery notice; no AddItem, Steam grant, payment or progress completion here.
        _blindBoxService.PreserveRecoveredRewardOpportunity(state, reward);
        DiagnosticLog.Record("blindbox_unopened_reward_released_on_startup", new Dictionary<string, object>
        {
            ["scheduleId"] = reward.ScheduleId,
            ["itemId"] = reward.ItemId,
            ["platformInstanceId"] = reward.PlatformInstanceId,
            ["platformQuantityAfterGrant"] = reward.PlatformQuantityAfterGrant,
            ["isLate"] = reward.IsLate,
        });
    }

    private uint HighestVisibleQuantity(ulong instanceId) =>
        InventoryAccounting.Instances.TryGetValue(instanceId, out var known) ? known.VisibleQuantity : 0;

    private void RecordVisibleInventoryUnits(IReadOnlyList<PlatformInventoryItem> items)
    {
        // A stack can contain both a reserved blind-box unit and visible duplicates from
        // other sources. Only newly attributed units consult this watermark; existing
        // reservations keep their exact quantity ordinal until claimed or released.
        var reserved = GetReservedInventoryUnits().ToHashSet();
        foreach (var item in items)
        {
            var quantity = item.Quantity;
            while (quantity > 0 && (reserved.Contains((item.InstanceId, quantity))
                                   || (quantity == item.Quantity && reserved.Contains((item.InstanceId, 0u)))))
                quantity--;
            if (InventoryAccounting.Instances.TryGetValue(item.InstanceId, out var known))
                known.VisibleQuantity = Math.Max(known.VisibleQuantity, quantity);
        }
    }

    private PlatformInventoryAccountingState InventoryAccounting =>
        ActiveBlindBoxRuntimeState.InventoryAccounting ??= new();

    private Dictionary<ulong, uint> BuildBlindBoxInventoryBaseline(IReadOnlyList<PlatformInventoryItem> items)
    {
        var baseline = BuildInstanceQuantityMap(items);
        foreach (var (id, observation) in InventoryAccounting.Instances)
            baseline[id] = observation.Quantity;
        foreach (var unit in GetReservedInventoryUnits())
            baseline[unit.InstanceId] = Math.Max(baseline.GetValueOrDefault(unit.InstanceId), unit.Quantity);
        return baseline;
    }

    private IEnumerable<(ulong InstanceId, uint Quantity)> GetReservedInventoryUnits()
    {
        var state = ActiveBlindBoxRuntimeState;
        if (state.PreparedReward is { PlatformInstanceId: > 0 } prepared)
            yield return (prepared.PlatformInstanceId, prepared.PlatformQuantityAfterGrant);
        if (state.GeneratorActivation?.DeferredReward is { PlatformInstanceId: > 0 } deferred)
            yield return (deferred.PlatformInstanceId, deferred.PlatformQuantityAfterGrant);
        if (PendingBlindBoxReward is { IsPlatformInventoryReward: true, PlatformInstanceId: > 0 } pending)
            yield return (pending.PlatformInstanceId, pending.PlatformQuantityAfterGrant);
    }

    private uint HighestReservedQuantity(ulong instanceId) => GetReservedInventoryUnits()
        .Where(x => x.InstanceId == instanceId).Select(x => x.Quantity).DefaultIfEmpty(0u).Max();

    private void CompleteActivationWithoutReward(
        BlindBoxRuntimeState state, PendingPlaytimeGeneratorActivation pending)
    {
        var activation = GetGeneratorActivationState(state);
        activation.ActivatedAtTotalPlaySecondsByGenerator[pending.GeneratorItemDefId] =
            pending.SubmittedAtTotalPlaySeconds;
        activation.PendingActivation = null;
        DiagnosticLog.Record("playtime_generator_activation_confirmed", new Dictionary<string, object>
        {
            ["scheduleId"] = pending.ScheduleId,
            ["generatorItemDefId"] = pending.GeneratorItemDefId,
            ["result"] = "successful_callback_without_reward",
        });
        SaveImmediatelyIfUsingLocalSave();
        EmitSignal(SignalName.BlindBoxStateChanged);
    }

    private void ReconcileLegacyDeferredReward()
    {
        var ledger = InventoryAccounting;
        if (ledger.LegacyDeferredRewardReconciled)
            return;
        ledger.LegacyDeferredRewardReconciled = true;
        var activation = ActiveBlindBoxRuntimeState.GeneratorActivation;
        if (activation?.DeferredReward is not { PlatformQuantityAfterGrant: 0 } legacy)
            return;

        // Old deferred records have no unit identity: they can refer to a previously claimed
        // unit (0.6.17) or a genuine early grant. Release the ambiguous reservation to normal
        // Steam inventory reconciliation instead of adding it again or requesting a replacement.
        // Existing eligibility timestamps and sequence progress are deliberately preserved.
        activation.DeferredReward = null;
        _blindBoxService.PreserveRecoveredRewardOpportunity(ActiveBlindBoxRuntimeState, legacy);
        ledger.LegacyReleasedItemId = legacy.ItemId;
        if (_recoveredItemCounts.TryGetValue(legacy.ItemId, out var recovered))
        {
            if (recovered > 1) _recoveredItemCounts[legacy.ItemId] = recovered - 1;
            else _recoveredItemCounts.Remove(legacy.ItemId);
        }
        DiagnosticLog.Record("blindbox_legacy_deferred_released_to_inventory", new Dictionary<string, object>
        {
            ["scheduleId"] = legacy.ScheduleId,
            ["itemId"] = legacy.ItemId,
            ["platformInstanceId"] = legacy.PlatformInstanceId,
        });
    }
}
