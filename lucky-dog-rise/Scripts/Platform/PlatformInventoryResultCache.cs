using System.Collections.Generic;
using System.Linq;

namespace LuckyDogRise;

/// <summary>
/// Combines full inventories with confirmed grant results from the same Steam session.
/// GetAllItems may return an older cached result even after a successful write.
/// Quantities are absolute instance quantities, never amounts to add locally.
/// </summary>
internal sealed class PlatformInventoryResultCache
{
    private Dictionary<ulong, PlatformInventoryItem> _items = new();
    private readonly Dictionary<ulong, (PlatformInventoryItem Item, uint Timestamp)> _confirmedGrants = new();
    private uint _fullResultTimestamp;

    public PlatformInventoryItem[] Items => _items.Values.ToArray();

    public void ApplyGrant(IReadOnlyList<PlatformInventoryItem> items, uint resultTimestamp)
    {
        if (resultTimestamp < _fullResultTimestamp)
            return;

        foreach (var item in items)
        {
            if (!IsValid(item))
                continue;
            if (_confirmedGrants.TryGetValue(item.InstanceId, out var confirmed)
                && (resultTimestamp < confirmed.Timestamp
                    || (resultTimestamp == confirmed.Timestamp && item.Quantity < confirmed.Item.Quantity)))
                continue;

            // A full result from this same second may already include another grant.
            // A delayed smaller grant result must not roll that quantity backwards.
            var effective = resultTimestamp == _fullResultTimestamp
                            && _items.TryGetValue(item.InstanceId, out var current)
                            && current.ItemDefId == item.ItemDefId
                            && current.Quantity > item.Quantity
                ? current : item;
            _items[item.InstanceId] = effective;
            // A missing timestamp cannot establish ordering. Do not create a permanent
            // minimum quantity for an undated result; a subsequent full inventory wins.
            if (resultTimestamp > 0)
                _confirmedGrants[item.InstanceId] = (effective, resultTimestamp);
        }
    }

    public bool ApplyFull(IReadOnlyList<PlatformInventoryItem> items, uint resultTimestamp)
    {
        if (resultTimestamp < _fullResultTimestamp)
            return true;

        var next = items.Where(IsValid).ToDictionary(item => item.InstanceId);
        var preservedConfirmation = false;
        foreach (var (instanceId, confirmed) in _confirmedGrants.ToArray())
        {
            if (resultTimestamp > confirmed.Timestamp)
            {
                // A strictly newer full result is authoritative, including removals
                // and reductions. This is not a permanent max(local, server) rule.
                _confirmedGrants.Remove(instanceId);
                continue;
            }

            if (!next.TryGetValue(instanceId, out var item)
                || item.ItemDefId != confirmed.Item.ItemDefId
                || item.Quantity < confirmed.Item.Quantity)
            {
                next[instanceId] = confirmed.Item;
                preservedConfirmation = true;
            }
            // Steam timestamps have second precision. Retain the confirmation even
            // after a matching same-second full result, which may be followed by an
            // older cached snapshot from that same second.
        }

        _items = next;
        _fullResultTimestamp = resultTimestamp;
        return preservedConfirmation;
    }

    private static bool IsValid(PlatformInventoryItem item) =>
        item.InstanceId > 0 && item.ItemDefId > 0 && item.Quantity > 0;
}
