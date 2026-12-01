#if !DEMO_BUILD && !RECORDING_BUILD
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace LuckyDogRise.Rooms;

/// <summary>
/// Steam owns lobby membership. This adapter owns one local client and maps Steam identities
/// to display identities without reading/writing inventory, statistics or local saves.
/// </summary>
public sealed class SteamRoomService : IRoomService, IRoomInviteService, IRoomReconnectService, IRoomPokerLinkProvider, IDisposable
{
    public Poker.IPokerLink OpenPokerLink(RoomClient client) => _transport.OpenPokerLink(() =>
    {
        if (_disposed || !IsAvailable || _client != client || _lobby == 0 || client.View == null || client.IsLocalArrival) return null;
        var peers = new List<Poker.PokerPeer>();
        foreach (var member in client.View.Members)
        {
            if (member.IsCompanion)
            { peers.Add(new("bot:" + member.Id, member.Presence.ToString(), member.Id, member.Name, true)); continue; }
            var steam = _identities.FirstOrDefault(p => p.Value.Id == member.Id).Key;
            var ticket = steam == _transport.LocalSteamId ? _chatSession : _chatSessions.GetValueOrDefault(steam);
            if (steam != 0 && ticket != Guid.Empty)
                peers.Add(new(steam.ToString(), ticket.ToString("N"), member.Id, member.Name, false, client.ReadyOnPokerEntry(member)));
        }
        var owner = peers.FirstOrDefault(p => p.LocalId == client.View.OwnerId);
        return owner == null ? null : new Poker.PokerRoomContext(client.View.Code + ":" + client.View.GameId,
            _transport.LocalSteamId.ToString(), owner.Key, peers.ToArray(), client.View.GameId,
            client.View.GameChange != null && client.GameChangeSecondsRemaining > 0,
            (minimum, preferred) => ReconcilePokerCompanions(client, minimum, preferred), _companionCapacityReady);
    });
    private bool _companionCapacityReady = true;
    private double _nextCapacityWrite;

    private string[] ReconcilePokerCompanions(RoomClient client, int minimum, string[] preferred)
    {
        if (!ReferenceEquals(client, _client) || !_companionPlanAvailable || _lastRoomData is not { Game: "mischief" } data
            || data.LobbyId != _lobby || data.OwnerId != _transport.LocalSteamId) return Array.Empty<string>();
        var before = _companionPlan;
        var next = before.WithHumanCount(data.Count, minimum, true,
            before.MembersAt(_gameNow).Where(m => preferred.Contains("bot:" + m.Id)).Select(m => m.Id).ToArray());
        if (ReferenceEquals(before, next)) return Array.Empty<string>();
        _companionPlan = next;
        // The owner applies the change locally once and retries only its metadata write.
        // Poker records the retired seats before its next SyncMembers invocation.
        Publish(data);
        var remaining = next.MembersAt(_gameNow).Select(m => m.Id).ToHashSet();
        return before.MembersAt(_gameNow).Where(m => !remaining.Contains(m.Id)).Select(m => "bot:" + m.Id).ToArray();
    }

    private void UpdateAdmissionLimit(SteamRoomData data)
    {
        if (data.OwnerId != _transport.LocalSteamId) return;
        int desired = RoomRules.Capacity - (data.Game == "mischief" && _companionPlanAvailable ? _companionPlan.RemainingCount : 0);
        _companionCapacityReady = data.AdmissionLimit <= desired;
        if (data.AdmissionLimit == desired || Now < _nextCapacityWrite) return;
        _nextCapacityWrite = Now + 2;
        if (_transport.SetMemberLimit(data.LobbyId, desired))
        {
            _companionCapacityReady = true;
            if (_lastRoomData?.LobbyId == data.LobbyId) _lastRoomData = _lastRoomData with { AdmissionLimit = desired };
        }
    }
    private enum DisconnectKind { NetworkLost, Terminal, SessionDisposed }
    private sealed class Pending(RoomClient client, RoomRequest request)
    {
        public readonly RoomClient Client = client;
        public readonly RoomRequest Request = request;
        public IDisposable Handle;
        public bool Cancelled;
        public bool CheckingAccess;
        public double RequestedAt;
        public double StartedAt;
        public bool MembershipCleaned;
        public bool RecoveryCleanupStarted;
        public double JoinNotBefore;
        public ulong VerificationLobby;
        public ulong VerificationPeer;
        public Guid VerificationNonce;
        public int VerificationReplies;
        public double NextVerification;
    }

    private readonly ISteamRoomTransport _transport;
    private readonly RoomReconnectContext _reconnect;
    private readonly long _reconnectSource;
    private readonly SteamRoomInviteInbox _invitations;
    private readonly int _defaultSkin;
    private readonly Func<int, bool> _validSkin;
    private readonly Func<int, bool> _validHeadwear;
    private readonly Func<int, bool> _validPawAccessory;
    private readonly Func<int, bool> _validReaction;
    private readonly Func<double> _now;
    private readonly Action<string, object> _diagnostics;
    internal const double MembershipRefreshSeconds = 5;
    internal const double RecoverySettleSeconds = 1;
    internal const double RecoveryProbeIntervalSeconds = 2;
    internal const double MembershipProbeIntervalSeconds = 10;
    internal const double MembershipProbeTimeoutSeconds = 15;
    private ulong _membershipPeer;
    private Guid _membershipNonce;
    private double _nextMembershipProbe;
    private double _membershipProbeDeadline;
    private double _nextMembershipRefresh;
    private readonly Dictionary<ulong, double> _receivedMembershipProbeAt = new();
    private readonly Func<long, RoomCompanionPlan> _createCompanions;
    private readonly Dictionary<ulong, (int Id, long Presence)> _identities = new();
    private readonly HashSet<ulong> _banned = new();
    private readonly HashSet<ulong> _blockedLobbies = new();
    private RoomClient _client;
    private Pending _inFlight;
    private Pending _queued;
    private ulong _lobby;
    private ulong _accessOwner;
    private string _acceptedName = "";
    private ulong _renameOwner;
    private readonly HashSet<string> _staleRenameNames = new(StringComparer.Ordinal);
    private RoomCompanionPlan _companionPlan;
    private bool _companionPlanAvailable;
    private SteamRoomData _lastRoomData;
    private long _lastCompanionSecond = -1;
    private string _pendingCompanions = "";
    private double _nextCompanionWrite;
    private int _companionWriteFailures;
    private bool _companionWriteInProgress;
    private bool _refreshLobbyAfterCompanionWrite;
    private SteamRoomGameState _gameState;
    private long? _roomCreatedAt;
    private long _gameNow;
    private double _gameClock;
    private double _gameClockSampleAt;
    private long _lastGameDisplaySecond = -1;
    private ulong _gameOwner;
    private bool _gameWriteInProgress;
    private double _nextGameCleanup;
    private Guid _deadlineProposal;
    private double _proposalDeadline;
    private long _gameVoteSequence;
    private Guid _localGameProposal;
    private double _localCompanionAcceptAt;
    private readonly HashSet<Guid> _invalidGameProposals = new();
    private readonly Dictionary<ulong, (Guid Proposal, Guid Session, long Sequence, bool Accept)> _gameVotes = new();
    private long _nextPresence;
    private long _revision;
    private int _nextMemberId = 2;
    private bool _completing;
    private bool _disposed;
    private bool _suspended;
    private bool _settlementTimedOut;
    private string _lastAppearance = "";
    private string _lastActivity = "";
    private Guid _chatSession;
    private long _chatSequence;
    private long _chatJoinedAt;
    private double _lastChatSentAt = double.NegativeInfinity;
    private readonly Dictionary<ulong, Guid> _chatSessions = new();
    private readonly Dictionary<ulong, double> _receivedChatAt = new();
    public bool IsAvailable => !_disposed && !_suspended && !_settlementTimedOut && _transport.IsAvailable;
    // A timed-out create must settle before another create can be sent.
    internal bool CanPrepareArrival => IsAvailable && !_completing && _inFlight == null && _queued == null;
    public bool RestartRequired => !_disposed && _settlementTimedOut;
    public double Now => _now();
    public long CompanionTime => _transport.ServerTime;
    public bool HasPendingJoinRequest => IsAvailable && _invitations.HasPending;
    public RoomReconnectContext ReconnectContext => _reconnect;

    // A provider must settle an observed outage before withdrawing this service:
    // the page releases its old client as soon as the provider returns null.
    public bool CheckAvailability()
    {
        if (IsAvailable) return true;
        if (!_disposed)
            Disconnect(_suspended || _settlementTimedOut ? DisconnectKind.Terminal : DisconnectKind.NetworkLost);
        return false;
    }

    public SteamRoomService(ISteamRoomTransport transport, int defaultSkin,
        Func<int, bool> validSkin, Func<int, bool> validHeadwear, Func<int, bool> validReaction,
        Func<double> now = null, SteamRoomInviteInbox invitations = null,
        Func<long, RoomCompanionPlan> companions = null, RoomReconnectContext reconnect = null, uint appId = 0,
        Action<string, object> diagnostics = null, Func<int, bool> validPawAccessory = null)
    {
        _transport = transport;
        _reconnect = reconnect ?? new RoomReconnectContext(now);
        _reconnectSource = _reconnect.Bind(transport.LocalSteamId, appId);
        _invitations = invitations ?? new SteamRoomInviteInbox();
        _defaultSkin = defaultSkin;
        _validSkin = validSkin;
        _validHeadwear = validHeadwear;
        _validPawAccessory = validPawAccessory ?? (_ => false);
        _validReaction = validReaction;
        _createCompanions = companions;
        _now = now ?? (() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency);
        _diagnostics = diagnostics;
        _transport.LobbyChanged += OnLobbyChanged;
        _transport.MemberDeparted += OnMemberDeparted;
        _transport.MemberDeparture += OnMemberDeparture;
        _transport.ConnectionLost += OnConnectionLost;
        _transport.ChatReceived += OnChatReceived;
        _transport.JoinRequested += OnJoinRequested;
    }

    public string InviteFriends(RoomClient client)
    {
        if (!IsAvailable || !ReferenceEquals(client, _client) || _lobby == 0 || client.IsBusy)
            return "Rooms_InviteUnavailable";
        try
        {
            var data = _transport.ReadLobby(_lobby, true);
            if (!Compatible(data) || data.Members == null
                || !data.Members.Any(member => member.SteamId == _transport.LocalSteamId)
                || !SteamRoomProtocol.TryDecodeBannedMembers(data.BannedMembers, out var bans)
                || bans.Contains(_transport.LocalSteamId)) return "Rooms_InviteUnavailable";
            return _transport.OpenInviteDialog(_lobby) ? "ok" : "Rooms_InviteOverlayUnavailable";
        }
        catch { return "Rooms_InviteUnavailable"; }
    }

    private void OnJoinRequested(ulong lobbyId)
    {
        if (!_disposed && !_suspended && _invitations.Queue(lobbyId))
        {
            if (_reconnect.IsSourceCurrent(_reconnectSource)) _reconnect.Cancel();
            CancelObsoleteRecovery();
            if (_client?.IsLocalArrival == true) _client.Cancel();
        }
    }

    public void CancelReconnect(RoomClient client)
    {
        if (!_disposed && _reconnect.IsSourceCurrent(_reconnectSource)
            && (_client == null || ReferenceEquals(_client, client))) _reconnect.Cancel();
    }

    public bool TryReconnect(RoomClient client)
    {
        _reconnect.Tick();
        CancelObsoleteRecovery();
        if (!IsAvailable || client == null || client.IsBusy || client.JoinedCode.Length > 0
            || _invitations.HasPending || _inFlight != null || _queued != null
            || _client != null && !ReferenceEquals(_client, client) && (_client.IsBusy || _client.JoinedCode.Length > 0)) return false;
        if (!_reconnect.TryBeginAttempt(_reconnectSource, out var lobby, out var generation)) return false;
        if (client.JoinForRecovery(SteamRoomProtocol.Encode(lobby), generation)) return true;
        _reconnect.CompleteAttempt(_reconnectSource, generation, RoomFailure.Unavailable);
        return false;
    }

    private void CancelObsoleteRecovery()
    {
        foreach (var pending in new[] { _queued, _inFlight })
        {
            if (pending == null || pending.Request.RecoveryGeneration == 0
                || _reconnect.IsAttemptCurrent(_reconnectSource, pending.Request.RecoveryGeneration)) continue;
            pending.Cancelled = true;
            pending.Client.CancelRecoveryRequest(pending.Request.Id);
        }
    }

    public bool TryTakeJoinRequest(out string roomCode)
    {
        roomCode = "";
        if (!IsAvailable || !_invitations.TryTake(out var lobbyId)) return false;
        // Duplicated acceptance callbacks must not restart a pending join. A later fresh
        // acceptance after failure is still allowed, and an invite never bypasses join validation.
        var pending = _queued ?? _inFlight;
        if (pending != null && !pending.Cancelled && pending.Request.Operation == RoomOperation.Join
            && pending.Request.AcceptedInvitation
            && pending.Client.IsRequestCurrent(pending.Request.Id)
            && SteamRoomProtocol.TryDecode(pending.Request.Value, out var joining) && joining == lobbyId)
            return false;
        if (lobbyId == _lobby && _client?.IsBusy != true) return false;
        roomCode = SteamRoomProtocol.Encode(lobbyId);
        return true;
    }

    public void Request(RoomClient client, RoomRequest request)
    {
        if (request.RecoveryGeneration != 0 && !_reconnect.IsAttemptCurrent(_reconnectSource, request.RecoveryGeneration))
        {
            client.TryComplete(request.Id, () => new RoomResult(RoomFailure.Unavailable));
            return;
        }
        if (!IsAvailable || client.Id != 1 || _client != null && !ReferenceEquals(_client, client)
            && (_client.JoinedCode.Length > 0 || _client.IsBusy))
        {
            CompleteRequestFailure(client, request, RoomFailure.Unavailable);
            return;
        }
        _client = client;
        if (request.Operation == RoomOperation.Create && !SteamRoomProtocol.IsNameValid(request.Value))
        {
            CompleteRequestFailure(client, request, RoomFailure.InvalidName);
            return;
        }
        if (request.Operation == RoomOperation.Join)
        {
            if (!SteamRoomProtocol.TryDecode(request.Value, out var lobby))
            {
                CompleteRequestFailure(client, request, RoomFailure.NotFound);
                return;
            }
            if (_blockedLobbies.Contains(lobby))
            {
                CompleteRequestFailure(client, request, RoomFailure.Banned);
                return;
            }
            if (lobby == _lobby)
            {
                if (request.RecoveryGeneration != 0)
                    _reconnect.CompleteAttempt(_reconnectSource, request.RecoveryGeneration, RoomFailure.None);
                client.TryComplete(request.Id, () => RoomResult.Success);
                return;
            }
        }
        // A cancelled Steam join can still succeed. Never launch a new membership operation
        // until that callback has arrived and its old membership has been cleaned up.
        _queued = new Pending(client, request) { RequestedAt = _now() };
        StartQueued();
    }

    public void Cancel(RoomClient client, long requestId)
    {
        if (_queued?.Client == client && _queued.Request.Id == requestId) _queued = null;
        if (_inFlight?.Client == client && _inFlight.Request.Id == requestId)
        {
            _inFlight.Cancelled = true;
            // A metadata read has no membership to settle. Release it immediately;
            // late data must never start a native join after cancellation/timeout.
            if (_inFlight.CheckingAccess) Finish(_inFlight);
        }
        // Keep the native CallResult registered: cancellation is local, not remote.
    }

    private void StartQueued()
    {
        if (_disposed || _completing || _inFlight != null || _queued == null) return;
        var pending = _queued;
        // The shared callback pump may run before the page advances its client
        // clock. CanCommit also enforces the original UI/recovery deadline.
        if (!CanCommit(pending))
        {
            _queued = null;
            CompleteMembershipFailure(pending, RoomFailure.Unavailable);
            return;
        }
        if (pending.Request.Operation == RoomOperation.Join && pending.Request.RecoveryGeneration != 0)
        {
            if (!pending.RecoveryCleanupStarted)
            {
                // LeaveLobby has no server-side completion callback. Let the shared
                // Steam pump advance before JoinLobby, then verify with a real peer;
                // this delay alone is deliberately not considered proof of cleanup.
                pending.RecoveryCleanupStarted = true;
                pending.JoinNotBefore = Now + RecoverySettleSeconds;
                var target = Decode(pending.Request.Value);
                Trace("rooms_reconnect_cleanup", ("lobby", target), ("request", pending.Request.Id));
                SafeLeave(target);
                return;
            }
            if (Now < pending.JoinNotBefore) return;
        }
        _queued = null;
        _inFlight = pending;
        pending.StartedAt = _now();
        if (pending.Request.Operation == RoomOperation.Join && !AllowsPrivateJoin(pending.Request))
        {
            pending.CheckingAccess = true;
            try
            {
                var handle = _transport.RequestJoinAccess(Decode(pending.Request.Value),
                    (failure, access) => CompleteJoinAccess(pending, failure, access));
                if (_inFlight == pending && pending.CheckingAccess) pending.Handle = handle;
                else handle?.Dispose();
            }
            catch { CompleteMembership(pending, new SteamRoomJoinResult(RoomFailure.Unavailable, 0)); }
            return;
        }
        StartNativeRequest(pending);
    }

    private static bool AllowsPrivateJoin(RoomRequest request)
        => request.AcceptedInvitation || request.RecoveryGeneration != 0;

    private void CompleteJoinAccess(Pending pending, RoomFailure failure, RoomAccess access)
    {
        if (_inFlight != pending || !pending.CheckingAccess) return;
        pending.Handle?.Dispose();
        pending.Handle = null;
        pending.CheckingAccess = false;
        if (!CanCommit(pending)) { if (_inFlight == pending) Finish(pending); return; }
        if (failure == RoomFailure.None)
            failure = !SteamRoomProtocol.IsAccessValid(access) ? RoomFailure.NotFound
                : access == RoomAccess.InviteOnly ? RoomFailure.AccessDenied : RoomFailure.None;
        Trace("rooms_join_access_checked", ("lobby", Decode(pending.Request.Value)),
            ("access", access.ToString()), ("failure", failure.ToString()));
        if (failure != RoomFailure.None)
            CompleteMembership(pending, new SteamRoomJoinResult(failure, 0));
        else StartNativeRequest(pending);
    }

    private void StartNativeRequest(Pending pending)
    {
        try
        {
            Trace("rooms_request_started", ("operation", pending.Request.Operation.ToString()),
                ("request", pending.Request.Id), ("recovery", pending.Request.RecoveryGeneration != 0),
                ("invitation", pending.Request.AcceptedInvitation));
            var handle = pending.Request.Operation switch
            {
                RoomOperation.Search => _transport.Search(result => CompleteSearch(pending, result)),
                RoomOperation.Create => pending.Request.Arrival == null
                    ? _transport.Create(result => CompleteMembership(pending, result))
                    : _transport.CreatePrivate(result => CompleteMembership(pending, result)),
                RoomOperation.Join => _transport.Join(Decode(pending.Request.Value), result => CompleteMembership(pending, result)),
                _ => throw new InvalidOperationException("Unsupported room operation.")
            };
            // A fake transport or immediate native failure may complete synchronously.
            if (_inFlight == pending) pending.Handle = handle;
            else handle?.Dispose();
        }
        catch
        {
            CompleteMembership(pending, new SteamRoomJoinResult(RoomFailure.Unavailable, 0));
        }
    }

    private static ulong Decode(string code)
        => SteamRoomProtocol.TryDecode(code, out var lobby) ? lobby : 0;

    private bool CanCommit(Pending pending) => pending.Client.IsRequestCurrent(pending.Request.Id) && CanCommitState(pending);

    private bool CanCommitState(Pending pending) => !_disposed && !pending.Cancelled && IsAvailable
        && ReferenceEquals(_client, pending.Client)
        && (pending.Request.Arrival == null || ReferenceEquals(pending.Request.Arrival, pending.Client.Arrival))
        && (pending.Request.RecoveryGeneration == 0 || _reconnect.IsAttemptCurrent(_reconnectSource, pending.Request.RecoveryGeneration))
        && _now() - pending.RequestedAt < RoomRules.RequestTimeout;

    private void CompleteMembershipFailure(Pending pending, RoomFailure failure, bool retryable = true)
        => CompleteRequestFailure(pending.Client, pending.Request, failure, retryable);

    private void CompleteRequestFailure(RoomClient client, RoomRequest request, RoomFailure failure, bool retryable = true)
    {
        Trace("rooms_request_failed", ("operation", request.Operation.ToString()), ("request", request.Id),
            ("failure", failure.ToString()), ("recovery", request.RecoveryGeneration != 0));
        if (request.RecoveryGeneration != 0)
        {
            if (!retryable && _reconnect.IsAttemptCurrent(_reconnectSource, request.RecoveryGeneration)) _reconnect.Stop(failure);
            else _reconnect.CompleteAttempt(_reconnectSource, request.RecoveryGeneration, failure);
        }
        client.TryComplete(request.Id, () => new RoomResult(failure));
    }

    private void CompleteSearch(Pending pending, SteamRoomSearchResult result)
    {
        if (_inFlight != pending) return;
        _completing = true;
        try
        {
            if (!CanCommit(pending)) return;
            var failure = result.Failure;
            var listings = new List<RoomListing>();
            if (failure == RoomFailure.None)
            {
                foreach (var id in (result.LobbyIds ?? []).Distinct().Take(50))
                {
                    var data = _transport.ReadLobby(id, false);
                    if (!Compatible(data) || data.AdmissionLimit < RoomRules.Capacity && data.Count >= data.AdmissionLimit
                        || data.Access != RoomAccess.Public || RequiresInviteOnly(data) || _blockedLobbies.Contains(id)
                        || !SteamRoomProtocol.TryDecodeBannedMembers(data.BannedMembers, out var bans)
                        || bans.Contains(_transport.LocalSteamId)) continue;
                    int visibleCount = data.Count;
                    if (RoomCompanionPlan.TryRead(data.Companions, out var companions))
                    {
                        // Our current room may have already observed a later retirement
                        // than this discovery callback. Never revive it just for the list.
                        if (data.LobbyId == _lobby && _companionPlan != null)
                            companions = companions.SameGeneration(_companionPlan)
                                ? companions.MergeRetirements(_companionPlan) : null;
                        if (companions != null)
                            visibleCount += (data.Game == "mischief" ? companions : companions.WithHumanCount(data.Count)).RemainingCount;
                    }
                    listings.Add(new RoomListing(SteamRoomProtocol.Encode(data.LobbyId), data.Name,
                        SteamRoomProtocol.IsGameValid(data.Game) ? data.Game : "social", visibleCount,
                        data.Capacity, data.Count));
                }
            }
            Trace("rooms_directory_received", ("request", pending.Request.Id), ("failure", failure.ToString()),
                ("returned", result.LobbyIds?.Length ?? 0), ("shown", listings.Count));
            pending.Client.TryComplete(pending.Request.Id, () => new RoomResult(failure, listings.ToArray()));
        }
        catch { pending.Client.TryComplete(pending.Request.Id, () => new RoomResult(RoomFailure.Unavailable)); }
        finally { Finish(pending); }
    }

    private void CompleteMembership(Pending pending, SteamRoomJoinResult result, bool verified = false)
    {
        Trace(verified ? "rooms_membership_verified" : "rooms_membership_callback", ("request", pending.Request.Id), ("lobby", result.LobbyId),
            ("failure", result.Failure.ToString()), ("recovery", pending.Request.RecoveryGeneration != 0),
            ("current", _inFlight == pending), ("cancelled", pending.Cancelled));
        if (_inFlight != pending) return;
        _completing = true;
        var accepted = false;
        var deferred = false;
        try
        {
            if (!CanCommit(pending)) return;
            if (result.Failure != RoomFailure.None || result.LobbyId == 0)
            {
                CompleteMembershipFailure(pending, result.Failure == RoomFailure.None ? RoomFailure.Unavailable : result.Failure);
                return;
            }
            if (pending.Request.Operation == RoomOperation.Join && Decode(pending.Request.Value) != result.LobbyId)
                throw new InvalidOperationException("Steam returned a different lobby.");
            bool arrival = pending.Request.Arrival != null;
            if (pending.Request.Operation == RoomOperation.Create
                && !(arrival ? _transport.InitializeLobby(result.LobbyId, pending.Request.Value.Trim(), RoomAccess.InviteOnly)
                    : _transport.InitializeLobby(result.LobbyId, pending.Request.Value.Trim())))
                throw new InvalidOperationException("Steam lobby metadata could not be initialized.");
            if (pending.Request.Operation == RoomOperation.Create && (arrival || _createCompanions != null))
            {
                var companions = arrival
                    ? pending.Request.Arrival.Plan.ForArrivalHandoff(pending.Request.Arrival.HostMemberId)
                    : _createCompanions(_transport.ServerTime);
                if (companions != null && !_transport.SetCompanions(result.LobbyId, companions.ToWire()))
                    throw new InvalidOperationException("Steam room companions could not be initialized.");
            }
            var data = _transport.ReadLobby(result.LobbyId, true);
            Trace("rooms_membership_snapshot", ("request", pending.Request.Id), ("lobby", result.LobbyId),
                ("local", _transport.LocalSteamId), ("owner", data?.OwnerId ?? 0),
                ("members", data?.Members?.Select(member => member.SteamId).ToArray() ?? Array.Empty<ulong>()));
            if (!Compatible(data) || data.Members == null || data.Members.Length > RoomRules.Capacity
                || !data.Members.Any(member => member.SteamId == _transport.LocalSteamId))
            {
                CompleteMembershipFailure(pending, RoomFailure.NotFound);
                return;
            }
            if (arrival && (data.OwnerId != _transport.LocalSteamId || data.Access != RoomAccess.InviteOnly || data.Count != 1))
                throw new InvalidOperationException("Arrival preparation lost its private owner-only membership.");
            if (!SteamRoomProtocol.TryDecodeBannedMembers(data.BannedMembers, out var bans))
            {
                CompleteMembershipFailure(pending, RoomFailure.Unavailable, retryable: false);
                return;
            }
            if (bans.Contains(_transport.LocalSteamId) || _blockedLobbies.Contains(result.LobbyId))
            {
                _blockedLobbies.Add(result.LobbyId);
                CompleteMembershipFailure(pending, RoomFailure.Banned);
                return;
            }
            // The host can change policy while JoinLobby is in flight. Check again
            // before publishing appearance or committing this client's room view.
            if (pending.Request.Operation == RoomOperation.Join && !AllowsPrivateJoin(pending.Request)
                && (data.Access == RoomAccess.InviteOnly || RequiresInviteOnly(data)))
            {
                CompleteMembershipFailure(pending, RoomFailure.AccessDenied);
                return;
            }
            if (pending.Request.RecoveryGeneration != 0 && !verified)
            {
                // LobbyEnter and ReadLobby may agree with each other while the
                // remote owner has already removed us. Keep the UI disconnected
                // until fresh control messages prove bidirectional membership.
                pending.VerificationLobby = result.LobbyId;
                pending.VerificationPeer = VerificationPeer(data);
                pending.NextVerification = Now + RecoverySettleSeconds;
                deferred = true;
                return;
            }
            // The stored policy survives the former host. Reconcile native
            // admission once when joining as owner, before committing our view.
            if (RequiresInviteOnly(data)) data = data with { Access = RoomAccess.InviteOnly };
            if (data.OwnerId == _transport.LocalSteamId
                && !_transport.SetAccess(result.LobbyId, data.Access))
            {
                CompleteMembershipFailure(pending, RoomFailure.Unavailable, retryable: false);
                return;
            }
            // Publish local appearance before switching our committed view. A failed join
            // leaves the old room and its window layout untouched.
            var appearance = AppearanceOf(pending.Client);
            _transport.SetAppearance(result.LobbyId, appearance);
            var activity = SteamRoomProtocol.EncodeActivity(pending.Client.ActivitySequence + 1, false);
            _transport.SetActivity(result.LobbyId, activity);
            var chatSession = Guid.NewGuid();
            _transport.SetChatSession(result.LobbyId, chatSession.ToString("N"));
            if (arrival)
            {
                if (!CanCommit(pending)) return;
                if (!_transport.SetAccess(result.LobbyId, RoomAccess.Public))
                    throw new InvalidOperationException("Arrival room could not be published.");
                // Publishing admits other players immediately. Read their latest
                // membership before committing; callbacks during the setter may
                // precede _lobby and cannot be relied on to replay this change.
                data = _transport.ReadLobby(result.LobbyId, true);
                if (!Compatible(data) || data.Members == null || data.Members.Length > RoomRules.Capacity
                    || !data.Members.Any(member => member.SteamId == _transport.LocalSteamId))
                    throw new InvalidOperationException("Published arrival membership could not be confirmed.");
                data = data with { Access = RoomAccess.Public };
            }
            pending.Client.TryComplete(pending.Request.Id, () =>
            {
                // TryComplete owns the client request gate. Recheck only the service
                // state and recovery deadline after the native metadata writes.
                if (!CanCommitState(pending)) return new RoomResult(RoomFailure.Unavailable);
                var previous = _lobby;
                _lobby = result.LobbyId;
                _nextMembershipRefresh = Now + MembershipRefreshSeconds;
                _accessOwner = data.OwnerId;
                ClearRenameOverride();
                ResetCompanions();
                ResetGameState();
                _identities.Clear();
                _banned.Clear();
                _banned.UnionWith(bans);
                _nextMemberId = 2;
                _lastAppearance = appearance;
                _lastActivity = activity;
                _chatSession = chatSession;
                _chatJoinedAt = _transport.ServerTime;
                _chatSequence = 0;
                _chatSessions.Clear();
                _receivedChatAt.Clear();
                _receivedMembershipProbeAt.Clear();
                ResetMembershipProbe(pending.Request.RecoveryGeneration != 0
                    ? RecoveryProbeIntervalSeconds : MembershipProbeIntervalSeconds);
                pending.Client.BeginSession(SteamRoomProtocol.Encode(_lobby), preserveLayout: arrival, preserveArrival: arrival);
                if (arrival) pending.Client.PrepareArrival(pending.Request.Id, committed: true);
                Publish(data);
                Trace("rooms_membership_joined", ("lobby", _lobby), ("members", data.Count),
                    ("owner", data.OwnerId), ("recovery", pending.Request.RecoveryGeneration != 0));
                if (pending.Request.RecoveryGeneration != 0)
                    _reconnect.CompleteAttempt(_reconnectSource, pending.Request.RecoveryGeneration, RoomFailure.None);
                accepted = true;
                if (previous != 0 && previous != _lobby) SafeLeave(previous);
                return RoomResult.Success;
            });
        }
        catch { CompleteMembershipFailure(pending, RoomFailure.Unavailable, retryable: !_transport.IsAvailable); }
        finally
        {
            if (deferred) _completing = false;
            else
            {
                if (!accepted && pending.Request.RecoveryGeneration != 0)
                    _reconnect.CompleteAttempt(_reconnectSource, pending.Request.RecoveryGeneration, RoomFailure.Unavailable);
                var cleanup = pending.VerificationLobby != 0 ? pending.VerificationLobby
                    : result.Failure == RoomFailure.None ? result.LobbyId : 0;
                if (!accepted && !pending.MembershipCleaned && cleanup != 0 && cleanup != _lobby)
                {
                    pending.MembershipCleaned = true;
                    SafeLeave(cleanup);
                }
                Finish(pending);
            }
        }
    }

    private ulong VerificationPeer(SteamRoomData data) => data.OwnerId != _transport.LocalSteamId
        ? data.OwnerId : data.Members.Where(m => m.SteamId != _transport.LocalSteamId)
            .Select(m => m.SteamId).OrderBy(id => id).FirstOrDefault();

    private void ResetMembershipProbe(double delay = MembershipProbeIntervalSeconds)
    {
        _membershipPeer = 0;
        _membershipNonce = Guid.Empty;
        _membershipProbeDeadline = 0;
        _nextMembershipProbe = Now + delay;
    }

    private void AdvanceMembershipProbe()
    {
        // The owner must not abandon a healthy room just because one guest is
        // offline. Guests verify that their current owner still recognizes them.
        var data = _lastRoomData;
        if (_completing || data == null || _lobby == 0 || _inFlight != null || _queued != null) return;
        ulong peer = data.OwnerId == _transport.LocalSteamId ? 0 : data.OwnerId;
        if (peer == 0)
        {
            ResetMembershipProbe();
            if (data.Count == 1) _reconnect.ConfirmStableMembership(_reconnectSource, _lobby);
            return;
        }
        if (_membershipPeer != peer)
        {
            // A new owner gets its own challenge and deadline; an old owner's
            // delayed reply cannot satisfy it. Preserve the first join's delay.
            bool changed = _membershipPeer != 0;
            _membershipPeer = peer;
            _membershipNonce = Guid.Empty;
            _membershipProbeDeadline = 0;
            if (changed) _nextMembershipProbe = Now + RecoverySettleSeconds;
        }
        if (_membershipNonce != Guid.Empty && Now >= _membershipProbeDeadline)
        {
            Trace("rooms_membership_probe_timeout", ("lobby", _lobby), ("peer", peer),
                ("cached_members", data.Members.Select(m => m.SteamId).ToArray()));
            Disconnect(DisconnectKind.NetworkLost);
            return;
        }
        if (Now < _nextMembershipProbe) return;
        if (_membershipNonce == Guid.Empty)
        {
            _membershipNonce = Guid.NewGuid();
            _membershipProbeDeadline = Now + MembershipProbeTimeoutSeconds;
            Trace("rooms_membership_probe", ("lobby", _lobby), ("peer", peer));
        }
        _nextMembershipProbe = Now + MembershipRefreshSeconds;
        _transport.SendChat(_lobby, SteamRoomProtocol.EncodeMembershipProbe(
            _transport.LocalSteamId, peer, _membershipNonce, false));
    }

    private void AcceptMembershipProbe(ulong lobby, ulong peer, Guid nonce)
    {
        if (_lobby == 0 || lobby != _lobby || nonce == Guid.Empty || nonce != _membershipNonce
            || peer != _membershipPeer || Now >= _membershipProbeDeadline || !IsAvailable) return;
        var data = _transport.ReadLobby(lobby, true);
        if (!Compatible(data) || data.Members == null || data.OwnerId != peer
            || !data.Members.Any(m => m.SteamId == _transport.LocalSteamId)
            || !data.Members.Any(m => m.SteamId == peer)
            || !SteamRoomProtocol.TryDecodeBannedMembers(data.BannedMembers, out var bans)
            || bans.Contains(_transport.LocalSteamId)) return;
        _membershipNonce = Guid.Empty;
        _nextMembershipProbe = Now + MembershipProbeIntervalSeconds;
        _reconnect.ConfirmStableMembership(_reconnectSource, lobby);
        Trace("rooms_membership_ack", ("lobby", lobby), ("peer", peer));
    }

    private void AdvanceMembershipVerification()
    {
        if (_completing || _inFlight is not { VerificationLobby: not 0 } pending) return;
        var lobby = pending.VerificationLobby;
        if (!CanCommit(pending))
        {
            CompleteMembership(pending, new(RoomFailure.Unavailable, lobby), verified: true);
            return;
        }
        try
        {
            var data = _transport.ReadLobby(lobby, true);
            if (!Compatible(data) || data.Members == null || data.Members.Length > RoomRules.Capacity
                || !data.Members.Any(m => m.SteamId == _transport.LocalSteamId)
                || !data.Members.Any(m => m.SteamId == data.OwnerId))
            {
                CompleteMembership(pending, new(RoomFailure.Unavailable, lobby), verified: true);
                return;
            }
            if (!SteamRoomProtocol.TryDecodeBannedMembers(data.BannedMembers, out var bans) || bans.Contains(_transport.LocalSteamId))
            {
                CompleteMembership(pending, new(bans.Contains(_transport.LocalSteamId) ? RoomFailure.Banned : RoomFailure.NotFound, lobby), verified: true);
                return;
            }
            var peer = VerificationPeer(data);
            if (pending.VerificationPeer != peer)
            {
                pending.VerificationPeer = peer;
                pending.VerificationNonce = Guid.Empty;
                pending.VerificationReplies = 0;
                pending.NextVerification = Now + RecoverySettleSeconds;
            }
            if (Now < pending.NextVerification) return;
            // A genuinely lone owner has nobody to acknowledge. Its successful
            // native Join remains the authority; never use this path with peers.
            if (peer == 0)
            {
                Trace("rooms_reconnect_verified", ("lobby", lobby), ("peer", 0UL), ("replies", 0));
                CompleteMembership(pending, new(RoomFailure.None, lobby), verified: true);
                return;
            }
            if (pending.VerificationNonce == Guid.Empty) pending.VerificationNonce = Guid.NewGuid();
            pending.NextVerification = Now + RecoveryProbeIntervalSeconds;
            Trace("rooms_reconnect_probe", ("lobby", lobby), ("peer", peer), ("request", pending.Request.Id),
                ("round", pending.VerificationReplies + 1));
            _transport.SendChat(lobby, SteamRoomProtocol.EncodeMembershipProbe(_transport.LocalSteamId, peer, pending.VerificationNonce, false));
        }
        catch { CompleteMembership(pending, new(RoomFailure.Unavailable, lobby), verified: true); }
    }

    private void OnMembershipProbe(ulong lobby, ulong sender, ulong requester, ulong peer, Guid nonce, bool reply)
    {
        try
        {
            if (reply)
            {
                if (requester != _transport.LocalSteamId || sender != peer) return;
                AcceptMembershipProbe(lobby, peer, nonce);
                if (_inFlight is not { VerificationLobby: not 0 } pending || pending.VerificationLobby != lobby
                    || pending.VerificationPeer != peer || pending.VerificationNonce != nonce || !CanCommit(pending)) return;
                var data = _transport.ReadLobby(lobby, true);
                if (!Compatible(data) || data.Members == null || VerificationPeer(data) != peer
                    || !data.Members.Any(m => m.SteamId == requester) || !data.Members.Any(m => m.SteamId == peer)) return;
                pending.VerificationNonce = Guid.Empty; // Replayed replies cannot count twice.
                pending.VerificationReplies++;
                Trace("rooms_reconnect_ack", ("lobby", lobby), ("peer", peer), ("request", pending.Request.Id),
                    ("round", pending.VerificationReplies));
                if (pending.VerificationReplies < 2)
                    pending.NextVerification = Now + RecoverySettleSeconds;
                else
                    CompleteMembership(pending, new(RoomFailure.None, lobby), verified: true);
                return;
            }
            if (sender != requester || peer != _transport.LocalSteamId || _banned.Contains(sender)) return;
            if (lobby != _lobby && !(_inFlight is { VerificationLobby: not 0 } candidate
                && candidate.VerificationLobby == lobby && CanCommit(candidate))) return;
            var room = _transport.ReadLobby(lobby, true);
            if (!Compatible(room) || room.Members == null || room.Members.Length > RoomRules.Capacity
                || !room.Members.Any(m => m.SteamId == requester) || !room.Members.Any(m => m.SteamId == peer)
                || !SteamRoomProtocol.TryDecodeBannedMembers(room.BannedMembers, out var banned)
                || banned.Contains(requester) || banned.Contains(peer)) return;
            if (_receivedMembershipProbeAt.TryGetValue(sender, out var last) && Now - last < 0.5) return;
            _receivedMembershipProbeAt[sender] = Now;
            Trace("rooms_reconnect_peer_ack", ("lobby", lobby), ("requester", requester));
            if (_transport.SendChat(lobby, SteamRoomProtocol.EncodeMembershipProbe(requester, peer, nonce, true))
                && lobby == _lobby && room.OwnerId == _transport.LocalSteamId)
                _reconnect.ConfirmStableMembership(_reconnectSource, lobby);
        }
        catch { /* Control traffic cannot break the shared Steam callback pump. */ }
    }

    private void Finish(Pending pending)
    {
        pending.Handle?.Dispose();
        pending.Handle = null;
        if (_inFlight == pending) _inFlight = null;
        _settlementTimedOut = false;
        _completing = false;
        StartQueued();
    }

    private static bool Compatible(SteamRoomData data) => data != null && data.LobbyId != 0
        && data.Protocol == SteamRoomProtocol.Version && SteamRoomProtocol.IsNameValid(data.Name)
        && SteamRoomProtocol.IsAccessValid(data.Access)
        && SteamRoomProtocol.TryDecodeGameState(data.GameState, out _)
        && data.Capacity == RoomRules.Capacity && data.Count is >= 1 and <= RoomRules.Capacity;

    private string AppearanceOf(RoomClient client) => SteamRoomProtocol.EncodeAppearance(
        _validSkin(client.SkinId) ? client.SkinId : _defaultSkin,
        client.HeadwearId == 0 || _validHeadwear(client.HeadwearId) ? client.HeadwearId : 0,
        _validReaction(client.Reaction) ? client.Reaction : 1001,
        client.PawAccessoryId == 0 || _validPawAccessory(client.PawAccessoryId) ? client.PawAccessoryId : 0);

    public void UpdateAppearance(RoomClient client)
    {
        if (!IsAvailable || !ReferenceEquals(client, _client) || _lobby == 0) return;
        try
        {
            var appearance = AppearanceOf(client);
            if (appearance == _lastAppearance) return;
            _transport.SetAppearance(_lobby, appearance);
            _lastAppearance = appearance;
            OnLobbyChanged(_lobby);
        }
        catch { DisconnectForCurrentAvailability(); }
    }

    public string SetGame(RoomClient client, string gameId) => "Rooms_GameChangeRequired";

    private void ResetGameState()
    {
        _gameState = null; _roomCreatedAt = null; _gameNow = 0; _lastGameDisplaySecond = -1;
        _gameClock = 0; _gameClockSampleAt = Now;
        _gameOwner = 0; _gameWriteInProgress = false; _nextGameCleanup = 0;
        _deadlineProposal = Guid.Empty; _proposalDeadline = 0; _gameVoteSequence = 0;
        _localGameProposal = Guid.Empty; _localCompanionAcceptAt = 0;
        _invalidGameProposals.Clear(); _gameVotes.Clear();
    }

    private void AdvanceGameClock()
    {
        double now = Now;
        _gameClock = Math.Max(_gameClock + Math.Max(0, now - _gameClockSampleAt), _transport.ServerTime);
        _gameClockSampleAt = now;
        _gameNow = (long)Math.Min(long.MaxValue, Math.Floor(_gameClock));
    }

    private SteamRoomGameVoter[] CurrentVoters(SteamRoomData data)
    {
        var voters = new List<SteamRoomGameVoter>();
        foreach (var raw in data.Members.Where(m => !_banned.Contains(m.SteamId)).OrderBy(m => m.SteamId))
        {
            var session = raw.SteamId == _transport.LocalSteamId ? _chatSession
                : Guid.TryParseExact(raw.ChatSession, "N", out var parsed) ? parsed : Guid.Empty;
            if (raw.SteamId == 0 || session == Guid.Empty || voters.Any(v => v.SteamId == raw.SteamId)) return null;
            voters.Add(new(raw.SteamId, session));
        }
        if (RoomCompanionPlan.TryRead(data.Companions, out var plan)
            && (_companionPlan == null || plan.SameGeneration(_companionPlan)))
        {
            if (_companionPlan != null) plan = plan.MergeRetirements(_companionPlan);
            foreach (var bot in (data.Game == "mischief" ? plan : plan.WithHumanCount(voters.Count)).MembersAt(_gameNow).OrderBy(m => m.Id))
                voters.Add(new(0, Guid.Empty, bot.Id, bot.Presence));
        }
        return voters.Count is >= 1 and <= RoomRules.Capacity ? voters.ToArray() : null;
    }

    private bool ProposalMatches(SteamRoomData data, SteamRoomGameProposal proposal)
        => proposal.Owner == data.OwnerId && proposal.StartedAt <= _gameNow + 2
            && !_invalidGameProposals.Contains(proposal.Id)
            && CurrentVoters(data) is { } voters && voters.SequenceEqual(proposal.Voters);

    private SteamRoomData ObserveGameState(SteamRoomData data)
    {
        if (!SteamRoomProtocol.TryDecodeGameState(data.GameState, out var incoming)) return data;
        AdvanceGameClock();
        if (_roomCreatedAt == null && data.CreatedAt is > 0 && data.CreatedAt <= _gameNow + 2)
            _roomCreatedAt = data.CreatedAt;
        if (_gameOwner != 0 && _gameOwner != data.OwnerId && _gameState?.Proposal is { } previous)
            _invalidGameProposals.Add(previous.Id);
        _gameOwner = data.OwnerId;
        // Same revision has exactly one payload; late callbacks cannot undo a
        // successful local write or revive a completed/cancelled proposal.
        if (_gameState == null || incoming.Revision > _gameState.Revision) _gameState = incoming;
        if (_gameState.Proposal is { } p && (!ProposalMatches(data, p) || _gameNow >= p.ExpiresAt))
            _invalidGameProposals.Add(p.Id);
        return data with { Game = _gameState.Game, GameState = SteamRoomProtocol.EncodeGameState(_gameState), CreatedAt = _roomCreatedAt };
    }

    private string ReadGame(RoomClient client, bool ownerOnly, out SteamRoomData data, bool allowBusy = false)
    {
        data = null;
        if (!IsAvailable || !ReferenceEquals(client, _client) || _lobby == 0 || client.IsBusy && !allowBusy)
            return "Rooms_GameChangeUnavailable";
        data = ApplyRenameOverride(_transport.ReadLobby(_lobby, true));
        if (!Compatible(data) || data.Members == null || !data.Members.Any(m => m.SteamId == _transport.LocalSteamId))
            return "Rooms_GameChangeUnavailable";
        data = ObserveGameState(data);
        Publish(data);
        return ownerOnly && data.OwnerId != _transport.LocalSteamId ? "Rooms_GameChangeNotOwner" : "";
    }

    private string WriteGame(SteamRoomData data, SteamRoomGameState next)
    {
        var lobby = _lobby;
        if (next.Revision <= 0 || data.OwnerId != _transport.LocalSteamId || _gameWriteInProgress)
            return "Rooms_GameChangeUnavailable";
        _gameWriteInProgress = true;
        try
        {
            string wire = SteamRoomProtocol.EncodeGameState(next);
            // Hide the room before advertising the vote, not just after the game starts.
            // A cancelled/failed vote deliberately leaves it private; only the owner
            // can explicitly publish the social room again.
            if (RoomRules.RequiresInviteOnly(next.Game, next.Proposal?.Target)
                && data.Access != RoomAccess.InviteOnly)
            {
                if (!_transport.SetAccess(lobby, RoomAccess.InviteOnly)) return "Rooms_AccessUpdateFailed";
                data = data with { Access = RoomAccess.InviteOnly };
                Publish(data);
            }
            if (!_transport.SetGameState(lobby, wire)) return "Rooms_GameChangeUpdateFailed";
            if (_lobby != lobby) return "Rooms_GameChangeUnavailable";
            _gameState = next;
            Publish(data with { Game = next.Game, GameState = wire });
            return "ok";
        }
        finally { _gameWriteInProgress = false; }
    }

    private string GetProposal(RoomClient client, string id, bool ownerOnly,
        out SteamRoomData data, out SteamRoomGameProposal proposal)
    {
        proposal = null;
        var error = ReadGame(client, ownerOnly, out data);
        if (error.Length > 0) return error;
        if (!Guid.TryParseExact(id, "N", out var guid) || _gameState.Proposal is not { } p || p.Id != guid)
            return "Rooms_GameChangeInvalidProposal";
        if (_gameNow >= p.ExpiresAt) return "Rooms_GameChangeExpired";
        if (!ProposalMatches(data, p)) return "Rooms_GameChangeInvalidProposal";
        proposal = p;
        return "";
    }

    public string ProposeGameChange(RoomClient client, string gameId)
    {
        try
        {
            var error = ReadGame(client, true, out var data);
            if (error.Length > 0) return error;
            if (!RoomRules.IsRoomMode(gameId) || gameId == _gameState.Game) return "Rooms_GameChangeInvalidMode";
            if (!client.CanProposeGame(gameId)) return "Rooms_GameChangeUnavailable";
            if (_gameState.Proposal is { } current && ProposalMatches(data, current) && _gameNow < current.ExpiresAt)
                return "Rooms_GameChangeAlreadyPending";
            var voters = CurrentVoters(data);
            if (voters == null || _gameNow <= 0 || _gameNow > long.MaxValue - 60) return "Rooms_GameChangeUnavailable";
            var proposal = new SteamRoomGameProposal(Guid.NewGuid(), gameId, data.OwnerId, _chatSession,
                _gameNow, _gameNow + 60, voters);
            _localGameProposal = proposal.Id;
            _localCompanionAcceptAt = Now + RoomRules.CompanionVoteDelay;
            return WriteGame(data, new(checked(_gameState.Revision + 1), _gameState.Game, proposal));
        }
        catch { return "Rooms_GameChangeUpdateFailed"; }
    }

    public string RespondGameChange(RoomClient client, string proposalId, bool accept)
    {
        try
        {
            var error = GetProposal(client, proposalId, false, out var data, out var proposal);
            if (error.Length > 0) return error;
            if (proposal.Owner == _transport.LocalSteamId) return accept ? "ok" : "Rooms_GameChangeInvalidProposal";
            if (_gameVotes.TryGetValue(_transport.LocalSteamId, out var prior)
                && prior.Proposal == proposal.Id && prior.Session == _chatSession && prior.Accept == accept) return "ok";
            var sequence = checked(++_gameVoteSequence);
            _transport.SetGameVote(_lobby, SteamRoomProtocol.EncodeGameVote(proposal.Id, _chatSession, sequence, accept));
            _gameVotes[_transport.LocalSteamId] = (proposal.Id, _chatSession, sequence, accept);
            Publish(data);
            return "ok";
        }
        catch { return "Rooms_GameChangeUpdateFailed"; }
    }

    public string ConfirmGameChange(RoomClient client, string proposalId)
    {
        try
        {
            var error = GetProposal(client, proposalId, true, out var data, out var proposal);
            if (error.Length > 0) return error;
            if (!client.CanProposeGame(proposal.Target)) return "Rooms_GameChangeUnavailable";
            if (BuildGameChange(data)?.HasMajority != true) return "Rooms_GameChangeNoMajority";
            return WriteGame(data, new(checked(_gameState.Revision + 1), proposal.Target));
        }
        catch { return "Rooms_GameChangeUpdateFailed"; }
    }

    public string CancelGameChange(RoomClient client, string proposalId)
    {
        try
        {
            var error = GetProposal(client, proposalId, true, out var data, out _);
            return error.Length > 0 ? error : WriteGame(data, new(checked(_gameState.Revision + 1), _gameState.Game));
        }
        catch { return "Rooms_GameChangeUpdateFailed"; }
    }

    private RoomGameChange BuildGameChange(SteamRoomData data)
    {
        if (_gameState?.Proposal is not { } p || _gameNow >= p.ExpiresAt || !ProposalMatches(data, p)) return null;
        if (_deadlineProposal != p.Id)
        { _deadlineProposal = p.Id; _proposalDeadline = Now + p.ExpiresAt - _gameNow; }
        else _proposalDeadline = Math.Min(_proposalDeadline, Now + p.ExpiresAt - _gameNow);
        var votes = new List<RoomGameVote>();
        foreach (var voter in p.Voters)
        {
            if (voter.SteamId == 0)
            {
                votes.Add(new(voter.CompanionId, voter.CompanionPresence,
                    _gameNow >= p.StartedAt + 1 && (p.Id != _localGameProposal || Now >= _localCompanionAcceptAt)
                        ? RoomGameVoteState.Accepted : RoomGameVoteState.Pending));
                continue;
            }
            if (!_identities.TryGetValue(voter.SteamId, out var identity)) return null;
            var state = voter.SteamId == p.Owner ? RoomGameVoteState.Accepted : RoomGameVoteState.Pending;
            var raw = data.Members.FirstOrDefault(m => m.SteamId == voter.SteamId);
            if (raw != null && SteamRoomProtocol.TryDecodeGameVote(raw.GameVote, out var proposal, out var session, out var sequence, out var accept)
                && proposal == p.Id && session == voter.Session
                && (!_gameVotes.TryGetValue(voter.SteamId, out var old) || old.Proposal != p.Id
                    || old.Session != session || sequence > old.Sequence))
                _gameVotes[voter.SteamId] = (proposal, session, sequence, accept);
            if (voter.SteamId != p.Owner && _gameVotes.TryGetValue(voter.SteamId, out var vote)
                && vote.Proposal == p.Id && vote.Session == voter.Session)
                state = vote.Accept ? RoomGameVoteState.Accepted : RoomGameVoteState.Declined;
            votes.Add(new(identity.Id, identity.Presence, state));
        }
        return new(p.Id.ToString("N"), p.Target, _proposalDeadline, votes.ToArray());
    }

    private static bool SameGameChange(RoomGameChange a, RoomGameChange b) => a == null ? b == null
        : b != null && a.Id == b.Id && a.TargetGameId == b.TargetGameId
            && a.ExpiresAt == b.ExpiresAt && a.Votes.SequenceEqual(b.Votes);

    public string SetName(RoomClient client, string name)
    {
        if (!IsAvailable || !ReferenceEquals(client, _client) || _lobby == 0 || client.IsBusy)
            return "Rooms_NameUnavailable";
        try
        {
            var lobby = _lobby;
            var raw = _transport.ReadLobby(lobby, true);
            if (raw?.OwnerId != _transport.LocalSteamId) return "Rooms_NameNotOwner";
            if (!Compatible(raw) || raw.Members == null) return "Rooms_NameUnavailable";
            if (!RoomRules.TryNormalizeName(name, out var normalized)) return "Rooms_InvalidName";
            var data = ApplyRenameOverride(raw);
            if (data.Name == normalized) return "ok";
            if (!_transport.SetName(lobby, normalized)) return "Rooms_NameUpdateFailed";
            if (_lobby != lobby) return "Rooms_NameUnavailable";
            _staleRenameNames.Add(raw.Name);
            _staleRenameNames.Add(data.Name);
            if (_staleRenameNames.Count > 40)
            {
                _staleRenameNames.Clear();
                _staleRenameNames.Add(raw.Name);
                _staleRenameNames.Add(data.Name);
            }
            _acceptedName = normalized;
            _renameOwner = data.OwnerId;
            Publish(data with { Name = normalized });
            return "ok";
        }
        catch { return "Rooms_NameUpdateFailed"; }
    }

    private SteamRoomData ApplyRenameOverride(SteamRoomData data)
    {
        if (data == null || _acceptedName.Length == 0) return data;
        if (data.OwnerId != _renameOwner || data.Name == _acceptedName || !_staleRenameNames.Contains(data.Name))
        {
            ClearRenameOverride();
            return data;
        }
        // An accepted SetLobbyData updates the local name immediately. A delayed
        // callback with its old value must not flicker it backwards or write it back.
        return data with { Name = _acceptedName };
    }

    private void ClearRenameOverride()
    {
        _acceptedName = "";
        _renameOwner = 0;
        _staleRenameNames.Clear();
    }

    public string SetAccess(RoomClient client, RoomAccess access)
    {
        if (!IsAvailable || !ReferenceEquals(client, _client) || _lobby == 0 || client.IsBusy
            || !SteamRoomProtocol.IsAccessValid(access)) return "Rooms_AccessUnavailable";
        try
        {
            var lobby = _lobby;
            var data = _transport.ReadLobby(lobby, false);
            if (data?.OwnerId != _transport.LocalSteamId) return "Rooms_AccessNotOwner";
            if (!Compatible(data)) return "Rooms_AccessUnavailable";
            if (access != RoomAccess.InviteOnly && RequiresInviteOnly(data)) return "Rooms_AccessInviteOnly";
            if (data.Access == access) return "ok";
            if (!_transport.SetAccess(lobby, access)) return "Rooms_AccessUpdateFailed";
            OnLobbyChanged(lobby);
            return _lobby == lobby ? "ok" : "Rooms_AccessUnavailable";
        }
        catch
        {
            // A transport exception can mean both the update and its rollback
            // failed. Stop this membership instead of asserting a stale policy.
            // Existing members remain and Steam can appoint the next owner.
            Disconnect();
            return "Rooms_AccessUnavailable";
        }
    }

    public string Kick(RoomClient client, int memberId, long presence)
    {
        if (!IsAvailable || !ReferenceEquals(client, _client) || _lobby == 0)
            return "Rooms_KickUnavailable";
        try
        {
            var lobby = _lobby;
            var data = ApplyRenameOverride(_transport.ReadLobby(lobby, true));
            if (data?.OwnerId != _transport.LocalSteamId) return "Rooms_KickNotOwner";
            if (!Compatible(data) || data.Members == null
                || !SteamRoomProtocol.TryDecodeBannedMembers(data.BannedMembers, out var bans))
                return "Rooms_KickUnavailable";
            if (memberId < 0)
            {
                if (!RoomCompanionPlan.TryRead(data.Companions, out var plan)
                    || _companionPlan != null && !plan.SameGeneration(_companionPlan))
                    return "Rooms_KickInvalidTarget";
                plan = plan.MergeRetirements(_companionPlan);
                if (data.Game != "mischief") plan = plan.WithHumanCount(data.Count);
                if (!plan.TryRetire(memberId, presence, out var retired)) return "Rooms_KickInvalidTarget";
                bool written;
                _companionWriteInProgress = true;
                try { written = _transport.SetCompanions(lobby, retired.ToWire()); }
                finally { _companionWriteInProgress = false; }
                if (!written) return "Rooms_KickUnavailable";
                if (_lobby != lobby) return "Rooms_KickUnavailable";
                _companionPlan = retired.MergeRetirements(_companionPlan);
                _pendingCompanions = "";
                _companionWriteFailures = 0;
                Publish(data with { Companions = _companionPlan.ToWire() });
                return "";
            }
            var identity = _identities.FirstOrDefault(pair => pair.Value.Id == memberId
                && pair.Value.Presence == presence);
            var target = data.Members.FirstOrDefault(member => member.SteamId == identity.Key);
            if (target == null || target.SteamId == _transport.LocalSteamId || target.SteamId == 0)
                return "Rooms_KickInvalidTarget";
            Guid.TryParseExact(target.ChatSession, "N", out var targetSession);
            if (_chatSessions.TryGetValue(target.SteamId, out var previous) && previous != targetSession)
                return "Rooms_KickInvalidTarget";
            bans.UnionWith(_banned);
            if (bans.Contains(target.SteamId)) return ""; // Idempotent: no repeated network writes.
            if (bans.Count >= SteamRoomProtocol.MaxBannedMembers) return "Rooms_KickListFull";
            bans.Add(target.SteamId);
            // Write the durable room-scoped rule before sending a best-effort prompt.
            // Metadata callbacks also enforce removal, so lost/reordered prompts are harmless.
            if (!_transport.SetBannedMembers(lobby, SteamRoomProtocol.EncodeBannedMembers(bans)))
                return "Rooms_KickUnavailable";
            if (_lobby != lobby) return "";
            _banned.UnionWith(bans);
            if (targetSession != Guid.Empty)
            {
                try { _transport.SendChat(lobby, SteamRoomProtocol.EncodeKick(target.SteamId, targetSession)); }
                catch { /* The accepted metadata update remains authoritative. */ }
            }
            OnLobbyChanged(lobby);
            return "";
        }
        catch { return "Rooms_KickUnavailable"; }
    }

    private static string ActivityOf(RoomClient client)
        => SteamRoomProtocol.EncodeActivity(client.ActivitySequence, client.TongueActive);

    public void UpdateActivity(RoomClient client)
    {
        if (!IsAvailable || !ReferenceEquals(client, _client) || _lobby == 0) return;
        try
        {
            var activity = ActivityOf(client);
            if (activity == _lastActivity) return;
            _transport.SetActivity(_lobby, activity);
            _lastActivity = activity;
            OnLobbyChanged(_lobby);
        }
        catch { DisconnectForCurrentAvailability(); }
    }

    public string SendChat(RoomClient client, string text)
    {
        if (!IsAvailable || !ReferenceEquals(client, _client) || _lobby == 0) return "Rooms_ChatUnavailable";
        try
        {
            if (ReadGame(client, false, out var room, allowBusy: true).Length > 0) return "Rooms_ChatUnavailable";
            if (room.Game == "work") return "Rooms_ChatDisabled";
        }
        catch { return "Rooms_ChatUnavailable"; }
        var error = RoomRules.ValidateChat(text);
        if (error.Length > 0) return error;
        double now = _now();
        if (now - _lastChatSentAt < RoomRules.ChatCooldown) return "Rooms_ChatTooFast";
        var member = client.View?.Members.FirstOrDefault(m => m.Id == client.Id);
        if (member == null) return "Rooms_ChatUnavailable";
        try
        {
            long sentAt = _transport.ServerTime;
            if (sentAt <= 0) return "Rooms_ChatUnavailable";
            text = text.Trim();
            var displayText = _transport.FilterChatForDisplay(_transport.LocalSteamId, text);
            if (RoomRules.ValidateChat(displayText).Length > 0) return "Rooms_ChatUnavailable";
            long sequence = ++_chatSequence;
            if (!_transport.SendChat(_lobby, SteamRoomProtocol.EncodeChat(_chatSession, sequence, sentAt, text, _gameState.Revision)))
                return "Rooms_ChatUnavailable";
            _lastChatSentAt = now;
            client.Receive(new RoomChat(sequence, client.JoinedCode, member.Id, member.Presence,
                displayText, now + RoomRules.ChatLifetime), now);
            return "";
        }
        catch { return "Rooms_ChatUnavailable"; }
    }

    public string FilterLocalChatForDisplay(string text)
        => IsAvailable ? _transport.FilterChatForDisplay(_transport.LocalSteamId, text) : throw new InvalidOperationException("Steam unavailable.");

    private void OnChatReceived(ulong lobby, ulong sender, byte[] bytes)
    {
        if (!IsAvailable || sender == _transport.LocalSteamId) return;
        if (SteamRoomProtocol.TryDecodeMembershipProbe(bytes, out var requester, out var peer, out var nonce, out var reply))
        {
            OnMembershipProbe(lobby, sender, requester, peer, nonce, reply);
            return;
        }
        if (_lobby == 0 || lobby != _lobby) return;
        if (SteamRoomProtocol.TryDecodeKick(bytes, out var target, out var membership))
        {
            if (target != _transport.LocalSteamId || membership != _chatSession) return;
            try
            {
                var data = _transport.ReadLobby(lobby, true);
                // Never trust an owner id carried in a packet or our last rendered snapshot.
                if (data?.OwnerId == sender && Compatible(data)
                    && SteamRoomProtocol.TryDecodeBannedMembers(data.BannedMembers, out var bans)
                    && bans.Contains(target)) ApplyBans(bans);
            }
            catch { /* A metadata notification can still complete removal. */ }
            return;
        }
        if (_banned.Contains(sender)
            || !SteamRoomProtocol.TryDecodeChat(bytes, out var session, out var sequence, out var sentAt, out var text, out var modeRevision)) return;
        try
        {
            if (ReadGame(_client, false, out var room, allowBusy: true).Length > 0 || room.Game == "work"
                || modeRevision != _gameState.Revision) return;
        }
        catch { return; }
        // Both clocks are supplied by Steam; local wall-clock settings are irrelevant.
        var age = _transport.ServerTime - sentAt;
        if (age < -2 || age >= RoomRules.ChatLifetime || sentAt < _chatJoinedAt) return;
        if (!_identities.TryGetValue(sender, out var identity)
            || !_chatSessions.TryGetValue(sender, out var current) || current != session) return;
        double now = _now();
        if (_receivedChatAt.TryGetValue(sender, out var last) && now - last < RoomRules.ChatCooldown) return;
        _receivedChatAt[sender] = now;
        string displayText;
        try { displayText = _transport.FilterChatForDisplay(sender, text); }
        catch
        {
            // A filtering failure must neither reveal raw text nor escape through
            // the shared Steam callback pump and tear down unrelated platform services.
            return;
        }
        if (RoomRules.ValidateChat(displayText).Length > 0) return;
        _client.Receive(new RoomChat(sequence, _client.JoinedCode, identity.Id, identity.Presence,
            displayText, now + RoomRules.ChatLifetime - Math.Max(0, age)), now);
    }

    private void OnMemberDeparted(ulong lobby, ulong member)
    {
        if (lobby == _lobby)
        {
            if (_gameState?.Proposal is { } proposal && proposal.Voters.Any(v => v.SteamId == member))
                _invalidGameProposals.Add(proposal.Id);
            _identities.Remove(member); _chatSessions.Remove(member); _receivedChatAt.Remove(member);
            _receivedMembershipProbeAt.Remove(member);
        }
    }

    private void OnConnectionLost()
    {
        if (!_disposed && !_suspended) Disconnect(DisconnectKind.NetworkLost);
    }

    private void OnMemberDeparture(ulong lobby, ulong member, SteamRoomDepartureKind reason)
    {
        if (!_disposed && lobby == _lobby)
            Trace("rooms_member_departure", ("lobby", lobby), ("member", member),
                ("reason", reason.ToString()), ("local", member == _transport.LocalSteamId));
        if (_disposed || lobby != _lobby || member != _transport.LocalSteamId) return;
        if (reason == SteamRoomDepartureKind.Disconnected) { Disconnect(DisconnectKind.NetworkLost); return; }
        if (reason is SteamRoomDepartureKind.Removed or SteamRoomDepartureKind.Banned)
        {
            _blockedLobbies.Add(lobby);
            _client?.RemoveFromRoom(reason == SteamRoomDepartureKind.Banned ? RoomFailure.Banned : RoomFailure.Removed);
            return;
        }
        Disconnect();
    }

    private void DisconnectForCurrentAvailability()
        => Disconnect(!_suspended && !_settlementTimedOut && !_transport.IsAvailable
            ? DisconnectKind.NetworkLost : DisconnectKind.Terminal);

    private void OnLobbyChanged(ulong lobby)
    {
        if (_disposed || _lobby == 0 || lobby != 0 && lobby != _lobby) return;
        if (_companionWriteInProgress || _gameWriteInProgress)
        {
            // Steam dispatches later, but a fake/alternate transport may notify
            // from its setter. Re-read on the next tick rather than nesting Publish.
            _refreshLobbyAfterCompanionWrite = true;
            return;
        }
        if (!IsAvailable) { DisconnectForCurrentAvailability(); return; }
        try
        {
            var data = ApplyRenameOverride(_transport.ReadLobby(_lobby, true));
            if (!Compatible(data) || data.Members == null || data.Members.Length > RoomRules.Capacity)
            {
                Disconnect();
                return;
            }
            if (!SteamRoomProtocol.TryDecodeBannedMembers(data.BannedMembers, out var bans))
            {
                Disconnect();
                return;
            }
            if (!ApplyBans(bans)) return;
            if (!data.Members.Any(m => m.SteamId == _transport.LocalSteamId))
            {
                // Steam can update its cached roster before/without delivering
                // the disconnect callback. A vanished local membership needs
                // the same fresh join as a transport outage. Explicit leave and
                // kicks have already cleared _lobby and cannot reach this path.
                Trace("rooms_membership_missing", ("lobby", _lobby), ("members", data.Count));
                Disconnect(DisconnectKind.NetworkLost);
                return;
            }
            if (_lastRoomData == null || data.OwnerId != _lastRoomData.OwnerId
                || !data.Members.Select(m => m.SteamId).OrderBy(id => id)
                    .SequenceEqual(_lastRoomData.Members.Select(m => m.SteamId).OrderBy(id => id)))
                Trace("rooms_membership_changed", ("lobby", _lobby), ("owner", data.OwnerId),
                    ("members", data.Members.Select(m => m.SteamId).ToArray()));
            bool needsPrivate = RequiresInviteOnly(data);
            if (data.OwnerId != _accessOwner || needsPrivate && data.Access != RoomAccess.InviteOnly)
            {
                var access = needsPrivate ? RoomAccess.InviteOnly : data.Access;
                if (data.OwnerId == _transport.LocalSteamId && !_transport.SetAccess(_lobby, access))
                {
                    Disconnect();
                    return;
                }
                data = data with { Access = access };
                _accessOwner = data.OwnerId;
            }
            Publish(data);
        }
        catch { DisconnectForCurrentAvailability(); }
    }

    private bool RequiresInviteOnly(SteamRoomData data)
    {
        SteamRoomProtocol.TryDecodeGameState(data.GameState, out var state);
        // Native metadata can lag a successful local game write. A stale public
        // callback must not reopen access or republish our own test room.
        if (data.LobbyId == _lobby && _gameState != null
            && (state == null || _gameState.Revision > state.Revision)) state = _gameState;
        return state != null ? RoomRules.RequiresInviteOnly(state.Game, state.Proposal?.Target)
            : RoomRules.RequiresInviteOnly(data.Game);
    }

    private bool ApplyBans(HashSet<ulong> bans)
    {
        _banned.UnionWith(bans);
        if (!_banned.Contains(_transport.LocalSteamId)) return true;
        _blockedLobbies.Add(_lobby);
        _client.RemoveFromRoom(RoomFailure.Removed);
        return false;
    }

    private void Publish(SteamRoomData data, bool refreshCompanions = true)
    {
        data = ObserveGameState(data);
        if (refreshCompanions)
        {
            UpdateCompanionPlan(data);
            _lastRoomData = data;
        }
        UpdateAdmissionLimit(data);
        var present = data.Members.Where(m => !_banned.Contains(m.SteamId)).Select(m => m.SteamId).ToHashSet();
        foreach (var stale in _identities.Keys.Where(id => !present.Contains(id)).ToArray()) _identities.Remove(stale);
        foreach (var stale in _chatSessions.Keys.Where(id => !present.Contains(id)).ToArray()) _chatSessions.Remove(stale);
        foreach (var stale in _receivedChatAt.Keys.Where(id => !present.Contains(id)).ToArray()) _receivedChatAt.Remove(stale);
        foreach (var stale in _gameVotes.Keys.Where(id => !present.Contains(id)).ToArray()) _gameVotes.Remove(stale);
        var members = new List<RoomMember>();
        foreach (var raw in data.Members.DistinctBy(m => m.SteamId).Take(RoomRules.Capacity))
        {
            if (raw.SteamId == 0 || _banned.Contains(raw.SteamId)) continue;
            if (Guid.TryParseExact(raw.ChatSession, "N", out var chatToken) && chatToken != Guid.Empty)
            {
                if (_chatSessions.TryGetValue(raw.SteamId, out var previousToken) && previousToken != chatToken
                    && raw.SteamId != _transport.LocalSteamId) _identities.Remove(raw.SteamId);
                _chatSessions[raw.SteamId] = chatToken;
            }
            else _chatSessions.Remove(raw.SteamId);
            if (!_identities.TryGetValue(raw.SteamId, out var identity))
            {
                identity = (raw.SteamId == _transport.LocalSteamId ? 1 : _nextMemberId++, ++_nextPresence);
                _identities.Add(raw.SteamId, identity);
            }
            // A newly joined member may not have published metadata yet. Invalid/untrusted
            // item ids are resolved to local safe defaults; they never become owned items.
            var appearance = raw.SteamId == _transport.LocalSteamId ? AppearanceOf(_client) : raw.Appearance;
            var valid = SteamRoomProtocol.TryDecodeAppearance(appearance, out var skin, out var hat, out var reaction, out var paw);
            var activity = raw.SteamId == _transport.LocalSteamId ? ActivityOf(_client) : raw.Activity;
            bool validActivity = SteamRoomProtocol.TryDecodeActivity(activity, out var sequence, out var active);
            var visibleName = new string((raw.Name ?? "").Where(c => !char.IsControl(c)).Take(64).ToArray());
            var name = raw.SteamId == _transport.LocalSteamId && string.IsNullOrWhiteSpace(visibleName)
                ? "" : SteamRoomProtocol.SafePersonaName(raw.Name);
            members.Add(new RoomMember(identity.Id, name,
                valid && _validSkin(skin) ? skin : _defaultSkin,
                valid && (hat == 0 || _validHeadwear(hat)) ? hat : 0,
                valid && _validReaction(reaction) ? reaction : 1001, identity.Presence,
                validActivity ? sequence : 0, validActivity && active,
                PawAccessoryId: valid && (paw == 0 || _validPawAccessory(paw)) ? paw : 0));
        }
        var owner = _identities.TryGetValue(data.OwnerId, out var ownerIdentity) ? ownerIdentity.Id : 0;
        var displayed = members.OrderBy(m => m.Id).ToList();
        if (_companionPlanAvailable)
        {
            _lastCompanionSecond = Math.Max(_lastCompanionSecond, _transport.ServerTime);
            foreach (var member in _companionPlan.MembersAt(_lastCompanionSecond))
            {
                if (displayed.Count >= RoomRules.Capacity) break;
                displayed.Add(member with
                {
                    SkinId = _validSkin(member.SkinId) ? member.SkinId : _defaultSkin,
                    HeadwearId = member.HeadwearId == 0 || _validHeadwear(member.HeadwearId) ? member.HeadwearId : 0,
                    PawAccessoryId = member.PawAccessoryId == 0 || _validPawAccessory(member.PawAccessoryId) ? member.PawAccessoryId : 0,
                    Reaction = _validReaction(member.Reaction) ? member.Reaction : 1001
                });
            }
        }
        var game = SteamRoomProtocol.IsGameValid(data.Game) ? data.Game : "social";
        var gameChange = BuildGameChange(data);
        var previous = _client.View;
        if (previous != null && previous.Code == SteamRoomProtocol.Encode(_lobby)
            && previous.Name == data.Name && previous.GameId == game && previous.OwnerId == owner
            && previous.Access == data.Access && previous.CreatedAt == data.CreatedAt
            && SameGameChange(previous.GameChange, gameChange) && previous.Members.SequenceEqual(displayed)) return;
        _client.Receive(new RoomSnapshot(SteamRoomProtocol.Encode(_lobby), data.Name,
            game, owner, ++_revision, displayed.ToArray(), data.Access, data.CreatedAt, _gameNow, gameChange));
    }

    private void UpdateCompanionPlan(SteamRoomData data)
    {
        if (!RoomCompanionPlan.TryRead(data.Companions, out var incoming)
            || _companionPlan != null && !incoming.SameGeneration(_companionPlan))
        {
            // Corrupt/missing or a replaced generation cannot fabricate people or
            // cause disconnects. Retain the retirement memory for a later valid update.
            _companionPlanAvailable = false;
            _pendingCompanions = "";
            return;
        }
        _companionPlan = incoming.MergeRetirements(_companionPlan);
        if (data.Game != "mischief") _companionPlan = _companionPlan.WithHumanCount(data.Count);
        _companionPlanAvailable = true;
        var desired = _companionPlan.ToWire();
        if (data.OwnerId != _transport.LocalSteamId || desired == data.Companions)
        {
            _pendingCompanions = "";
            _companionWriteFailures = 0;
            return;
        }
        // Only retirement changes are written. Animation derives from the shared
        // plan and Steam clock locally; it never writes per-second member data.
        if (_pendingCompanions != desired)
        {
            _pendingCompanions = desired;
            _nextCompanionWrite = Now;
            _companionWriteFailures = 0;
        }
        FlushCompanionWrite(data);
    }

    private void FlushCompanionWrite(SteamRoomData data)
    {
        if (_pendingCompanions.Length == 0 || Now < _nextCompanionWrite
            || data.OwnerId != _transport.LocalSteamId || data.LobbyId != _lobby
            || _companionWriteInProgress) return;
        var lobby = _lobby;
        var written = _pendingCompanions;
        _companionWriteInProgress = true;
        try
        {
            if (_transport.SetCompanions(lobby, written))
            {
                // A synchronous test transport callback may already have queued
                // a newer retirement mask. Do not clear that update with this result.
                if (_lobby == lobby && _pendingCompanions == written)
                {
                    _pendingCompanions = "";
                    _companionWriteFailures = 0;
                }
                return;
            }
        }
        catch { /* Optional companions keep the last safe local retirement state. */ }
        finally { _companionWriteInProgress = false; }
        if (_lobby != lobby || _pendingCompanions != written) return;
        _companionWriteFailures++;
        _nextCompanionWrite = Now + (_companionWriteFailures switch { 1 => 5, 2 => 15, 3 => 30, _ => 60 });
    }

    private void ResetCompanions()
    {
        _companionPlan = null;
        _companionPlanAvailable = false;
        _lastRoomData = null;
        _lastCompanionSecond = -1;
        _pendingCompanions = "";
        _companionWriteFailures = 0;
        _nextCompanionWrite = 0;
        _refreshLobbyAfterCompanionWrite = false;
    }

    public void Leave(RoomClient client)
    {
        if (!ReferenceEquals(client, _client)) return;
        CancelReconnect(client);
        // The page also disposes its old client when a platform session becomes
        // unavailable. That teardown must not erase the shared recovery inbox.
        if (IsAvailable) _invitations.Clear();
        LeaveRoom(client);
    }

    public void Release(RoomClient client) => LeaveRoom(client);

    public void DetachLocalArrival(RoomClient client)
    {
        if (!ReferenceEquals(client, _client) || !client.IsLocalArrival || _lobby != 0) return;
        if (_queued?.Client == client) _queued = null;
        if (_inFlight?.Client == client) Cancel(client, _inFlight.Request.Id);
        _client = null;
    }

    private void LeaveRoom(RoomClient client)
    {
        if (!ReferenceEquals(client, _client)) return;
        if (_queued?.Client == client) _queued = null;
        if (_inFlight?.Client == client) Cancel(client, _inFlight.Request.Id);
        var old = _lobby;
        _lobby = 0;
        _nextMembershipRefresh = 0;
        _accessOwner = 0;
        ClearRenameOverride();
        ResetCompanions();
        ResetGameState();
        _identities.Clear();
        _banned.Clear();
        _lastAppearance = "";
        _lastActivity = "";
        _chatSession = Guid.Empty;
        _chatSessions.Clear();
        _receivedChatAt.Clear();
        _receivedMembershipProbeAt.Clear();
        ResetMembershipProbe();
        if (client.JoinedCode.Length > 0) client.BeginSession("");
        if (old != 0) SafeLeave(old);
    }

    // Called from the existing platform service before and after its Steam callback pump.
    public void Tick()
    {
        _reconnect.Tick();
        CancelObsoleteRecovery();
        // A callback can be delayed beyond the UI's 15-second timeout. After a bounded
        // grace period, fail the room service closed instead of trapping new requests in
        // an endless queue. Keep the callback for late membership cleanup; it can restore
        // availability after settlement. If Steam never settles, a platform restart is
        // needed, and we must not reset the shared inventory session speculatively.
        if (_inFlight != null && _now() - _inFlight.StartedAt >= 45) _settlementTimedOut = true;
        CheckAvailability();
        AdvanceMembershipVerification();
        StartQueued();
        // The membership is already committed. Only presentation time advances;
        // the end of the fade must never perform another fallible network action.
        if (_client?.Arrival is { Committed: true }) _client.AdvanceTo(Now);
        if (!_disposed && IsAvailable && _lobby != 0 && _lastRoomData != null)
        {
            try
            {
                // These are local SDK cache reads, not directory searches or
                // metadata writes. Reconcile even if a callback was missed or
                // its snapshot was read before Steam finished updating it.
                if (Now >= _nextMembershipRefresh)
                {
                    _nextMembershipRefresh = Now + MembershipRefreshSeconds;
                    OnLobbyChanged(_lobby);
                    if (_lobby == 0 || _lastRoomData == null) return;
                }
                if (_refreshLobbyAfterCompanionWrite)
                {
                    _refreshLobbyAfterCompanionWrite = false;
                    OnLobbyChanged(_lobby);
                    if (_lobby == 0 || _lastRoomData == null) return;
                }
                AdvanceMembershipProbe();
                if (_lobby == 0 || _lastRoomData == null) return;
                FlushCompanionWrite(_lastRoomData);
                UpdateAdmissionLimit(_lastRoomData);
                AdvanceGameClock();
                if (_gameState?.Proposal is { } proposal && _gameNow != _lastGameDisplaySecond)
                {
                    _lastGameDisplaySecond = _gameNow;
                    Publish(_lastRoomData, refreshCompanions: false);
                }
                if (_gameState?.Proposal is { } invalid && (!ProposalMatches(_lastRoomData, invalid) || _gameNow >= invalid.ExpiresAt)
                    && _lastRoomData.OwnerId == _transport.LocalSteamId && Now >= _nextGameCleanup)
                {
                    _nextGameCleanup = Now + 2;
                    WriteGame(_lastRoomData, new(checked(_gameState.Revision + 1), _gameState.Game));
                }
                long second = Math.Max(_lastCompanionSecond, _transport.ServerTime);
                if (_companionPlanAvailable && second != _lastCompanionSecond)
                {
                    _lastCompanionSecond = second;
                    Publish(_lastRoomData, refreshCompanions: false);
                }
            }
            catch { DisconnectForCurrentAvailability(); }
        }
    }

    public void SetSuspended(bool suspended)
    {
        _suspended = suspended;
        if (suspended) _invitations.Clear();
        if (suspended && !_disposed) Disconnect();
    }

    private void Disconnect(DisconnectKind kind = DisconnectKind.Terminal)
    {
        if (_lobby != 0) Trace("rooms_disconnected", ("lobby", _lobby), ("reason", kind switch
        {
            DisconnectKind.NetworkLost => "NetworkLost",
            DisconnectKind.SessionDisposed => "SessionDisposed",
            _ => "Terminal"
        }));
        if (_reconnect.IsSourceCurrent(_reconnectSource))
        {
            bool explicitMembershipPending = new[] { _queued, _inFlight }.Any(p => p != null && !p.Cancelled
                && p.Request.RecoveryGeneration == 0 && p.Request.Operation is RoomOperation.Create or RoomOperation.Join);
            if (kind == DisconnectKind.NetworkLost && !_suspended && !_settlementTimedOut
                && !_invitations.HasPending && !explicitMembershipPending
                && _lobby != 0 && _client?.View != null && RoomRules.IsRoomMode(_client.View.GameId))
                _reconnect.Interrupt(_reconnectSource, _lobby);
            else if (kind == DisconnectKind.Terminal)
            {
                if (_reconnect.IsPending) _reconnect.Stop();
                else if (_lobby != 0) _reconnect.Clear();
            }
        }
        if (_queued != null)
            CompleteMembershipFailure(_queued, RoomFailure.Unavailable);
        _queued = null;
        if (_inFlight != null)
        {
            _inFlight.Cancelled = true;
            CompleteMembershipFailure(_inFlight, RoomFailure.Unavailable);
        }
        if (_client?.Arrival is { Committed: false } && !_suspended)
        {
            _client.FailArrival(RoomFailure.Unavailable);
            return;
        }
        // A freshly accepted invitation may outlive a transient platform disconnect.
        // Recovery owns the inbox; unlike an explicit Leave/kick, teardown does not discard it.
        if (_client != null) LeaveRoom(_client);
    }

    private void SafeLeave(ulong lobby)
    {
        Trace("rooms_membership_leave", ("lobby", lobby), ("active_lobby", _lobby));
        try { _transport.Leave(lobby); }
        catch { /* Local teardown must remain safe if Steam has already shut down. */ }
    }

    private void Trace(string name, params (string Key, object Value)[] fields)
    {
        try
        {
            if (_diagnostics == null) return;
            // Fixed string keys survive export obfuscation. Anonymous objects
            // require reflected constructor/property names and fail in Playtest.
            var data = new Dictionary<string, object>();
            foreach (var (key, value) in fields) data[key] = value;
            _diagnostics(name, data);
        }
        catch { /* Diagnostics must never interrupt Steam's shared callback pump. */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Disconnect(DisconnectKind.SessionDisposed);
        _disposed = true;
        // The native callback already arrived for a verification candidate; it
        // will not arrive again to clean this temporary membership on disposal.
        if (_inFlight is { VerificationLobby: not 0, MembershipCleaned: false } candidate)
        {
            candidate.MembershipCleaned = true;
            SafeLeave(candidate.VerificationLobby);
        }
        _transport.LobbyChanged -= OnLobbyChanged;
        _transport.MemberDeparted -= OnMemberDeparted;
        _transport.MemberDeparture -= OnMemberDeparture;
        _transport.ConnectionLost -= OnConnectionLost;
        _transport.ChatReceived -= OnChatReceived;
        _transport.JoinRequested -= OnJoinRequested;
        _inFlight?.Handle?.Dispose();
        _inFlight = null;
        _transport.Dispose();
    }
}
#endif
