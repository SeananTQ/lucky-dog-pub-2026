#if DEBUG
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using DataTables;
using Godot;
using Luban.SimpleJSON;

namespace LuckyDogRise;

// Real panel/claim/ledger code, with in-memory GameData only: no Steam or player saves.
public partial class DemoLinkTreeSmoke : Node
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static object Field(object target, string name) => target.GetType().GetField(name, Members)!.GetValue(target)!;
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, Members)!.SetValue(target, value);
    private static object Call(object target, string name, params object[] args) =>
        target.GetType().GetMethod(name, Members)!.Invoke(target, args)!;
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static GameData NewSandbox()
    {
        var data = new GameData();
        Set(data, "_blindBoxLocalTestMode", true);
        Set(data, "_blindBoxService", new BlindBoxService(data));
        return data;
    }

    // Same engine-side capture path as RoomLab: no desktop capture or real mouse input.
    // Run with rendering enabled and -- --linktree-capture. Headless runs remain logic-only.
    private async Task Capture(string name, Rect2I? region = null)
    {
        if (!OS.GetCmdlineUserArgs().Contains("--linktree-capture")) return;
        Require(DisplayServer.GetName() != "headless", "LinkTree screenshots require rendering");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var folder = ProjectSettings.GlobalizePath("res://../.local-build/linktree-capture");
        System.IO.Directory.CreateDirectory(folder);
        using var image = GetViewport().GetTexture().GetImage();
        using var cropped = region.HasValue ? image.GetRegion(region.Value) : null;
        Require((cropped ?? image).SavePng(System.IO.Path.Combine(folder, name + ".png")) == Error.Ok,
            $"Could not save LinkTree screenshot: {name}");
        GD.Print($"[LinkTreeCapture] {name}");
    }

    public override async void _Ready()
    {
        GameData data = null;
        GameData restored = null;
        SystemPanelController panel = null;
        var previousChannel = BuildInfo.SelectedDebugGameplayChannel;
        try
        {
            VerifySteamResultBoundaries();
            if (OS.GetCmdlineUserArgs().Contains("--linktree-capture"))
                L10n.SetLocale("zh_CN", save: false);
            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Demo);
            data = NewSandbox();
            panel = GD.Load<PackedScene>("res://Scenes/App/SystemPanel.tscn").Instantiate<SystemPanelController>();
            AddChild(panel);
            panel.GameData = data;
            panel.Open();
            Call(panel, "SwitchTab", 1);
            await Frames();
            Require(BuildCapabilities.LinkTree && !BuildCapabilities.SteamInventory, "Demo capabilities incorrect");
            var entries = ((IList)Field(panel, "_linkTreeRewardEntries")).Cast<object>().ToArray();
            Require(entries.Select(entry => ((LinkTree)Field(entry, "Data")).Id).SequenceEqual(new[] { 2002, 2003, 2001, 2004 }),
                "Demo banner list/order incorrect");
            Require(Field(panel, "_linkTreePageState").ToString() == "Ready", "Demo waits for Steam inventory");
            foreach (var entry in entries)
            {
                var banner = (Button)Field(entry, "Banner");
                Require(banner.IsVisibleInTree() && !banner.Disabled, "Demo banner unavailable");
                Require(((TextureRect)Field(entry, "BannerImage")).Texture != null, "Missing banner texture");
                var row = (LinkTree)Field(entry, "Data");
                var before = data.Inventory.GetCount(row.RewardItemId);
                // Simulate the existing successful external-open stage, without opening browsers.
                var stateField = entry.GetType().GetField("State", Members)!;
                stateField.SetValue(entry, Enum.Parse(stateField.FieldType, "OpenedAwaitingReturn"));
                panel.OnGlobalMousePressed(Vector2I.Zero, true);
                Require(Field(entry, "State").ToString() == "ReadyToClaim", "External return not claimable");
                banner.EmitSignal(Button.SignalName.Pressed);
                Require(data.Inventory.GetCount(row.RewardItemId) == before + 1, "Consumable not granted once");
                Require(data.HasAppliedLinkTreeReward(row.Id), "Missing claim ledger");
                Require(Field(entry, "State").ToString() == "Claimed", "Claim UI not settled");
                Require((bool)Field(entry, "RewardFeedbackPlaying"), "Visible reward feedback did not start");
                Call(panel, "ClaimLinkTreeReward", entry);
                Require(data.Inventory.GetCount(row.RewardItemId) == before + 1, "Duplicate reward");
            }
            await ToSignal(GetTree().CreateTimer(2.5), SceneTreeTimer.SignalName.Timeout);
            Require(entries.All(entry => !(bool)Field(entry, "RewardFeedbackPlaying")), "Feedback never completed");

            var profile = new SaveProfile
            {
                AppliedLinkTreeRewardIds = ((HashSet<int>)Field(data, "_appliedLinkTreeRewardIds")).ToList(),
                OwnedItemCounts = data.Inventory.GetOwnedItemCounts(),
            };
            profile = JsonSerializer.Deserialize<SaveProfile>(JsonSerializer.Serialize(profile))!;
            restored = NewSandbox();
            restored.Inventory.LoadState(profile.OwnedItemCounts, profile.EquippedItemIdsByType, profile.NewItemIds, emitChanged: false);
            Call(restored, "LoadBlindBoxState", profile);
            Set(panel, "_gameData", restored);
            Call(panel, "BuildLinkTree");
            Call(panel, "SwitchTab", 1);
            Require(((IList)Field(panel, "_linkTreeRewardEntries")).Cast<object>()
                .All(entry => Field(entry, "State").ToString() == "Claimed"), "Loaded ledger did not restore UI");
            var first = LubanData.Tables.TbLinkTree.GetOrDefault(2001);
            var count = restored.Inventory.GetCount(first.RewardItemId);
            Require(restored.TryApplyDemoLinkTreeRewardOnce(first) && restored.Inventory.GetCount(first.RewardItemId) == count,
                "Restored save allows duplicate claim");
            Call(restored, "LoadBlindBoxState", new SaveProfile());
            Call(panel, "RefreshLinkTreePageFromPlatformState");
            Require(((IList)Field(panel, "_linkTreeRewardEntries")).Cast<object>()
                .All(entry => Field(entry, "State").ToString() == "Unopened"), "Fresh ledger did not reset UI");
            Require(restored.TryApplyDemoLinkTreeRewardOnce(first) && restored.Inventory.GetCount(first.RewardItemId) == count + 1,
                "Fresh save cannot claim again");

            var jsonRows = JSON.Parse(FileAccess.GetFileAsString("res://Data/Json/tblinktree.json")).AsArray;
            var multiJson = JSON.Parse(jsonRows.Children.First(row => row["Id"].AsInt == 2001).ToString());
            multiJson["Id"] = 2998;
            var extra = LubanData.Tables.TbItem.DataList.First(item => item.Id != first.RewardItemId
                && item.ItemType == EItemType.Refreshment && item.AcquisitionType == EAcquisitionType.RefreshmentBlindBox);
            multiJson["RewardType"] = (int)ELinkTreeRewardType.FixedItemList;
            multiJson["RewardItemId"] = 0;
            multiJson["RewardItemIds"].AsArray.Add(first.RewardItemId);
            multiJson["RewardItemIds"].AsArray.Add(extra.Id);
            var multi = new LinkTree(multiJson);
            var ordinaryEntry = ((IList)Field(panel, "_linkTreeRewardEntries"))[0]!;
            Set(ordinaryEntry, "Data", multi);
            Call(panel, "RefreshLinkTreeVisibleEntries");
            var ordinaryBanner = (Button)Field(ordinaryEntry, "Banner");
            Require(ordinaryBanner.Visible, "Ordinary multi-item banner missing");
            var state = Field(ordinaryEntry, "State").GetType();
            Set(ordinaryEntry, "State", Enum.Parse(state, "OpenedAwaitingReturn"));
            panel.OnGlobalMousePressed(Vector2I.Zero, true);
            var previousCounts = multi.FixedRewardItemIds.ToDictionary(id => id, restored.Inventory.GetCount);
            ordinaryBanner.EmitSignal(Button.SignalName.Pressed);
            Require(panel.GetNode<Control>("LinkTreeRewardsOverlay").IsVisibleInTree()
                && restored.TryApplyDemoLinkTreeRewardOnce(multi)
                && previousCounts.All(pair => restored.Inventory.GetCount(pair.Key) == pair.Value + 1),
                "Ordinary Demo LinkTree did not settle every configured item exactly once");
            Call(panel, "ConfirmLinkTreeRewards");
            var chipsJson = JSON.Parse(jsonRows.Children.First(row => row["Id"].AsInt == 2001).ToString());
            chipsJson["Id"] = 2999;
            chipsJson["RewardType"] = 2;
            chipsJson["RewardItemId"] = 0;
            chipsJson["RewardChips"] = 2500;
            var chips = new LinkTree(chipsJson);
            var balance = restored.Chips;
            Require(restored.TryApplyDemoLinkTreeRewardOnce(chips) && restored.Chips == balance + 2500, "Chips not granted");
            Require(restored.TryApplyDemoLinkTreeRewardOnce(chips) && restored.Chips == balance + 2500, "Duplicate chips");
            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Standard);
            Require(!restored.TryApplyDemoLinkTreeRewardOnce(first), "Local rewards escaped Demo");
            Call(panel, "BuildLinkTree");
            Call(panel, "RefreshLinkTreePageFromPlatformState");
            Require(((IList)Field(panel, "_linkTreeRewardEntries")).Cast<object>()
                .All(entry => ((LinkTree)Field(entry, "Data")).BuildChannelMask != EBuildChannelMask.Demo), "Demo rows leaked into standard mode");
            Require(Field(panel, "_linkTreePageState").ToString() == "Unavailable", "Standard mode gained offline rewards");
            await VerifyParticipationGifts(panel, restored, data);
            await VerifySteamMock(DebugSteamScenario.SlowSuccess, 3001);
            await VerifySteamMock(DebugSteamScenario.LinkTreePostClaimSyncDelay, 3001);
            await VerifySteamMock(DebugSteamScenario.LinkTreePostClaimSyncDelay, 3002);
            await VerifySteamMock(DebugSteamScenario.DisconnectRecoverSuccess, 3001);
            await VerifySteamMock(DebugSteamScenario.LinkTreeNoGrant, 3001);
            await VerifySteamMock(DebugSteamScenario.LinkTreeNoGrant, 3002);
            VerifyNoGrantOtherOperations();
            GD.Print("[DemoLinkTreeSmoke] PASS: four banners, return/claim, consumables, chips, feedback, duplicate prevention, save JSON reload, fresh ledger, channel isolation.");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError($"[DemoLinkTreeSmoke] FAIL: {error}");
            GetTree().Quit(1);
        }
        finally
        {
            panel?.Free();
            data?.Free();
            restored?.Free();
            BuildInfo.ConfigureDebugGameplayChannel(previousChannel);
        }
    }

    private async Task Frames()
    {
        for (var i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static (Rect2 Caption, Rect2 Title, Rect2 Description, int TitleLines, int DescriptionLines)
        ReadParticipationCaptionLayout(object entry)
    {
        var caption = (Control)Field(entry, "ParticipationCaption");
        var title = (Label)Field(entry, "ParticipationTitle");
        var description = (Label)Field(entry, "ParticipationSubtitle");
        return (caption.GetRect(), title.GetRect(), description.GetRect(),
            title.GetLineCount(), description.GetLineCount());
    }

    // Optional visual sweep: -- --linktree-capture --linktree-caption-locales.
    // Live language changes must keep the same text layout when the loading overlay appears.
    private async Task VerifyParticipationCaptionLocales(SystemPanelController panel, object[] gifts)
    {
        if (!OS.GetCmdlineUserArgs().Contains("--linktree-caption-locales")) return;
        using var catalog = FileAccess.Open("res://Data/Localization/LocalizationText.csv", FileAccess.ModeFlags.Read);
        var locales = catalog.GetCsvLine().Skip(1).Where(column => !column.StartsWith("_")).ToArray();
        var previousLocale = L10n.CurrentLocale;
        try
        {
            foreach (var locale in locales)
            {
                L10n.SetLocale(locale, save: false);
                foreach (var entry in gifts)
                {
                    Set(entry, "ClaimPending", false);
                    Call(panel, "RefreshLinkTreeRewardEntry", entry);
                }
                await Frames();
                var readyLayouts = gifts.ToDictionary(entry => entry, ReadParticipationCaptionLayout);
                foreach (var busy in new[] { false, true })
                {
                    foreach (var entry in gifts)
                    {
                        Set(entry, "ClaimPending", busy);
                        Call(panel, "RefreshLinkTreeRewardEntry", entry);
                    }
                    await Frames();
                    foreach (var entry in gifts)
                    {
                        var row = (LinkTree)Field(entry, "Data");
                        Require(ReadParticipationCaptionLayout(entry) == readyLayouts[entry],
                            $"{locale}/{row.Id}: loading overlay moved or reflowed the caption");
                        var banner = (Button)Field(entry, "Banner");
                        var title = (Label)Field(entry, "ParticipationTitle");
                        var description = (Label)Field(entry, "ParticipationSubtitle");
                        Require(title.Text != row.TooltipKey && description.Visible
                            && description.Text.Contains("30") && !description.Text.Contains("_Description"),
                            $"{locale}/{row.Id}: missing localized eligibility text");
                        foreach (var label in new[] { title, description })
                        {
                            Require(banner.GetGlobalRect().Grow(1).Encloses(label.GetGlobalRect())
                                && label.GetVisibleLineCount() == label.GetLineCount(),
                                $"{locale}/{row.Id}/busy={busy}: clipped {label.Name}, bounds={label.GetGlobalRect()}, banner={banner.GetGlobalRect()}");
                        }
                    }
                    var rect = panel.GetNode<Control>("Panel").GetGlobalRect();
                    await Capture($"captions-{locale}-{(busy ? "loading" : "ready")}",
                        new Rect2I((Vector2I)rect.Position, (Vector2I)rect.Size));
                }
            }
            GD.Print($"[LinkTreeCaptions] PASS: {locales.Length} locales, both gifts, unchanged caption layout under loading overlays and live language changes.");
        }
        finally
        {
            foreach (var entry in gifts)
            {
                Set(entry, "ClaimPending", false);
                Call(panel, "RefreshLinkTreeRewardEntry", entry);
            }
            L10n.SetLocale(previousLocale, save: false);
        }
    }

    private async Task VerifyParticipationGifts(SystemPanelController panel, GameData data, GameData freshSession)
    {
        var gifts = ((IList)Field(panel, "_linkTreeRewardEntries")).Cast<object>()
            .Where(entry => ((LinkTree)Field(entry, "Data")).Group == ELinkTreeGroup.QualifiedGift).ToArray();
        Require(gifts.Length == 2, "Expected two independent participation gifts");
        var banners = gifts.Select(entry => (Button)Field(entry, "Banner")).ToArray();
        var rows = gifts.Select(entry => (LinkTree)Field(entry, "Data")).ToArray();
        var ordinaryBanners = ((IList)Field(panel, "_linkTreeRewardEntries")).Cast<object>()
            .Where(entry => Field(entry, "Data") is LinkTree { Group: ELinkTreeGroup.ExternalLink } row
                && (row.BuildChannelMask & EBuildChannelMask.Release) != 0)
            .Select(entry => (Button)Field(entry, "Banner")).ToArray();
        var links = (Control)Field(panel, "_externalLinkGroup");
        var qualified = (Control)Field(panel, "_qualifiedGiftGroup");
        var divider = (Control)Field(panel, "_linkTreeDivider");
        Require(rows.Select(row => row.Id).SequenceEqual([3001, 3002])
            && ordinaryBanners.Length > 0 && ordinaryBanners.All(b => b.GetParent() == links)
            && banners.All(b => b.GetParent() == qualified) && banners[0].GetIndex() < banners[1].GetIndex()
            && links.GetIndex() < divider.GetIndex() && divider.GetIndex() < qualified.GetIndex()
            && qualified.Visible && !links.Visible && !divider.Visible, "Gift group layout/order is incorrect");
        Require(new[] { 1012, 1013 }.All(id => LubanData.Tables.TbLinkTree.Get(id) is
            { IsEnabled: false, RewardType: ELinkTreeRewardType.None, SteamClaimBundleItemDefId: 0, SteamReceiptItemDefId: 0 }),
            "Retired link IDs must have no reward");
        foreach (var banner in banners)
        {
            Require(banner.IsVisibleInTree() && !banner.Disabled, "Dev gift not claimable");
            Require(banner.GetNode<TextureRect>("BannerImage").Texture != null, "Temporary gift banner missing");
        }
        await VerifyParticipationCaptionLocales(panel, gifts);
        HashSet<int> expected = [
            2035, 13001, 1008, 1011, 1013, 2003, 2009, 2013, 2022,
            2029, 2032, 5004, 6006, 6008, 7008, 8005, 8012,
        ];
        Require(rows[0].FixedRewardItemIds.Count() == expected.Count
            && expected.SetEquals(rows[0].FixedRewardItemIds),
            "Demo gift must contain the classic cap, champagne bottle and the other 15 outfits");
        Require(rows[1].RewardType == ELinkTreeRewardType.FixedItem && rows[1].RewardItemId == 13002,
            "Playtest gift must contain the pioneer wrench");
        var before = expected.ToDictionary(id => id, data.Inventory.GetCount);
        var modal = panel.GetNode<Control>("LinkTreeRewardsOverlay");
        var scroll = modal.GetNode<ScrollContainer>("OverlayPanel/Margin/Content/ItemsPanel/ItemsScroll");
        var grid = scroll.GetNode<GridContainer>("ItemGrid");
        var confirm = modal.GetNode<Button>("OverlayPanel/Margin/Content/ConfirmButton");
        banners[0].EmitSignal(Button.SignalName.Pressed);
        banners[0].EmitSignal(Button.SignalName.Pressed);
        await Frames();
        Require(modal.IsVisibleInTree() && confirm.IsVisibleInTree()
            && modal.GetNode<Label>("OverlayPanel/Margin/Content/Title").Text.Contains(expected.Count.ToString()),
            "Multi-item dialog missing or reward count incorrect");
        Require(modal.HasFocus() && !confirm.HasFocus(), "Reward dialog preselected its confirm button");
        var cells = grid.GetChildren().Cast<ItemCellController>().ToArray();
        Require(cells.Select(cell => cell.ItemId).SequenceEqual(rows[0].FixedRewardItemIds)
            && cells.All(cell => cell.GetNode<TextureRect>("Content/IconRect").Texture != null),
            "Reward grid has missing, duplicate, or misordered icons");
        await Capture("preview-demo-rewards-top");
        var bar = scroll.GetVScrollBar();
        Require(bar.Page > 0 && bar.MaxValue > bar.Page, "All rows must be accessible via a vertical scrollbar");
        var pointer = scroll.GetGlobalRect().GetCenter();
        var viewport = panel.GetViewport();
        viewport.PushInput(new InputEventMouseMotion { Position = pointer, GlobalPosition = pointer }, true);
        viewport.PushInput(new InputEventMouseButton
        {
            Position = pointer, GlobalPosition = pointer, ButtonIndex = MouseButton.WheelDown, Pressed = true,
        }, true);
        await Frames();
        Require(scroll.ScrollVertical > 0, "Mouse wheel over the reward icons did not scroll the dialog");
        scroll.ScrollVertical = (int)bar.MaxValue;
        await Frames();
        Require(scroll.ScrollVertical > 0 && scroll.GetGlobalRect().HasPoint(cells[^1].GetGlobalRect().GetCenter()),
            "Last reward cannot be scrolled into view");
        await Capture("preview-demo-rewards-bottom");
        panel.CloseImmediate();
        Require(!modal.Visible, "Closing the panel left a modal behind");
        panel.Open();
        await Frames();
        Require(modal.Visible && scroll.ScrollVertical == 0, "Reward summary lost on reopen");
        Require(modal.HasFocus() && !confirm.HasFocus(), "Reopening the dialog preselected the confirm button");
        await Capture("preview-demo-rewards-reopened");
        void PressKey(Key key)
        {
            viewport.PushInput(new InputEventKey { Keycode = key, Pressed = true }, true);
            viewport.PushInput(new InputEventKey { Keycode = key, Pressed = false }, true);
        }
        PressKey(Key.Enter);
        Require(modal.Visible, "Enter confirmed the reward before selecting the button");
        PressKey(Key.Tab);
        Require(confirm.HasFocus(), "Tab did not select the confirm button");
        PressKey(Key.Enter);
        banners[0].EmitSignal(Button.SignalName.Pressed);
        Require(!modal.Visible && !banners[0].Visible && banners[1].Visible
            && expected.All(id => data.Inventory.GetCount(id) == before[id] + 1),
            $"Demo confirmation did not settle all {expected.Count} distinct items once");
        var singleCount = data.Inventory.GetCount(rows[1].RewardItemId);
        banners[1].EmitSignal(Button.SignalName.Pressed);
        banners[1].EmitSignal(Button.SignalName.Pressed);
        Require(!modal.Visible && ((Control)Field(gifts[1], "RewardVisualRoot")).Visible
            && data.Inventory.GetCount(rows[1].RewardItemId) == singleCount + 1, "Single gift feedback or count incorrect");
        Require(rows.All(row => !data.HasAppliedLinkTreeReward(row.Id)), "Session gift persisted a claim receipt");
        await ToSignal(GetTree().CreateTimer(1.3), SceneTreeTimer.SignalName.Timeout);
        Require(banners.All(b => !b.Visible) && !qualified.Visible && !divider.Visible, "Empty gift group stayed visible");
        Set(panel, "_gameData", freshSession);
        Call(panel, "BuildLinkTree");
        Call(panel, "RefreshLinkTreePageFromPlatformState");
        gifts = ((IList)Field(panel, "_linkTreeRewardEntries")).Cast<object>()
            .Where(entry => ((LinkTree)Field(entry, "Data")).Group == ELinkTreeGroup.QualifiedGift).ToArray();
        banners = gifts.Select(entry => (Button)Field(entry, "Banner")).ToArray();
        Require(banners.All(b => b.Visible && !b.Disabled), "Fresh session did not restore test gifts");

        var query = new GiftInventory();
        Set(panel, "_inventoryService", query);
        Set(panel, "_recoverablePlatformService", query);
        query.ConnectionStateChanged += state => Call(panel, "OnPlatformConnectionStateChanged", state);
        var statusCenter = (Control)Field(panel, "_linkTreeStatusCenter");
        void RequirePageLoading()
        {
            Require(statusCenter.IsVisibleInTree() && ((IList)Field(panel, "_linkTreeRewardEntries")).Cast<object>()
                .All(entry => !((Button)Field(entry, "Banner")).IsVisibleInTree()),
                "Page-level Steam loading must hide every banner, including the Playtest gift");
        }
        Set(freshSession, "_steamMockSimulationActive", true);
        Set(freshSession, "_saveDataMode", SettingsManager.SaveDataMode.LocalSave);
        var isolatedProgress = new PlayerProgress(AccountStorageContext.ForDevelopment("linktree-smoke"));
        typeof(GameData).GetProperty(nameof(GameData.PlayerProgress))!.SetValue(freshSession, isolatedProgress);
        Call(panel, "RefreshLinkTreePageFromPlatformState");
        RequirePageLoading();
        query.SetReady(true);
        var retiredReceipt = new PlatformInventoryItem(119, 501012, 1);
        query.InventoryItems = [retiredReceipt];
        Call(panel, "OnPlatformInventorySnapshotChanged", new PlatformInventorySnapshot(
            true, "retired Playtest-build receipt", new HashSet<int> { retiredReceipt.ItemDefId }, [retiredReceipt]));
        Require(!statusCenter.Visible && banners.All(button => button.IsVisibleInTree() && !button.Disabled
            && button.TooltipText.Contains(L10n.Tr(L10nKey.LinkTree_CheckAndClaim))), "Unclaimed gifts must allow a Steam check");
        var notice = (ConfirmOverlayController)Field(panel, "_participationNotice");
        var beforePlaytest = freshSession.Inventory.GetCount(rows[1].RewardItemId);
        banners[0].EmitSignal(Button.SignalName.Pressed);
        banners[0].EmitSignal(Button.SignalName.Pressed);
        banners[1].EmitSignal(Button.SignalName.Pressed);
        Require(!statusCenter.Visible && ((Control)Field(gifts[0], "LoadingIndicator")).IsVisibleInTree()
            && banners[1].IsVisibleInTree() && !((Control)Field(gifts[1], "LoadingIndicator")).IsVisibleInTree(),
            "Only the initiating banner should show loading while Steam processes the claim");
        Require(query.Requests.SequenceEqual([(rows[0].SteamClaimBundleItemDefId, rows[0].SteamReceiptItemDefId)])
            && freshSession.PendingLinkTreeClaim?.LinkTreeId == rows[0].Id, "Duplicate or competing Steam claim accepted");
        Call(panel, "OnPlatformPromoItemGrantCompleted", new PlatformPromoItemGrantResult(
            rows[0].SteamClaimBundleItemDefId, rows[0].SteamReceiptItemDefId, true, false, "verified no grant", []));
        Require(notice.Visible && Field(panel, "_participationTrialEntry") == gifts[0] && !modal.Visible
            && freshSession.PendingLinkTreeClaim == null && !freshSession.HasAppliedLinkTreeReward(rows[0].Id),
            "Empty result should offer Demo and leave the gift available");
        await Frames();
        await Capture("stub-demo-no-grant-notice");
        Call(panel, "SuspendLinkTreeRewards");
        banners[0].EmitSignal(Button.SignalName.Pressed);
        Call(panel, "OnPlatformPromoItemGrantCompleted", new PlatformPromoItemGrantResult(
            rows[0].SteamClaimBundleItemDefId, rows[0].SteamReceiptItemDefId, false, false, "transport failure", []));
        Require(notice.Visible && Field(panel, "_participationTrialEntry") == null && query.Requests.Count == 2
            && freshSession.PendingLinkTreeClaim?.LinkTreeId == rows[0].Id,
            "Network failure lost the unresolved claim or suggested that Steam denied eligibility");
        await Frames();
        await Capture("stub-demo-request-failed-notice");
        Call(panel, "SuspendLinkTreeRewards");
        banners[0].EmitSignal(Button.SignalName.Pressed);
        Require(query.Requests.Count == 2, "Retried an unresolved Steam claim before inventory reconciliation");
        query.SetReady(true);
        Call(panel, "OnPlatformInventorySnapshotChanged", new PlatformInventorySnapshot(
            true, "verified empty inventory", new HashSet<int>(), []));
        Require(freshSession.PendingLinkTreeClaim == null && !banners[0].Disabled, "Empty trusted snapshot did not unlock retry");
        banners[1].EmitSignal(Button.SignalName.Pressed);
        Require(query.Requests.Last() == (rows[1].SteamClaimBundleItemDefId, rows[1].SteamReceiptItemDefId)
            && beforePlaytest == freshSession.Inventory.GetCount(rows[1].RewardItemId), "Click granted a local Playtest outfit");
        var playtestResult = new PlatformInventoryItem[] {
            new(1234, rows[1].SteamReceiptItemDefId, 1),
            new(1235, LubanData.Tables.TbItem.Get(rows[1].RewardItemId).SteamItemDefId, 1),
        };
        Call(panel, "OnPlatformPromoItemGrantCompleted", new PlatformPromoItemGrantResult(
            rows[1].SteamClaimBundleItemDefId, rows[1].SteamReceiptItemDefId, true, true, "Steam grant", playtestResult));
        Require(!statusCenter.Visible && banners[1].IsVisibleInTree() && banners[1].Disabled
            && ((Control)Field(gifts[1], "LoadingIndicator")).IsVisibleInTree(),
            "Normal claim synchronization replaced its inline wait with full-page loading");
        Require((bool)Field(gifts[1], "RewardFeedbackPending") && !(bool)Field(gifts[1], "RewardFeedbackPlaying"),
            "Playtest animation started during inventory synchronization");
        query.RequireInventoryRevalidation("injected inventory read failure after the grant");
        RequirePageLoading();
        Require((bool)Field(gifts[1], "RewardFeedbackPending") && !(bool)Field(gifts[1], "RewardFeedbackPlaying"),
            "Inventory revalidation lost or prematurely played confirmed reward feedback");
        query.SetReady(true);
        Require(freshSession.HasAppliedLinkTreeReward(rows[1].Id) && !modal.Visible
            && ((Control)Field(gifts[1], "RewardVisualRoot")).Visible, "Confirmed Playtest claim did not show single-item feedback");
        await ToSignal(GetTree().CreateTimer(1.3), SceneTreeTimer.SignalName.Timeout);
        Call(panel, "OnPlatformPromoItemGrantCompleted", new PlatformPromoItemGrantResult(
            rows[1].SteamClaimBundleItemDefId, rows[1].SteamReceiptItemDefId, true, true,
            "duplicate callback with the same instances", playtestResult));
        var inventoryBeforeDuplicate = query.InventoryItems;
        query.InventoryItems = playtestResult;
        Call(panel, "OnPlatformInventorySnapshotChanged", new PlatformInventorySnapshot(
            true, "repeated complete inventory", playtestResult.Select(item => item.ItemDefId).ToHashSet(), playtestResult));
        Require(freshSession.Inventory.GetCount(rows[1].RewardItemId) == beforePlaytest
            && !(bool)Field(gifts[1], "RewardFeedbackPending") && !(bool)Field(gifts[1], "RewardFeedbackPlaying"),
            "Duplicate callback or inventory replayed feedback or fabricated an outfit");
        query.InventoryItems = inventoryBeforeDuplicate;
        banners[1].EmitSignal(Button.SignalName.Pressed);
        Require(query.Requests.Count == 3 && !banners[1].Visible, "Confirmed participation gift was claimable twice");

        // A new account-local ledger on either shipped channel must recover past Steam receipts silently.
        Set(panel, "_gameData", data);
        Set(data, "_steamMockSimulationActive", true);
        Call(panel, "BuildLinkTree");
        Call(panel, "RefreshLinkTreePagePresentation");
        gifts = ((IList)Field(panel, "_linkTreeRewardEntries")).Cast<object>()
            .Where(entry => ((LinkTree)Field(entry, "Data")).Group == ELinkTreeGroup.QualifiedGift).ToArray();
        banners = gifts.Select(entry => (Button)Field(entry, "Banner")).ToArray();
        Require(banners.All(b => b.Visible), "Test claims blocked Release eligibility");
        var receipt = new PlatformInventoryItem(123, rows[0].SteamReceiptItemDefId, 1);
        query.InventoryItems = [receipt];
        Call(panel, "OnPlatformInventorySnapshotChanged", new PlatformInventorySnapshot(
            true, "test receipt", new HashSet<int> { receipt.ItemDefId }, [receipt]));
        Require(!banners[0].Visible && banners[1].Visible && !(bool)Field(gifts[0], "RewardFeedbackPending"),
            "Release failed to restore the individual receipt without replaying feedback");
        var inFlight = NewSandbox();
        try
        {
            var gift = rows[0];
            Set(inFlight, "_steamMockSimulationActive", true);
            Call(inFlight, "LoadBlindBoxState", new SaveProfile
            {
                PendingLinkTreeClaim = new PendingLinkTreeClaim
                {
                    LinkTreeId = gift.Id, SteamClaimBundleItemDefId = gift.SteamClaimBundleItemDefId,
                    SteamReceiptItemDefId = gift.SteamReceiptItemDefId,
                },
            });
            Set(panel, "_gameData", inFlight);
            Call(panel, "BuildLinkTree");
            var currentBanners = ((IList)Field(panel, "_linkTreeRewardEntries")).Cast<object>()
                .ToDictionary(entry => ((LinkTree)Field(entry, "Data")).Id, entry => (Button)Field(entry, "Banner"));
            var complete = gift.FixedRewardItemIds.Select(id => new PlatformInventoryItem(
                (ulong)id, LubanData.Tables.TbItem.Get(id).SteamItemDefId, 1)).Prepend(receipt).ToArray();
            var partial = complete.SkipLast(1).ToArray();
            Call(panel, "OnPlatformPromoItemGrantCompleted", new PlatformPromoItemGrantResult(
                gift.SteamClaimBundleItemDefId, receipt.ItemDefId, true, true, "partial bundle", partial));
            void Sync(PlatformInventoryItem[] items)
            {
                query.InventoryItems = items;
                Call(panel, "OnPlatformInventorySnapshotChanged", new PlatformInventorySnapshot(
                    true, "test bundle", items.Select(item => item.ItemDefId).ToHashSet(), items));
            }
            Sync(partial);
            Require(inFlight.PendingLinkTreeClaim != null && !modal.Visible, "Partial Steam reward shown as complete");
            Sync(complete);
            Require(!statusCenter.Visible && currentBanners[gift.Id].IsVisibleInTree()
                && currentBanners[gift.Id].Disabled,
                "Delayed Demo synchronization must keep its Banner visible and locked");
            Require(!modal.Visible, "Demo reward dialog started before inventory synchronization completed");
            query.SetReady(true);
            Require(modal.Visible && grid.GetChildCount() == expected.Count && inFlight.PendingLinkTreeClaim == null,
                "Complete Steam bundle did not display all rewards");
            confirm.EmitSignal(Button.SignalName.Pressed);
            Sync(complete);
            Require(!modal.Visible && inFlight.HasAppliedLinkTreeReward(gift.Id)
                && !currentBanners[gift.Id].IsVisibleInTree() && currentBanners[rows[1].Id].IsVisibleInTree(),
                "After the Demo dialog only the unclaimed Playtest gift should return");
        }
        finally
        {
            Set(panel, "_gameData", freshSession);
            inFlight.Free();
        }
        GD.Print($"[ParticipationGifts] PASS: Dev preview, Steam claim on click, empty result, transport recovery, confirmed rewards, scrollable {expected.Count}-item gift, single Playtest animation and historical receipts.");
    }

    private async Task VerifySteamMock(DebugSteamScenario scenario, int giftId)
    {
        using var platform = GamePlatformServiceFactory.Create(new DebugLaunchSelection(DebugRuntimeEnvironment.SteamMock, scenario));
        var mock = (IDebugSteamMockController)platform;
        var inventory = (IPlatformInventoryService)platform;
        var data = NewSandbox();
        var panel = GD.Load<PackedScene>("res://Scenes/App/SystemPanel.tscn").Instantiate<SystemPanelController>();
        var mockPanel = GD.Load<PackedScene>("res://Scenes/Dev/Debug/SteamMockPanel.tscn").Instantiate<SteamMockPanelController>();
        try
        {
            Set(data, "_saveDataMode", SettingsManager.SaveDataMode.LocalSave);
            typeof(GameData).GetProperty(nameof(GameData.PlayerProgress))!.SetValue(data,
                new PlayerProgress(AccountStorageContext.ForDevelopment("linktree-smoke")));
            // Keep test progress read-only without emitting the production account-conflict error.
            Set(data.PlayerProgress, "_writesFrozen", true);
            data.Inventory.LoadState(LubanData.Tables.TbItem.DataList
                    .Where(item => item.AcquisitionType == EAcquisitionType.Initial)
                    .ToDictionary(item => item.Id, _ => 1),
                new Dictionary<string, int>(), [], emitChanged: false);
            Set(data, "_blindBoxLocalTestMode", false);
            Set(data, "_platformInventoryService", inventory);
            Require(data.SetSteamMockSimulationActive(true), "Could not initialize the repeatable Mock sandbox");
            AddChild(panel);
            panel.GameData = data;
            panel.PlatformService = platform;
            panel.SetSteamMockActive(true);
            AddChild(mockPanel);
            mockPanel.Bind(platform, data);
            mockPanel.SimulationReset += panel.ResetSteamMockLinkTreeState;
            var advance = (Button)Field(mockPanel, "_advanceButton");
            var scenarios = (OptionButton)Field(mockPanel, "_scenarioOption");
            Require(Enumerable.Range(0, scenarios.ItemCount)
                .Any(i => scenarios.GetItemId(i) == (int)DebugSteamScenario.LinkTreeNoGrant),
                "Top Mock panel is missing the no-grant option");
            panel.Open();
            Call(panel, "SwitchTab", 1);
            await Frames();
            var entries = ((IList)Field(panel, "_linkTreeRewardEntries")).Cast<object>().ToArray();
            var entry = entries.Single(e => ((LinkTree)Field(e, "Data")).Id == giftId);
            var row = (LinkTree)Field(entry, "Data");
            var button = (Button)Field(entry, "Banner");
            var divider = (Control)Field(panel, "_linkTreeDivider");
            var center = (Control)Field(panel, "_linkTreeStatusCenter");
            var scroll = (ScrollContainer)Field(panel, "_panelScroll");
            var overlay = panel.GetNode<Control>("LinkTreeRewardsOverlay");
            var initialCounts = row.FixedRewardItemIds.ToDictionary(id => id, data.Inventory.GetCount);
            var promoResults = new List<PlatformPromoItemGrantResult>();
            inventory.PromoItemGrantCompleted += promoResults.Add;
            scroll.EnsureControlVisible(button);
            await Frames();
            Require(divider.IsVisibleInTree() && button.IsVisibleInTree() && !button.Disabled,
                $"{scenario}: missing initial groups");
            var readyCaptionLayout = ReadParticipationCaptionLayout(entry);
            void CheckCaptionLayout() => Require(ReadParticipationCaptionLayout(entry) == readyCaptionLayout,
                $"{scenario}/{giftId}: loading or reward overlay moved or reflowed the caption");
            var panelRect = panel.GetNode<Control>("Panel").GetGlobalRect();
            var captureRegion = new Rect2I((Vector2I)panelRect.Position, (Vector2I)panelRect.Size);
            await Capture($"mock-{scenario}-{giftId}-ready", captureRegion);
            var visible = entries.Where(e => ((Control)Field(e, "Banner")).IsVisibleInTree()).ToArray();
            button.EmitSignal(Button.SignalName.Pressed);
            Require(inventory.IsPromoGrantPending && data.PendingLinkTreeClaim?.LinkTreeId == giftId
                && mock.Snapshot.Phase == DebugSteamPhase.PromoGrantWaiting && !center.Visible
                && visible.All(e => ((Button)Field(e, "Banner")).Disabled && ((Control)Field(e, "BannerImage")).Modulate.R < 1f)
                && visible.Where(e => ((Control)Field(e, "LoadingIndicator")).IsVisibleInTree()).SequenceEqual([entry]),
                $"{scenario}: missing shared dimming, single spinner or pending Steam transaction");
            await Frames();
            CheckCaptionLayout();
            await Capture($"mock-{scenario}-{giftId}-request", captureRegion);

            if (scenario == DebugSteamScenario.LinkTreeNoGrant)
            {
                var notice = (ConfirmOverlayController)Field(panel, "_participationNotice");
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    if (attempt == 0)
                    {
                        await ToSignal(GetTree().CreateTimer(0.15), SceneTreeTimer.SignalName.Timeout);
                        platform.RunCallbacks();
                    }
                    else
                    {
                        button.EmitSignal(Button.SignalName.Pressed);
                        Require(!advance.Disabled, "Cannot manually finish the no-grant request");
                        advance.EmitSignal(Button.SignalName.Pressed);
                    }
                    await Frames();
                    Require(promoResults.Count == attempt + 1 && promoResults[^1] is
                        { Succeeded: true, ReceiptOwned: false, ChangedItems.Count: 0 }
                        && inventory.IsInventoryReady && !mock.Snapshot.HasPendingTransaction
                        && inventory.InventoryItems.Count == 0 && data.PendingLinkTreeClaim == null
                        && !data.HasAppliedLinkTreeReward(giftId) && !data.HasSessionParticipationGift(giftId)
                        && initialCounts.All(pair => data.Inventory.GetCount(pair.Key) == pair.Value)
                        && notice.IsVisibleInTree() && !overlay.Visible && !center.Visible
                        && button.IsVisibleInTree() && !button.Disabled
                        && !(bool)Field(entry, "RewardFeedbackPlaying"),
                        $"No-grant {giftId}: request was not settled cleanly without awarding anything");
                    var isDemo = !string.IsNullOrWhiteSpace(row.PreClaimUrl);
                    Require(((Label)Field(notice, "_messageLabel")).Text == L10n.Tr(isDemo
                            ? L10nKey.LinkTree_DemoNotGranted : L10nKey.LinkTree_ParticipationRequired)
                        && (Field(panel, "_participationTrialEntry") == entry) == isDemo,
                        $"No-grant {giftId}: wrong participation notice");
                    await Capture($"mock-{scenario}-{giftId}-notice-{attempt + 1}");
                    ((Button)Field(notice, isDemo ? "_cancelButton" : "_confirmButton"))
                        .EmitSignal(Button.SignalName.Pressed);
                    Require(!notice.Visible, "No-grant notice did not close");
                }
                // A real scenario selection resets both the sandbox and its claim UI.
                var successIndex = Enumerable.Range(0, scenarios.ItemCount)
                    .Single(i => scenarios.GetItemId(i) == (int)DebugSteamScenario.NormalSuccess);
                Require(!scenarios.Disabled, "No-grant result left scenario selection locked");
                scenarios.Select(successIndex);
                scenarios.EmitSignal(OptionButton.SignalName.ItemSelected, (long)successIndex);
                button.EmitSignal(Button.SignalName.Pressed);
                advance.EmitSignal(Button.SignalName.Pressed);
                await Frames();
                Require(data.HasAppliedLinkTreeReward(giftId) && data.PendingLinkTreeClaim == null
                    && inventory.InventoryItems.Any(item => item.ItemDefId == row.SteamReceiptItemDefId)
                    && initialCounts.All(pair => data.Inventory.GetCount(pair.Key) == pair.Value + 1),
                    $"No-grant {giftId}: switching to success did not allow the same gift to be claimed");
                GD.Print($"[LinkTreeMock] PASS {scenario} {giftId}: automatic/manual empty results, repeat, then success.");
                return;
            }

            void CheckFullPage()
            {
                Require(center.IsVisibleInTree() && !divider.IsVisibleInTree() && !overlay.Visible
                    && entries.All(e => !((Control)Field(e, "Banner")).IsVisibleInTree()), $"{scenario}: page loading leaked content");
            }
            if (scenario == DebugSteamScenario.DisconnectRecoverSuccess)
            {
                mock.AdvancePhase();
                Require(mock.Snapshot.Phase == DebugSteamPhase.Unavailable && data.PendingLinkTreeClaim != null,
                    "Disconnect discarded the pending claim");
                CheckFullPage();
                await Capture($"mock-{scenario}-{giftId}-disconnected");
                mock.AdvancePhase();
                CheckFullPage();
                mock.AdvancePhase();
            }
            else
            {
                await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
                platform.RunCallbacks();
                if (scenario == DebugSteamScenario.LinkTreePostClaimSyncDelay)
                {
                    Require(!center.Visible && divider.IsVisibleInTree() && !overlay.Visible
                        && visible.All(e => ((Button)Field(e, "Banner")).IsVisibleInTree()
                            && ((Button)Field(e, "Banner")).Disabled
                            && Mathf.IsEqualApprox(((TextureRect)Field(e, "BannerImage")).Modulate.R, 0.4f))
                        && ((Control)Field(entry, "LoadingIndicator")).IsVisibleInTree()
                        && entries.Where(e => e != entry).All(e => !((Control)Field(e, "LoadingIndicator")).Visible)
                        && (bool)Field(entry, "RewardFeedbackPending") && !(bool)Field(entry, "RewardFeedbackPlaying")
                        && !inventory.IsInventoryReady,
                        "Post-claim synchronization must keep only the claiming Banner spinning and defer feedback");
                    Require(mock.Snapshot.HasPendingTransaction && !advance.Disabled
                        && advance.Text == "完成库存复查" && scenarios.Disabled
                        && !mock.TrySelectScenario(DebugSteamScenario.NormalSuccess, out _),
                        "Post-claim synchronization was not exposed as a pending operation");
                    CheckCaptionLayout();
                    await Capture($"mock-{scenario}-{giftId}-inventory-sync", captureRegion);
                }
                else
                    Require(inventory.IsPromoGrantPending && !overlay.Visible, "Slow request completed early");
                await ToSignal(GetTree().CreateTimer(3.15), SceneTreeTimer.SignalName.Timeout);
                platform.RunCallbacks();
            }
            await Frames();
            Require(!center.Visible && data.HasAppliedLinkTreeReward(giftId) && data.PendingLinkTreeClaim == null
                && !data.HasSessionParticipationGift(giftId)
                && inventory.InventoryItems.Any(item => item.ItemDefId == row.SteamReceiptItemDefId)
                && row.FixedRewardItemIds.All(id => inventory.InventoryItems.Any(item =>
                    item.ItemDefId == LubanData.Tables.TbItem.Get(id).SteamItemDefId)), $"{scenario}: incomplete Steam grant");
            if (giftId == 3001)
            {
                Require(overlay.IsVisibleInTree(), $"{scenario}: multi-item dialog missing");
                await Capture($"mock-{scenario}-{giftId}-rewards");
                Call(panel, "ConfirmLinkTreeRewards");
            }
            else
            {
                Require(((Control)Field(entry, "RewardVisualRoot")).IsVisibleInTree()
                    && scroll.GetGlobalRect().HasPoint(button.GetGlobalRect().GetCenter()),
                    $"Single reward visibility={button.IsVisibleInTree()}, playing={Field(entry, "RewardFeedbackPlaying")}, " +
                    $"button={button.GetGlobalRect()}, viewport={scroll.GetGlobalRect()}, scroll={scroll.ScrollVertical}/{scroll.GetVScrollBar().MaxValue}");
                CheckCaptionLayout();
                await Capture($"mock-{scenario}-{giftId}-animation-enter", captureRegion);
                await ToSignal(GetTree().CreateTimer(0.22), SceneTreeTimer.SignalName.Timeout);
                CheckCaptionLayout();
                await Capture($"mock-{scenario}-{giftId}-animation-hold", captureRegion);
                await ToSignal(GetTree().CreateTimer(0.43), SceneTreeTimer.SignalName.Timeout);
                CheckCaptionLayout();
                await Capture($"mock-{scenario}-{giftId}-animation-exit", captureRegion);
                await ToSignal(GetTree().CreateTimer(0.65), SceneTreeTimer.SignalName.Timeout);
            }
            Require(!button.Visible && divider.Visible, $"{scenario}: claiming one hid the other gift or divider");
            await Frames();
            await Capture($"mock-{scenario}-{giftId}-settled");
            // Exercise the same sandbox + panel reset used by the top Steam Mock panel.
            // GameData stays outside the tree, so no real-save lifecycle runs in this test.
            ((Button)Field(mockPanel, "_resetButton")).EmitSignal(Button.SignalName.Pressed);
            await Frames();
            Require(button.IsVisibleInTree() && !button.Disabled && data.PendingLinkTreeClaim == null
                && !data.HasAppliedLinkTreeReward(giftId)
                && inventory.InventoryItems.All(item => item.ItemDefId != row.SteamReceiptItemDefId),
                $"{scenario}: reset retained the gift receipt or claim state");
            var countsBeforeRepeat = row.FixedRewardItemIds.ToDictionary(id => id, data.Inventory.GetCount);
            button.EmitSignal(Button.SignalName.Pressed);
            for (var step = 0; step < 4
                && (!data.HasAppliedLinkTreeReward(giftId) || !inventory.IsInventoryReady); step++)
            {
                Require(!advance.Disabled, $"{scenario}: manual advance is disabled during a pending operation");
                advance.EmitSignal(Button.SignalName.Pressed);
            }
            await Frames();
            Require(data.HasAppliedLinkTreeReward(giftId) && data.PendingLinkTreeClaim == null
                && countsBeforeRepeat.All(pair => data.Inventory.GetCount(pair.Key) == pair.Value + 1)
                && (giftId == 3001 ? overlay.IsVisibleInTree() : (bool)Field(entry, "RewardFeedbackPlaying")),
                $"{scenario}: repeated claim after reset did not grant exactly one fresh reward set");
            await Capture($"mock-{scenario}-{giftId}-repeat-after-reset");
            GD.Print($"[LinkTreeMock] PASS {scenario} {giftId}");
        }
        finally
        {
            mockPanel.Free();
            panel.Free();
            data.Free();
        }
    }

    private void VerifyNoGrantOtherOperations()
    {
        var launcher = GD.Load<PackedScene>("res://Scenes/Dev/Debug/DeveloperLauncher.tscn")
            .Instantiate<DeveloperLauncherController>();
        AddChild(launcher);
        var options = (OptionButton)Field(launcher, "_scenarioOption");
        Require(Enumerable.Range(0, options.ItemCount)
            .Any(i => options.GetItemId(i) == (int)DebugSteamScenario.LinkTreeNoGrant),
            "Developer launcher is missing the no-grant option");
        launcher.Free();

        using var platform = GamePlatformServiceFactory.Create(new DebugLaunchSelection(
            DebugRuntimeEnvironment.SteamMock, DebugSteamScenario.LinkTreeNoGrant));
        var mock = (IDebugSteamMockController)platform;
        var inventory = (IPlatformInventoryService)platform;
        var schedule = LubanData.Tables.TbBlindBoxSchedule.DataList
            .First(row => row.IsEnabled && row.SteamPlaytimeGeneratorItemDefId > 0);
        var rewardDef = LubanData.Tables.TbItem.Get(2034).SteamItemDefId;
        mock.ConfigureBlindBox(schedule.BlindBoxId, rewardDef,
            new DebugSteamPlaytimeDropRule(schedule.SteamPlaytimeGeneratorItemDefId, 60, 600, 10));
        Require(inventory.TryTriggerPlaytimeDrop(schedule.SteamPlaytimeGeneratorItemDefId, out _), "Preheat refused");
        mock.AdvancePhase();
        Require(inventory.InventoryItems.Count == 0, "No-grant scenario bypassed normal Generator preheat");
        mock.AdvanceSimulatedPlaytime(65);
        Require(inventory.TryTriggerPlaytimeDrop(schedule.SteamPlaytimeGeneratorItemDefId, out _), "Drop refused");
        mock.AdvancePhase();
        Require(inventory.InventoryItems.Any(item => item.ItemDefId == rewardDef),
            "LinkTree no-grant scenario incorrectly suppressed a normal playtime drop");
        var receipt = LubanData.Tables.TbBlindBoxSchedule.DataList
            .First(row => BlindBoxService.IsScheduleEnabledForCurrentChannel(row)
                && row.SteamCompletionReceiptItemDefId > 0).SteamCompletionReceiptItemDefId;
        Require(inventory.TryGrantPromoItem(receipt, receipt, out _), "Completion receipt refused");
        mock.AdvancePhase();
        Require(inventory.InventoryItems.Any(item => item.ItemDefId == receipt),
            "LinkTree no-grant scenario incorrectly suppressed a newcomer completion receipt");
        GD.Print("[LinkTreeMock] PASS no-grant option in both selectors; normal playtime drops and completion receipts preserved.");
    }

    private sealed class GiftInventory : IPlatformInventoryService, IRecoverablePlatformService
    {
        public List<(int Bundle, int Receipt)> Requests { get; } = [];
        public event Action<PlatformInventorySnapshot> InventorySnapshotChanged { add { } remove { } }
        public event Action<PlatformPromoItemGrantResult> PromoItemGrantCompleted { add { } remove { } }
        public event Action<PlatformPlaytimeDropResult> PlaytimeDropCompleted { add { } remove { } }
        public event Action<PlatformConnectionState> ConnectionStateChanged = delegate { };
        public event Action<PlatformInventoryTrustState> InventoryTrustStateChanged { add { } remove { } }
        public event Action<string, string> AccountIdentityConflictDetected { add { } remove { } }
        public bool IsInventoryReady { get; private set; }
        public PlatformConnectionState ConnectionState => IsInventoryReady ? PlatformConnectionState.Ready : PlatformConnectionState.InventorySyncing;
        public PlatformInventoryTrustState InventoryTrustState { get; private set; } = PlatformInventoryTrustState.Unknown;
        public string InventoryTrustMessage => string.Empty;
        public bool HasAccountIdentityConflict => false;
        public bool CanRequestClientRelaunch => false;
        public void RequestReconnect() { }
        public bool TryRequestClientRelaunch(out string message) => throw new NotSupportedException();
        public void RequireInventoryRevalidation(string reason)
        {
            InventoryTrustState = PlatformInventoryTrustState.RevalidationRequired;
            SetReady(false);
        }
        public bool IsPromoGrantPending => false;
        public bool IsPlaytimeDropPending => false;
        public IReadOnlyList<PlatformInventoryItem> InventoryItems { get; set; } = [];
        public void StartInventorySynchronization() => SetReady(false);
        public void SetReady(bool ready)
        {
            IsInventoryReady = ready;
            if (ready)
                InventoryTrustState = PlatformInventoryTrustState.Trusted;
            ConnectionStateChanged(ConnectionState);
        }
        public bool TryGrantPromoItem(int promoItemDefId, int receiptItemDefId, out string message)
        {
            Requests.Add((promoItemDefId, receiptItemDefId));
            message = "Test promo request";
            return true;
        }
        public bool TryTriggerPlaytimeDrop(int generatorItemDefId, out string message)
            => throw new InvalidOperationException();
    }
}
#endif
