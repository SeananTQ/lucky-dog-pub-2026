using System;
using Godot;

namespace LuckyDogRise;

// Uses the real lobby layout, but intentionally has no platform/client references.
public partial class DemoRoomPreviewController : VBoxContainer
{
    public event Action PurchaseRequested;
    private Control _lobby;
    private LineEdit _name;
    private LineEdit _code;
    private OptionButton _display;
    private bool _nameEdited;
    public PopupMenu DisplayMenu => _display?.GetPopup();
    public PopupMenu NameMenu { get; private set; }
    public PopupMenu CodeMenu { get; private set; }

    public void CloseMenus()
    {
        DisplayMenu?.Hide();
        NameMenu?.Hide();
        CodeMenu?.Hide();
    }

    public override void _Ready()
    {
        _lobby = GD.Load<PackedScene>("res://Scenes/Shared/RoomEntryLobby.tscn").Instantiate<Control>();
        _lobby.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        AddChild(_lobby);
        _name = _lobby.GetNode<LineEdit>("CreateRow/Name");
        _code = _lobby.GetNode<LineEdit>("JoinRow/Code");
        _display = _lobby.GetNode<OptionButton>("Display/Mode");
        NameMenu = _name.GetMenu();
        CodeMenu = _code.GetMenu();
        _display.AddItem("");
        _display.AddItem("");
        _display.ItemSelected += _ => RefreshText();
        _name.TextChanged += _ => _nameEdited = true;
        _code.TextChanged += _ => RefreshJoinText();
        _code.TextSubmitted += _ => RequestPurchase();
        foreach (var path in new[] { "CreateRow/Action/Create", "JoinAction/Join", "Header/Refresh" })
            _lobby.GetNode<Button>(path).Pressed += RequestPurchase;
        // Do not imply that a server query ran or invent rooms/player counts.
        _lobby.GetNode<Control>("Empty").Hide();
        L10n.Changed += RefreshText;
        RefreshText();
    }

    private void RequestPurchase() => PurchaseRequested?.Invoke();

    private void RefreshJoinText() => _lobby.GetNode<Button>("JoinAction/Join").Text =
        RoomUiText.Translate(string.IsNullOrWhiteSpace(_code.Text) ? "Rooms_Random" : "Rooms_JoinByCode");

    private void RefreshText()
    {
        string Text(string key) => RoomUiText.Translate(key);
        _lobby.GetNode<Label>("Display/Title").Text = Text("Rooms_DisplayTitle");
        _display.SetItemText(0, Text("Rooms_DisplayFullScreen"));
        _display.SetItemText(1, Text("Rooms_DisplayHalfScreen"));
        _lobby.GetNode<Label>("Display/Description").Text = Text(_display.Selected == 1
            ? "Rooms_DisplayHalfScreenHint" : "Rooms_DisplayFullScreenHint");
        if (!_nameEdited) _name.Text = Text("Rooms_DefaultName");
        _name.PlaceholderText = Text("Rooms_Name");
        _code.PlaceholderText = Text("Rooms_Code");
        _lobby.GetNode<Button>("CreateRow/Action/Create").Text = Text("Rooms_Create");
        _lobby.GetNode<Label>("Header/Title").Text = Text("Rooms_DirectoryTitle");
        _lobby.GetNode<Button>("Header/Refresh").Text = Text("Rooms_Refresh");
        RefreshJoinText();
    }

    public override void _ExitTree() => L10n.Changed -= RefreshText;
}
