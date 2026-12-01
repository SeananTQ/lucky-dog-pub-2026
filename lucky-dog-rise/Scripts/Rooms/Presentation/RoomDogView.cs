#if !DEMO_BUILD && !RECORDING_BUILD
using System;
using System.Linq;
using Godot;
using DataTables;

namespace LuckyDogRise.Rooms;

public partial class RoomDogView : Node2D
{
    [Export] public RoomPokerHandView PokerHand { get; private set; }
    [Export] public DogVisual Dog { get; private set; } = null!;
    [Export] private PanelContainer _nameBar = null!;
    [Export] private Label _name = null!;
    [Export] private TextureRect _hostIcon = null!;
    [Export] public RoomChatView Chat { get; private set; } = null!;
    [Export] private Godot.Collections.Array<Button> _dogHits = new();
    [Export] private PackedScene _departureScene = null!;
    private DesktopRiseIntroController _departure;
    private float _transitionTime, _departureProgress;
    private bool _entering, _showName;
    private Rect2 _transitionFootprint;
    private Vector2 _transitionScale = Vector2.One;
    public bool Departing { get; private set; }
    public bool DepartureFinished => Departing && _transitionTime <= 0;
    public bool Transitioning => _departure != null;
    public long Presence => _member?.Presence ?? 0;
    private const float MembershipAnimationSeconds = .8f;
    public event Action<string> SendRequested;
    private RoomMember _member;
    private bool _isLocal;
    private Sprite2D[] _footprintSprites;
    private string _measuredName;
    private Font _measuredNameFont;
    private float _measuredNameWidth = -1;
    private bool _measuredCompanion;
    public bool Editing => Chat.Editing;
    public int MemberId => _member?.Id ?? 0;
    // A departed seat still has a poker result, but is no longer a room member.
    public int PokerPlayerId { get; set; }
    public bool RetainedForPoker { get; set; }

    public override void _Ready()
    {
        _footprintSprites = Dog.FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>().ToArray();
        Chat.SendRequested += text =>
        {
            if (_isLocal && _member?.IsCompanion == false) SendRequested?.Invoke(text);
        };
    }

    public void Display(RoomMember member, bool local, bool owner, bool showName, string bubble,
        bool tongueActive = false)
    {
        // Companions share avatar presentation, but never local input even if
        // a caller accidentally supplies the local-player flag.
        local &= !member.IsCompanion;
        // A companion can wear the temporary local host marker during arrival.
        // Ownership permissions remain in RoomClient and the platform service.
        if (_member?.Id != member.Id || _isLocal != local) CloseChat();
        _isLocal = local;
        if (_member?.SkinId != member.SkinId)
            Dog.SetPreviewAppearance(DogAppearanceSpec.FromDogSkin(LubanData.Tables.TbDogSkin.Get(member.SkinId)));
        if (_member?.HeadwearId != member.HeadwearId || _member?.SkinId != member.SkinId)
            Dog.SetPreviewHeadwear(LubanData.Tables.TbItem.GetOrDefault(member.HeadwearId));
        if (_member?.PawAccessoryId != member.PawAccessoryId || _member?.SkinId != member.SkinId)
            Dog.SetPreviewPawAccessory(LubanData.Tables.TbItem.GetOrDefault(member.PawAccessoryId));
        if (_member?.Reaction != member.Reaction || _member?.SkinId != member.SkinId)
            Dog.ApplyReaction((EDogReactionTrigger)member.Reaction);
        Dog.SetRoomTongueActivity(tongueActive);
        _member = member;
        _hostIcon.Visible = owner;
        _name.Text = InGameRoomPreview.MemberName(member) + (local ? " · 本机" : "");
        FitCompanionName();
        _showName = showName;
        _nameBar.Visible = showName && _departure == null;
        _currentBubble = bubble;
        if (!Transitioning) Chat.Present(local, IsPointerOverDog(), bubble);
    }

    public void SetDepartureProgress(float? progress)
    {
        if (progress == null)
        {
            if (_departure == null) return;
            _departure.HideImmediate();
            _departure.QueueFree();
            _departure = null;
            Dog.Show();
            _nameBar.Visible = _showName;
            return;
        }
        if (_departure == null)
        {
            _transitionFootprint = Footprint;
            _transitionScale = Scale;
            _departure = _departureScene.Instantiate<DesktopRiseIntroController>();
            _departure.Name = "Departure";
            AddChild(_departure);
            _departure.BeginReverse(Dog);
            Dog.Hide();
        }
        _nameBar.Hide();
        PokerHand?.Hide();
        CloseChat();
        _departureProgress = progress.Value;
        _departure.SeekReverse(progress.Value);
    }

    public void SetArrivalDepartureProgress(float progress)
    {
        _transitionTime = 0;
        _entering = false;
        SetDepartureProgress(progress);
    }

    public void BeginEntry()
    {
        _entering = true;
        _transitionTime = MembershipAnimationSeconds;
        SetDepartureProgress(1);
    }

    public bool BeginExit()
    {
        Departing = true;
        // The staging host has already performed the same reverse animation.
        if (!_entering && _departure != null && _departureProgress >= .99f) return false;
        _entering = false;
        _transitionTime = MembershipAnimationSeconds * (1 - (_departure != null ? _departureProgress : 0));
        SetDepartureProgress(_departure != null ? _departureProgress : 0);
        return _transitionTime > 0;
    }

    public void ApplyNameBarLayout(Rect2 idleRect, Font font, StyleBox style,
        bool centerOnTaskbar, float taskbarHeight, float taskbarAnchorY, float tongueClearance)
    {
        // Use the real counter's cached font/style, including its scale-specific
        // oversampling and antialiasing. No per-frame resource duplication.
        if (_name.GetThemeFont("font") != font) _name.AddThemeFontOverride("font", font);
        if (_nameBar.GetThemeStylebox("panel") != style) _nameBar.AddThemeStyleboxOverride("panel", style);
        var position = idleRect.Position;
        if (centerOnTaskbar && taskbarHeight > 0)
        {
            position.Y = taskbarAnchorY + (taskbarHeight - idleRect.Size.Y) / 2;
            float tongueBottom = Dog.Position.Y + Dog.TongueLayoutBottomY * Mathf.Abs(Dog.Scale.Y);
            position.Y = Mathf.Max(position.Y, tongueBottom + tongueClearance);
        }
        _nameBar.Position = position;
        _nameBar.Size = idleRect.Size;
        FitCompanionName();
    }

    private void FitCompanionName()
    {
        var font = _name.GetThemeFont("font");
        var style = _nameBar.GetThemeStylebox("panel");
        float width = _nameBar.Size.X - style.GetContentMargin(Side.Left) - style.GetContentMargin(Side.Right);
        if (_hostIcon.Visible) width -= _hostIcon.CustomMinimumSize.X + _hostIcon.GetParent<HBoxContainer>().GetThemeConstant("separation");
        bool companion = _member?.IsCompanion == true;
        if (_measuredName == _name.Text && _measuredNameFont == font
            && Mathf.IsEqualApprox(_measuredNameWidth, width) && _measuredCompanion == companion) return;
        _measuredName = _name.Text;
        _measuredNameFont = font;
        _measuredNameWidth = width;
        _measuredCompanion = companion;
        // Preserve the compact single-line nickname alongside the host icon. Only a few
        // translations need a one-point reduction; human name styling is unchanged.
        int size = NameFontSize(font, _name.Text, width, companion);
        if (_name.GetThemeFontSize("font_size") != size) _name.AddThemeFontSizeOverride("font_size", size);
    }

    // Shared with the standalone localization matrix, so it exercises the
    // production fit rule without instantiating dogs, chat or a room service.
    internal static int NameFontSize(Font font, string text, float width, bool companion)
    {
        int size = 14;
        if (companion && width > 0)
            while (size > 12 && font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X > width) size--;
        return size;
    }

    public override void _Process(double delta)
    {
        if (_transitionTime > 0)
        {
            _transitionTime = Mathf.Max(0, _transitionTime - (float)delta);
            SetDepartureProgress(_entering ? _transitionTime / MembershipAnimationSeconds
                : 1 - _transitionTime / MembershipAnimationSeconds);
            if (_entering && _transitionTime == 0) { _entering = false; SetDepartureProgress(null); }
        }
        if (!Transitioning && Visible && _isLocal && IsPointerOverDog()) Chat.Present(true, true, _currentBubble);
    }

    private string _currentBubble = "";
    private bool Contains(Control control) => control.IsVisibleInTree()
        && new Rect2(Vector2.Zero, control.Size).HasPoint(control.GetLocalMousePosition());
    public bool IsPointerOverDog()
    {
        foreach (var hit in _dogHits) if (Contains(hit)) return true;
        return false;
    }
    public bool ContainsDogPoint(Vector2 windowPoint)
    {
        if (Departing || Transitioning || RetainedForPoker) return false;
        if (ContainsWindowPoint(PokerHand, windowPoint)) return true;
        foreach (var hit in _dogHits) if (ContainsWindowPoint(hit, windowPoint)) return true;
        return false;
    }
    internal static bool ContainsWindowPoint(Control control, Vector2 windowPoint) => control.IsVisibleInTree()
        && new Rect2(Vector2.Zero, control.Size).HasPoint(
            control.GetGlobalTransformWithCanvas().AffineInverse() * windowPoint);

    internal Rect2 Footprint
    {
        get
        {
            if (Transitioning)
            {
                var ratio = Scale / _transitionScale;
                return new Rect2(_transitionFootprint.Position * ratio, _transitionFootprint.Size * ratio);
            }
            var footprint = MeasureFootprint(_footprintSprites, _nameBar, Position);
            if (!PokerHand.IsVisibleInTree()) return footprint;
            var hand = PokerHand.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, PokerHand.Size);
            return footprint.Merge(new Rect2(hand.Position - Position, hand.Size).Grow(4));
        }
    }

    // Cached sprite references, no texture readback, alpha scan or scene traversal
    // while dragging. Includes headwear, paws and the actual counter/name bar.
    internal static Rect2 MeasureFootprint(Sprite2D[] sprites, Control bar, Vector2 origin)
    {
        Rect2? result = null;
        foreach (var sprite in sprites)
        {
            if (!sprite.IsVisibleInTree() || sprite.Texture == null) continue;
            var rect = sprite.GetGlobalTransformWithCanvas() * sprite.GetRect();
            result = result is { } bounds ? bounds.Merge(rect) : rect;
        }
        if (bar.IsVisibleInTree())
        {
            var rect = bar.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, bar.Size);
            result = result is { } bounds ? bounds.Merge(rect) : rect;
        }
        var footprint = result ?? new Rect2(origin - Vector2.One, Vector2.One * 2);
        return new Rect2(footprint.Position - origin, footprint.Size).Grow(4);
    }
    public bool IsPointerOverContent() => Visible && (Contains(PokerHand) || IsPointerOverDog()
        || Chat.ContainsPoint(GetGlobalMousePosition()));

    public void MakePassivePreview()
    {
        foreach (var hit in _dogHits)
        {
            hit.MouseFilter = Control.MouseFilterEnum.Ignore;
            hit.FocusMode = Control.FocusModeEnum.None;
        }
    }

    public void OpenChat() { if (_isLocal && _member?.IsCompanion == false) Chat.OpenChat(); }
    public void AcceptSend() => Chat.SetSendResult("");
#if DEBUG
    public void SubmitChatForSmoke(string text) => Chat.SubmitForSmoke(text);
#endif
    public void CloseChat() => Chat.Reset();
}
#endif
