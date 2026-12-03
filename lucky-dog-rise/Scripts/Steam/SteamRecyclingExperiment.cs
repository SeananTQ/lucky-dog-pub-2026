using System;
using System.Collections.Generic;
using System.Linq;

namespace LuckyDogRise;

// Deliberately restricted to the reviewed Playtest experiment, not a production recipe selector.
internal static class SteamRecyclingExperiment
{
    internal sealed record Stack(ulong Instance, int Definition, uint Quantity);
    internal sealed record Delta(ulong Instance, int Definition, long Quantity);
    internal sealed record Case(string Name, int Recipe, bool Success, Dictionary<int, uint> Materials);
    internal sealed record PhaseTwoState(uint AppId, ulong SteamId, Stack[] OldItems,
        bool? OldSucceeded, Stack[] NewItems, bool? NewSucceeded);

    internal static void ValidatePinnedMaterials(Stack[] materials)
    {
        Require(materials != null && materials.Length == 10
            && materials.All(s => s.Instance > 0 && s.Definition == 411005 && s.Quantity == 1)
            && materials.Select(s => s.Instance).Distinct().Count() == 10,
            "Phase two requires ten distinct, non-stacked 411005 instances");
    }

    internal static bool SameMaterials(Stack[] a, Stack[] b) => a.OrderBy(s => s.Instance)
        .SequenceEqual(b.OrderBy(s => s.Instance));

    internal static Stack[] SelectPinnedMaterials(Stack[] inventory, Stack[] pinned)
    {
        ValidatePinnedMaterials(pinned);
        Require(inventory.Select(s => s.Instance).Distinct().Count() == inventory.Length, "Duplicate inventory instance");
        Require(pinned.All(s => inventory.Contains(s)),
            "Recorded instances are missing or changed; new materials cannot replace them");
        return pinned.ToArray();
    }

    // Pure transition: both the live path and read-only recovery must prove the same exact delta.
    internal static PhaseTwoState ApplyPhaseTwoOutcome(PhaseTwoState state, string step,
        Stack[] selected, Stack[] before, Stack[] after, bool? success)
    {
        ValidatePinnedMaterials(state.OldItems);
        if (step == "grant")
        {
            Require(state.OldSucceeded.HasValue && success == null && selected.Length == 0,
                "New control materials can only be granted after the old-instance test");
            Require(MatchesGrant(before, after, new Dictionary<int, uint> { [411005] = 10 }), "Control grant delta mismatch");
            var granted = Difference(before, after).Select(d => new Stack(d.Instance, d.Definition, (uint)d.Quantity)).ToArray();
            ValidatePinnedMaterials(granted);
            Require(granted.All(s => before.All(old => old.Instance != s.Instance)
                && state.OldItems.All(old => old.Instance != s.Instance)), "Control must consist of newly created instances");
            Require(state.NewItems.Length == 0 || SameMaterials(state.NewItems, granted), "Cannot replace existing control record");
            return state with { NewItems = granted };
        }
        Require(step is "old" or "new", "Unknown phase-two step");
        var pinned = step == "old" ? state.OldItems : state.NewItems;
        Require(step == "old" || state.OldSucceeded.HasValue, "Old-instance result required first");
        Require(SameMaterials(pinned, selected), "Exchange must use the recorded instances");
        _ = SelectPinnedMaterials(before, pinned);
        Require(success.HasValue && MatchesExchange(before, after, pinned, success.Value), "Phase-two exchange delta mismatch");
        var existing = step == "old" ? state.OldSucceeded : state.NewSucceeded;
        Require(!existing.HasValue || existing == success, "Cannot overwrite a recorded result");
        return step == "old" ? state with { OldSucceeded = success } : state with { NewSucceeded = success };
    }

    internal static readonly int[] Definitions = [411001, 411002, 411003, 411004, 411005, 411011, 411012, 411101, 411102];
    internal static readonly Dictionary<int, uint> Preparation = new()
    {
        [411001] = 44, [411002] = 15, [411003] = 1, [411004] = 1, [411005] = 10,
    };
    internal static readonly Case[] Cases =
    [
        new("explicit-id-10A", 411102, true, new() { [411001] = 10 }),
        new("tag-10A", 411101, true, new() { [411001] = 10 }),
        new("tag-5A-5B", 411101, true, new() { [411001] = 5, [411002] = 5 }),
        new("tag-10B-stack", 411101, true, new() { [411002] = 10 }),
        new("reject-9A", 411101, false, new() { [411001] = 9 }),
        new("reject-wrong-rarity", 411101, false, new() { [411001] = 9, [411003] = 1 }),
        new("reject-no-tag", 411101, false, new() { [411001] = 9, [411004] = 1 }),
        new("reject-legacy-no-tag", 411101, false, new() { [411005] = 10 }),
        new("tag-10A-after-rejections", 411101, true, new() { [411001] = 10 }),
    ];

    internal static Stack[] Select(IReadOnlyCollection<Stack> inventory, IReadOnlyDictionary<int, uint> wanted)
    {
        Require(inventory.Select(s => s.Instance).Distinct().Count() == inventory.Count, "Duplicate inventory instance");
        var selected = new List<Stack>();
        foreach (var (definition, quantity) in wanted)
        {
            Require(Preparation.ContainsKey(definition) && quantity > 0 && quantity <= Preparation[definition],
                "Selection is outside recycling test materials");
            var remaining = quantity;
            foreach (var stack in inventory.Where(s => s.Definition == definition && s.Quantity > 0).OrderBy(s => s.Instance))
            {
                var take = Math.Min(remaining, stack.Quantity);
                selected.Add(stack with { Quantity = take });
                remaining -= take;
                if (remaining == 0) break;
            }
            Require(remaining == 0, $"Missing test material {definition}: need {quantity}, missing {remaining}");
        }
        return selected.ToArray();
    }

    internal static Delta[] Difference(IEnumerable<Stack> before, IEnumerable<Stack> after)
    {
        var old = before.Where(s => s.Quantity > 0).ToDictionary(s => s.Instance);
        var current = after.Where(s => s.Quantity > 0).ToDictionary(s => s.Instance);
        var result = new List<Delta>();
        foreach (var instance in old.Keys.Union(current.Keys))
        {
            old.TryGetValue(instance, out var a);
            current.TryGetValue(instance, out var b);
            Require(a == null || b == null || a.Definition == b.Definition, "Instance definition changed");
            var delta = (long)(b?.Quantity ?? 0) - (a?.Quantity ?? 0);
            if (delta != 0) result.Add(new(instance, b?.Definition ?? a!.Definition, delta));
        }
        return result.ToArray();
    }

    internal static bool MatchesExchange(Stack[] before, Stack[] after, Stack[] selected, bool success)
    {
        var changes = Difference(before, after);
        if (!success) return changes.Length == 0;
        var costs = selected.ToDictionary(s => s.Instance);
        if (changes.Count(d => d.Quantity < 0) != costs.Count) return false;
        if (changes.Where(d => d.Quantity < 0).Any(d => !costs.TryGetValue(d.Instance, out var cost)
                || d.Definition != cost.Definition || d.Quantity != -(long)cost.Quantity)) return false;
        var rewards = changes.Where(d => d.Quantity > 0).ToArray();
        return rewards.Length == 1 && rewards[0].Quantity == 1 && rewards[0].Definition is 411011 or 411012;
    }

    internal static bool MatchesGrant(Stack[] before, Stack[] after, IReadOnlyDictionary<int, uint> requested)
    {
        var changes = Difference(before, after);
        if (changes.Any(d => d.Quantity < 0 || !requested.ContainsKey(d.Definition))) return false;
        return requested.All(pair => changes.Where(d => d.Definition == pair.Key).Sum(d => d.Quantity) == pair.Value);
    }

    internal static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    internal static int SelfTest()
    {
        var assertions = 0;
        void Check(bool value, string message) { Require(value, message); assertions++; }
        void Reject(Action action)
        {
            try { action(); } catch (InvalidOperationException) { assertions++; return; }
            throw new InvalidOperationException("Unsafe selection was not rejected");
        }
        Stack[] before = [new(1, 411001, 3), new(2, 411001, 7), new(3, 411002, 15), new(4, 101002, 10)];
        var selected = Select(before, new Dictionary<int, uint> { [411001] = 5, [411002] = 5 });
        Check(selected.Length == 3 && selected.Sum(s => s.Quantity) == 10, "Mixed-stack selection");
        Check(selected.Single(s => s.Instance == 2).Quantity == 2, "Stack partial selection");
        Reject(() => Select(before, new Dictionary<int, uint> { [101002] = 10 }));
        Reject(() => Select(before, new Dictionary<int, uint> { [411001] = 11 }));
        Reject(() => Select(before, new Dictionary<int, uint> { [411001] = 0 }));
        Reject(() => Select([before[0], before[0]], new Dictionary<int, uint> { [411001] = 1 }));
        Stack[] after = [new(2, 411001, 5), new(3, 411002, 10), before[3], new(5, 411011, 1)];
        Check(MatchesExchange(before, after, selected, true), "Exact consumed instances and one reward");
        Check(!MatchesExchange(before, after.Append(new Stack(6, 411012, 1)).ToArray(), selected, true), "Extra reward rejected");
        Check(!MatchesExchange(before, after.Where(s => s.Instance != 4).ToArray(), selected, true), "Formal item loss rejected");
        Check(!MatchesExchange(before, before, selected, true), "Successful callback without changes rejected");
        Check(MatchesExchange(before, before, selected, false), "No change on failure");
        Check(!MatchesExchange(before, after, selected, false), "Mutation on failure rejected");
        Check(MatchesGrant(before, before.Select(s => s.Instance == 3 ? s with { Quantity = 20 } : s).ToArray(),
            new Dictionary<int, uint> { [411002] = 5 }), "Existing stack grant");
        Reject(() => Difference(before, [new(1, 411002, 3)]));
        var oldItems = Enumerable.Range(100, 10).Select(i => new Stack((ulong)i, 411005, 1)).ToArray();
        var newItems = Enumerable.Range(200, 10).Select(i => new Stack((ulong)i, 411005, 1)).ToArray();
        var state = new PhaseTwoState(4972240, 1, oldItems, null, [], null);
        Stack[] reward = [new(300, 411011, 1)];
        Reject(() => SelectPinnedMaterials(newItems, oldItems));
        Reject(() => SelectPinnedMaterials(oldItems, [..oldItems.Take(9), oldItems[0]]));
        Reject(() => SelectPinnedMaterials(oldItems, [..oldItems.Take(9), oldItems[9] with { Definition = 101002 }]));
        Reject(() => ApplyPhaseTwoOutcome(state, "grant", [], oldItems, [..oldItems, ..newItems], null));
        Reject(() => ApplyPhaseTwoOutcome(state, "old", newItems, [..oldItems, ..newItems], [..oldItems, ..reward], true));
        var succeeded = ApplyPhaseTwoOutcome(state, "old", oldItems, oldItems, reward, true);
        Check(succeeded.OldSucceeded == true, "Old-instance success recorded");
        Check(ApplyPhaseTwoOutcome(succeeded, "old", oldItems, oldItems, reward, true).OldSucceeded == true,
            "Recovery after state save is idempotent");
        Reject(() => ApplyPhaseTwoOutcome(succeeded, "old", oldItems, oldItems, oldItems, false));
        var rejected = ApplyPhaseTwoOutcome(state, "old", oldItems, oldItems, oldItems, false);
        var prepared = ApplyPhaseTwoOutcome(rejected, "grant", [], oldItems, [..oldItems, ..newItems], null);
        Check(SameMaterials(prepared.NewItems, newItems), "New control pins full-inventory grant delta");
        Check(SameMaterials(ApplyPhaseTwoOutcome(prepared, "grant", [], oldItems, [..oldItems, ..newItems], null).NewItems,
            newItems), "Grant recovery does not replace materials");
        var completed = ApplyPhaseTwoOutcome(prepared, "new", newItems, [..oldItems, ..newItems], [..oldItems, ..reward], true);
        Check(completed.OldSucceeded == false && completed.NewSucceeded == true, "Rejected old / successful new control recorded");
        Reject(() => ApplyPhaseTwoOutcome(prepared, "new", newItems, [..oldItems, ..newItems], reward, true));
        return assertions;
    }
}
