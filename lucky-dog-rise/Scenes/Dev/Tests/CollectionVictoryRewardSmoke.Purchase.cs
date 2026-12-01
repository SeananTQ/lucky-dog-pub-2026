#if DEBUG
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace LuckyDogRise;

public partial class CollectionVictoryRewardSmoke
{
    private async Task VerifyPurchaseCallToAction()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var previousChannel = BuildInfo.SelectedDebugGameplayChannel;
        var previousLocale = L10n.CurrentLocale;
        var previousOpen = WishlistCallToAction.OpenUrlOverrideForTesting;
        BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Demo);
        var openCount = 0;
        var openResult = Error.Ok;
        WishlistCallToAction.OpenUrlOverrideForTesting = _ => { openCount++; return openResult; };
        using var data = new GameData();
        SystemPanelController panel = null;
        try
        {
            // Captured from the preceding commit's isolated smoke run, not a player's save.
            var legacyJson = Godot.FileAccess.GetFileAsString(
                "res://Scenes/Dev/Tests/Fixtures/PurchaseCtaLegacyV16.json");
            var legacy = JsonSerializer.Deserialize<SaveProfile>(legacyJson)!;
            Require(!legacyJson.Contains(nameof(SaveProfile.PurchaseCallToActionVisited))
                && legacy.WishlistCallToActionPageOpened && !legacy.PurchaseCallToActionVisited
                && SaveIntegrity.Verify(legacy), "Pre-change V16 signatures must remain valid without a purchase field.");
            legacy.PurchaseCallToActionVisited = true;
            Require(!SaveIntegrity.Verify(legacy), "The new purchase record must be covered by the save signature.");
            legacy.PurchaseCallToActionVisited = false;
            // Model a graduated returning player who already visited the old wishlist page.
            legacy.CollectionEventVictoryRewardClaimedEventIds = [DemoGraduationRewards.EventId];
            legacy.CollectionEventVictoryCompletedAtUnixSecondsByEvent = new() { [DemoGraduationRewards.EventId] = 1700000000 };
            legacy.WishlistExitCallToActionSuppressed = false;
            SaveManager.Save(legacy);
            typeof(GameData).GetField("_saveDataMode", flags)!.SetValue(data, SettingsManager.SaveDataMode.LocalSave);
            typeof(GameData).GetMethod("LoadCollectionEventState", flags)!.Invoke(data, [SaveManager.LoadOrCreateDetailed().Profile]);
            data.Inventory.LoadState(legacy.OwnedItemCounts, legacy.EquippedItemIdsByType, legacy.NewItemIds, emitChanged: false);
            panel = GD.Load<PackedScene>("res://Scenes/App/SystemPanel.tscn").Instantiate<SystemPanelController>();
            AddChild(panel);
            typeof(SystemPanelController).GetField("_gameData", flags)!.SetValue(panel, data);
            typeof(SystemPanelController).GetMethod("ConfigureCollectionEventPage", flags)!.Invoke(panel, null);
            var page = (CollectionEventPageController)typeof(SystemPanelController)
                .GetField("_collectionEventContent", flags)!.GetValue(panel)!;
            var overlay = panel.GetNode<WishlistCallToActionOverlayController>("WishlistCallToActionOverlay");
            var primary = overlay.GetNode<Button>("OverlayPanel/Margin/Content/ButtonColumn/PrimaryButton");
            var secondary = overlay.GetNode<Button>("OverlayPanel/Margin/Content/ButtonColumn/SecondaryButton");
            var suppress = overlay.GetNode<CheckButton>("OverlayPanel/Margin/Content/SuppressExitArea/CheckBox");
            var bubble = page.GetNode<Label>("WishlistCallToActionModule/Balloon/CopyMargins/Message");
            var bubbleButton = page.GetNode<Button>("WishlistCallToActionModule/ModuleHitArea");
            var storeButton = page.GetNode<Button>("WishlistCallToActionModule/WishlistButton");
            var share = page.GetNode<Button>("WishlistCallToActionModule/ShareButton");
            var quitCount = 0;
            panel.QuitAfterWishlistRequested += () => quitCount++;
            void ClearCooldown() => typeof(GameData).GetProperty(nameof(GameData.WishlistCallToActionLastShownAtUnixSeconds))!
                .SetValue(data, 0L);
            void ShowGraduationPrompt() => typeof(SystemPanelController)
                .GetMethod("TryShowCollectionCompletedWishlistCallToAction", flags)!.Invoke(panel, null);

            L10n.SetLocale(L10n.SimplifiedChineseLocale, save: false);
            panel.ShowCollectionEventPage();
            await ToSignal(GetTree().CreateTimer(0.1), SceneTreeTimer.SignalName.Timeout);
            Require(overlay.Visible, "An old wishlist visit must not suppress the new purchase prompt.");
            primary.EmitSignal(Button.SignalName.Pressed);
            Require(openCount == 1 && !data.PurchaseCallToActionVisited && !overlay.Visible,
                "Opening the store alone must not complete the purchase visit.");
            panel.OnGlobalMousePressed(Vector2I.Zero, clickedOutsideInteractiveContent: false);
            Require(!data.PurchaseCallToActionVisited, "Clicks inside game content must not count.");
            panel.OnGlobalMousePressed(Vector2I.Zero, clickedOutsideInteractiveContent: true);
            Require(data.PurchaseCallToActionVisited, "An external click must confirm the pending purchase visit.");
            var saved = SaveManager.LoadOrCreateDetailed().Profile;
            Require(saved.PurchaseCallToActionVisited && saved.WishlistCallToActionPageOpened && SaveIntegrity.Verify(saved),
                "Both independent visits must survive a signed save round trip.");
            ClearCooldown();
            ShowGraduationPrompt();
            Require(!overlay.Visible, "A confirmed purchase visit must stop automatic graduation prompts.");

            // The permanent wishlist bubble stays available and cannot mark purchase as visited.
            data.SetPurchaseCallToActionVisited(false);
            data.SetWishlistCallToActionPageOpened(false);
            bubbleButton.EmitSignal(Button.SignalName.Pressed);
            Require(!data.WishlistCallToActionPageOpened, "Wishlist opening must also wait for an external click.");
            panel.OnGlobalMousePressed(Vector2I.Zero, true);
            Require(data.WishlistCallToActionPageOpened && !data.PurchaseCallToActionVisited
                && bubbleButton.IsVisibleInTree() && storeButton.IsVisibleInTree() && share.IsVisibleInTree(),
                "Wishlist visits must leave purchase state and permanent controls unchanged.");
            openResult = Error.Failed;
            storeButton.EmitSignal(Button.SignalName.Pressed);
            panel.OnGlobalMousePressed(Vector2I.Zero, true);
            Require(!data.PurchaseCallToActionVisited, "Failed Steam and web opens must never confirm a purchase visit.");
            openResult = Error.Ok;
            storeButton.EmitSignal(Button.SignalName.Pressed);
            panel.OnGlobalMousePressed(Vector2I.Zero, true);
            Require(data.PurchaseCallToActionVisited, "The permanent store button must track purchase visits.");

            foreach (var locale in new[] { L10n.SimplifiedChineseLocale, L10n.EnglishLocale })
            {
                L10n.SetLocale(locale, save: false);
                ClearCooldown();
                Require(panel.TryShowWishlistCallToActionForExit(), "Exit prompts ignore visit flags; only suppression/cooldown apply.");
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Require(bubble.Text == L10n.Tr(L10nKey.CollectionEvent_WishlistShyRequest)
                    && storeButton.Text == L10n.Tr(L10nKey.PurchaseCallToAction_StoreButton)
                    && primary.Text == L10n.Tr(L10nKey.PurchaseCallToAction_ExitAndOpenStoreButton)
                    && share.Text == L10n.Tr(L10nKey.CollectionEvent_SaveScreenshot),
                    "Only the permanent speech bubble retains wishlist copy; screenshot remains a screenshot action.");
                var message = overlay.GetNode<Label>("OverlayPanel/Margin/Content/WishlistPrompt/Balloon/CopyMargins/Message");
                Require(message.Text == L10n.Tr(L10nKey.PurchaseCallToAction_Message), "Dialog must use purchase copy.");
                foreach (var line in message.Text.Split('\n'))
                    Require(message.GetThemeFont("font").GetStringSize(line, fontSize: message.GetThemeFontSize("font_size")).X
                        <= message.Size.X + 1, $"Purchase message must fit the existing bubble: {locale}.");
                Require(primary.GetThemeFont("font").GetStringSize(primary.Text, fontSize: primary.GetThemeFontSize("font_size")).X
                    <= primary.Size.X - 12, $"Exit purchase button must fit: {locale}.");
                overlay.HideOverlay();
            }

            ClearCooldown();
            data.SetPurchaseCallToActionVisited(false);
            Require(panel.TryShowWishlistCallToActionForExit(), "Exit prompt should be available.");
            primary.EmitSignal(Button.SignalName.Pressed);
            panel.OnGlobalMousePressed(Vector2I.Zero, true);
            Require(quitCount == 1 && !data.PurchaseCallToActionVisited,
                "Exit opens the store and quits immediately without waiting for or recording a visit.");
            ClearCooldown();
            Require(panel.TryShowWishlistCallToActionForExit(), "Exit prompt can be repeated without suppression.");
            var beforeDirectExit = openCount;
            suppress.ButtonPressed = true;
            secondary.EmitSignal(Button.SignalName.Pressed);
            Require(quitCount == 2 && openCount == beforeDirectExit && data.WishlistExitCallToActionSuppressed,
                "Direct exit must respect the saved no-reminder preference without opening a browser.");
            ClearCooldown();
            Require(!panel.TryShowWishlistCallToActionForExit(), "Suppressed exit prompts must stay suppressed.");
            saved = SaveManager.LoadOrCreateDetailed().Profile;
            Require(saved.WishlistExitCallToActionSuppressed && !saved.PurchaseCallToActionVisited && SaveIntegrity.Verify(saved),
                "Exit suppression must persist independently of the purchase record.");

            // A pending external interaction belongs to this session, not a future load.
            data.BeginStoreVisit(StoreCallToActionPurpose.Purchase, Error.Ok);
            typeof(GameData).GetMethod("LoadCollectionEventState", flags)!.Invoke(data, [saved]);
            panel.OnGlobalMousePressed(Vector2I.Zero, true);
            Require(!data.PurchaseCallToActionVisited, "Reload must discard unconfirmed external visits.");
            Require(WishlistCallToAction.GetWebFallbackUrl(StoreCallToActionPurpose.Purchase).Contains("utm_campaign=demo_purchase")
                && WishlistCallToAction.GetWebFallbackUrl(StoreCallToActionPurpose.Wishlist).Contains("collection_event_wishlist"),
                "Purchase and wishlist browser fallbacks must use separate campaigns.");
            await VerifyDemoRoomPreview(panel, data);
        }
        finally
        {
            panel?.Free();
            data.Free();
            WishlistCallToAction.OpenUrlOverrideForTesting = previousOpen;
            L10n.SetLocale(previousLocale, save: false);
            BuildInfo.ConfigureDebugGameplayChannel(previousChannel);
        }
        GD.Print("[PurchaseCtaSmoke] PASS: old signed saves, independent visits, external clicks, exit/suppression, persistent bubble, screenshot and zh_CN/en layout.");
    }
}
#endif
