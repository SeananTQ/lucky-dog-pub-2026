#if DEBUG && !RECORDING_BUILD
using System;
using System.Collections.Generic;
using System.Linq;

namespace LuckyDogRise.Rooms;

public enum MockRoomFailure { None, Unavailable, NoResponse }

// Transport faults belong only to the simulator, never the shared client contract.
public sealed class MockRoomSettings
{
    private double _latency;
    private double _requestDelay;
    public double Latency { get => _latency; set => _latency = double.IsFinite(value) ? Math.Clamp(value, 0, 10) : 0; }
    public bool Paused { get; internal set; }
    public bool SendingPaused { get; internal set; }
    public double RequestDelay { get => _requestDelay; set => _requestDelay = double.IsFinite(value) ? Math.Clamp(value, 0, 30) : 0; }
    public MockRoomFailure NextFailure { get; set; }
}

// Stage A only: no Steam, GameData or persistence. The same client contract can
// later be supplied by a Steam adapter without exposing these simulator controls.
public sealed partial class RoomSandbox : IRoomService
{
    partial void TickPokerSimulation(double delta);
    private sealed class Room
    {
        public string Code = "";
        public string Name = "";
        public string GameId = "social";
        public int Owner;
        public long CreatedAt;
        public long Revision;
        public RoomAccess Access;
        public RoomGameChange GameChange;
        public int GameChangeOwner;
        public double CompanionVoteAt;
        public RoomCompanionPlan Companions;
        public long LastCompanionSecond = -1;
        public RoomMember[] LastCompanionMembers = Array.Empty<RoomMember>();
        public readonly Dictionary<int, RoomMember> Members = new();
        public readonly HashSet<int> BannedClients = new();
        public readonly HashSet<int> Invitees = new();
    }
    private sealed record Delivery(int ClientId, long Session, double Due,
        RoomSnapshot Snapshot, RoomChat Chat);
    private sealed record PendingRequest(RoomClient Client, RoomRequest Request,
        double Due, MockRoomFailure Failure);
    private sealed record PreparedArrival(PendingRequest Pending, double PreparedAt);
    private readonly Dictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, RoomClient> _clients = new();
    private readonly Dictionary<int, MockRoomSettings> _settings = new();
    private readonly List<Delivery> _pending = new();
    private readonly List<PendingRequest> _requests = new();
    private readonly List<PreparedArrival> _arrivals = new();
    private readonly Dictionary<int, double> _lastChat = new();
    private readonly HashSet<(int, int)> _friends = new();
    private int _nextRoom;
    private long _nextPresence;
    private long _nextChat;
    private long _nextGameChange;
    public double Now { get; private set; }
    public int PendingCount => _pending.Count;
    public int PendingRequestCount => _requests.Count;
    // Opt-in C-stage feature. The A-stage lab keeps independent human simulators.
    public Func<long, RoomCompanionPlan> CompanionFactory { get; set; }

    public RoomClient AddClient(int id, string name, int skinId, Func<bool> canInitiateMischiefPoker = null)
    {
        if (id <= 0 || _clients.ContainsKey(id)) throw new ArgumentException("Invalid or duplicate client identity.");
        // Standalone rule labs opt in; the real game's local Mock client passes
        // the same Dev preference as the Steam client.
        var client = new RoomClient(this, id, name, skinId, canInitiateMischiefPoker ?? (() => true));
        _clients.Add(id, client);
        _settings.Add(id, new MockRoomSettings());
        client.AdvanceTo(Now);
        return client;
    }

    public MockRoomSettings Settings(RoomClient client)
    {
        if (!_clients.TryGetValue(client.Id, out var actual) || !ReferenceEquals(actual, client))
            throw new ArgumentException("Client does not belong to this room simulator.");
        return _settings[client.Id];
    }

    public void Request(RoomClient client, RoomRequest request)
    {
        var settings = Settings(client);
        var failure = settings.NextFailure;
        settings.NextFailure = MockRoomFailure.None;
        _requests.Add(new PendingRequest(client, request,
            failure == MockRoomFailure.NoResponse ? double.PositiveInfinity : Now + settings.RequestDelay,
            failure));
    }

    public void Cancel(RoomClient client, long requestId)
    {
        _requests.RemoveAll(r => ReferenceEquals(r.Client, client) && r.Request.Id == requestId);
        _arrivals.RemoveAll(r => ReferenceEquals(r.Pending.Client, client) && r.Pending.Request.Id == requestId);
    }

    private RoomResult Complete(PendingRequest pending)
    {
        if (pending.Failure == MockRoomFailure.Unavailable) return new RoomResult(RoomFailure.Unavailable);
        return pending.Request.Operation switch
        {
            RoomOperation.Search => new RoomResult(RoomFailure.None, Search(pending.Client)),
            RoomOperation.Create => CreateResult(pending.Client, pending.Request.Value),
            RoomOperation.Join => JoinResult(pending.Client, pending.Request.Value),
            _ => new RoomResult(RoomFailure.Unavailable)
        };
    }

    private static int AdmissionLimit(Room room) => RoomRules.Capacity - (room.GameId == "mischief" ? room.Companions?.RemainingCount ?? 0 : 0);
    public RoomListing[] Search() => _rooms.Values.Where(r => r.Access == RoomAccess.Public
        && !RoomRules.RequiresInviteOnly(r.GameId, r.GameChange?.TargetGameId)
        && r.Members.Count < AdmissionLimit(r)).OrderBy(r => r.Code)
        .Select(r => new RoomListing(r.Code, r.Name, r.GameId,
            r.Members.Count + (r.Companions?.RemainingCount ?? 0),
            RoomRules.Capacity, r.Members.Count)).ToArray();

    private RoomListing[] Search(RoomClient client) => Search()
        .Where(r => !_rooms[r.Code].BannedClients.Contains(client.Id)).ToArray();

    // Synchronous helpers only seed tests. Product-facing UI uses RoomClient requests.
    public string Create(RoomClient client, string name, RoomCompanionPlan companions = null)
        => FailureText(CreateResult(client, name, companions ?? CompanionFactory?.Invoke((long)Now)).Failure);
    private RoomResult CreateResult(RoomClient client, string name, RoomCompanionPlan companions = null)
    {
        if (!RoomRules.TryNormalizeName(name, out name)) return new RoomResult(RoomFailure.InvalidName);
        Leave(client);
        var room = new Room { Code = $"MOCK{++_nextRoom:000}", Name = name,
            Owner = client.Id, CreatedAt = (long)Now };
        room.Companions = companions;
        _rooms.Add(room.Code, room);
        return JoinResult(client, room.Code);
    }

    private RoomResult CompleteArrival(PendingRequest pending)
    {
        var client = pending.Client;
        var arrival = pending.Request.Arrival;
        if (arrival == null || !ReferenceEquals(arrival, client.Arrival)
            || !RoomRules.TryNormalizeName(arrival.Name, out var name)) return new RoomResult(RoomFailure.Unavailable);
        var room = new Room { Code = $"MOCK{++_nextRoom:000}", Name = name,
            Owner = client.Id, CreatedAt = (long)Now,
            Companions = arrival.Plan.ForArrivalHandoff(arrival.HostMemberId) };
        _rooms.Add(room.Code, room);
        client.BeginSession(room.Code, preserveLayout: true);
        room.Members.Add(client.Id, new RoomMember(client.Id, client.Name,
            client.SkinId, client.HeadwearId, client.Reaction, ++_nextPresence, client.ActivitySequence,
            PawAccessoryId: client.PawAccessoryId));
        Broadcast(room);
        return RoomResult.Success;
    }

    public string Join(RoomClient client, string code) => FailureText(JoinResult(client, code).Failure);
    private RoomResult JoinResult(RoomClient client, string code)
    {
        if (!_rooms.TryGetValue((code ?? "").Trim(), out var room)) return new RoomResult(RoomFailure.NotFound);
        if (room.BannedClients.Contains(client.Id)) return new RoomResult(RoomFailure.Banned);
        if (client.JoinedCode == room.Code) return RoomResult.Success;
        if (room.Access != RoomAccess.Public && !room.Invitees.Contains(client.Id)
            && !(room.Access == RoomAccess.FriendsOnly && room.Members.Keys.Any(id =>
                _friends.Contains((Math.Min(id, client.Id), Math.Max(id, client.Id))))))
            return new RoomResult(RoomFailure.AccessDenied);
        if (room.Members.Count >= AdmissionLimit(room)) return new RoomResult(RoomFailure.Full);
        Leave(client);
        client.BeginSession(room.Code);
        room.Members.Add(client.Id, new RoomMember(client.Id, client.Name,
            client.SkinId, client.HeadwearId, client.Reaction, ++_nextPresence, client.ActivitySequence,
            PawAccessoryId: client.PawAccessoryId));
        if (room.GameId != "mischief") room.Companions = room.Companions?.WithHumanCount(room.Members.Count);
        Broadcast(room);
        return RoomResult.Success;
    }

    private static string FailureText(RoomFailure failure) => failure switch
    {
        RoomFailure.None => "",
        RoomFailure.InvalidName => "房间名称需要 1–40 个字符。",
        RoomFailure.NotFound => "房间不存在，请刷新列表。",
        RoomFailure.Full => "房间已满。",
        RoomFailure.Banned => "你已被房主请出，无法再次加入这个房间。",
        RoomFailure.AccessDenied => "没有加入权限，请让房间成员发送邀请。",
        _ => "房间服务暂不可用。"
    };

    public void CloseRoom(string code)
    {
        if (!_rooms.Remove(code, out var room)) return;
        foreach (var id in room.Members.Keys)
        {
            var client = _clients[id];
            client.Leave();
        }
    }

    public void Leave(RoomClient client)
    {
        _arrivals.RemoveAll(r => ReferenceEquals(r.Pending.Client, client));
        var previous = client.JoinedCode;
        client.BeginSession("");
        _pending.RemoveAll(d => d.ClientId == client.Id);
        if (!_rooms.TryGetValue(previous, out var room)) return;
        room.Members.Remove(client.Id);
        if (room.Members.Count == 0) _rooms.Remove(room.Code);
        else
        {
            if (room.Owner == client.Id) room.Owner = room.Members.Keys.Min();
            Broadcast(room);
        }
    }

    public void UpdateAppearance(RoomClient client)
    {
        if (Settings(client).SendingPaused || !_rooms.TryGetValue(client.JoinedCode, out var room)
            || !room.Members.TryGetValue(client.Id, out var member)) return;
        room.Members[client.Id] = member with { SkinId = client.SkinId,
            HeadwearId = client.HeadwearId, Reaction = client.Reaction, PawAccessoryId = client.PawAccessoryId };
        Broadcast(room);
    }

    public void UpdateActivity(RoomClient client)
    {
        if (Settings(client).SendingPaused || !_rooms.TryGetValue(client.JoinedCode, out var room)
            || !room.Members.TryGetValue(client.Id, out var member)) return;
        room.Members[client.Id] = member with { ActivitySequence = client.ActivitySequence,
            TongueActive = client.TongueActive };
        Broadcast(room);
    }

    public void SetSendingPaused(RoomClient client, bool paused)
    {
        Settings(client).SendingPaused = paused;
        if (!paused) { UpdateAppearance(client); UpdateActivity(client); }
    }

    public string SetGame(RoomClient client, string gameId)
        => "Rooms_GameChangeRequired";

    public string ProposeGameChange(RoomClient client, string targetGameId)
    {
        string error = GameChangeRoom(client, out var room);
        if (error.Length > 0) return error;
        if (room.Owner != client.Id) return "Rooms_GameChangeNotOwner";
        if (!RoomRules.IsRoomMode(targetGameId) || room.GameId == targetGameId)
            return "Rooms_GameChangeInvalidMode";
        if (!client.CanProposeGame(targetGameId)) return "Rooms_GameChangeUnavailable";
        if (UpdateGameChange(room)) Broadcast(room);
        if (room.GameChange != null) return "Rooms_GameChangeAlreadyPending";
        if (FailGameChange(client)) return "Rooms_GameChangeUpdateFailed";
        if (targetGameId == RoomRules.MischiefPoker) room.Access = RoomAccess.InviteOnly;
        var votes = DisplayMembers(room).Select(member => new RoomGameVote(member.Id, member.Presence,
            member.Id == room.Owner ? RoomGameVoteState.Accepted : RoomGameVoteState.Pending)).ToArray();
        room.GameChange = new RoomGameChange($"mock-{++_nextGameChange}", targetGameId,
            Now + RoomRules.GameChangeLifetime, votes);
        room.GameChangeOwner = room.Owner;
        room.CompanionVoteAt = Now + RoomRules.CompanionVoteDelay;
        Broadcast(room);
        return "ok";
    }

    public string RespondGameChange(RoomClient client, string proposalId, bool accepted)
    {
        string error = GameChangeRoom(client, out var room);
        if (error.Length > 0) return error;
        error = CurrentGameChange(room, proposalId);
        if (error.Length > 0) return error;
        // The proposing host has accepted by proposing; withdrawing that intent
        // cancels the proposal instead of recording a contradictory host vote.
        if (room.Owner == client.Id) return accepted ? "ok" : "Rooms_GameChangeInvalidProposal";
        var member = room.Members[client.Id];
        int index = Array.FindIndex(room.GameChange.Votes,
            vote => vote.MemberId == client.Id && vote.Presence == member.Presence);
        if (index < 0) return "Rooms_GameChangeInvalidProposal";
        var state = accepted ? RoomGameVoteState.Accepted : RoomGameVoteState.Declined;
        if (room.GameChange.Votes[index].State == state) return "ok";
        if (FailGameChange(client)) return "Rooms_GameChangeUpdateFailed";
        var votes = (RoomGameVote[])room.GameChange.Votes.Clone();
        votes[index] = votes[index] with { State = state };
        room.GameChange = room.GameChange with { Votes = votes };
        Broadcast(room);
        return "ok";
    }

    public string ConfirmGameChange(RoomClient client, string proposalId)
    {
        string error = GameChangeRoom(client, out var room);
        if (error.Length > 0) return error;
        if (room.Owner != client.Id) return "Rooms_GameChangeNotOwner";
        error = CurrentGameChange(room, proposalId);
        if (error.Length > 0) return error;
        if (!client.CanProposeGame(room.GameChange.TargetGameId)) return "Rooms_GameChangeUnavailable";
        if (!room.GameChange.HasMajority) return "Rooms_GameChangeNoMajority";
        if (FailGameChange(client)) return "Rooms_GameChangeUpdateFailed";
        room.GameId = room.GameChange.TargetGameId;
        room.GameChange = null;
        // A delayed message from the former chatting mode must not resurface
        // after this room is switched back to chatting later.
        if (room.GameId == "work") _pending.RemoveAll(delivery => delivery.Chat?.Code == room.Code);
        Broadcast(room);
        return "ok";
    }

    public string CancelGameChange(RoomClient client, string proposalId)
    {
        string error = GameChangeRoom(client, out var room);
        if (error.Length > 0) return error;
        if (room.Owner != client.Id) return "Rooms_GameChangeNotOwner";
        error = CurrentGameChange(room, proposalId);
        if (error.Length > 0) return error;
        if (FailGameChange(client)) return "Rooms_GameChangeUpdateFailed";
        room.GameChange = null;
        Broadcast(room);
        return "ok";
    }

    private string GameChangeRoom(RoomClient client, out Room room)
    {
        room = null;
        if (client == null || !_clients.TryGetValue(client.Id, out var registered)
            || !ReferenceEquals(registered, client) || client.IsBusy
            || !_rooms.TryGetValue(client.JoinedCode, out room) || !room.Members.ContainsKey(client.Id))
            return "Rooms_GameChangeUnavailable";
        return "";
    }

    private bool FailGameChange(RoomClient client)
    {
        if (Settings(client).NextFailure == MockRoomFailure.None) return false;
        Settings(client).NextFailure = MockRoomFailure.None;
        return true;
    }

    private string CurrentGameChange(Room room, string proposalId)
    {
        if (room.GameChange == null || room.GameChange.Id != proposalId)
            return "Rooms_GameChangeInvalidProposal";
        bool expired = room.GameChange.ExpiresAt <= Now;
        if (UpdateGameChange(room)) Broadcast(room);
        return expired ? "Rooms_GameChangeExpired"
            : room.GameChange == null ? "Rooms_GameChangeInvalidProposal" : "";
    }

    private bool UpdateGameChange(Room room)
    {
        if (room.GameChange == null) return false;
        var members = DisplayMembers(room);
        if (room.GameChange.ExpiresAt <= Now || room.Owner != room.GameChangeOwner
            || room.GameChange.Votes.Length != members.Length
            || room.GameChange.Votes.Any(vote => !members.Any(member =>
                member.Id == vote.MemberId && member.Presence == vote.Presence)))
        {
            room.GameChange = null;
            return true;
        }
        if (Now < room.CompanionVoteAt) return false;
        var bots = members.Where(member => member.IsCompanion).Select(member => member.Id).ToHashSet();
        var votes = room.GameChange.Votes;
        if (!votes.Any(vote => bots.Contains(vote.MemberId) && vote.State == RoomGameVoteState.Pending))
            return false;
        room.GameChange = room.GameChange with
        {
            Votes = votes.Select(vote => bots.Contains(vote.MemberId) && vote.State == RoomGameVoteState.Pending
                ? vote with { State = RoomGameVoteState.Accepted } : vote).ToArray()
        };
        return true;
    }

    private RoomMember[] DisplayMembers(Room room) => room.Members.Values.OrderBy(member => member.Id)
        .Concat(room.Companions?.MembersAt((long)Now) ?? Array.Empty<RoomMember>()).ToArray();

    // Development-only relationships; the production adapter delegates admission to Steam.
    public void SetFriends(RoomClient a, RoomClient b, bool friends = true)
    {
        Settings(a); Settings(b);
        var pair = (Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id));
        if (friends) _friends.Add(pair); else _friends.Remove(pair);
    }

    public void GrantInvitation(string code, RoomClient client)
    {
        Settings(client);
        if (_rooms.TryGetValue(code, out var room)) room.Invitees.Add(client.Id);
    }

    public string SetAccess(RoomClient client, RoomAccess access)
    {
        Settings(client);
        if (!_rooms.TryGetValue(client.JoinedCode, out var room) || !room.Members.ContainsKey(client.Id)
            || client.IsBusy) return "Rooms_AccessUnavailable";
        if (room.Owner != client.Id) return "Rooms_AccessNotOwner";
        if (!Enum.IsDefined(access)) return "Rooms_AccessUpdateFailed";
        if (access != RoomAccess.InviteOnly && RoomRules.RequiresInviteOnly(room.GameId, room.GameChange?.TargetGameId))
            return "Rooms_AccessInviteOnly";
        if (Settings(client).NextFailure != MockRoomFailure.None)
        {
            Settings(client).NextFailure = MockRoomFailure.None;
            return "Rooms_AccessUpdateFailed";
        }
        if (room.Access != access) { room.Access = access; Broadcast(room); }
        return "ok";
    }

    public string SetName(RoomClient client, string name)
    {
        if (!_clients.TryGetValue(client.Id, out var actual) || !ReferenceEquals(actual, client)
            || !_rooms.TryGetValue(client.JoinedCode, out var room)
            || !room.Members.ContainsKey(client.Id) || client.IsBusy) return "Rooms_NameUnavailable";
        if (room.Owner != client.Id) return "Rooms_NameNotOwner";
        if (!RoomRules.TryNormalizeName(name, out var normalized)) return "Rooms_InvalidName";
        if (room.Name == normalized) return "ok";
        if (Settings(client).NextFailure != MockRoomFailure.None)
        {
            Settings(client).NextFailure = MockRoomFailure.None;
            return "Rooms_NameUpdateFailed";
        }
        room.Name = normalized;
        Broadcast(room);
        return "ok";
    }

    public string Kick(RoomClient client, int memberId, long presence)
    {
        if (!_clients.TryGetValue(client.Id, out var actual) || !ReferenceEquals(actual, client)
            || !_rooms.TryGetValue(client.JoinedCode, out var room)
            || !room.Members.ContainsKey(client.Id)) return "Rooms_KickUnavailable";
        if (room.Owner != client.Id) return "Rooms_KickNotOwner";
        if (memberId < 0)
        {
            if (room.Companions == null || !room.Companions.TryRetire(memberId, presence, out var retired))
                return "Rooms_KickInvalidTarget";
            if (Settings(client).NextFailure != MockRoomFailure.None)
            {
                Settings(client).NextFailure = MockRoomFailure.None;
                return "Rooms_KickUnavailable";
            }
            room.Companions = retired;
            Broadcast(room);
            return "";
        }
        if (memberId == client.Id || !room.Members.TryGetValue(memberId, out var member)
            || member.Presence != presence) return "Rooms_KickInvalidTarget";

        // Identity stays stable across re-entry, while Presence protects against
        // a stale member-row confirmation targeting a newer membership.
        room.BannedClients.Add(memberId);
        _clients[memberId].RemoveFromRoom(RoomFailure.Removed);
        return "";
    }

    public string SendChat(RoomClient client, string text)
    {
        if (!_rooms.TryGetValue(client.JoinedCode, out var room)
            || !room.Members.TryGetValue(client.Id, out var member)) return "Rooms_ChatUnavailable";
        if (room.GameId == "work") return "Rooms_ChatDisabled";
        var error = RoomRules.ValidateChat(text);
        if (error.Length > 0) return error;
        if (_lastChat.TryGetValue(client.Id, out var last) && Now - last < RoomRules.ChatCooldown)
            return "Rooms_ChatTooFast";
        _lastChat[client.Id] = Now;
        var chat = new RoomChat(++_nextChat, room.Code, client.Id, member.Presence,
            text.Trim(), Now + RoomRules.ChatLifetime);
        foreach (var id in room.Members.Keys)
        {
            var recipient = _clients[id];
            var settings = Settings(recipient);
            if (settings.Paused) continue;
            // One pending bubble per sender/recipient; cannot grow an unbounded queue.
            _pending.RemoveAll(d => d.ClientId == id && d.Chat?.SenderId == client.Id);
            _pending.Add(new Delivery(id, recipient.Session, Now + settings.Latency,
                null, chat));
        }
        return "";
    }

    public void SetPaused(RoomClient client, bool paused)
    {
        Settings(client).Paused = paused;
        _pending.RemoveAll(d => d.ClientId == client.Id);
        if (!paused && _rooms.TryGetValue(client.JoinedCode, out var room))
            QueueSnapshot(client, room);
    }

    public void Tick(double delta)
    {
        if (!double.IsFinite(delta) || delta < 0) throw new ArgumentOutOfRangeException(nameof(delta));
        Now += delta;
        // Deterministic boundary: a deadline reached on this tick expires before
        // a result is applied. Cancellation/timeout must not commit membership.
        foreach (var client in _clients.Values.ToArray()) client.AdvanceTo(Now);
        var requests = _requests.Where(r => r.Due <= Now).OrderBy(r => r.Due).ToArray();
        _requests.RemoveAll(r => r.Due <= Now);
        foreach (var pending in requests)
        {
            if (pending.Request.Arrival != null && pending.Failure == MockRoomFailure.None
                && pending.Client.IsRequestCurrent(pending.Request.Id))
            {
                var prepared = new PreparedArrival(pending, Now);
                _arrivals.Add(prepared);
                if (!pending.Client.PrepareArrival(pending.Request.Id)) _arrivals.Remove(prepared);
            }
            else pending.Client.TryComplete(pending.Request.Id, () => Complete(pending));
        }
        foreach (var prepared in _arrivals.ToArray())
        {
            var pending = prepared.Pending;
            double progress = (Now - prepared.PreparedAt) / RoomRules.ArrivalDepartureSeconds;
            pending.Client.AdvanceArrivalDeparture(pending.Request.Id, progress);
            if (progress < 1) continue;
            _arrivals.Remove(prepared);
            pending.Client.TryComplete(pending.Request.Id, () => CompleteArrival(pending));
        }
        foreach (var room in _rooms.Values)
        {
            bool changed = UpdateGameChange(room);
            if (room.Companions != null && room.LastCompanionSecond != (long)Now)
            {
                room.LastCompanionSecond = (long)Now;
                changed |= !room.LastCompanionMembers.SequenceEqual(room.Companions.MembersAt((long)Now));
            }
            if (changed) Broadcast(room);
        }
        var due = _pending.Where(d => d.Due <= Now).OrderBy(d => d.Due).ToArray();
        _pending.RemoveAll(d => d.Due <= Now);
        foreach (var delivery in due)
        {
            var client = _clients[delivery.ClientId];
            if (Settings(client).Paused || client.Session != delivery.Session) continue;
            if (delivery.Snapshot != null) client.Receive(delivery.Snapshot);
            else if (delivery.Chat != null) client.Receive(delivery.Chat, Now);
        }
        TickPokerSimulation(delta);
    }

    private void Broadcast(Room room)
    {
        UpdateGameChange(room);
        if (room.GameId != "mischief") room.Companions = room.Companions?.WithHumanCount(room.Members.Count);
        room.LastCompanionMembers = room.Companions?.MembersAt((long)Now) ?? Array.Empty<RoomMember>();
        room.LastCompanionSecond = (long)Now;
        room.Revision++;
        foreach (var id in room.Members.Keys) QueueSnapshot(_clients[id], room);
    }

    private void QueueSnapshot(RoomClient client, Room room)
    {
        var settings = Settings(client);
        if (settings.Paused) return;
        // Keep the original due time when coalescing so continuous activity cannot
        // postpone delivery forever on a high-latency link.
        var old = _pending.FirstOrDefault(d => d.ClientId == client.Id && d.Snapshot != null);
        var due = old?.Due ?? Now + settings.Latency;
        _pending.RemoveAll(d => d.ClientId == client.Id && d.Snapshot != null);
        var members = DisplayMembers(room);
        var gameChange = room.GameChange == null ? null
            : room.GameChange with { Votes = (RoomGameVote[])room.GameChange.Votes.Clone() };
        var snapshot = new RoomSnapshot(room.Code, room.Name, room.GameId, room.Owner,
            room.Revision, members, room.Access, room.CreatedAt, (long)Now, gameChange);
        _pending.Add(new Delivery(client.Id, client.Session, due, snapshot, null));
    }
}

#endif
