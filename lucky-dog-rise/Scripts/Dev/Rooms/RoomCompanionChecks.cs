#if DEBUG && !DEMO_BUILD && !RECORDING_BUILD
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LuckyDogRise.Rooms.Poker;

namespace LuckyDogRise.Rooms;

// Pure room/model checks. No Steam session, Godot nodes, global input or saves.
internal static class RoomCompanionChecks
{
    public static string Run()
    {
        CheckCreationAndWire();
        CheckOutfitPools();
        CheckFixedNames();
        CheckRetirements();
        CheckPokerRetirements();
        CheckSandboxPokerCapacity();
        CheckSandboxPokerHandoff();
        CheckArrivalHandoff();
        CheckActivity();
        return "Companion plans: fixed outfits with paw accessories, bounded v4/legacy codec, room-owned names, arrival handoff, monotonic retirements and activity passed.";
    }

    private static void CheckOutfitPools()
    {
        RoomCompanionOutfitPool[] pools = [new([1001], [2035], [13001]), new([1002], [2036], [13002])];
        var seen = new HashSet<int>();
        for (int seed = 1; seed <= 100; seed++)
        {
            var plan = RoomCompanionPlan.CreateFromPools(pools, 100, seed);
            Check(RoomCompanionPlan.TryRead(plan.ToWire(), out var copy) && plan.SameGeneration(copy),
                "paw accessories survive plan transfer and participate in generation identity");
            foreach (var member in copy.MembersAt(500))
            {
                Check(member.SkinId == 1001 && member.HeadwearId == 2035 && member.PawAccessoryId == 13001
                    || member.SkinId == 1002 && member.HeadwearId == 2036 && member.PawAccessoryId == 13002,
                    "fixed schemes cannot mix hats or paws across outfits");
                seen.Add(member.PawAccessoryId);
            }
            var handoff = copy.ForArrivalHandoff(-1).WithHumanCount(2);
            Check(handoff.Appearances.SequenceEqual(plan.Appearances), "handoff preserves all outfit slots");
            var fields = plan.ToWire().Split(':');
            foreach (string bad in new[] { "-1", "2147483648", "01", "" })
            {
                fields[6] = bad;
                Check(!RoomCompanionPlan.TryRead(string.Join(':', fields), out _), "invalid v4 paw rejected");
            }
        }
        Check(seen.SetEquals(new[] { 13001, 13002 }), "both enabled fixed schemes can be selected");
        Throws(() => RoomCompanionPlan.CreateFromPools([], 0), "empty scheme collection rejected");
        Throws(() => RoomCompanionPlan.CreateFromPools([new([1001], [0], [])], 0), "empty paw pool rejected");
    }

    private static void CheckCreationAndWire()
    {
        int[] skins = { 1012, 1013, 1014 };
        int[] hats = { 0, 2201, 2202 };
        var plan = RoomCompanionPlan.Create(skins, hats, 1000, 12345);
        string wire = plan.ToWire();
        Check(RoomCompanionPlan.Create(skins, hats, 1000, 12345).ToWire() == wire,
            "same creation seed fixes the same appearance choices");
        Check(plan.Appearances.All(a => skins.Contains(a.SkinId) && hats.Contains(a.HeadwearId)),
            "creation samples only the supplied legal visual assets");
        skins[0] = hats[0] = 999999;
        Check(plan.ToWire() == wire, "caller arrays cannot change an existing room plan");
        var members = plan.MembersAt(1000);
        members[0] = members[0] with { SkinId = 999999 };
        Check(plan.ToWire() == wire && plan.MembersAt(1000)[0].SkinId != 999999,
            "returned member arrays cannot mutate the plan");
        Check(plan.Appearances is not RoomCompanionAppearance[], "appearance collection is read-only");
        Check(RoomCompanionPlan.TryRead(wire, out var copy) && copy.ToWire() == wire
            && plan.SameGeneration(copy), "wire round trip preserves the room generation");
        Check(RoomCompanionPlan.Create(new[] { 1012 }, Array.Empty<int>(), 0, 1)
            .MembersAt(0).All(m => m.HeadwearId == 0), "empty headwear pool is supported without a hat");
        Check(RoomCompanionPlan.Create(new[] { 1012 }, null, 0, int.MaxValue).Seed == int.MaxValue,
            "largest explicit seed remains valid");
        Check(RoomCompanionPlan.TryRead("1:1:0:0:1012:0:1012:0:1012:0", out var legacy)
            && legacy.TargetMemberCount == 4 && legacy.WithHumanCount(1).RemainingCount == 3,
            "legacy plans retain ordinary-room replacement rules and may start at zero");
        Check(RoomCompanionPlan.TryRead("2:1:0:1:1012:0:1012:0:1012:0:3", out var arrival)
            && arrival.TargetMemberCount == 3 && arrival.WithHumanCount(2).RemainingCount == 1,
            "arrival plans read their own replacement target");
        var maximum = RoomCompanionPlan.Create(new[] { int.MaxValue }, new[] { int.MaxValue },
            long.MaxValue, int.MaxValue).ForArrivalHandoff(-3);
        Check(maximum.ToWire().Length <= RoomCompanionPlan.MaxWireLength
            && RoomCompanionPlan.TryRead(maximum.ToWire(), out var maximumCopy)
            && maximumCopy.ToWire() == maximum.ToWire(),
            "all largest supported wire fields still fit the metadata bound");

        var oldCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            Check(plan.ToWire() == wire && RoomCompanionPlan.TryRead(wire, out _),
                "wire numbers are culture-independent");
        }
        finally { CultureInfo.CurrentCulture = oldCulture; }

        foreach (var bad in new[]
        {
            null, "", new string('1', RoomCompanionPlan.MaxWireLength + 1),
            "2:1:0:0:1012:0:1012:0:1012:0", "1:0:0:0:1012:0:1012:0:1012:0",
            "1:-1:0:0:1012:0:1012:0:1012:0", "1:2147483648:0:0:1012:0:1012:0:1012:0",
            "1:1:-1:0:1012:0:1012:0:1012:0", "1:1:9223372036854775808:0:1012:0:1012:0:1012:0",
            "1:1:0:8:1012:0:1012:0:1012:0", "1:1:0:-1:1012:0:1012:0:1012:0",
            "1:1:0:0:0:0:1012:0:1012:0", "1:1:0:0:1012:-1:1012:0:1012:0",
            "1:1:0:0:1012:2147483648:1012:0:1012:0", "1:1:0:0:1012:0:1012:0",
            "1:1:0:0:1012:0:1012:0:1012:0:0", "1:+1:0:0:1012:0:1012:0:1012:0",
            "1:01:0:0:1012:0:1012:0:1012:0", "1:1:0:0:1012:0:1012:0:1012:0 ",
            "1:１:0:0:1012:0:1012:0:1012:0", "1:1:0:0:1012:0:1012:0:1012:\n0",
            "3:1:0:1:1012:0:1012:0:1012:0:3", "1:1:0:1:1012:0:1012:0:1012:0:3",
            "2:1:0:0:1012:0:1012:0:1012:0:3", "2:1:0:1:1012:0:1012:0:1012:0:2",
            "2:1:0:1:1012:0:1012:0:1012:0:5", "2:1:0:1:1012:0:1012:0:1012:0:-3",
            "2:1:0:1:1012:0:1012:0:1012:0:03", "2:1:0:1:1012:0:1012:0:1012:0:",
            "2:1:0:1:1012:0:1012:0:1012:0:3:0", "2:1:0:1:1012:0:1012:0:1012:0:3 "
        })
            Check(!RoomCompanionPlan.TryRead(bad, out var rejected) && rejected == null,
                "malformed or noncanonical plans are rejected");
        Throws(() => RoomCompanionPlan.Create(Array.Empty<int>(), null, 0), "empty skin pool rejected");
        Throws(() => RoomCompanionPlan.Create(new[] { 0 }, null, 0), "invalid skin rejected");
        Throws(() => RoomCompanionPlan.Create(new[] { 1 }, new[] { -1 }, 0), "invalid hat rejected");
        Throws(() => RoomCompanionPlan.Create(new[] { 1 }, null, -1), "negative creation time rejected");
        Throws(() => RoomCompanionPlan.Create(new[] { 1 }, null, 0, 0), "zero seed rejected");
    }

    private static void CheckFixedNames()
    {
        var names = new[] { "働きづめのプログラマー", "髪を洗わない絵師", "くしゃみするプランナー" };
        var expected = names.ToArray();
        var plan = RoomCompanionPlan.Create([1012], [0], 100, 123, names);
        names[0] = "Overworked Coder";
        Check(plan.Names.SequenceEqual(expected) && plan.MembersAt(100).Select(m => m.Name).SequenceEqual(expected),
            "creation captures actual names and cannot be renamed by the caller");
        Check(RoomCompanionPlan.TryRead(plan.ToWire(), out var received) && received.SameGeneration(plan)
            && received.MembersAt(200).Select(m => m.Name).SequenceEqual(expected),
            "a late joiner or new owner receives the same Japanese names");
        var handoff = received.ForArrivalHandoff(-2);
        var retired = handoff.WithHumanCount(2);
        Check(handoff.Names.SequenceEqual(expected) && retired.Names.SequenceEqual(expected)
            && handoff.MergeRetirements(retired).Names.SequenceEqual(expected),
            "handoff, population changes and merged retirement snapshots retain names");
        var renamed = RoomCompanionPlan.Create([1012], [0], 100, 123, names);
        Check(!renamed.SameGeneration(plan), "names participate in generation identity");
        var maximum = RoomCompanionPlan.Create([int.MaxValue], [int.MaxValue], long.MaxValue, int.MaxValue,
            Enumerable.Repeat(new string('猫', RoomCompanionPlan.MaxNameLength), 3));
        Check(maximum.ToWire().Length <= RoomCompanionPlan.MaxWireLength
            && RoomCompanionPlan.TryRead(maximum.ToWire(), out _), "largest valid UTF-8 names fit the metadata bound");
        foreach (var bad in new[] { "", " ", "one\ntwo", "one\ttwo", "one\u2028two", "\ud800", new string('x', 65) })
            Throws(() => RoomCompanionPlan.Create([1012], [0], 0, names: [bad, "artist", "designer"]),
                "invalid names cannot enter a new plan");
        Throws(() => RoomCompanionPlan.Create([1012], [0], 0, names: ["one"]), "missing names rejected");
        string prefix = string.Join(':', plan.ToWire().Split(':').Take(14));
        foreach (var badWireName in new[] { "", "not-base64", "/w==", "Cg==", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(new string('x', 65))) })
            Check(!RoomCompanionPlan.TryRead(prefix + ":" + badWireName + ":YQ==:Yg==", out _),
                "malformed, invalid UTF-8, multiline and oversized wire names fail closed");
    }

    private static void CheckArrivalHandoff()
    {
        var original = RoomCompanionPlan.Create(new[] { 1012, 1013, 1014 }, new[] { 0, 2201, 2202 }, 100, 99);
        var originalMembers = original.MembersAt(127);
        for (int host = -1; host >= -RoomCompanionPlan.Count; host--)
        {
            var arrival = original.ForArrivalHandoff(host);
            int hostBit = 1 << (-host - 1);
            Check(arrival.TargetMemberCount == 3 && arrival.RetiredMask == hostBit,
                "any of the three companions can be the departing arrival host");
            Check(arrival.Seed == original.Seed && arrival.StartedAt == original.StartedAt
                && arrival.Appearances.SequenceEqual(original.Appearances),
                "handoff keeps the shared identity, visual choices and activity clock");
            Check(arrival.MembersAt(127).SequenceEqual(originalMembers.Where(m => m.Id != host)),
                "handoff removes only the chosen host without renumbering or replaying survivors");
            Check(ReferenceEquals(arrival.ForArrivalHandoff(host), arrival),
                "the same handoff can be applied twice without retiring another companion");
            Check(!arrival.SameGeneration(original)
                && original.MergeRetirements(arrival).RetiredMask == 0
                && arrival.MergeRetirements(original).RetiredMask == hostBit,
                "plans with different replacement rules cannot merge each other's retirements");
            Check(RoomCompanionPlan.TryRead(arrival.ToWire(), out var copy)
                && copy.ToWire() == arrival.ToWire() && arrival.SameGeneration(copy)
                && copy.MembersAt(127).SequenceEqual(arrival.MembersAt(127)),
                "v2 metadata preserves handoff rules and both remaining members");

            var current = copy;
            for (int humans = 1; humans <= RoomRules.Capacity; humans++)
            {
                var before = current;
                current = current.WithHumanCount(humans);
                Check(current.RemainingCount == Math.Max(0, 3 - humans)
                    && (current.RetiredMask & before.RetiredMask) == before.RetiredMask,
                    "arrival room replaces one companion per arriving human and never restores one");
                Check(current.MembersAt(128).All(m => m.Id != host)
                    && arrival.SameGeneration(current),
                    "replacement never revives the departed host or changes the arrival generation");
                Check(current.WithHumanCount(1).RetiredMask == current.RetiredMask,
                    "a later human departure never fills an arrival room with companions again");
            }
            var oneReplaced = arrival.WithHumanCount(2);
            Check(arrival.MergeRetirements(oneReplaced).RemainingCount == 1
                && oneReplaced.MergeRetirements(arrival).RemainingCount == 1,
                "late metadata cannot restore an arrival companion after replacement");
            var survivor = arrival.MembersAt(127)[0];
            Check(arrival.TryRetire(survivor.Id, survivor.Presence, out var kicked)
                && kicked.TargetMemberCount == 3 && kicked.RemainingCount == 1
                && kicked.WithHumanCount(1).RemainingCount == 1,
                "manually removing a survivor preserves arrival rules and does not refill");
            Check(arrival.WithHumanCount(0).RemainingCount == 0,
                "no arrival companion survives the last real member");
        }
        Check(original.RetiredMask == 0 && original.TargetMemberCount == 4
            && original.WithHumanCount(1).RemainingCount == 3,
            "arrival conversion leaves ordinary room creation unchanged");
        foreach (int invalid in new[] { 0, 1, -RoomCompanionPlan.Count - 1, int.MinValue, int.MaxValue })
            Throws(() => original.ForArrivalHandoff(invalid), "only a room companion may be the arrival host");
    }

    private static void CheckRetirements()
    {
        var original = RoomCompanionPlan.Create(new[] { 1012 }, new[] { 0 }, 100, 99);
        var current = original;
        for (int humans = 1; humans <= RoomRules.Capacity; humans++)
        {
            current = current.WithHumanCount(humans);
            var members = current.MembersAt(200);
            Check(members.Length == Math.Max(0, 4 - humans), "real members replace companions one by one");
            Check(members.All(m => m.IsCompanion && m.Id < 0 && m.Presence == original.Seed),
                "companions have room-local identities separate from platform members");
            Check(original.SameGeneration(current), "retirement never changes names, generation or appearance");
            if (humans <= 3)
                Check(members[0].Id == -humans, "retirement order is -1 then -2 then -3");
        }
        Check(current.WithHumanCount(1).MembersAt(201).Length == 0, "departures never respawn retired companions");
        Check(original.RetiredMask == 0, "retirement methods do not mutate older snapshots");
        var two = original.WithHumanCount(2);
        Check(two.WithHumanCount(1).RetiredMask == two.RetiredMask, "partly retired plan also never refills");
        Check(original.MergeRetirements(two).RetiredMask == 1, "late metadata cannot resurrect a retired companion");
        Check(two.MergeRetirements(original).RetiredMask == 1, "retirement merge is monotonic in either direction");
        string[] fields = original.ToWire().Split(':');
        fields[3] = "4";
        Check(RoomCompanionPlan.TryRead(string.Join(":", fields), out var third), "all valid retirement masks decode");
        Check(third.MergeRetirements(two).RetiredMask == 5, "independently observed retirements are combined");
        Check(original.WithHumanCount(0).MembersAt(200).Length == 0, "no companions survive the last real member");
        var differentSeed = RoomCompanionPlan.Create(new[] { 1012 }, new[] { 0 }, 100, 100);
        var differentStart = RoomCompanionPlan.Create(new[] { 1012 }, new[] { 0 }, 101, 99);
        var differentLook = RoomCompanionPlan.Create(new[] { 1013 }, new[] { 0 }, 100, 99);
        foreach (var nextRoom in new[] { differentSeed, differentStart, differentLook })
            Check(!original.SameGeneration(nextRoom) && nextRoom.MergeRetirements(current).RetiredMask == 0,
                "a different room generation cannot inherit old retirements");
        Check(!original.SameGeneration(null) && ReferenceEquals(original.MergeRetirements(null), original),
            "missing prior plan is harmless");
        Throws(() => original.WithHumanCount(-1), "negative real-member count rejected");
        Throws(() => original.WithHumanCount(RoomRules.Capacity + 1), "over-capacity real-member count rejected");
    }

    private static void CheckSandboxPokerHandoff()
    {
        var hub = new RoomSandbox();
        using var owner = hub.AddClient(1, "owner", 1012);
        hub.Settings(owner).Latency = 0;
        hub.Create(owner, "companions", RoomCompanionPlan.Create([1012], [0], 0, 99).ForArrivalHandoff(-1)); hub.Tick(0);
        owner.ProposeGameChange("mischief"); hub.Tick(1.2);
        owner.ConfirmGameChange(owner.View.GameChange.Id); hub.Tick(0);
        using var table = new PokerNetworkSession(owner.OpenPokerLink());
        Action<double> tickGuest = null;
        void Step(double seconds)
        {
            for (double t = 0; t < seconds; t += .05)
            { hub.Tick(.05); table.Tick(.05); tickGuest?.Invoke(.05); }
        }
        Step(1.2);
        Check(table.Start(), "production Mock link starts a companion table"); Step(3.2);
        using var guest = hub.AddClient(2, "spectator", 1012);
        hub.Settings(guest).Latency = 0;
        hub.GrantInvitation(owner.JoinedCode, guest);
        hub.Join(guest, owner.JoinedCode);
        for (int id = 3; id <= 4; id++)
        {
            var spectator = hub.AddClient(id, "spectator", 1012);
            hub.GrantInvitation(owner.JoinedCode, spectator);
            hub.Join(spectator, owner.JoinedCode);
        }
        using var guestTable = new PokerNetworkSession(guest.OpenPokerLink());
        tickGuest = guestTable.Tick;
        Step(.1);
        Check(owner.View.Members.Length == 6 && table.State.Players.Count(p => p.Companion) == 2,
            "actual membership callbacks do not interrupt or trim an active companion hand");
        table.SetPauseRequested(true);
        for (int i = 0; i < 1000 && table.State.Hand.Public.Phase != PokerPhase.Settled; i++)
        {
            if (table.State.Hand.Public.ActivePlayerId == table.State.Hand.PlayerId) table.Act(PokerAction.EndTurn);
            Step(.05);
        }
        Check(table.State.Hand.Public.Phase == PokerPhase.Settled, "actual Mock companion hand completes");
        Step(PokerNetworkSession.PayoutDuration(table.State.Hand.Public) + .2);
        Check(table.IsPaused && owner.View.Members.Length == 5 && table.State.RetiredCompanions.Length == 1
            && guestTable.State.RetiredCompanions.Length == 1,
            "room broadcast and private serialized result agree after deferred retirement");
        guestTable.SetReady(true); Step(.2);
        Check(table.Resume(), "actual spectator admission allows continuation after retirement");
        Step(PokerNetworkSession.CollectionDuration + .3);
        Check(table.State.Hand.Public.HandNumber == 2 && guestTable.IsInHand && guestTable.State.Hand.HoleCards.Count == 2
            && guestTable.State.Hand.Public.Seats.Single(s => s.PlayerId == guestTable.State.Hand.PlayerId).Chips == 900,
            "replacement participant receives a fresh bankroll and private hand through real Mock transport");
    }

    private static void CheckSandboxPokerCapacity()
    {
        var hub = new RoomSandbox();
        using var owner = hub.AddClient(1, "owner", 1012);
        hub.Settings(owner).Latency = 0;
        hub.Create(owner, "companions", RoomCompanionPlan.Create([1012], [0], 0, 99).ForArrivalHandoff(-1));
        hub.Tick(0);
        Check(owner.ProposeGameChange("mischief") == "ok", "Mock owner can propose poker"); hub.Tick(1.2);
        Check(owner.ConfirmGameChange(owner.View.GameChange.Id) == "ok", "Mock companions accept the poker switch"); hub.Tick(0);
        using var link = owner.OpenPokerLink();
        for (int id = 2; id <= 4; id++)
        {
            var spectator = hub.AddClient(id, "spectator", 1012);
            hub.GrantInvitation(owner.JoinedCode, spectator);
            Check(hub.Join(spectator, owner.JoinedCode) == "", "Mock admits invited humans into vacant places");
        }
        hub.Tick(0);
        Check(owner.View.Members.Length == 6 && hub.Search().Length == 0, "full in-hand Mock room disappears from discovery temporarily");
        var fifth = hub.AddClient(5, "fifth", 1012);
        hub.GrantInvitation(owner.JoinedCode, fifth);
        Check(hub.Join(fifth, owner.JoinedCode) != "", "Mock rejects a seventh visible dog without evicting an active bot");
        var retired = link.Context.ReconcileCompanions(1, ["-3"]); hub.Tick(0);
        Check(retired.SequenceEqual(new[] { "-2" }) && owner.View.Members.Length == 5 && hub.Search().Length == 0,
            "safe-boundary retirement opens a vacancy without publishing an invite-only test room");
        Check(hub.Join(fifth, owner.JoinedCode) == "", "human can take the newly opened vacancy"); hub.Tick(0);
        Check(link.Context.ReconcileCompanions(1, ["-3"]).Length == 1, "five humans retire the final bot despite a requested opponent"); hub.Tick(0);
        Check(owner.View.Members.Length == 5 && owner.View.Members.All(m => !m.IsCompanion), "Mock final bot removal restores the open slot");
    }

    private static void CheckPokerRetirements()
    {
        var plan = RoomCompanionPlan.Create([1012], [0], 100, 99).ForArrivalHandoff(-1);
        Check(plan.WithHumanCount(2, 1, true).RemainingCount == 1, "one real opponent replaces a surplus companion at a safe boundary");
        var retained = plan.WithHumanCount(4, 1, true, [-3]);
        Check(retained.RemainingCount == 1 && retained.MembersAt(200).Single().Id == -3,
            "four humans with three spectators retain a funded companion and leave one slot open");
        Check(plan.WithHumanCount(5, 1, true).RemainingCount == 0,
            "open entrance outranks minimum participants at five humans; session must pause");
        Check(plan.WithHumanCount(4, 0, true).RemainingCount == 0, "ready humans do not unnecessarily retain companions");
        Check(retained.WithHumanCount(1, 2, true).RemainingCount == 1, "safe-boundary adjustment never respawns companions");
        Check(retained.TryRetire(-3, retained.Seed, out var kicked) && kicked.RemainingCount == 0,
            "host can explicitly remove a protected last companion");
        for (int humans = 1; humans <= 6; humans++)
        for (int minimum = 0; minimum <= 5; minimum++)
        {
            var next = plan.WithHumanCount(humans, minimum, true);
            Check(next.RemainingCount == 0 || humans + next.RemainingCount <= 5,
                "every boundary population with bots reserves a human slot");
        }
    }

    private static void CheckActivity()
    {
        var allowed = new HashSet<int> { 1001, 1003, 1005, 1006 };
        for (int seed = 1; seed <= 32; seed++)
        {
            var plan = RoomCompanionPlan.Create(new[] { 1012, 1013 }, new[] { 0, 2201 }, 1000, seed);
            Check(RoomCompanionPlan.TryRead(plan.ToWire(), out var other), "second viewer reads the shared plan");
            var previous = plan.MembersAt(1000);
            var pulses = new int[RoomCompanionPlan.Count];
            var lastRise = new long[RoomCompanionPlan.Count];
            var upward = new HashSet<(int, int)>();
            var downward = new HashSet<(int, int)>();
            var seen = new HashSet<int>();
            bool sawTongue = false;
            bool sawStable = false;
            for (long time = 1000; time <= 1240; time++)
            {
                var members = plan.MembersAt(time);
                Check(members.SequenceEqual(other.MembersAt(time)), "viewers derive identical activity at the same server time");
                for (int slot = 0; slot < members.Length; slot++)
                {
                    var member = members[slot];
                    var prior = previous[slot];
                    Check(allowed.Contains(member.Reaction) && member.ActivitySequence > 0,
                        "only safe base reactions and positive activity sequences are produced");
                    Check(member.ActivitySequence >= prior.ActivitySequence, "activity stages have monotonic sequences");
                    bool changed = member.Reaction != prior.Reaction || member.TongueActive != prior.TongueActive;
                    if (changed) Check(member.ActivitySequence > prior.ActivitySequence,
                        "reaction and tongue transitions both advance the sequence");
                    else
                    {
                        Check(member == prior, "unchanged stages do not cause per-second presentation snapshots");
                        sawStable = true;
                    }
                    int rank = ActivityRank(member.Reaction);
                    int priorRank = ActivityRank(prior.Reaction);
                    if (rank > priorRank)
                    {
                        Check(rank == priorRank + 1, "rising activity does not skip an intermediate mood");
                        Check(prior.TongueActive && member.TongueActive,
                            "input visibly starts before every mood rise and bridges the change");
                        if (lastRise[slot] > 0 && rank >= 2)
                            Check(time - lastRise[slot] >= (rank == 2 ? 5 : 9),
                                "focused and excited moods require a sustained build-up");
                        lastRise[slot] = time;
                        upward.Add((prior.Reaction, member.Reaction));
                    }
                    else if (rank < priorRank)
                    {
                        Check(rank == priorRank - 1, "cooling activity descends through each intermediate mood");
                        Check(!prior.TongueActive && !member.TongueActive,
                            "mood reductions follow quiet input rather than new tongue feedback");
                        downward.Add((prior.Reaction, member.Reaction));
                    }
                    Check(member.SkinId == prior.SkinId && member.HeadwearId == prior.HeadwearId
                        && member.Name == prior.Name && member.Presence == prior.Presence,
                        "activity never changes the fixed appearance or identity");
                    pulses[slot] = member.TongueActive ? pulses[slot] + 1 : 0;
                    Check(pulses[slot] <= 2, "a tongue pulse never outlives the three-second activity lease");
                    sawTongue |= member.TongueActive;
                    seen.Add(member.Reaction);
                }
                previous = members;
            }
            Check(sawTongue && sawStable && seen.SetEquals(allowed), "the shared script contains sparse activity and all base moods");
            Check(upward.SetEquals(new[] { (1003, 1001), (1001, 1005), (1005, 1006) })
                && downward.SetEquals(new[] { (1006, 1005), (1005, 1001), (1001, 1003) }),
                "every cycle has input-led progressive rises and quiet progressive cooldowns");
            for (int slot = 0; slot < RoomCompanionPlan.Count; slot++)
            {
                var transitions = new HashSet<(int, int)>();
                var before = plan.MembersAt(1000)[slot];
                for (long time = 1001; time <= 1000 + RoomCompanionPlan.MaxActivityCycleSeconds; time++)
                {
                    var after = plan.MembersAt(time)[slot];
                    if (before.Reaction != after.Reaction) transitions.Add((before.Reaction, after.Reaction));
                    before = after;
                }
                Check(transitions.Count == 6, "each companion completes all rise and cooldown transitions within the advertised cycle bound");
            }
            Check(plan.MembersAt(1100).SequenceEqual(other.MembersAt(1100)), "a later join derives the current stage without replay");
            Check(plan.MembersAt(long.MinValue).All(m => !m.TongueActive && m.Reaction == 1001 && m.ActivitySequence == 0),
                "a clock before creation stays idle without arithmetic underflow");
            Check(plan.MembersAt(1005).SequenceEqual(other.MembersAt(1005)), "a backwards clock read cannot mutate the shared plan");
        }
        var zero = RoomCompanionPlan.Create(new[] { 1012 }, null, 0, 1);
        Check(zero.MembersAt(long.MaxValue).All(m => m.ActivitySequence > 0), "extreme future time cannot overflow the sequence");
        var late = RoomCompanionPlan.Create(new[] { 1012 }, null, long.MaxValue, int.MaxValue);
        Check(late.MembersAt(long.MaxValue).Length == 3 && late.MembersAt(0).All(m => !m.TongueActive),
            "large absolute creation time remains safe");
    }

    private static int ActivityRank(int reaction) => reaction switch
    {
        1003 => 0,
        1001 => 1,
        1005 => 2,
        1006 => 3,
        _ => throw new InvalidOperationException("Unexpected companion reaction."),
    };

    private static void Throws(Action action, string message)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Room companion check failed: " + message);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Room companion check failed: " + message);
    }
}
#endif
