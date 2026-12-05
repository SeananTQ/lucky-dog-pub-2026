using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace LuckyDogRise;

/// <summary>
/// Account-scoped observations, not locally issued items. A contradictory reduction needs
/// two independently dated observations at least 30 active-play seconds apart. Cached repeats
/// cannot erase confirmed ownership. Confirmed real reductions are not blocked permanently.
/// </summary>
public sealed class PlatformInventoryAccountingState
{
    public Dictionary<ulong, PlatformInventoryQuantityObservation> Instances { get; set; } = new();
    public bool LegacyDeferredRewardReconciled { get; set; }
    public int LegacyReleasedItemId { get; set; }

    public void Confirm(PlatformInventoryItem item)
    {
        if (item.InstanceId == 0 || item.ItemDefId <= 0 || item.Quantity == 0)
            return;
        if (!Instances.TryGetValue(item.InstanceId, out var known))
            Instances[item.InstanceId] = known = new() { ItemDefId = item.ItemDefId };
        known.Quantity = Math.Max(known.Quantity, item.Quantity);
        known.ReductionQuantity = null;
    }

    public PlatformInventoryItem[] Observe(
        IReadOnlyList<PlatformInventoryItem> items, uint timestamp, double playSeconds)
    {
        var incoming = items.Where(x => x.InstanceId > 0 && x.ItemDefId > 0 && x.Quantity > 0)
            .GroupBy(x => x.InstanceId).ToDictionary(g => g.Key, g => g.MaxBy(x => x.Quantity));
        foreach (var item in incoming.Values)
        {
            if (!Instances.ContainsKey(item.InstanceId))
                Instances[item.InstanceId] = new() { ItemDefId = item.ItemDefId, Quantity = item.Quantity };
        }
        foreach (var (id, known) in Instances)
        {
            if (timestamp != 0 && timestamp < known.LastResultTimestamp)
                continue;
            var quantity = incoming.TryGetValue(id, out var item) && item.ItemDefId == known.ItemDefId
                ? item.Quantity : 0;
            if (quantity >= known.Quantity)
            {
                known.Quantity = quantity;
                known.ReductionQuantity = null;
            }
            else if (known.ReductionQuantity != quantity)
            {
                known.ReductionQuantity = quantity;
                known.ReductionFirstSeenSeconds = playSeconds;
                known.ReductionFirstTimestamp = timestamp;
            }
            else if (playSeconds - known.ReductionFirstSeenSeconds >= 30
                     && (timestamp == 0 || timestamp > known.ReductionFirstTimestamp))
            {
                known.Quantity = quantity;
                known.ReductionQuantity = null;
            }
            known.VisibleQuantity = Math.Min(known.VisibleQuantity, known.Quantity);
            known.LastResultTimestamp = Math.Max(known.LastResultTimestamp, timestamp);
        }
        return Items();
    }

    public PlatformInventoryItem[] Items() => Instances
        .Where(p => p.Value.Quantity > 0)
        .Select(p => new PlatformInventoryItem(p.Key, p.Value.ItemDefId, p.Value.Quantity)).ToArray();
}

public sealed class PlatformInventoryQuantityObservation
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public uint VisibleQuantity { get; set; }
    public int ItemDefId { get; set; }
    public uint Quantity { get; set; }
    public uint LastResultTimestamp { get; set; }
    public uint? ReductionQuantity { get; set; }
    public double ReductionFirstSeenSeconds { get; set; }
    public uint ReductionFirstTimestamp { get; set; }
}
