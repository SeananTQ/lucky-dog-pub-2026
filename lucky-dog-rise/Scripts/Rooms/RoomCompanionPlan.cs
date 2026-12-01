#if !DEMO_BUILD && !RECORDING_BUILD
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;

namespace LuckyDogRise.Rooms;

public sealed record RoomCompanionAppearance(int SkinId, int HeadwearId, int PawAccessoryId = 0);
public sealed record RoomCompanionOutfitPool(int[] Skins, int[] Headwear, int[] PawAccessories);

// A room-owned cosmetic plan, not fake platform accounts or persistent inventory.
// Only the fixed plan and retirements cross the network. Everyone derives the same
// sparse activity stages from the shared server clock, including after host migration.
public sealed class RoomCompanionPlan
{
    public const int Count = 3;
    public const int MaxWireLength = 1024;
    public const int MaxNameLength = 64;
    public const int MaxActivityCycleSeconds = 75;
    private static readonly string[] DefaultNames = { "连轴转的程序员", "没洗头的美术", "打喷嚏的策划" };
    private static readonly UTF8Encoding NameEncoding = new(false, true);
    private readonly ReadOnlyCollection<RoomCompanionAppearance> _appearances;
    private readonly ReadOnlyCollection<string> _names;
    public int Seed { get; }
    public long StartedAt { get; }
    public int RetiredMask { get; }
    public int TargetMemberCount { get; }
    public int RemainingCount => Remaining(RetiredMask);
    public IReadOnlyList<RoomCompanionAppearance> Appearances => _appearances;
    public IReadOnlyList<string> Names => _names;

    private RoomCompanionPlan(int seed, long startedAt, int retiredMask,
        IEnumerable<RoomCompanionAppearance> appearances, int targetMemberCount = 4, IEnumerable<string> names = null)
    {
        Seed = seed;
        StartedAt = startedAt;
        RetiredMask = retiredMask;
        TargetMemberCount = targetMemberCount;
        _appearances = Array.AsReadOnly(appearances.ToArray());
        _names = Array.AsReadOnly((names ?? DefaultNames).ToArray());
    }

    public static RoomCompanionPlan Create(int[] skins, int[] hats, long startedAt, int? seed = null,
        IEnumerable<string> names = null)
        => CreateFromPools(new[] { new RoomCompanionOutfitPool(skins,
            hats is { Length: > 0 } ? hats : new[] { 0 }, new[] { 0 }) }, startedAt, seed, names);

    public static RoomCompanionPlan CreateFromPools(IReadOnlyList<RoomCompanionOutfitPool> pools,
        long startedAt, int? seed = null, IEnumerable<string> names = null)
    {
        if (startedAt < 0) throw new ArgumentOutOfRangeException(nameof(startedAt));
        if (seed.HasValue && seed.Value <= 0) throw new ArgumentOutOfRangeException(nameof(seed));
        if (pools == null || pools.Count == 0 || pools.Any(p => p == null
            || p.Skins == null || p.Skins.Length == 0 || p.Skins.Any(id => id <= 0)
            || p.Headwear == null || p.Headwear.Length == 0 || p.Headwear.Any(id => id < 0)
            || p.PawAccessories == null || p.PawAccessories.Length == 0 || p.PawAccessories.Any(id => id < 0)))
            throw new ArgumentException("Companions need nonempty, valid outfit pools.", nameof(pools));
        var fixedNames = (names ?? DefaultNames).ToArray();
        if (fixedNames.Length != Count || fixedNames.Any(name => !IsNameValid(name)))
            throw new ArgumentException("Companions need three valid, single-line names.", nameof(names));
        int fixedSeed = seed ?? Random.Shared.Next(1, int.MaxValue);
        var random = new Random(fixedSeed);
        var appearances = new RoomCompanionAppearance[Count];
        for (int slot = 0; slot < Count; slot++)
        {
            // Pick one scheme first. Never mix slots from different fixed outfits.
            var pool = pools[random.Next(pools.Count)];
            appearances[slot] = new RoomCompanionAppearance(pool.Skins[random.Next(pool.Skins.Length)],
                pool.Headwear[random.Next(pool.Headwear.Length)], pool.PawAccessories[random.Next(pool.PawAccessories.Length)]);
        }
        return new RoomCompanionPlan(fixedSeed, startedAt, 0, appearances, names: fixedNames);
    }

    public RoomCompanionPlan WithHumanCount(int humanCount, int minimumCompanions = 0,
        bool reserveHumanSlot = false, IReadOnlyCollection<int> preferred = null)
    {
        if (humanCount is < 0 or > RoomRules.Capacity)
            throw new ArgumentOutOfRangeException(nameof(humanCount));
        // No human means the room has ended. A temporary decrease never brings
        // retired companions back, and real players always have capacity priority.
        int remaining = humanCount == 0 ? 0 : Math.Min(
            Math.Max(0, RoomRules.Capacity - humanCount - (reserveHumanSlot ? 1 : 0)),
            Math.Max(minimumCompanions, TargetMemberCount - humanCount));
        int mask = RetiredMask;
        foreach (int slot in Enumerable.Range(0, Count).OrderBy(slot => preferred?.Contains(-slot - 1) == true ? 1 : 0))
        {
            if (Remaining(mask) <= remaining) break;
            mask |= 1 << slot;
        }
        return mask == RetiredMask ? this
            : new RoomCompanionPlan(Seed, StartedAt, mask, _appearances, TargetMemberCount, _names);
    }

    // The local arrival's host leaves before the room becomes public. Keep the
    // remaining identities and activity clock, but now fill to three members:
    // one human + two companions, then two + one, then three + none.
    public RoomCompanionPlan ForArrivalHandoff(int hostMemberId)
    {
        if (hostMemberId >= 0 || hostMemberId < -Count)
            throw new ArgumentOutOfRangeException(nameof(hostMemberId));
        int mask = RetiredMask | (1 << (-hostMemberId - 1));
        return TargetMemberCount == 3 && mask == RetiredMask ? this
            : new RoomCompanionPlan(Seed, StartedAt, mask, _appearances, 3, _names);
    }

    private static int Remaining(int mask)
    {
        int count = 0;
        for (int slot = 0; slot < Count; slot++)
            if ((mask & (1 << slot)) == 0) count++;
        return count;
    }

    public bool TryRetire(int memberId, long presence, out RoomCompanionPlan retired)
    {
        retired = this;
        if (presence != Seed || memberId >= 0 || memberId < -Count) return false;
        int bit = 1 << (-memberId - 1);
        if ((RetiredMask & bit) != 0) return false;
        retired = new RoomCompanionPlan(Seed, StartedAt, RetiredMask | bit, _appearances, TargetMemberCount, _names);
        return true;
    }

    public bool SameGeneration(RoomCompanionPlan other) => other != null
        && Seed == other.Seed && StartedAt == other.StartedAt
        && TargetMemberCount == other.TargetMemberCount
        && _appearances.SequenceEqual(other._appearances) && _names.SequenceEqual(other._names);

    public RoomCompanionPlan MergeRetirements(RoomCompanionPlan previous)
    {
        if (!SameGeneration(previous)) return this;
        int mask = RetiredMask | previous.RetiredMask;
        return mask == RetiredMask ? this
            : new RoomCompanionPlan(Seed, StartedAt, mask, _appearances, TargetMemberCount, _names);
    }

    public string ToWire()
    {
        // Names belong to this generation, not the viewing client's locale.
        // Base64 UTF-8 keeps punctuation in translated names out of the wire delimiters.
        string value = string.Create(CultureInfo.InvariantCulture,
            $"4:{Seed}:{StartedAt}:{RetiredMask}:{_appearances[0].SkinId}:{_appearances[0].HeadwearId}:{_appearances[0].PawAccessoryId}:{_appearances[1].SkinId}:{_appearances[1].HeadwearId}:{_appearances[1].PawAccessoryId}:{_appearances[2].SkinId}:{_appearances[2].HeadwearId}:{_appearances[2].PawAccessoryId}:{TargetMemberCount}");
        return value + ":" + string.Join(":", _names.Select(name => Convert.ToBase64String(NameEncoding.GetBytes(name))));
    }

    public static bool TryRead(string value, out RoomCompanionPlan plan)
    {
        plan = null;
        if (string.IsNullOrEmpty(value) || value.Length > MaxWireLength) return false;
        var fields = value.Split(':');
        bool version1 = fields.Length == 10 && fields[0] == "1";
        bool version2 = fields.Length == 11 && fields[0] == "2";
        bool version3 = fields.Length == 14 && fields[0] == "3";
        bool version4 = fields.Length == 17 && fields[0] == "4";
        if ((!version1 && !version2 && !version3 && !version4)
            || !TryNumber(fields[1], out long seed) || seed is <= 0 or > int.MaxValue
            || !TryNumber(fields[2], out long startedAt)
            || !TryNumber(fields[3], out long mask) || mask > 7) return false;
        int targetMemberCount = 4;
        int stride = version4 ? 3 : 2;
        int targetIndex = 4 + Count * stride;
        if (version2 || version3 || version4)
        {
            if (!TryNumber(fields[targetIndex], out long target) || target is < 3 or > 4
                || target == 3 && mask == 0) return false;
            targetMemberCount = (int)target;
        }
        var appearances = new RoomCompanionAppearance[Count];
        for (int slot = 0; slot < Count; slot++)
        {
            if (!TryNumber(fields[4 + slot * stride], out long skin) || skin is <= 0 or > int.MaxValue
                || !TryNumber(fields[5 + slot * stride], out long hat) || hat > int.MaxValue) return false;
            long paw = 0;
            if (version4 && (!TryNumber(fields[6 + slot * stride], out paw) || paw > int.MaxValue)) return false;
            appearances[slot] = new RoomCompanionAppearance((int)skin, (int)hat, (int)paw);
        }
        var names = DefaultNames;
        if (version3 || version4)
        {
            names = new string[Count];
            try
            {
                for (int slot = 0; slot < Count; slot++)
                {
                    names[slot] = NameEncoding.GetString(Convert.FromBase64String(fields[targetIndex + 1 + slot]));
                    if (!IsNameValid(names[slot])) return false;
                }
            }
            catch (Exception error) when (error is FormatException or DecoderFallbackException) { return false; }
        }
        plan = new RoomCompanionPlan((int)seed, startedAt, (int)mask, appearances, targetMemberCount, names);
        return true;
    }

    private static bool IsNameValid(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength || name.Any(char.IsControl)
            || name.Contains('\u2028') || name.Contains('\u2029')) return false;
        try { NameEncoding.GetByteCount(name); return true; }
        catch (EncoderFallbackException) { return false; }
    }

    private static bool TryNumber(string value, out long result)
    {
        result = 0;
        if (value.Length == 0 || value.Length > 19 || value.Length > 1 && value[0] == '0') return false;
        foreach (char character in value)
            if (character is < '0' or > '9') return false;
        return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);
    }

    public RoomMember[] MembersAt(long serverTime)
    {
        var members = new List<RoomMember>(Count);
        bool beforeStart = serverTime < StartedAt;
        // Both operands are nonnegative on the subtraction path, so even a
        // malformed/rolled-back clock cannot overflow elapsed or ActivitySequence.
        long elapsed = beforeStart ? 0 : serverTime - StartedAt;
        for (int slot = 0; slot < Count; slot++)
        {
            if ((RetiredMask & (1 << slot)) != 0) continue;
            var appearance = _appearances[slot];
            var activity = beforeStart ? (1001, false, 0L) : ActivityAt(slot, elapsed);
            members.Add(new RoomMember(-slot - 1, _names[slot], appearance.SkinId,
                appearance.HeadwearId, activity.Item1, Seed, activity.Item3, activity.Item2, true, appearance.PawAccessoryId));
        }
        return members.ToArray();
    }

    private readonly record struct ActivityStage(int Seconds, int Reaction, bool Tongue);

    private (int Reaction, bool Tongue, long Sequence) ActivityAt(int slot, long elapsed)
    {
        uint mixed = Mix(unchecked((uint)Seed + (uint)(slot + 1) * 0x9E3779B9u));
        // Like the real desktop activity flow, input feedback comes first and a
        // sustained burst then raises the mood. These are cosmetic input bouts,
        // never global keystrokes, counters or rewards. The return to idle follows
        // stopped input: excited -> focused -> casual -> bored, without tongue taps.
        Span<ActivityStage> stages = stackalloc ActivityStage[]
        {
            new(10 + (int)(mixed % 7), 1003, false),
            new(1, 1003, true),
            new(1, 1001, true),
            new(3 + (int)((mixed >> 16) % 4), 1001, false),
            new(1, 1001, true),
            new(2, 1001, false),
            new(2, 1001, true),
            new(1, 1001, false),
            new(1, 1001, true),
            new(1, 1005, true),
            new(1, 1005, false),
            new(2, 1005, true),
            new(1, 1005, false),
            new(2, 1005, true),
            new(1, 1005, false),
            new(2, 1005, true),
            new(1, 1005, false),
            new(1, 1005, true),
            new(1, 1006, true),
            new(1, 1006, false),
            new(2, 1006, true),
            new(1, 1006, false),
            new(2, 1006, true),
            new(1, 1006, false),
            new(2, 1006, true),
            new(5 + (int)((mixed >> 24) % 3), 1006, false),
            new(5, 1005, false),
            new(10, 1001, false),
        };
        int period = 0;
        foreach (var stage in stages) period += stage.Seconds;
        int offset = (int)((mixed >> 8) % (uint)period);
        int phase = (int)((elapsed % period + offset) % period);
        int stageStart = 0;
        foreach (var stage in stages)
        {
            if (phase < stageStart + stage.Seconds)
            {
                long began = Math.Max(0, elapsed - (phase - stageStart));
                // Stable inside a stage: no per-second UI rebuild or network heartbeat.
                // Even across a mood rise, adjacent active stages total <= 2 seconds,
                // so the unchanged activity lease always covers a complete input bout.
                return (stage.Reaction, stage.Tongue,
                    began == long.MaxValue ? long.MaxValue : began + 1);
            }
            stageStart += stage.Seconds;
        }
        throw new InvalidOperationException("Companion activity phase is outside its cycle.");
    }

    private static uint Mix(uint value)
    {
        unchecked
        {
            value ^= value >> 16;
            value *= 0x7FEB352Du;
            value ^= value >> 15;
            value *= 0x846CA68Bu;
            return value ^ (value >> 16);
        }
    }
}
#endif
