using System.Linq;
using Godot;

namespace LuckyDogRise;

public partial class SystemPanelController
{
    private ConfirmOverlayController _participationNotice;
    private LinkTreeRewardEntry _participationTrialEntry;

    private bool UsesSessionParticipationGift(LinkTreeRewardEntry entry)
    {
#if DEBUG
        return entry.IsQualifiedGift && BuildInfo.Channel == BuildChannel.Dev
            && _platformService is not IDebugSteamMockController { IsMockActive: true }
            && _gameData?.IsSteamMockSimulationActive != true;
#else
        return false;
#endif
    }

    private bool HasClaimedParticipationGift(LinkTreeRewardEntry entry) =>
        UsesSessionParticipationGift(entry)
            ? _gameData?.HasSessionParticipationGift(entry.Data.Id) == true
            : entry.State == LinkTreeRewardState.Claimed || _gameData?.HasAppliedLinkTreeReward(entry.Data.Id) == true
                || (_inventoryService?.IsInventoryReady == true && _inventoryService.InventoryItems.Any(item =>
                    item.ItemDefId == entry.Data.SteamReceiptItemDefId && item.Quantity > 0));

    private bool CanShowParticipationGift(LinkTreeRewardEntry entry) =>
        entry.RewardFeedbackPending || entry.RewardFeedbackPlaying || entry.ClaimPending
        || !HasClaimedParticipationGift(entry);

    private bool CanRequestParticipationGift(LinkTreeRewardEntry entry, bool claimed) =>
        _gameData != null && !claimed && !entry.ClaimPending
        && (UsesSessionParticipationGift(entry)
            || _inventoryService?.IsInventoryReady == true);

    private void RefreshParticipationCaption(LinkTreeRewardEntry entry)
    {
        var preview = UsesSessionParticipationGift(entry);
        entry.ParticipationTitle.Text = ResolveLinkTreeTooltip(entry.Data);
        // Gift descriptions share the title key plus this suffix; no extra table field is needed.
        var descriptionKey = entry.Data.TooltipKey + "_Description";
        var description = L10n.Tr(descriptionKey);
        entry.ParticipationSubtitle.Text = description == descriptionKey ? "" : description;
        entry.ParticipationSubtitle.Visible = !string.IsNullOrWhiteSpace(entry.ParticipationSubtitle.Text);
        var action = preview ? L10nKey.BlindBox_TapToClaim : L10nKey.LinkTree_CheckAndClaim;
        if (entry.ClaimPending || IsLinkTreeClaimInventorySyncing(entry))
            action = L10nKey.LinkTree_CheckingParticipation;
        entry.Banner.TooltipText = entry.ParticipationTitle.Text + "\n" + L10n.Tr(action);
    }

    private void OnParticipationGiftPressed(LinkTreeRewardEntry entry)
    {
        if (IsSharedInventoryWritePending() || !CanRequestParticipationGift(entry, HasClaimedParticipationGift(entry)))
            return;
        if (UsesSessionParticipationGift(entry))
        {
            if (!_gameData.TryGrantSessionParticipationGift(entry.Data))
                return;
            MarkLinkTreeEntryClaimed(entry);
            SetupLinkTreeRewardPreview(entry);
            QueueLinkTreeRewardFeedback(entry);
            return;
        }
        ClaimLinkTreeReward(entry);
    }

    private void ShowParticipationClaimNotice(LinkTreeRewardEntry entry, bool noGrantConfirmed)
    {
        if (!entry.IsQualifiedGift || _closingPanel || !entry.Banner.IsVisibleInTree())
            return;
        var title = ResolveLinkTreeTooltip(entry.Data);
        if (noGrantConfirmed && !string.IsNullOrWhiteSpace(entry.Data.PreClaimUrl))
        {
            _participationTrialEntry = entry;
            _participationNotice.ShowConfirm(title, L10n.Tr(L10nKey.LinkTree_DemoNotGranted),
                L10n.Tr(L10nKey.LinkTree_TryDemo), L10n.Tr(L10nKey.Common_Cancel));
            return;
        }
        _participationTrialEntry = null;
        var message = noGrantConfirmed ? L10nKey.LinkTree_ParticipationRequired : L10nKey.LinkTree_RewardsUnavailable;
        _participationNotice.ShowNotice(title, L10n.Tr(message), L10n.Tr(L10nKey.Common_Confirm));
    }

    private void OpenParticipationTrial()
    {
        var entry = _participationTrialEntry;
        _participationTrialEntry = null;
        if (entry != null)
            OpenLinkTreeUrl(entry.Data.Key, entry.Data.PreClaimUrl);
    }
}
