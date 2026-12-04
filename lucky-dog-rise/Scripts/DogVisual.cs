using Godot;
using System.Collections.Generic;
using System.Linq;
using DataTables;

namespace LuckyDogRise;

public partial class DogVisual : Node2D, IInteractionHintTarget
{
    private const int HeadwearBaseZIndex = 1;

    [Signal]
    public delegate void DogClickedEventHandler();

    private Sprite2D _head = null!;
    private Sprite2D _nose = null!;
    private Sprite2D _mouth = null!;
    private Marker2D _headClipBoundary = null!;
    private bool _headClippingEnabled = true;
    private readonly Dictionary<Sprite2D, (string Path, Vector2 Position)> _partReferences = new();
    private Sprite2D _eyes = null!;
    private Sprite2D _ears = null!;
    private Sprite2D _tongue = null!;
    private Vector2 _tongueRestPosition;
    private bool _reactionShowsTongue = true;
    private bool _introShowsTongue = true;
    private Node2D _clawLeft = null!;
    private Node2D _clawRight = null!;
    // Presentation borrows a temporary copy and only suppresses the original's alpha.
    public Node2D PokerPaw(bool right) => right ? _clawRight : _clawLeft;
    private Sprite2D _eyewear = null!;
    private Sprite2D _headwear = null!;
    private Sprite2D _pawAccessory = null!;
    private bool _introShowsHeadParts = true;
    private bool _introShowsClaws = true;
    private Button _hitButton = null!;
    private readonly List<Button> _hitButtons = new();

    private GameData _gameData = null!;
    private DogAppearanceSpec _dogSkin = null!;
    private DogAppearanceSpec _previewAppearance = null!;
    private Item _previewHeadwear = null!;
    private Item _previewPawAccessory = null!;
    private bool _hasPreviewPawAccessory;
    private EDogReactionTrigger _currentReaction = EDogReactionTrigger.Default;
    public EDogReactionTrigger CurrentReaction => _currentReaction;
#if !DEMO_BUILD && !RECORDING_BUILD
    // Reserve the whole authored motion range. A name bar must not follow the
    // current animation frame, or change position when typing/panting starts.
    internal float TongueLayoutBottomY
    {
        get
        {
            if (_tongue?.Texture == null) return float.NegativeInfinity;
            var rest = _tongue.Transform;
            rest.Origin = _tongueRestPosition;
            float travel = Mathf.Max(Mathf.Abs(_desktopTongueTapOffset), Mathf.Abs(_tonguePantOffset));
            var bounds = (rest * _tongue.GetRect()).GrowIndividual(0, travel, 0, travel);
            return (_tongue.GetParent<Node2D>().Transform * bounds).End.Y;
        }
    }

    private bool _roomTongueDriven;
    private bool _roomTongueActive;
    internal EDogReactionTrigger? RoomPokerReaction { get; private set; }
    public bool RoomTongueActive => !RoomPokerReaction.HasValue && _roomTongueDriven && _roomTongueActive && _reactionShowsTongue;

    // A presentation override, not the member's published desktop activity. Keep the
    // latest underlying reaction so leaving the table restores current normal behavior.
    internal void SetRoomPokerReaction(EDogReactionTrigger? reaction)
    {
        if (RoomPokerReaction == reaction) return;
        RoomPokerReaction = reaction;
        if (IsNodeReady()) ReapplyCurrentReaction();
    }
#endif
    private Tween _tongueTween = null!;
    private Tween _pawTween = null!;
    private Tween _headwearDropTween = null!;
    private string _equippedHeadwearAssetPath = "";
    private bool _headwearStateInitialized;
    private Tween _pawAccessoryDropTween = null!;
    private string _equippedPawAccessoryAssetPath = "";
    private bool _pawAccessoryStateInitialized;
    private Vector2 _desktopTongueBasePosition;
    private float _desktopTongueTimer;
    private float _desktopTongueActiveTimer;
    private float _desktopTongueBeatTimer;
    private float _desktopTongueBurstTimer;
    private int _desktopTongueBurstCount;
    private bool _desktopTongueExtended;
    private int _temporaryReactionToken;
    private bool _temporaryReactionActive;
    private EDogReactionTrigger _temporaryReactionTrigger;
    private EDogReactionTrigger _temporaryReactionRestore = EDogReactionTrigger.Default;

    [Export] private float _tonguePantOffset = 10f;
    [Export] private float _tonguePantStepDuration = 0.06f;
    [Export] private int _tonguePantLoops = 2;
    [Export] private bool _desktopTongueImmediateMode;
    [Export] private float _desktopTongueTapOffset = 10f;
    [Export] private float _desktopTongueTapHoldSeconds = 0.08f;
    [Export] private float _desktopTongueActiveSeconds = 0.7f;
    [Export] private float _desktopTongueBeatSeconds = 0.12f;
    [Export] private float _desktopTongueBurstWindowSeconds = 0.25f;
    [Export] private int _desktopTongueBurstThreshold = 2;
    [Export] private float _headwearDropHeight = 140f;
    [Export] private float _headwearDropSeconds = 0.38f;
    [Export] private float _pawAccessoryDropHeight = 140f;
    [Export] private float _pawAccessoryDropSeconds = 0.38f;
    public bool CanPlayInteractionHint => IsNodeReady()
        && _hitButtons.Any(button => button.Visible && !button.Disabled);
    public bool IsInteractionHintPlaying => (_pawTween?.IsRunning() ?? false)
        || (_tongueTween?.IsRunning() ?? false);

    public GameData GameData
    {
        get => _gameData;
        set
        {
            _gameData = value;
            RefreshEquippedVisuals();
        }
    }


    private Dictionary<string, Vector2> _psdCenterCache = null!;
    private Vector2 _headwearReferenceLocalPosition;
    private Vector2 _eyewearReferenceLocalPosition;
    private string _headwearReferenceLayerPath = "";
    private string _eyewearReferenceLayerPath = "";
    private Vector2 _pawAccessoryReferenceLocalPosition;
    private string _pawAccessoryReferenceLayerPath = "";
    private int _pawAccessoryBaseZIndex;

    public override void _Ready()
    {
        _head = GetNode<Sprite2D>("HeadRoot/Head");
        _nose = GetNode<Sprite2D>("HeadRoot/Nose");
        _mouth = GetNode<Sprite2D>("HeadRoot/Mouth");
        _headClipBoundary = GetNode<Marker2D>("HeadClipBoundary");
        _eyes = GetNode<Sprite2D>("HeadRoot/Eyes");
        _ears = GetNode<Sprite2D>("HeadRoot/Ears");
        _tongue = GetNodeOrNull<Sprite2D>("HeadRoot/Tonghe");
        _tongueRestPosition = _tongue?.Position ?? Vector2.Zero;
        _clawLeft = GetNode<Node2D>("ClawLeft");
        _clawRight = GetNode<Node2D>("ClawRight");
        _eyewear = GetNode<Sprite2D>("HeadRoot/Eyewear");
        _headwear = GetNode<Sprite2D>("HeadRoot/Headwear");
        // The scene's bottle is the artist-adjustable reference, independent of paw motion.
        _pawAccessory = GetNode<Sprite2D>("PawAccessory");
        _pawAccessoryReferenceLocalPosition = _pawAccessory.Position;
        _pawAccessoryReferenceLayerPath = GetLayerPath(_pawAccessory.Texture);
        _pawAccessoryBaseZIndex = _pawAccessory.ZIndex;
        _eyewearReferenceLocalPosition = _eyewear.Position;
        _headwearReferenceLocalPosition = _headwear.Position;
        _eyewearReferenceLayerPath = GetLayerPath(_eyewear.Texture);
        _headwearReferenceLayerPath = GetLayerPath(_headwear.Texture);
        _hitButton = GetNode<Button>("HitButton");
        RegisterHitButton(_hitButton);
        RegisterHitButton(GetNodeOrNull<Button>("ClawLeftHitButton"));
        RegisterHitButton(GetNodeOrNull<Button>("ClawRightHitButton"));

        EnsurePositionCache();
        foreach (var sprite in new[] { _head, _eyes, _ears, _tongue,
            _clawLeft.GetNode<Sprite2D>("Claw_Back_Left"), _clawLeft.GetNode<Sprite2D>("Claw_Palm_Left"),
            _clawRight.GetNode<Sprite2D>("Claw_Back_Left"), _clawRight.GetNode<Sprite2D>("Claw_Palm_Left") })
            _partReferences[sprite] = (GetLayerPath(sprite.Texture), sprite.Position);
        RefreshEquippedVisuals();
    }

    public override void _Process(double delta)
    {
        if (_tongue == null) return;

#if !DEMO_BUILD && !RECORDING_BUILD
        if (RoomPokerReaction.HasValue) return;
        if (_roomTongueDriven)
        {
            if (!RoomTongueActive) return;
            // Reapplying a reaction/skin resets animation timers and positions.
            // Capture the new base before resuming this locally timed animation.
            if (_desktopTongueActiveTimer <= 0f)
            {
                _desktopTongueBasePosition = _tongue.Position;
                _desktopTongueActiveTimer = 1f;
            }
            _desktopTongueBeatTimer -= (float)delta;
            StepDesktopTongueBeat();
            return;
        }
#endif

        if (IsDesktopTongueImmediateMode())
        {
            if (_desktopTongueTimer <= 0f) return;

            _desktopTongueTimer -= (float)delta;
            if (_desktopTongueTimer <= 0f)
                _tongue.Position = _desktopTongueBasePosition;
            return;
        }

        if (_desktopTongueBurstTimer > 0f)
        {
            _desktopTongueBurstTimer -= (float)delta;
            if (_desktopTongueBurstTimer <= 0f)
                _desktopTongueBurstCount = 0;
        }

        if (_desktopTongueTimer > 0f)
        {
            _desktopTongueTimer -= (float)delta;
            if (_desktopTongueTimer <= 0f && _desktopTongueActiveTimer <= 0f)
                _tongue.Position = _desktopTongueBasePosition;
        }

        if (_desktopTongueActiveTimer <= 0f) return;

        _desktopTongueActiveTimer -= (float)delta;
        _desktopTongueBeatTimer -= (float)delta;

        StepDesktopTongueBeat();

        if (_desktopTongueActiveTimer <= 0f)
        {
            _desktopTongueExtended = false;
            _tongue.Position = _desktopTongueBasePosition;
        }
    }

    private void StepDesktopTongueBeat()
    {
        if (_desktopTongueBeatTimer > 0f) return;
        _desktopTongueExtended = !_desktopTongueExtended;
        _desktopTongueBeatTimer = _desktopTongueBeatSeconds;
        _tongue.Position = _desktopTongueBasePosition
            + (_desktopTongueExtended ? new Vector2(0, _desktopTongueTapOffset) : Vector2.Zero);
    }

#if !DEMO_BUILD && !RECORDING_BUILD
    // Only room replicas use this entry. It deliberately ignores this computer's
    // instantaneous/smooth setting, which still belongs to its own desktop dog.
    public void SetRoomTongueActivity(bool active)
    {
        _roomTongueDriven = true;
        if (_roomTongueActive == active) return;
        _roomTongueActive = active;
        if (!active)
        {
            if (_tongue != null && _desktopTongueActiveTimer > 0f)
                _tongue.Position = _desktopTongueBasePosition;
            _desktopTongueActiveTimer = _desktopTongueBeatTimer = 0f;
            _desktopTongueExtended = false;
        }
    }
#endif

    /// <summary>
    /// 以场景中的默认狗头为参照，将资源所属版本的 PSD 中心点换算到 HeadRoot。
    /// </summary>
    public Vector2 GetScenePosition(string assetPath)
    {
        EnsurePositionCache();
        return GetAdornmentScenePosition(assetPath, _partReferences[_head].Path, _partReferences[_head].Position);
    }

    private void EnsurePositionCache()
    {
        if (_psdCenterCache != null) return;
        _psdCenterCache = new Dictionary<string, Vector2>();

        LoadPositionCache("res://Assets/v3/layer_index_v3.json", "v3");
        LoadPositionCache("res://Assets/v1/layer_index_v1.json", "v1");
        LoadPositionCache("res://Assets/v2/layer_index_v2.json", "v2");
    }

    private void LoadPositionCache(string indexPath, string assetVersion)
    {
        using var file = FileAccess.Open(indexPath, FileAccess.ModeFlags.Read);
        if (file == null) return;

        var json = new Json();
        if (json.Parse(file.GetAsText()) != Error.Ok) return;

        var layers = json.Data.AsGodotDictionary()["layers"].AsGodotArray();
        foreach (var layer in layers)
        {
            var d = layer.AsGodotDictionary();
            var path = $"{assetVersion}/{NormalizeLayerPath(d["file"].AsString())}";
            var fileOnly = path.Split('/')[^1];
            var cx = ReadFloat(d, "doc_x", "x") + ReadFloat(d, "width", "w") / 2f;
            var cy = ReadFloat(d, "doc_y", "y") + ReadFloat(d, "height", "h") / 2f;

            var center = new Vector2(cx, cy);
            _psdCenterCache[path] = center;
            _psdCenterCache.TryAdd($"{assetVersion}/{fileOnly}", center);
        }
    }

    private Vector2 GetAdornmentScenePosition(
        string assetPath,
        string referenceLayerPath,
        Vector2 referenceLocalPosition)
    {
        if (!TryGetPsdCenter(assetPath, out var currentCenter))
        {
            GD.PushWarning($"[DogVisual] PSD center not found for adornment: {assetPath}");
            return referenceLocalPosition;
        }

        if (!TryGetPsdCenter(referenceLayerPath, out var referenceCenter))
        {
            GD.PushWarning($"[DogVisual] Reference PSD center not found for adornment: {referenceLayerPath}");
            return referenceLocalPosition;
        }

        return referenceLocalPosition + currentCenter - referenceCenter;
    }

    private bool TryGetPsdCenter(string assetPath, out Vector2 center)
    {
        var key = NormalizeLayerPath(assetPath);
        if (_psdCenterCache.TryGetValue(key, out center))
            return true;

        var fileName = key.Split('/')[^1];
        var version = key.Split('/')[0];
        return _psdCenterCache.TryGetValue($"{version}/{fileName}", out center);
    }

    public void ResetAppearance()
    {
        ApplyReaction(EDogReactionTrigger.Default);
    }

    public void ResetDisguiseAppearance()
    {
        ApplyReaction(EDogReactionTrigger.Default);
    }

    // TODO: 待清理。旧硬编码表情入口，主流程已改为 DogReaction 表驱动。
    public void ShowSignal(DogSignal signal)
    {
        ApplyReaction(signal switch
        {
            DogSignal.Bored => EDogReactionTrigger.Bored,
            DogSignal.Happy => EDogReactionTrigger.Excited,
            DogSignal.LuckyEye => EDogReactionTrigger.Starstruck,
            DogSignal.TopTier => EDogReactionTrigger.Starstruck,
            _ => EDogReactionTrigger.Default,
        });
    }

    // TODO: 待清理。旧硬编码表情入口，主流程已改为 DogReaction 表驱动。
    public void ShowSunglasses()
    {
        ApplyReaction(EDogReactionTrigger.Silent);
    }

    public void ResetAccessories()
    {
        _eyewear.Visible = false;
        _headwear.Visible = false;
    }

    public void PlayDesktopTongueTap(int inputCount = 1)
    {
        if (!IsNodeReady() || _tongue == null || !_reactionShowsTongue) return;
#if !DEMO_BUILD && !RECORDING_BUILD
        if (RoomPokerReaction.HasValue) return;
#endif

        if (_desktopTongueTimer <= 0f && _desktopTongueActiveTimer <= 0f)
            _desktopTongueBasePosition = _tongue.Position;

        StopTongueAnimation();
        if (!IsDesktopTongueImmediateMode())
        {
            _desktopTongueBurstTimer = _desktopTongueBurstWindowSeconds;
            _desktopTongueBurstCount += Mathf.Max(1, inputCount);

            if (_desktopTongueBurstCount < _desktopTongueBurstThreshold && _desktopTongueActiveTimer <= 0f)
            {
                _tongue.Position = _desktopTongueBasePosition + new Vector2(0, _desktopTongueTapOffset);
                _desktopTongueTimer = _desktopTongueTapHoldSeconds;
                return;
            }

            _desktopTongueActiveTimer = Mathf.Min(
                _desktopTongueActiveSeconds + Mathf.Max(0, inputCount - 1) * 0.04f,
                1.2f
            );

            if (_desktopTongueBeatTimer <= 0f)
            {
                _desktopTongueExtended = true;
                _desktopTongueBeatTimer = _desktopTongueBeatSeconds;
                _tongue.Position = _desktopTongueBasePosition + new Vector2(0, _desktopTongueTapOffset);
            }
            return;
        }

        _tongue.Position = _desktopTongueBasePosition + new Vector2(0, _desktopTongueTapOffset);
        _desktopTongueTimer = Mathf.Min(
            _desktopTongueTapHoldSeconds + Mathf.Max(0, inputCount - 1) * 0.015f,
            0.16f
        );
    }

    private bool IsDesktopTongueImmediateMode()
    {
        return _desktopTongueImmediateMode || SettingsManager.LoadDesktopTongueImmediateMode();
    }

    public void RefreshEquippedVisuals()
    {
        if (!IsNodeReady()) return;

        var dogItem = _gameData?.Inventory.GetEquipped(EItemType.Dog);
        _dogSkin = ResolveEquippedAppearance(dogItem);

        ReapplyCurrentReaction();
    }

    public void RefreshEquippedDisguiseVisuals()
    {
        if (!IsNodeReady()) return;

        var dogItem = _gameData?.Inventory.GetEquipped(EItemType.Dog);
        _dogSkin = ResolveEquippedAppearance(dogItem);

        ReapplyCurrentReaction();
    }

    public void ApplyReaction(EDogReactionTrigger trigger)
    {
        if (!IsNodeReady()) return;

        if (_temporaryReactionActive && trigger != _temporaryReactionTrigger)
            _temporaryReactionActive = false;

        _currentReaction = trigger;
#if !DEMO_BUILD && !RECORDING_BUILD
        if (RoomPokerReaction.HasValue) return;
#endif
        ReapplyCurrentReaction();
    }

    /// <summary>
    /// Tool-only expression pose, resolved from the same reaction table as gameplay.
    /// Hold paws on their backs and omit timed tongue motion for deterministic capture.
    /// </summary>
    public void ApplyPreviewExpression(EDogReactionTrigger trigger)
    {
        if (!IsNodeReady()) return;
        _temporaryReactionActive = false;
        _currentReaction = trigger;
        var visual = ResolveReaction(trigger);
        visual.IsHello = false;
        visual.LeftPawAnimation = "手背";
        visual.RightPawAnimation = "手背";
        visual.TongueAnimation = "正常";
        ApplyReactionVisual(visual);
    }

    /// <summary>
    /// Development-tool preview entry point. Runtime equipment remains untouched.
    /// Pass null to return to the equipped DogSkin.
    /// </summary>
    public void SetPreviewAppearance(DogAppearanceSpec appearance)
    {
        _previewAppearance = appearance;
        if (IsNodeReady())
            ReapplyCurrentReaction();
    }

    /// <summary>Development-tool headwear preview without changing player equipment.</summary>
    public void SetPreviewHeadwear(Item item)
    {
        _previewHeadwear = ItemAvailability.CanUse(item) ? item : null;
        if (IsNodeReady())
            ReapplyCurrentReaction();
    }

    /// <summary>Display a room member's paw accessory without changing local inventory.</summary>
    public void SetPreviewPawAccessory(Item item)
    {
        _hasPreviewPawAccessory = true;
        _previewPawAccessory = ItemAvailability.CanUse(item) ? item : null;
        if (IsNodeReady()) RefreshEquippedPawAccessory();
    }

    public void PlayTemporaryReaction(EDogReactionTrigger trigger, double seconds = 0.9)
    {
        if (!IsNodeReady()) return;

        if (!_temporaryReactionActive || _currentReaction != _temporaryReactionTrigger)
            _temporaryReactionRestore = _currentReaction;

        _temporaryReactionActive = true;
        _temporaryReactionTrigger = trigger;
        var token = ++_temporaryReactionToken;
        ApplyReaction(trigger);
        GetTree().CreateTimer(seconds).Timeout += () =>
        {
            if (!IsNodeReady()
                || token != _temporaryReactionToken
                || !_temporaryReactionActive
                || _currentReaction != _temporaryReactionTrigger)
                return;

            _temporaryReactionActive = false;
            ApplyReaction(_temporaryReactionRestore);
        };
    }

    /// <summary>
    /// 新手交互提示：播放 2009，借由 AssetRef 继承 1009 的通用 Hello 动作。
    /// </summary>
    public void PlayInteractionHint(InteractionHintTriggerKind triggerKind)
    {
        if (!CanPlayInteractionHint || IsInteractionHintPlaying)
            return;

        ApplyReaction(EDogReactionTrigger.InteractionHint);
    }

    public void SetHitButtonEnabled(bool enabled)
    {
        if (!IsNodeReady()) return;

        foreach (var button in _hitButtons)
        {
            button.Visible = enabled;
            button.Disabled = !enabled;
            button.MouseFilter = enabled
                ? Control.MouseFilterEnum.Stop
                : Control.MouseFilterEnum.Ignore;
        }
    }

    public void SetIntroPartVisibility(bool showHeadParts, bool showTongue, bool showClaws)
    {
        if (!IsNodeReady()) return;

        // Rise uses separate dog instances for the body, paws and foreground tongue.
        // Only the body instance owns the accessory, even when equipment refreshes.
        _introShowsHeadParts = showHeadParts;
        _introShowsClaws = showClaws;
        if (showHeadParts)
            ReapplyCurrentReaction();

        _ears.Visible = showHeadParts;
        _head.Visible = showHeadParts;
        _eyes.Visible = showHeadParts;
        _nose.Visible = showHeadParts && _nose.Texture != null;
        _mouth.Visible = showHeadParts && _mouth.Texture != null;
        if (!showHeadParts)
        {
            _eyewear.Visible = false;
            _headwear.Visible = false;
            _pawAccessory.Visible = false;
        }

        _introShowsTongue = showTongue;
        if (_tongue != null)
            _tongue.Visible = showTongue && _reactionShowsTongue;

        _clawLeft.Visible = showClaws;
        _clawRight.Visible = showClaws;
    }

    public void SetIntroTongueScaleY(float scaleY)
    {
        if (!IsNodeReady() || _tongue == null) return;

        _tongue.Scale = new Vector2(1f, scaleY);
    }

    private void ApplyIntroVisibilityRestrictions()
    {
        // Equipment/skin refreshes must preserve the split Rise instances.
        if (!_introShowsHeadParts)
            foreach (var sprite in new[] { _ears, _head, _eyes, _nose, _mouth, _eyewear, _headwear, _pawAccessory })
                sprite.Visible = false;
        if (!_introShowsClaws)
        {
            _clawLeft.Visible = false;
            _clawRight.Visible = false;
        }
    }

    public void RefreshEquippedHeadwear()
    {
        if (!IsNodeReady()) return;

        if (_gameData == null && _previewHeadwear == null)
        {
            StopHeadwearDropAnimation();
            _headwear.ZIndex = HeadwearBaseZIndex;
            _headwear.Visible = false;
            return;
        }

        var item = _previewHeadwear ?? _gameData?.Inventory.GetEquipped(EItemType.Headwear);
        if (item == null || item.AssetPathList.Count == 0)
        {
            StopHeadwearDropAnimation();
            _equippedHeadwearAssetPath = "";
            _headwearStateInitialized = true;
            _headwear.ZIndex = HeadwearBaseZIndex;
            _headwear.Visible = false;
            return;
        }

        var assetPath = item.AssetPathList[0];
        var path = PlayerInventory.ToResPath(assetPath);
        var texture = GD.Load<Texture2D>(path);
        if (texture == null)
        {
            StopHeadwearDropAnimation();
            _equippedHeadwearAssetPath = assetPath;
            _headwearStateInitialized = true;
            _headwear.Visible = false;
            return;
        }

        var targetPosition = GetAdornmentScenePosition(
            assetPath,
            _headwearReferenceLayerPath,
            _headwearReferenceLocalPosition);
        var shouldAnimateDrop = _headwearStateInitialized
            && !string.Equals(_equippedHeadwearAssetPath, assetPath, System.StringComparison.Ordinal);

        _equippedHeadwearAssetPath = assetPath;
        _headwearStateInitialized = true;
        _headwear.ZIndex = HeadwearBaseZIndex + item.VisualZOffset;
        _headwear.Texture = texture;
        _headwear.Visible = true;

        if (shouldAnimateDrop)
        {
            PlayHeadwearDrop(targetPosition);
            return;
        }

        if (!(_headwearDropTween?.IsRunning() ?? false))
            _headwear.Position = targetPosition;
    }

    private void RefreshEquippedPawAccessory()
    {
        var item = _hasPreviewPawAccessory ? _previewPawAccessory : _gameData?.Inventory.GetEquipped(EItemType.PawAccessory);
        _pawAccessory.ZIndex = _pawAccessoryBaseZIndex;
        if (item == null || item.AssetPathList.Count == 0)
        {
            StopPawAccessoryDropAnimation();
            _equippedPawAccessoryAssetPath = "";
            // _Ready can run before GameData is bound; that is not an equipment change.
            _pawAccessoryStateInitialized = _gameData != null || _hasPreviewPawAccessory;
            _pawAccessory.Texture = null;
            _pawAccessory.Visible = false;
            return;
        }

        var assetPath = item.AssetPathList[0];
        var path = PlayerInventory.ToResPath(assetPath);
        var texture = ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
        _pawAccessory.Texture = texture;
        _pawAccessory.Visible = texture != null && _introShowsHeadParts;
        if (texture == null)
        {
            StopPawAccessoryDropAnimation();
            _equippedPawAccessoryAssetPath = assetPath;
            _pawAccessoryStateInitialized = true;
            GD.PushWarning($"[DogVisual] Paw accessory texture not found: {path}");
            return;
        }

        var targetPosition = GetAdornmentScenePosition(
            assetPath, _pawAccessoryReferenceLayerPath, _pawAccessoryReferenceLocalPosition);
        var shouldAnimateDrop = _pawAccessoryStateInitialized && _introShowsHeadParts
            && !string.Equals(_equippedPawAccessoryAssetPath, assetPath, System.StringComparison.Ordinal);
        _equippedPawAccessoryAssetPath = assetPath;
        _pawAccessoryStateInitialized = true;
        _pawAccessory.ZIndex = _pawAccessoryBaseZIndex + item.VisualZOffset;

        if (shouldAnimateDrop)
        {
            PlayPawAccessoryDrop(targetPosition);
            return;
        }

        // Reactions and other equipment refreshes must not restart or snap an active drop.
        if (!(_pawAccessoryDropTween?.IsRunning() ?? false))
            _pawAccessory.Position = targetPosition;
    }

    private void PlayHeadwearDrop(Vector2 targetPosition)
    {
        StopHeadwearDropAnimation();
        _headwearDropTween = CreateAdornmentDropTween(
            _headwear, targetPosition, _headwearDropHeight, _headwearDropSeconds);
        _headwearDropTween.TweenCallback(Callable.From(() => _headwearDropTween = null!));
    }

    private void StopHeadwearDropAnimation()
    {
        _headwearDropTween?.Kill();
        _headwearDropTween = null!;
    }

    private void PlayPawAccessoryDrop(Vector2 targetPosition)
    {
        StopPawAccessoryDropAnimation();
        _pawAccessoryDropTween = CreateAdornmentDropTween(
            _pawAccessory, targetPosition, _pawAccessoryDropHeight, _pawAccessoryDropSeconds);
        _pawAccessoryDropTween.TweenCallback(Callable.From(() => _pawAccessoryDropTween = null!));
    }

    private void StopPawAccessoryDropAnimation()
    {
        _pawAccessoryDropTween?.Kill();
        _pawAccessoryDropTween = null!;
    }

    private Tween CreateAdornmentDropTween(Sprite2D sprite, Vector2 targetPosition, float height, float seconds)
    {
        sprite.Position = targetPosition + Vector2.Up * Mathf.Max(0f, height);
        var tween = CreateTween();
        tween.TweenProperty(sprite, "position", targetPosition, Mathf.Max(0.01f, seconds))
            .SetTrans(Tween.TransitionType.Bounce)
            .SetEase(Tween.EaseType.Out);
        return tween;
    }

    private void RefreshFixedEyewear()
    {
        if (!IsNodeReady()) return;

        var fileName = CurrentDogSkin.FixedEyewear;
        if (string.IsNullOrEmpty(fileName))
        {
            _eyewear.Visible = false;
            return;
        }

        // New rows store an Assets-relative, versioned path. Only legacy
        // filename-only values need the former v1 directory prefix.
        var assetPath = fileName.Replace('/', '\\');
        if (!assetPath.Contains('\\'))
            assetPath = $"v1\\Eyewear\\{assetPath}";
        var path = PlayerInventory.ToResPath(assetPath);
        var texture = GD.Load<Texture2D>(path);
        if (texture == null)
        {
            _eyewear.Visible = false;
            return;
        }

        _eyewear.Texture = texture;
        _eyewear.Position = GetAdornmentScenePosition(
            assetPath,
            _eyewearReferenceLayerPath,
            _eyewearReferenceLocalPosition);
        _eyewear.Visible = true;
    }

    // 手心（掌心朝上，被桌子挡住）
    // 层级：背景(0) < 狗头(1) < 爪子(1) < 桌子(2)
    public void ShowClawPalm()
    {
        _clawLeft.Visible = true;
        _clawRight.Visible = true;
        _clawLeft.ZAsRelative = false;
        _clawRight.ZAsRelative = false;
        _clawLeft.ZIndex = 1;
        _clawRight.ZIndex = 1;
        SetClawState(_clawLeft, "Palm");
        SetClawState(_clawRight, "Palm");
    }

    // 手背（手背朝上，挡住桌子）
    // 层级：背景(0) < 狗头(1) < 桌子(2) < 爪子(3)
    public void ShowClawBack()
    {
        _clawLeft.Visible = true;
        _clawRight.Visible = true;
        _clawLeft.ZAsRelative = false;
        _clawRight.ZAsRelative = false;
        _clawLeft.ZIndex = 3;
        _clawRight.ZIndex = 3;
        SetClawState(_clawLeft, "Back");
        SetClawState(_clawRight, "Back");
    }

    /// <summary>
    /// Development-tool inspection pose. Showing one paw back and one palm at
    /// the same time makes large eyewear collisions visible in every preview.
    /// Runtime reactions must not call this method.
    /// </summary>
    public void ShowInspectionClaws()
    {
        if (!IsNodeReady()) return;

        StopPawAnimation();
        SetClawPresentation(_clawLeft, "Back", 3);
        SetClawPresentation(_clawRight, "Palm", 1);
    }

    public void HideClaw()
    {
        StopPawAnimation();
        _clawLeft.Visible = false;
        _clawRight.Visible = false;
    }

    // TODO: 待清理。旧动画入口，主流程应通过 DogReaction.Left/RightPawAnimation 驱动。
    // 摇手拒绝动画（双手旋转摆动）
    public void ShakePaw()
    {
        StopPawAnimation();
        float angle = 0.25f; // ~15度
        _pawTween = CreateTween().SetParallel(true);
        _pawTween.TweenProperty(_clawLeft, "rotation", angle, 0.06);
        _pawTween.TweenProperty(_clawRight, "rotation", -angle, 0.06);
        _pawTween.Chain().TweenProperty(_clawLeft, "rotation", -angle, 0.06);
        _pawTween.TweenProperty(_clawRight, "rotation", angle, 0.06);
        _pawTween.Chain().TweenProperty(_clawLeft, "rotation", angle * 0.6f, 0.05);
        _pawTween.TweenProperty(_clawRight, "rotation", -angle * 0.6f, 0.05);
        _pawTween.Chain().TweenProperty(_clawLeft, "rotation", 0f, 0.04);
        _pawTween.TweenProperty(_clawRight, "rotation", 0f, 0.04);
    }

    private void SetClawState(Node2D claw, string state)
    {
        var back = claw.GetNode<Sprite2D>("Claw_Back_Left");
        var palm = claw.GetNode<Sprite2D>("Claw_Palm_Left");
        back.Visible = state == "Back";
        palm.Visible = state == "Palm";
    }

    private DogAppearanceSpec CurrentDogSkin => _previewAppearance
        ?? _dogSkin
        ?? DogAppearanceSpec.FromDogSkin(LubanData.Tables.TbDogSkin.Get(1001));

    private static DogAppearanceSpec ResolveEquippedAppearance(Item dogItem)
    {
        if (dogItem == null)
            return null;

        var skin = LubanData.Tables.TbDogSkin.GetOrDefault(dogItem.SkinId);
        return skin == null ? null : DogAppearanceSpec.FromDogSkin(skin);
    }

    private string DogResPath(string fileName)
    {
        return PlayerInventory.ToResPath($"{CurrentDogSkin.FolderPath}\\{fileName}");
    }

    private void SetDogTexture(Sprite2D sprite, string fileName)
    {
        var texture = GD.Load<Texture2D>(DogResPath(fileName));
        if (texture != null)
        {
            sprite.Texture = texture;
            var reference = _partReferences[sprite];
            var position = GetAdornmentScenePosition(DogResPath(fileName), reference.Path, reference.Position);
            // The shared left palm mirrors the PSD right-palm image; mirror its
            // center delta too. ClawRight then mirrors the whole prefab back.
            if (sprite.FlipH)
                position.X = 2f * reference.Position.X - position.X;
            sprite.Position = position;
            if (sprite == _tongue) _tongueRestPosition = position;
        }
    }

    public void SetHeadClippingEnabled(bool enabled)
    {
        if (_headClippingEnabled == enabled) return;
        _headClippingEnabled = enabled;
        if (!IsNodeReady()) return;
        ((ShaderMaterial)_head.Material).SetShaderParameter("clip_enabled", enabled);
    }

    private void ApplyFaceParts()
    {
        ApplyOptionalFacePart(_nose, CurrentDogSkin.DefaultNose);
        ApplyOptionalFacePart(_mouth, CurrentDogSkin.DefaultMouse);
        // Crop only the head; tongue and paws keep their existing foreground layers.
        ((ShaderMaterial)_head.Material).SetShaderParameter("clip_enabled", _headClippingEnabled);
        ((ShaderMaterial)_head.Material).SetShaderParameter("cutoff_y",
            _head.GetParent<Node2D>().ToLocal(_headClipBoundary.GlobalPosition).Y - _head.Position.Y);
    }

    private void ApplyOptionalFacePart(Sprite2D sprite, string fileName)
    {
        sprite.Texture = string.IsNullOrWhiteSpace(fileName) ? null : GD.Load<Texture2D>(DogResPath(fileName));
        sprite.Visible = sprite.Texture != null;
        if (sprite.Visible)
            sprite.Position = GetScenePosition(DogResPath(fileName));
    }

    private void ReapplyCurrentReaction()
    {
        var trigger = _currentReaction;
#if !DEMO_BUILD && !RECORDING_BUILD
        trigger = RoomPokerReaction ?? trigger;
#endif
        ApplyReactionVisual(ResolveReaction(trigger));
    }

    private DogReactionVisual ResolveReaction(EDogReactionTrigger trigger)
    {
        var reaction = LubanData.Tables.TbDogReaction.GetOrDefault((int)trigger);
        if (reaction == null)
            return DogReactionVisual.Default;

        if (reaction.AssetRef == EDogReactionTrigger.Bespoke)
            return ResolveBespokeReaction(reaction.Id);

        var result = DogReactionVisual.Default;
        if (reaction.AssetRef != EDogReactionTrigger.None && reaction.AssetRef != EDogReactionTrigger.Bespoke)
            result = ResolveReaction(reaction.AssetRef);

        if (!string.IsNullOrEmpty(reaction.EarAsset))
            result.EarAsset = reaction.EarAsset;
        if (!string.IsNullOrEmpty(reaction.EyeAsset))
            result.EyeAsset = reaction.EyeAsset;
        if (!string.IsNullOrEmpty(reaction.MouseAsset))
            result.MouseAsset = reaction.MouseAsset;
        if (!string.IsNullOrEmpty(reaction.OverrideHeadwear))
            result.OverrideHeadwear = reaction.OverrideHeadwear;
        if (!string.IsNullOrEmpty(reaction.LeftPawAnimation))
            result.LeftPawAnimation = reaction.LeftPawAnimation;
        if (!string.IsNullOrEmpty(reaction.RightPawAnimation))
            result.RightPawAnimation = reaction.RightPawAnimation;
        if (!string.IsNullOrEmpty(reaction.TongueAnimation))
            result.TongueAnimation = reaction.TongueAnimation;
        if (reaction.DogReactionTrigger == EDogReactionTrigger.Hello
            || reaction.AssetRef == EDogReactionTrigger.Hello)
            result.IsHello = true;

        return result;
    }

    private DogReactionVisual ResolveBespokeReaction(int reactionId)
    {
        return reactionId switch
        {
            2004 => DogReactionVisual.Default,
            2008 => DogReactionVisual.Default,
            _ => DogReactionVisual.Default,
        };
    }

    private void ApplyReactionVisual(DogReactionVisual visual)
    {
        var skin = CurrentDogSkin;
        var eyeAsset = ResolveDogAsset(visual.EyeAsset, skin.DefaultEyes, "EyeAsset");
        var earAsset = ResolveDogAsset(visual.EarAsset, skin.DefaultEars, "EarAsset");
        var mouseAsset = ResolveDogAsset(visual.MouseAsset, skin.DefaultMouse, "MouseAsset");

        SetDogTexture(_head, skin.Head);
        ApplyFaceParts();

        ApplyOptionalFacePart(_mouth, mouseAsset);
        _reactionShowsTongue = visual.MouseAsset != "Mouse_Silent" || string.IsNullOrWhiteSpace(skin.MouseSilent);
        if (_tongue != null)
            _tongue.Visible = _introShowsTongue && _reactionShowsTongue;

        SetDogTexture(_eyes, eyeAsset);

        SetDogTexture(_ears, earAsset);

        if (_tongue != null)
        {
            StopTongueAnimation();
            _desktopTongueTimer = 0f;
            _desktopTongueActiveTimer = 0f;
            _desktopTongueBeatTimer = 0f;
            _desktopTongueBurstTimer = 0f;
            _desktopTongueBurstCount = 0;
            _desktopTongueExtended = false;
            SetDogTexture(_tongue, skin.TongueRegular);
        }

        // _head.ZIndex = 1;
        // _eyes.ZIndex = 1;
        // _ears.ZIndex = 1;
        // if (_tongue != null)
        //     _tongue.ZIndex = 1;
        // _eyewear.ZIndex = 1;
        // _headwear.ZIndex = 1;

        ApplyClawTextures();
        ApplyPawVisual(visual);
        RefreshEquippedHeadwear();
        RefreshEquippedPawAccessory();

        if (_previewHeadwear == null && !string.IsNullOrEmpty(visual.OverrideHeadwear))
            ApplyHeadwearOverride(visual.OverrideHeadwear);

        RefreshFixedEyewear();

        ApplyTongueVisual(visual);
        ApplyIntroVisibilityRestrictions();
    }

    private void ApplyBaseAppearance(string eyesFileName, string earsFileName)
    {
        var skin = CurrentDogSkin;
        _reactionShowsTongue = true;
        if (_tongue != null)
            _tongue.Visible = _introShowsTongue;

        SetDogTexture(_head, skin.Head);
        ApplyFaceParts();

        SetDogTexture(_eyes, eyesFileName);

        SetDogTexture(_ears, earsFileName);

        if (_tongue != null)
        {
            SetDogTexture(_tongue, skin.TongueRegular);
        }

        // // 狗身体层级：背景(0) < 狗(1) < 桌子(2)
        // _head.ZIndex = 1;
        // _eyes.ZIndex = 1;
        // _ears.ZIndex = 1;
        // if (_tongue != null)
        //     _tongue.ZIndex = 1;
        // _eyewear.ZIndex = 1;
        // _headwear.ZIndex = 1;

        ApplyClawTextures();
        ShowClawBack();
        _eyewear.Visible = false;
        RefreshEquippedHeadwear();
        RefreshEquippedPawAccessory();
        ApplyIntroVisibilityRestrictions();
    }

    private void ApplyHeadwearOverride(string assetPath)
    {
        var texture = GD.Load<Texture2D>(PlayerInventory.ToResPath(assetPath));
        if (texture == null) return;

        StopHeadwearDropAnimation();
        _headwear.Texture = texture;
        _headwear.Position = GetAdornmentScenePosition(
            assetPath,
            _headwearReferenceLayerPath,
            _headwearReferenceLocalPosition);
        _headwear.Visible = true;
    }

    private void ApplyPawVisual(DogReactionVisual visual)
    {
        StopPawAnimation();
        if (visual.IsHello)
        {
            PlayHelloPawAnimation();
            return;
        }

        var left = visual.LeftPawAnimation;
        var right = visual.RightPawAnimation;
        if (left.Contains("手心") || right.Contains("手心"))
            ShowClawPalm();
        else
            ShowClawBack();

        if (left.Contains("摆手") || right.Contains("摆手"))
            ShakePaw();
    }

    /// <summary>
    /// 1009 Hello 的约定动作：左爪保持手背，右爪翻手心并摆两次。
    /// 2009 通过 AssetRef=1009 继承同一套动作。
    /// </summary>
    private void PlayHelloPawAnimation()
    {
        SetClawPresentation(_clawLeft, "Back", 3);
        SetClawPresentation(_clawRight, "Palm", 1);

        const float waveAngle = 0.20f;
        _pawTween = CreateTween();
        _pawTween.TweenProperty(_clawRight, "rotation", waveAngle, 0.09)
            .SetEase(Tween.EaseType.Out)
            .SetTrans(Tween.TransitionType.Quad);
        _pawTween.TweenProperty(_clawRight, "rotation", -waveAngle, 0.11)
            .SetEase(Tween.EaseType.InOut)
            .SetTrans(Tween.TransitionType.Quad);
        _pawTween.TweenProperty(_clawRight, "rotation", waveAngle * 0.8f, 0.10)
            .SetEase(Tween.EaseType.InOut)
            .SetTrans(Tween.TransitionType.Quad);
        _pawTween.TweenProperty(_clawRight, "rotation", -waveAngle * 0.65f, 0.10)
            .SetEase(Tween.EaseType.InOut)
            .SetTrans(Tween.TransitionType.Quad);
        _pawTween.TweenProperty(_clawRight, "rotation", 0f, 0.08)
            .SetEase(Tween.EaseType.Out)
            .SetTrans(Tween.TransitionType.Quad);
    }

    private void SetClawPresentation(Node2D claw, string state, int zIndex)
    {
        claw.Visible = true;
        claw.ZAsRelative = false;
        claw.ZIndex = zIndex;
        SetClawState(claw, state);
    }

    private void ApplyTongueVisual(DogReactionVisual visual)
    {
        if (_tongue == null || !_reactionShowsTongue) return;

        if (visual.TongueAnimation.Contains("哈气"))
            PlayTonguePant();
    }

    private void PlayTonguePant()
    {
        if (_tongue == null) return;

        StopTongueAnimation();
        var basePosition = _tongue.Position;
        _tongueTween = CreateTween();
        _tongueTween.SetLoops(Mathf.Max(1, _tonguePantLoops));
        _tongueTween.TweenProperty(_tongue, "position", basePosition + new Vector2(0, _tonguePantOffset), _tonguePantStepDuration);
        _tongueTween.TweenProperty(_tongue, "position", basePosition, _tonguePantStepDuration);
        _tongueTween.TweenProperty(_tongue, "position", basePosition - new Vector2(0, _tonguePantOffset), _tonguePantStepDuration);
        _tongueTween.TweenProperty(_tongue, "position", basePosition, _tonguePantStepDuration);
    }

    private void StopTongueAnimation()
    {
        if (_tongueTween == null) return;

        _tongueTween.Kill();
        _tongueTween = null;
    }

    private void StopPawAnimation()
    {
        _pawTween?.Kill();
        _pawTween = null;
        _clawLeft.Rotation = 0f;
        _clawRight.Rotation = 0f;
    }

    private string ResolveDogAsset(string asset, string defaultAsset, string column)
    {
        if (string.IsNullOrEmpty(asset) || asset == "默认")
            return defaultAsset;
        var skin = CurrentDogSkin;
        string value = (column, asset) switch
        {
            ("EarAsset", "DefaultEars") => skin.DefaultEars,
            ("EarAsset", "Ears_Normal") => skin.EarsNormal,
            ("EarAsset", "Ears_Drooped") => skin.EarsDrooped,
            ("EyeAsset", "DefaultEyes") => skin.DefaultEyes,
            ("EyeAsset", "Eyes_NormalMood") => skin.EyesNormalMood,
            ("EyeAsset", "Eyes_Bored") => skin.EyesBored,
            ("EyeAsset", "Eyes_Happy") => skin.EyesHappy,
            ("EyeAsset", "Eyes_Admiring") => skin.EyesAdmiring,
            ("EyeAsset", "Eyes_Stunned") => skin.EyesStunned,
            ("EyeAsset", "Eyes_Signaling") => skin.EyesSignaling,
            ("MouseAsset", "DefaultMouse") => skin.DefaultMouse,
            ("MouseAsset", "Mouse_Silent") => skin.MouseSilent,
            _ => null,
        };
        if (value == null)
            GD.PushWarning($"[小狗表情] {column} 引用了无效字段“{asset}”，使用默认素材。");
        return string.IsNullOrWhiteSpace(value) ? defaultAsset : value;
    }

    private void ApplyClawTextures()
    {
        var skin = CurrentDogSkin;
        SetClawTextures(_clawLeft, skin.ClawLeftBack, skin.ClawRightPalms);
        SetClawTextures(_clawRight, skin.ClawLeftBack, skin.ClawRightPalms);
    }

    private void SetClawTextures(Node2D claw, string backFileName, string palmFileName)
    {
        var back = claw.GetNode<Sprite2D>("Claw_Back_Left");
        var palm = claw.GetNode<Sprite2D>("Claw_Palm_Left");
        SetDogTexture(back, backFileName);
        SetDogTexture(palm, palmFileName);
    }

    private (string eyes, string ears) GetSignalTextureNames(DogSignal signal)
    {
        var skin = CurrentDogSkin;
        return signal switch
        {
            DogSignal.Bored => (skin.EyesBored, skin.EarsDrooped),
            DogSignal.Happy => (skin.EyesHappy, skin.EarsNormal),
            DogSignal.LuckyEye => (skin.EyesAdmiring, skin.EarsNormal),
            DogSignal.TopTier => (skin.EyesAdmiring, skin.EarsNormal),
            _ => (skin.EyesNormalMood, skin.EarsNormal),
        };
    }

    private struct DogReactionVisual
    {
        public string EarAsset;
        public string EyeAsset;
        public string MouseAsset;
        public string OverrideHeadwear;
        public string LeftPawAnimation;
        public string RightPawAnimation;
        public string TongueAnimation;
        public bool IsHello;

        public static DogReactionVisual Default => new()
        {
            EarAsset = "默认",
            EyeAsset = "默认",
            MouseAsset = "默认",
            OverrideHeadwear = "",
            LeftPawAnimation = "手背",
            RightPawAnimation = "手背",
            TongueAnimation = "正常",
            IsHello = false,
        };
    }

    private static string NormalizeLayerPath(string path)
    {
        path = path.Replace('\\', '/');
        const string assetsPrefix = "res://Assets/";
        if (path.StartsWith(assetsPrefix))
            path = path[assetsPrefix.Length..];
        return path;
    }

    private static string GetLayerPath(Texture2D texture)
    {
        return texture == null ? string.Empty : NormalizeLayerPath(texture.ResourcePath);
    }

    private static float ReadFloat(Godot.Collections.Dictionary d, string preferredKey, string fallbackKey)
    {
        return d.ContainsKey(preferredKey)
            ? (float)d[preferredKey].AsDouble()
            : (float)d[fallbackKey].AsDouble();
    }

    private void RegisterHitButton(Button button)
    {
        if (button == null)
            return;

        _hitButtons.Add(button);
        button.Pressed += () => EmitSignal(SignalName.DogClicked);
    }
}
