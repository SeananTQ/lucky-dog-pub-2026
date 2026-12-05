#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DataTables;

namespace LuckyDogRise;

internal static class SaveIntegrity
{
    public const int CurrentVersion = 16;
    private const int LegacyUnscopedVersion = 15;

    private static readonly JsonSerializerOptions CanonicalJsonOptions = new()
    {
        WriteIndented = false,
    };

    public static string Sign(SaveProfile profile)
    {
        if (!BuildInfo.TryGetSaveHmacKey(out var key))
            throw new InvalidOperationException("Save HMAC key is unavailable.");

        using var hmac = new HMACSHA256(key);
        return Convert.ToHexString(hmac.ComputeHash(GetCanonicalBytes(profile, includeOwner: true)));
    }

    public static bool Verify(SaveProfile profile)
    {
        if (profile.IntegrityVersion is not (LegacyUnscopedVersion or CurrentVersion)
            || string.IsNullOrWhiteSpace(profile.IntegrityTag)
            || !BuildInfo.TryGetSaveHmacKey(out var key))
            return false;

        byte[] expected;
        try
        {
            expected = Convert.FromHexString(profile.IntegrityTag);
        }
        catch (FormatException)
        {
            return false;
        }

        using var hmac = new HMACSHA256(key);
        var actual = hmac.ComputeHash(GetCanonicalBytes(
            profile,
            includeOwner: profile.IntegrityVersion >= CurrentVersion));
        return expected.Length == actual.Length
            && CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    private static byte[] GetCanonicalBytes(SaveProfile profile, bool includeOwner)
    {
        var canonical = new SaveProfile
        {
            Version = profile.Version,
            IntegrityVersion = profile.IntegrityVersion,
            IntegrityTag = string.Empty,
            OwnerProvider = includeOwner ? profile.OwnerProvider ?? string.Empty : null,
            OwnerAccountId = includeOwner ? profile.OwnerAccountId ?? string.Empty : null,
            Chips = profile.Chips,
            TotalPlaySeconds = profile.TotalPlaySeconds,
            NeedsPokerBasicsGuidance = profile.NeedsPokerBasicsGuidance,
            HasEnteredPokerMode = profile.HasEnteredPokerMode,
            HasOpenedDesktopMenu = profile.HasOpenedDesktopMenu,
            OwnedItemIds = (profile.OwnedItemIds ?? []).OrderBy(id => id).ToList(),
            OwnedItemCounts = SortDictionary(profile.OwnedItemCounts),
            EquippedItemIdsByType = (profile.EquippedItemIdsByType ?? new Dictionary<string, int>())
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
            NewItemIds = (profile.NewItemIds ?? []).OrderBy(id => id).ToList(),
            RecoveredItemCounts = profile.RecoveredItemCounts == null
                ? null
                : SortDictionary(profile.RecoveredItemCounts),
            ExpectedPlatformItemIncreaseCounts = profile.ExpectedPlatformItemIncreaseCounts == null
                ? null
                : SortDictionary(profile.ExpectedPlatformItemIncreaseCounts),
            AppliedLinkTreeRewardIds = (profile.AppliedLinkTreeRewardIds ?? []).OrderBy(id => id).ToList(),
            CollectionEventVictoryRewardClaimedEventIds = CanonicalizeEventIds(
                profile.CollectionEventVictoryRewardClaimedEventIds),
            CollectionEventVictoryCompletedAtUnixSecondsByEvent =
                profile.CollectionEventVictoryCompletedAtUnixSecondsByEvent == null
                    ? null
                    : profile.CollectionEventVictoryCompletedAtUnixSecondsByEvent
                        .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
            CollectionEventFirstDogCallToActionShownEventIds = CanonicalizeEventIds(
                profile.CollectionEventFirstDogCallToActionShownEventIds),
            CollectionEventPendingFirstDogItemIdsByEvent =
                profile.CollectionEventPendingFirstDogItemIdsByEvent == null
                    ? null
                    : profile.CollectionEventPendingFirstDogItemIdsByEvent
                        .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
            WishlistCallToActionLastShownAtUnixSeconds = Math.Max(
                0,
                profile.WishlistCallToActionLastShownAtUnixSeconds),
            WishlistExitCallToActionSuppressed = profile.WishlistExitCallToActionSuppressed,
            WishlistCallToActionPageOpened = profile.WishlistCallToActionPageOpened,
            PurchaseCallToActionVisited = profile.PurchaseCallToActionVisited,
            LinkTreeRewardLedgerInitialized = profile.LinkTreeRewardLedgerInitialized ?? false,
            BlindBoxRuntimeState = CanonicalizeRuntimeState(profile.BlindBoxRuntimeState),
            PendingBlindBoxReward = CanonicalizePendingReward(profile.PendingBlindBoxReward),
            PendingLinkTreeClaim = CanonicalizePendingLinkTreeClaim(profile.PendingLinkTreeClaim),
            PendingBlindBoxCompletionReceiptItemDefId = Math.Max(
                0,
                profile.PendingBlindBoxCompletionReceiptItemDefId),
            LuckyDealBuffState = CanonicalizeLuckyDealBuff(profile.LuckyDealBuffState, includeLuckyDealMode: true),
            RefreshmentRuntimeState = CanonicalizeRefreshmentRuntimeState(profile.RefreshmentRuntimeState),
            CreatedAt = profile.CreatedAt ?? string.Empty,
            UpdatedAt = profile.UpdatedAt ?? string.Empty,
        };

        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(canonical, CanonicalJsonOptions));
    }

    private static LuckyDealBuffState CanonicalizeLuckyDealBuff(
        LuckyDealBuffState? state,
        bool includeLuckyDealMode)
    {
        state ??= new LuckyDealBuffState();
        var luckyDealMode = Enum.IsDefined(state.LuckyDealMode) && state.LuckyDealMode != 0
            ? state.LuckyDealMode
            : ELuckyDealMode.GuidedDraw;
        return new LuckyDealBuffState
        {
            RemainingHands = Math.Max(0, state.RemainingHands),
            TriggerChance = Math.Clamp(state.TriggerChance, 0f, 1f),
            LuckyDealMode = includeLuckyDealMode ? luckyDealMode : 0,
        };
    }

    private static RefreshmentRuntimeState CanonicalizeRefreshmentRuntimeState(RefreshmentRuntimeState? state)
    {
        state ??= new RefreshmentRuntimeState();
        return new RefreshmentRuntimeState
        {
            CurrentItemId = Math.Max(0, state.CurrentItemId),
            Status = Enum.IsDefined(typeof(TableRefreshmentStatus), state.Status)
                ? state.Status
                : TableRefreshmentStatus.Empty,
            BuffSourceItemId = Math.Max(0, state.BuffSourceItemId),
            BuffTotalHands = Math.Max(0, state.BuffTotalHands),
        };
    }

    private static Dictionary<int, int> SortDictionary(Dictionary<int, int>? source)
    {
        return (source ?? new Dictionary<int, int>())
            .OrderBy(pair => pair.Key)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    private static List<string>? CanonicalizeEventIds(IEnumerable<string>? source)
    {
        var normalized = (source ?? [])
            .Where(eventId => !string.IsNullOrWhiteSpace(eventId))
            .Select(eventId => eventId.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(eventId => eventId, StringComparer.Ordinal)
            .ToList();
        return normalized.Count == 0 ? null : normalized;
    }

    private static BlindBoxRuntimeState CanonicalizeRuntimeState(BlindBoxRuntimeState? state)
    {
        state ??= new BlindBoxRuntimeState();
        return new BlindBoxRuntimeState
        {
            RecoveryFallbackScheduleIds = state.RecoveryFallbackScheduleIds?.Distinct().OrderBy(id => id).ToList(),
            SequenceIndex = state.SequenceIndex,
            ScheduleSeconds = state.ScheduleSeconds,
            LastClaimSeconds = state.LastClaimSeconds,
            NextLoopPresentationSeconds = state.NextLoopPresentationSeconds,
            NextLoopTriggerSeconds = state.NextLoopTriggerSeconds,
            LoopStageStarted = state.LoopStageStarted,
            PendingPreparation = CanonicalizePreparation(state.PendingPreparation),
            PreparedReward = CanonicalizePreparedReward(state.PreparedReward),
            LockedPresentation = CanonicalizeLockedPresentation(state.LockedPresentation),
            GeneratorActivation = CanonicalizeGeneratorActivation(state.GeneratorActivation),
            DrawnItemIdsByBlindBoxId = state.DrawnItemIdsByBlindBoxId == null
                ? null
                : state.DrawnItemIdsByBlindBoxId
                    .OrderBy(pair => pair.Key)
                    .ToDictionary(
                        pair => pair.Key,
                        pair => (pair.Value ?? []).Distinct().OrderBy(itemId => itemId).ToList()),
        };
    }

    private static PlaytimeGeneratorActivationState? CanonicalizeGeneratorActivation(
        PlaytimeGeneratorActivationState? state) =>
        state == null ? null : new PlaytimeGeneratorActivationState
        {
            ActivatedAtTotalPlaySecondsByGenerator =
                (state.ActivatedAtTotalPlaySecondsByGenerator ?? new Dictionary<int, double>())
                    .OrderBy(pair => pair.Key)
                    .ToDictionary(pair => pair.Key, pair => pair.Value),
            PendingActivation = CanonicalizeGeneratorActivationPending(state.PendingActivation),
            DeferredReward = CanonicalizePreparedReward(state.DeferredReward),
        };

    private static PendingPlaytimeGeneratorActivation? CanonicalizeGeneratorActivationPending(
        PendingPlaytimeGeneratorActivation? pending) =>
        pending == null ? null : new PendingPlaytimeGeneratorActivation
        {
            RecoverOnConfirmation = pending.RecoverOnConfirmation,
            ScheduleId = pending.ScheduleId,
            BlindBoxId = pending.BlindBoxId,
            GeneratorItemDefId = pending.GeneratorItemDefId,
            SubmittedAtTotalPlaySeconds = pending.SubmittedAtTotalPlaySeconds,
            CallbackCompleted = pending.CallbackCompleted,
            CallbackSucceeded = pending.CallbackSucceeded,
            InventoryQuantitiesBeforeRequest =
                (pending.InventoryQuantitiesBeforeRequest ?? new Dictionary<ulong, uint>())
                    .OrderBy(pair => pair.Key)
                    .ToDictionary(pair => pair.Key, pair => pair.Value),
        };

    private static PendingBlindBoxPreparation? CanonicalizePreparation(PendingBlindBoxPreparation? pending) =>
        pending == null ? null : new PendingBlindBoxPreparation
        {
            RecoverOnConfirmation = pending.RecoverOnConfirmation,
            ScheduleId = pending.ScheduleId,
            BlindBoxId = pending.BlindBoxId,
            GeneratorItemDefId = pending.GeneratorItemDefId,
            Phase = pending.Phase,
            IsLate = pending.IsLate,
            StopRetryAfterFallback = pending.StopRetryAfterFallback,
            SubmittedAtTotalPlaySeconds = pending.SubmittedAtTotalPlaySeconds,
            RetryNotBeforeTotalPlaySeconds = pending.RetryNotBeforeTotalPlaySeconds,
            InventoryQuantitiesBeforeRequest = (pending.InventoryQuantitiesBeforeRequest ?? new Dictionary<ulong, uint>())
                .OrderBy(pair => pair.Key)
                .ToDictionary(pair => pair.Key, pair => pair.Value),
        };

    private static PreparedBlindBoxReward? CanonicalizePreparedReward(PreparedBlindBoxReward? reward) =>
        reward == null ? null : new PreparedBlindBoxReward
        {
            ScheduleId = reward.ScheduleId,
            BlindBoxId = reward.BlindBoxId,
            PlatformInstanceId = reward.PlatformInstanceId,
            SteamItemDefId = reward.SteamItemDefId,
            ItemId = reward.ItemId,
            IsLate = reward.IsLate,
            ConfirmedAtTotalPlaySeconds = reward.ConfirmedAtTotalPlaySeconds,
            FirstMissingAtTotalPlaySeconds = reward.FirstMissingAtTotalPlaySeconds,
            ConsecutiveMissingInventorySnapshots = reward.ConsecutiveMissingInventorySnapshots,
        };

    private static LockedBlindBoxPresentation? CanonicalizeLockedPresentation(LockedBlindBoxPresentation? value) =>
        value == null ? null : new LockedBlindBoxPresentation
        {
            PreserveScheduleOnClaim = value.PreserveScheduleOnClaim,
            ScheduleId = value.ScheduleId,
            BlindBoxId = value.BlindBoxId,
            Kind = value.Kind,
            PreparedPlatformInstanceId = value.PreparedPlatformInstanceId,
        };

    private static PendingBlindBoxReward? CanonicalizePendingReward(PendingBlindBoxReward? pending)
    {
        if (pending == null)
            return null;

        return new PendingBlindBoxReward
        {
            BlindBoxId = pending.BlindBoxId,
            ScheduleId = pending.ScheduleId,
            ItemId = pending.ItemId,
            RevealPathId = pending.RevealPathId,
            RevealStep = pending.RevealStep,
            RewardShown = pending.RewardShown,
            IsPlatformInventoryReward = pending.IsPlatformInventoryReward,
            PlatformInstanceId = pending.PlatformInstanceId,
            CompletesSchedule = pending.CompletesSchedule,
            TotalPlaySeconds = pending.TotalPlaySeconds,
            DebugText = pending.DebugText ?? string.Empty,
        };
    }

    private static PendingLinkTreeClaim? CanonicalizePendingLinkTreeClaim(PendingLinkTreeClaim? pending)
    {
        if (pending == null)
            return null;

        return new PendingLinkTreeClaim
        {
            LinkTreeId = pending.LinkTreeId,
            SteamPromoItemDefId = pending.SteamPromoItemDefId,
            SteamClaimBundleItemDefId = pending.SteamClaimBundleItemDefId,
            SteamReceiptItemDefId = pending.SteamReceiptItemDefId,
        };
    }

}
