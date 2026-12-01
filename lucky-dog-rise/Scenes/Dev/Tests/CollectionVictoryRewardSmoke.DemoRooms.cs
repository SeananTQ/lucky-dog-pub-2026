#if DEBUG
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;

namespace LuckyDogRise;

public partial class CollectionVictoryRewardSmoke
{
    private async Task VerifyDemoRoomPreview(SystemPanelController panel, GameData data)
    {
        var surface = panel.GetNode<Control>("Panel");
        surface.Show();
        panel.SetRenderScale(1);
        panel.SetPanelPosition(Vector2.Zero);
        var row = panel.GetNode<HBoxContainer>("Panel/RootVBox/TitleRow");
        var tab = row.GetNode<Button>("RoomTab");
        Require(BuildCapabilities.DemoRoomPreview && !BuildCapabilities.SteamRooms && tab.Visible,
            "Demo exposes the lobby preview while room services remain disabled.");
        tab.EmitSignal(BaseButton.SignalName.Pressed);
        var preview = panel.GetNode<Control>("Panel/RootVBox/Scroll/ContentVBox/RoomContent/DemoRoomPreview");
        var lobby = preview.GetNode<Control>("Lobby");
        var overlay = panel.GetNode<WishlistCallToActionOverlayController>("WishlistCallToActionOverlay");
        var cancel = overlay.GetNode<Button>("OverlayPanel/Margin/Content/ButtonColumn/SecondaryButton");
        var title = overlay.GetNode<Label>("OverlayPanel/Margin/Content/Title");
        data.SetPurchaseCallToActionVisited(true);
        foreach (var path in new[] { "CreateRow/Action/Create", "JoinAction/Join", "Header/Refresh" })
        {
            lobby.GetNode<Button>(path).EmitSignal(BaseButton.SignalName.Pressed);
            Require(overlay.Visible, "Explicit room actions must offer purchase even after a previous store visit.");
            Require(title.Text == L10n.Tr(L10nKey.PurchaseCallToAction_MultiplayerTitle),
                "Room actions must explain that multiplayer is exclusive to the full game.");
            cancel.EmitSignal(BaseButton.SignalName.Pressed);
            Require(!overlay.Visible && preview.IsVisibleInTree(), "Cancel returns to the same Demo lobby.");
        }
        var code = lobby.GetNode<LineEdit>("JoinRow/Code");
        code.Text = "TEST123";
        code.EmitSignal(LineEdit.SignalName.TextChanged, code.Text);
        Require(lobby.GetNode<Button>("JoinAction/Join").Text == RoomUiText.Translate("Rooms_JoinByCode"),
            "Room code changes the join label without starting any request.");
        code.EmitSignal(LineEdit.SignalName.TextSubmitted, code.Text);
        Require(overlay.Visible, "Submitting a room code must use the same purchase gate.");
        cancel.EmitSignal(BaseButton.SignalName.Pressed);
        code.Clear();
        code.EmitSignal(LineEdit.SignalName.TextChanged, "");
        var demo = (DemoRoomPreviewController)preview;
        foreach (var menu in new[] { demo.DisplayMenu, demo.NameMenu, demo.CodeMenu })
        {
            menu.Popup(new Rect2I(440, 40, 200, 120));
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Require(panel.HasOpenDropdown && panel.ContainsPoint((Vector2)menu.Position + Vector2.One * 5),
                "Demo dropdowns and input menus must remain part of the panel hit area.");
            demo.CloseMenus();
        }
        foreach (var locale in new[] { "zh_CN", "en" })
        {
            L10n.SetLocale(locale, save: false);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var buttons = row.GetChildren().OfType<Button>().Where(b => b.Visible).ToArray();
            Require(buttons.Length == 8 && surface.Size.X <= 420.1f,
                "Dev Demo must fit seven tabs plus Close inside the 420px panel.");
            foreach (var button in buttons)
                Require(button.GetGlobalRect().End.X <= surface.GetGlobalRect().End.X - 11
                    && button.Size.Y >= 36, "Every tab and Close must stay inside the panel.");
            Require(tab.TooltipText == RoomUiText.Translate("Rooms_Online")
                && !tab.TooltipText.StartsWith("Rooms_"), "Demo tooltip must localize before opening any live room page.");
            await CaptureDemoRoomPanel(panel, $"demo-dev-{locale}");
        }
        // Verify the player layout too: hiding Debug restores the six wider tabs.
        typeof(SystemPanelController).GetMethod("HideDebugTabForSession", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(panel, null);
        tab.EmitSignal(BaseButton.SignalName.Pressed);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Require(row.GetChildren().OfType<Button>().Count(b => b.Visible) == 7 && surface.Size.X <= 420.1f,
            "Player Demo layout fits six tabs plus Close.");
        await CaptureDemoRoomPanel(panel, "demo-player-en");
        lobby.GetNode<Button>("CreateRow/Action/Create").EmitSignal(BaseButton.SignalName.Pressed);
        foreach (var locale in new[] { "zh_CN", "en", "zh_TW", "ja", "es_ES", "es_419", "pt_BR", "pt_PT",
                     "fr", "de", "da", "id", "nb", "sv", "nl", "vi", "ms", "ko", "ru", "uk" })
        {
            L10n.SetLocale(locale, save: false);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Require(title.Text == L10n.Tr(L10nKey.PurchaseCallToAction_MultiplayerTitle)
                && title.Text != L10nKey.PurchaseCallToAction_MultiplayerTitle,
                $"The multiplayer title must be translated and update while visible: {locale}.");
            var lineCount = title.GetLineCount();
            var textHeight = Enumerable.Range(0, lineCount).Sum(i => title.GetLineHeight(i))
                + (lineCount - 1) * title.GetThemeConstant("line_spacing");
            Require(lineCount <= 2 && title.Size.Y >= textHeight
                && overlay.Size.X <= 420.1f && title.GetGlobalRect().End.X <= overlay.GetGlobalRect().End.X - 17,
                $"The multiplayer title must fit in at most two lines at the original font size: {locale}.");
            await CaptureDemoRoomPanel(panel, $"multiplayer-title-{locale}");
        }
        cancel.EmitSignal(BaseButton.SignalName.Pressed);
        // Reusing the same overlay for other entry points must reset its title.
        overlay.ShowCallToAction(isExitPrompt: false);
        Require(title.Text == L10n.Tr(L10nKey.WishlistCallToAction_Title), "Graduation keeps its original title.");
        overlay.HideOverlay();
        overlay.ShowCallToAction(isExitPrompt: true);
        Require(title.Text == L10n.Tr(L10nKey.WishlistCallToAction_Title), "Exit keeps its original title.");
        overlay.HideOverlay();
        GD.Print("[DemoRoomsSmoke] TITLE_PASS: 20 translated titles fit two lines; language switching and other entry titles preserved.");
        GD.Print("[DemoRoomsSmoke] PASS: 7/6 tabs fit; room services disabled; all entry buttons and Enter gated; visited users can reopen CTA.");
    }

    private async Task CaptureDemoRoomPanel(SystemPanelController panel, string name)
    {
        if (!OS.GetCmdlineUserArgs().Contains("--demo-room-capture")) return;
        // The first visible overlay can still be warming its shaders/font atlas.
        await ToSignal(GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var folder = ProjectSettings.GlobalizePath("res://../.local-build/demo-rooms-20261201");
        Directory.CreateDirectory(folder);
        using var full = GetViewport().GetTexture().GetImage();
        using var cropped = full.GetRegion(new Rect2I(0, 0, 420, 600));
        Require(cropped.SavePng(Path.Combine(folder, name + ".png")) == Error.Ok, "Demo panel capture saves successfully.");
    }
}
#endif
