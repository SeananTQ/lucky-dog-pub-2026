using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DataTables;

namespace LuckyDogRise;

public partial class SystemPanelController : CanvasLayer
{
    private static readonly Color PendingScaleValueColor = new(0.4f, 0.8784314f, 0.69803923f, 1f);
#if DEBUG
    [Signal] public delegate void RandomizeRequestedEventHandler();
    [Signal] public delegate void RandomizeDogRequestedEventHandler();
    [Signal] public delegate void RandomAcquireItemRequestedEventHandler();
    [Signal] public delegate void DebugGrantChipsRequestedEventHandler();
    [Signal] public delegate void DebugGrantLuckyDealsRequestedEventHandler();
    [Signal] public delegate void DogReactionRequestedEventHandler(int trigger);
    [Signal] public delegate void GlobalMouseListeningDisabledChangedEventHandler(bool disabled);
    [Signal] public delegate void SteamMockPanelVisibilityChangedEventHandler(bool visible);
    [Signal] public delegate void DebugDemoExperienceResetRequestedEventHandler();
    [Signal] public delegate void DebugPokerQuickBarDiscoveryResetRequestedEventHandler();
#endif
    [Signal] public delegate void SwitchToPlayRequestedEventHandler();
    [Signal] public delegate void SwitchToBossKeyRequestedEventHandler();
    [Signal] public delegate void QuitRequestedEventHandler();
    [Signal] public delegate void QuitAfterWishlistRequestedEventHandler();
    [Signal] public delegate void DesktopBgmPlaybackChangedEventHandler(bool enabled);
    [Signal] public delegate void BlindBoxBubbleVisibilityChangedEventHandler();
    [Signal] public delegate void CounterLayoutChangedEventHandler();
    [Signal] public delegate void DesktopPetScalePreviewRequestedEventHandler(int step);
    [Signal] public delegate void DesktopPetScaleConfirmedEventHandler(int step);
    [Signal] public delegate void DesktopPetScaleCanceledEventHandler();
    [Signal] public delegate void DesktopPetScaleModeSwitchRequestedEventHandler();
    [Signal] public delegate void OtherUiScalePreviewRequestedEventHandler(int step);
    [Signal] public delegate void OtherUiScaleConfirmedEventHandler(int step);
    [Signal] public delegate void OtherUiScaleCanceledEventHandler();
    [Signal] public delegate void OpenStateChangedEventHandler(bool open);
    [Signal] public delegate void CollectionVictoryCelebratedEventHandler();

    [Export] private Label _buildVersionLabel = null!;
    [Export] private Label _globalInputChipsEarnedLabel = null!;
    [Export] private OptionButton _armAppearanceOption = null!;
    [Export] private OptionButton _pokerFrameRateOption = null!;
    [Export] private CheckButton _vsyncToggle = null!;
    [Export] private Label _onlineSettingsLabel = null!;
    [Export] private HSeparator _onlineSettingsSeparator = null!;
    [Export] private HBoxContainer _autoChatRow = null!;
    [Export] private Label _autoChatLabel = null!;
    [Export] private CheckButton _autoChatToggle = null!;
    [Export] private CheckButton _disableGlobalMouseListeningToggle = null!;
    [Export] private CheckButton _mischiefPokerEntryToggle = null!;
    [Export] private Button _updateAndRestartButton = null!;
    [Export] private Label _updateAndRestartStatusLabel = null!;
    [Export] private Button _exportDiagnosticsButton = null!;
    [Export] private Label _exportDiagnosticsStatusLabel = null!;
    [Export] private PackedScene _linkTreeBannerScene = null!;
    [Export] private float _qualifiedGiftBannerHeight = 104f;

    public bool IsOpen => _panel.Visible;
    public Rect2 PanelRect => new(_panel.Position, PanelSize);

    public float TopActionAreaHeight
    {
        get
        {
            if (_panel == null || _settingsActionRow == null)
                return 100f * _renderScale;

            var panelTransform = _panel.GetGlobalTransformWithCanvas();
            var actionTransform = _settingsActionRow.GetGlobalTransformWithCanvas();
            var panelTop = panelTransform.Origin.Y;
            var actionBottom = (actionTransform * new Vector2(0f, _settingsActionRow.Size.Y)).Y;
            var height = actionBottom - panelTop;
            return height > 0f ? height : 100f * _renderScale;
        }
    }

    public Vector2 PanelSize
    {
        get
        {
            var s = _panel.Size;
            var min = _panel.CustomMinimumSize;
            return new Vector2(Mathf.Max(s.X, min.X), Mathf.Max(s.Y, min.Y)) * _renderScale;
        }
    }

    private Vector2 PanelDesignSize => PanelSize / _renderScale;
    private float _renderScale = 1f;
    public float RenderScale => _renderScale;
    private Font _popupSourceFont = null!;
    private readonly Dictionary<int, Font> _popupFontsByOversampling = new();
    private readonly Dictionary<ulong, Font> _buttonSourceFonts = new();
    private readonly Dictionary<string, Font> _buttonFontsBySourceAndOversampling = new();

    private PanelContainer _panel = null!;
    private ScrollContainer _panelScroll = null!;
    private Tween _tween = null!;
    private const float PanelScrollDragThreshold = 8f;
    private bool _panelScrollDragPotential;
    private bool _panelScrollDragging;
    private Vector2 _panelScrollDragStartPosition;
    private int _panelScrollDragStartValue;
    private BaseButton _panelScrollPressedButton;
    private bool _panelScrollDisabledPressedButton;

    // 页签按钮
    private Button _settingsTab = null!;
    private Button _wardrobeTab = null!;
    private Button _linkTreeTab = null!;
    private Button _collectionEventTab = null!;
    private Button _outfitPresetTab = null!;
    private Button _roomTab;
    private VBoxContainer _roomContent;
    private int _roomTabIndex = -1;
    private DemoRoomPreviewController _demoRoomPreview;
#if !DEMO_BUILD && !RECORDING_BUILD
    private Rooms.InGameRoomPreview _roomPreview;
    private ConfirmOverlayController _roomKickConfirm;
    private ConfirmOverlayController _roomJoinFailureNotice;
    private ConfirmOverlayController _roomGamePauseConfirm;
    private Rooms.RoomGameProposalOverlay _roomGameProposal;
    public event Action<Rooms.RoomClient> RoomPreviewCreated;
    public event Action<Rooms.RoomClient> RoomPokerPreviewRequested;
    public void ShowPokerPreviewNotice(string text) => _roomPreview?.ShowPokerPreviewNotice(text);
    public Rooms.RoomPokerLobbyView RoomPokerLobby => _roomPreview?.PokerLobby;
#if DEBUG
    public void PrepareNetworkPokerMock(bool localHost)
    {
        if (ShowRoomPage()) _roomPreview?.PrepareNetworkPokerMock(localHost);
    }
    public void SetNetworkPokerMockChat(bool enabled) => _roomPreview?.SetNetworkPokerMockChat(enabled);
    public void TestNetworkPokerRecovery(int action) => _roomPreview?.TestNetworkPokerRecovery(action);
#endif
    public bool HasRoomModal => _roomKickConfirm?.Visible == true || _roomGamePauseConfirm?.Visible == true
        || _roomGameProposal?.Visible == true || _roomJoinFailureNotice?.Visible == true;
    public bool HasPendingRoomJoinFailure => _roomPreview?.HasPendingJoinFailureNotice == true;
    public bool HasPendingRoomGameProposal => _roomPreview?.HasPendingGameProposalPresentation == true;
#endif
#if DEBUG
    private Button _debugTab = null!;
#endif

    // 页签内容容器
    private VBoxContainer _settingsContent = null!;
    private VBoxContainer _wardrobeContent = null!;
    private VBoxContainer _linkTreeContent = null!;
    private VBoxContainer _externalLinkGroup = null!;
    private VBoxContainer _qualifiedGiftGroup = null!;
    private HSeparator _linkTreeDivider = null!;
    private CollectionEventPageController _collectionEventContent = null!;
    private CollectionCelebrationConfettiController _collectionCelebrationConfetti = null!;
    private Tween _collectionEventRewardScrollTween;
    private bool _collectionEventRewardClaimInProgress;
    private bool _collectionEventCelebrationTestInProgress;
    private const int CollectionEventReminderSequenceStep = 6;
    private const double CollectionEventRecentVisitSeconds = 60.0;
    private double _collectionEventLastVisitEndedAtSeconds = double.NegativeInfinity;
    private WishlistCallToActionOverlayController _wishlistCallToActionOverlay = null!;
    private WishlistCallToActionReason _wishlistCallToActionReason;
    private VBoxContainer _outfitPresetContent = null!;
    private VBoxContainer _outfitPresetSlots = null!;
    private Control _linkTreeStatusCenter = null!;
    private Label _linkTreeStatusLabel = null!;
#if DEBUG
    private VBoxContainer _debugContent = null!;
#endif
    private Control _settingsActionTopGap = null!;
    private Control _settingsActionRow = null!;
    private Control _settingsActionBottomGap = null!;
    private Control _settingsActionSep = null!;
    private Button _switchToPlayBtn = null!;
    private Button _switchToBossKeyBtn = null!;

    private enum WishlistCallToActionReason
    {
        None,
        CollectionCompleted,
        Multiplayer,
        Exit,
    }

    // Settings 页
    private HSlider _sfxVolumeSlider = null!;
    private HSlider _bgmVolumeSlider = null!;
    private Label _sfxVolumeValueLabel = null!;
    private Label _bgmVolumeValueLabel = null!;
    private CheckButton _desktopBgmToggle = null!;
    private CheckButton _rightClickQuickModeSwitchToggle = null!;
    private CheckButton _preventAccidentalDragToggle = null!;
    private OptionButton _languageOption = null!;
    private OptionButton _displayOption = null!;
    private HSlider _desktopPetScaleSlider = null!;
    private Label _desktopPetScaleValueLabel = null!;
    private Button _desktopPetScaleApplyButton = null!;
    private ConfirmOverlayController _desktopScaleConfirm = null!;
    private ConfirmOverlayController _desktopScaleModeSwitchConfirm = null!;
    private int _confirmedDesktopPetScaleStep = SettingsManager.DefaultDesktopPetScaleStep;
    private int _pendingDesktopPetScaleStep = -1;
    private HSlider _otherUiScaleSlider = null!;
    private Label _otherUiScaleValueLabel = null!;
    private Button _otherUiScaleApplyButton = null!;
    private ConfirmOverlayController _otherUiScaleConfirm = null!;
    private int _confirmedOtherUiScaleStep = SettingsManager.DefaultOtherUiScaleStep;
    private int _pendingOtherUiScaleStep = -1;
    private bool _isBossKeyMode = true;
#if DEBUG
    private OptionButton _saveDataModeOption = null!;
#endif
    private CheckButton _blindBoxBubbleToggle = null!;
    private CheckButton _quickStartAfterWinToggle = null!;
    private CheckButton _autoEquipToggle = null!;
    private CheckButton _taskbarSnapToggle = null!;
    private bool _refreshingArmAppearanceOption;

#if DEBUG
    // Debug 页
    private ConfirmOverlayController _resetSaveConfirm = null!;
    private enum DebugResetConfirmation
    {
        Save,
        PlayerProgress,
        DemoExperience,
    }
    private Label _seedLabel = null!;
    private Label _playTimeLabel = null!;
    private Label _luckyDealBuffLabel = null!;
    private Button _blindBoxDebugToggle = null!;
    private Control _blindBoxDebugContent = null!;
    private Label _blindBoxDebugLabel = null!;
    private CheckButton _blindBoxPaymentSourceLabelsToggle = null!;
    private CheckButton _blindBoxLocalTestModeToggle = null!;
    private Label _blindBoxLocalTestPreparedRewardCount = null!;
    private Button _blindBoxLocalTestPreparedRewardDecrease = null!;
    private Button _blindBoxLocalTestPreparedRewardIncrease = null!;
    private Button _blindBoxLocalTestAdvance = null!;
    private Button _blindBoxLocalTestClear = null!;
    private Label _playerProgressDebugLabel = null!;
    private OptionButton _playerProgressMultiplierOption = null!;
    private LineEdit _seedInput = null!;
    private OptionButton _reactionOption = null!;
    private int _currentSeed;
    private double _debugTimeRefreshTimer;
    private DebugResetConfirmation _resetConfirmation = DebugResetConfirmation.Save;
    private bool _steamMockActive;
    private CheckButton _showDeveloperLauncherNextStartupToggle = null!;
    private CheckButton _replayFirstUseGuidanceOnStartupToggle = null!;
    private CheckButton _wishlistPageOpenedDebugToggle = null!;
#endif

    // Wardrobe 页
    private RecoveredItemsOverlayController _recoveredItemsOverlay = null!;
    private RecoveredItemsOverlayController _linkTreeRewardsOverlay = null!;
    private LinkTreeRewardEntry _displayedLinkTreeReward;
    private bool _closingPanel;
#if DEBUG
    private bool _recoveredItemsMockPreviewActive;
#endif
    private GridContainer _wardrobeGrid = null!;
    private Control _emptyWardrobeCenter = null!;
    private HBoxContainer _typeFilterRow = null!;
    private TabGroup _selectedTab = null!;
    private Label _emptyWardrobeLabel = null!;
    private GameData _gameData = null!;
    private IGamePlatformService _platformService = null!;
    private IPlatformInventoryService _inventoryService;
    private IRecoverablePlatformService _recoverablePlatformService;
    private LinkTreePageState _linkTreePageState = LinkTreePageState.Loading;
    private double _linkTreeLoadingElapsedSeconds;
    private bool _linkTreeShowRecoveryAdvice;
    private bool _refreshLinkTreeSelectionOnNextInventorySnapshot = true;
    private double _linkTreeInventoryRecheckRemainingSeconds = -1.0;
    private int _linkTreeInventoryRecheckAttemptCount;
    public GameData GameData
    {
        get => _gameData;
        set
        {
            if (_gameData != null)
            {
                _gameData.EquipmentChanged -= RefreshWardrobeGrid;
                _gameData.InventoryChanged -= RefreshWardrobeGrid;
                _gameData.RefreshmentStateChanged -= RefreshWardrobeGrid;
                _gameData.EquipmentChanged -= RefreshArmAppearanceSelection;
                _gameData.InventoryChanged -= BuildArmAppearanceOptions;
                _gameData.ChipsChanged -= OnChipsChangedForGlobalInputLabel;
                _gameData.BlindBoxStateChanged -= OnSharedInventoryTransactionStateChanged;
                _gameData.OutfitPresetsChanged -= RebuildOutfitPresetSlots;
                _gameData.RecoveredItemsChanged -= RefreshRecoveredItemsOverlay;
            }

            _gameData = value;
            _gameData.EquipmentChanged += RefreshWardrobeGrid;
            _gameData.InventoryChanged += RefreshWardrobeGrid;
            _gameData.RefreshmentStateChanged += RefreshWardrobeGrid;
            _gameData.EquipmentChanged += RefreshArmAppearanceSelection;
            _gameData.InventoryChanged += BuildArmAppearanceOptions;
            _gameData.ChipsChanged += OnChipsChangedForGlobalInputLabel;
            _gameData.BlindBoxStateChanged += OnSharedInventoryTransactionStateChanged;
            _gameData.OutfitPresetsChanged += RebuildOutfitPresetSlots;
            _gameData.RecoveredItemsChanged += RefreshRecoveredItemsOverlay;
            ConfigureCollectionEventPage();
            EnsureCurrentTabReady();
            if (IsNodeReady())
            {
                BuildArmAppearanceOptions();
                RefreshGlobalInputChipsEarnedLabel();
                RefreshRecoveredItemsOverlay();
                if (BuildCapabilities.LocalLinkTreeRewards)
                    RefreshLinkTreePageFromPlatformState();
#if DEBUG
                RefreshBlindBoxLocalTestControls();
                RefreshWishlistPageOpenedDebugToggle();
#endif
            }
        }
    }

    public IGamePlatformService PlatformService
    {
        get => _platformService;
        set
        {
            if (_inventoryService != null)
            {
                _inventoryService.InventorySnapshotChanged -= OnPlatformInventorySnapshotChanged;
                _inventoryService.PromoItemGrantCompleted -= OnPlatformPromoItemGrantCompleted;
            }
            if (_recoverablePlatformService != null)
            {
                _recoverablePlatformService.ConnectionStateChanged -= OnPlatformConnectionStateChanged;
                _recoverablePlatformService.InventoryTrustStateChanged -= OnPlatformInventoryTrustStateChanged;
            }

            _platformService = value;
#if !DEMO_BUILD && !RECORDING_BUILD
            _roomPreview?.Configure(_platformService, _gameData);
#endif
            _inventoryService = BuildCapabilities.SteamInventory
                ? value as IPlatformInventoryService
                : null;
            _recoverablePlatformService = BuildCapabilities.LinkTree && !BuildCapabilities.LocalLinkTreeRewards
                ? value as IRecoverablePlatformService
                : null;
            if (_inventoryService != null)
            {
                _inventoryService.InventorySnapshotChanged += OnPlatformInventorySnapshotChanged;
                _inventoryService.PromoItemGrantCompleted += OnPlatformPromoItemGrantCompleted;
            }
            if (_recoverablePlatformService != null)
            {
                _recoverablePlatformService.ConnectionStateChanged += OnPlatformConnectionStateChanged;
                _recoverablePlatformService.InventoryTrustStateChanged += OnPlatformInventoryTrustStateChanged;
            }

            if (IsNodeReady())
            {
#if DEBUG
                ConfigureSteamMockLinkTreeGrants();
#endif
                if (BuildCapabilities.LinkTree)
                    InitializeLinkTreeInventory();
                RefreshUpdateAndRestartAvailability();
            }
        }
    }

    private readonly List<Button> _tabs = new();
    private readonly List<Control> _tabContents = new();
    private readonly List<LinkTreeRewardEntry> _linkTreeRewardEntries = new();
    private readonly Dictionary<Button, TabGroup> _filterTabs = new();
    private readonly List<Button> _typeFilterButtons = new();
    private static readonly StringName PanelTopTabStyle = "PanelTopTab";
    private static readonly StringName PanelTopTabSelectedStyle = "PanelTopTabSelected";
    private static readonly StringName CategoryTabStyle = "CategoryTab";
    private static readonly StringName CategoryTabSelectedStyle = "CategoryTabSelected";
    private static readonly string[] LocaleOptions =
    [
        L10n.SystemLocale,
        L10n.EnglishLocale,
        L10n.SimplifiedChineseLocale,
        L10n.TraditionalChineseLocale,
        L10n.JapaneseLocale,
        L10n.KoreanLocale,
        L10n.SpanishSpainLocale,
        L10n.SpanishLatinAmericaLocale,
        L10n.PortugueseBrazilLocale,
        L10n.PortuguesePortugalLocale,
        L10n.RussianLocale,
        L10n.FrenchLocale,
        L10n.GermanLocale,
        L10n.DanishLocale,
        L10n.IndonesianLocale,
        L10n.NorwegianLocale,
        L10n.SwedishLocale,
        L10n.DutchLocale,
        L10n.VietnameseLocale,
        L10n.MalayLocale,
        L10n.UkrainianLocale,
    ];
    private static readonly int[] PokerFrameRateOptions = [60, 30, 20, 15];
    private static readonly Color LinkTreeGiftLockedColor = new(0.6039216f, 0.70980394f, 0.7411765f, 1f);
    private static readonly Color LinkTreeGiftReadyColor = new(0f, 0.78039217f, 0.40392157f, 1f);
    private static readonly Color LinkTreeGiftClaimedColor = new(1f, 1f, 1f, 0f);
    private static readonly Color LinkTreeBusyImageModulate = new(0.4f, 0.4f, 0.4f, 1f);
    private const double LinkTreeRecoveryAdviceDelaySeconds = 10.0;
    private static readonly double[] LinkTreeInventoryRecheckDelaysSeconds = [1.0, 2.0, 4.0, 8.0, 8.0];
    private static readonly Vector2 LinkTreeRewardFeedbackStartScale = new(0.62f, 0.62f);
    private static readonly Vector2 LinkTreeRewardFeedbackRestScale = Vector2.One;
    private static readonly Vector2 LinkTreeRewardFeedbackEndScale = new(0.72f, 0.72f);
    private const double LinkTreeRewardFeedbackHoldSeconds = 0.5;
    private static readonly IReadOnlyDictionary<int, Texture2D> TabIconsByGroupId = new Dictionary<int, Texture2D>
    {
        [1001] = GD.Load<Texture2D>("res://Assets/UI/Icon/TabIcon_Dog.svg"),
        [1002] = GD.Load<Texture2D>("res://Assets/UI/Icon/TabIcon_Headwear.svg"),
        [1004] = GD.Load<Texture2D>("res://Assets/UI/Icon/TabIcon_Player.svg"),
        [1005] = GD.Load<Texture2D>("res://Assets/UI/Icon/TabIcon_Theme.svg"),
        [1006] = GD.Load<Texture2D>("res://Assets/UI/Icon/TabIcon_Refreshment.svg"),
    };
    private const string ArmColorChipPathPrefix = "res://Assets/UI/Icon/Arm_ColorChip_";
    private const float OutfitPresetRowHeight = 60f;
    private const float OutfitPresetItemCellSize = 44f;
    private const float OutfitPresetDeleteButtonSize = 32f;
    private const float OutfitPresetSeparatorRightInset = 10f;
    private static readonly Texture2D OutfitPresetDeleteIcon =
        GD.Load<Texture2D>("res://Assets/UI/Icon/Icon_OutfitPresetDelete.svg");

    public override void _EnterTree() => UiInteractionOccupancy.Track(this,
        () => GodotObject.IsInstanceValid(_panel) && HasOpenDropdown);

    public override void _Ready()
    {
        _panel = GetNode<PanelContainer>("Panel");
        _panelScroll = GetNode<ScrollContainer>("Panel/RootVBox/Scroll");

        _settingsTab = GetNode<Button>("Panel/RootVBox/TitleRow/SettingsTab");
        _wardrobeTab = GetNode<Button>("Panel/RootVBox/TitleRow/WardrobeTab");
        _linkTreeTab = GetNode<Button>("Panel/RootVBox/TitleRow/LinkTreeTab");
        _collectionEventTab = GetNode<Button>("Panel/RootVBox/TitleRow/CollectionEventTab");
        _outfitPresetTab = GetNode<Button>("Panel/RootVBox/TitleRow/OutfitPresetTab");
        _tabs.Add(_wardrobeTab);
        _tabs.Add(_linkTreeTab);
        _tabs.Add(_outfitPresetTab);
        _tabs.Add(_collectionEventTab);
        _tabs.Add(_settingsTab);

        _settingsContent = GetNode<VBoxContainer>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent");
        _wardrobeContent = GetNode<VBoxContainer>("Panel/RootVBox/Scroll/ContentVBox/WardrobeContent");
        _linkTreeContent = GetNode<VBoxContainer>("Panel/RootVBox/Scroll/ContentVBox/LinkTreeContent");
        _externalLinkGroup = AddLinkTreeGroup("ExternalLinks");
        _linkTreeDivider = new HSeparator { Name = "GroupDivider", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _linkTreeContent.AddChild(_linkTreeDivider);
        _qualifiedGiftGroup = AddLinkTreeGroup("QualifiedGifts");
        _collectionEventContent = GetNode<CollectionEventPageController>("Panel/RootVBox/Scroll/ContentVBox/CollectionEventContent");
        _collectionCelebrationConfetti = GetNode<CollectionCelebrationConfettiController>("CollectionCelebrationConfetti");
        _wishlistCallToActionOverlay = GetNode<WishlistCallToActionOverlayController>("WishlistCallToActionOverlay");
        _wishlistCallToActionOverlay.PrimaryPressed += OnWishlistCallToActionPrimaryPressed;
        _wishlistCallToActionOverlay.SecondaryPressed += OnWishlistCallToActionSecondaryPressed;
        _wishlistCallToActionOverlay.Closed += OnWishlistCallToActionClosed;
        _collectionEventContent.RewardsRevealed += OnCollectionEventRewardsRevealed;
        _collectionEventContent.VictoryRewardClaimRequested += OnCollectionEventVictoryRewardClaimRequested;
        _collectionEventContent.VictoryRewardClaimed += OnCollectionEventVictoryRewardClaimed;
        _collectionEventContent.CelebrationTestRequested += OnCollectionEventCelebrationTestRequested;
        _collectionEventContent.BackToTopRequested += OnCollectionEventBackToTopRequested;
        _outfitPresetContent = GetNode<VBoxContainer>("Panel/RootVBox/Scroll/ContentVBox/OutfitPresetContent");
        _outfitPresetSlots = GetNode<VBoxContainer>("Panel/RootVBox/Scroll/ContentVBox/OutfitPresetContent/PresetSlots");
        _linkTreeStatusCenter = GetNode<Control>("Panel/RootVBox/Scroll/ContentVBox/LinkTreeContent/LinkTreeStatusCenter");
        _linkTreeStatusLabel = GetNode<Label>("Panel/RootVBox/Scroll/ContentVBox/LinkTreeContent/LinkTreeStatusCenter/StatusVBox/LinkTreeStatusLabel");
        _tabContents.Add(_wardrobeContent);
        _tabContents.Add(_linkTreeContent);
        _tabContents.Add(_outfitPresetContent);
        _tabContents.Add(_collectionEventContent);
        _tabContents.Add(_settingsContent);
        _settingsActionTopGap = GetNode<Control>("Panel/RootVBox/ActionTopGap");
        _settingsActionRow = GetNode<Control>("Panel/RootVBox/SettingsActionRow");
        _settingsActionBottomGap = GetNode<Control>("Panel/RootVBox/ActionBottomGap");
        _settingsActionSep = GetNode<Control>("Panel/RootVBox/ActionSep");

        _wardrobeTab.Pressed += () => SwitchTab(0);
        _linkTreeTab.Pressed += () => SwitchTab(1);
        _outfitPresetTab.Pressed += () => SwitchTab(2);
        _collectionEventTab.Pressed += () => SwitchTab(3);
        _settingsTab.Pressed += () => SwitchTab(4);
        _collectionEventTab.Visible = BuildCapabilities.CollectionEvents;
        _collectionEventContent.Visible = false;
        if (BuildCapabilities.LinkTree)
        {
            BuildLinkTree();
            SetLinkTreePageState(LinkTreePageState.Loading);
            InitializeLinkTreeInventory();
        }
        else
        {
            _linkTreeTab.Visible = false;
            _linkTreeContent.Visible = false;
        }
#if DEBUG
        _debugTab = GetNode<Button>("Panel/RootVBox/TitleRow/DebugTab");
        _debugContent = GetNode<VBoxContainer>("Panel/RootVBox/Scroll/ContentVBox/DebugContent");
        _tabs.Add(_debugTab);
        _tabContents.Add(_debugContent);
        _debugTab.Pressed += () => SwitchTab(5);
#else
        GetNode("Panel/RootVBox/TitleRow/DebugTab").Free();
        GetNode("Panel/RootVBox/Scroll/ContentVBox/DebugContent").Free();
        GetNode("ResetSaveConfirm").Free();
#endif
        ConfigureRoomTab();
        FitTopTabs();
        SwitchTab(0);
        _buildVersionLabel.Text = BuildInfo.DisplayVersion;
        RefreshGlobalInputChipsEarnedLabel();

        // === Settings 页 ===
        _sfxVolumeSlider = GetNode<HSlider>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/SfxVolumeRow/SfxVolumeSlider");
        _bgmVolumeSlider = GetNode<HSlider>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/BgmVolumeRow/BgmVolumeSlider");
        _sfxVolumeValueLabel = GetNode<Label>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/SfxVolumeRow/SfxVolumeValueLabel");
        _bgmVolumeValueLabel = GetNode<Label>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/BgmVolumeRow/BgmVolumeValueLabel");
        _desktopBgmToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/DesktopBgmRow/DesktopBgmToggle");
        _rightClickQuickModeSwitchToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/RightClickQuickModeSwitchRow/RightClickQuickModeSwitchToggle");
        _preventAccidentalDragToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/PreventAccidentalDragRow/PreventAccidentalDragToggle");
        _languageOption = GetNode<OptionButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/LanguageRow/LanguageOption");
        _displayOption = GetNode<OptionButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/DisplayRow/DisplayOption");
        _desktopPetScaleValueLabel = GetNode<Label>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/DesktopPetScaleHeader/DesktopPetScaleValueLabel");
        _desktopPetScaleSlider = GetNode<HSlider>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/DesktopPetScaleControl/ControlRow/Slider");
        _desktopPetScaleApplyButton = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/DesktopPetScaleControl/ControlRow/ApplyButton");
        _desktopScaleConfirm = GetNode<ConfirmOverlayController>("DesktopScaleConfirm");
        _desktopScaleModeSwitchConfirm = GetNode<ConfirmOverlayController>("DesktopScaleModeSwitchConfirm");
        _confirmedDesktopPetScaleStep = SettingsManager.LoadDesktopPetScaleStep();
        _desktopPetScaleSlider.SetValueNoSignal(_confirmedDesktopPetScaleStep);
        _desktopPetScaleSlider.ValueChanged += _ => RefreshDesktopPetScaleApplyState();
        _desktopPetScaleApplyButton.Pressed += ApplySelectedDesktopPetScale;
        _desktopScaleConfirm.Confirmed += ConfirmDesktopPetScale;
        _desktopScaleConfirm.Canceled += RestoreDesktopPetScale;
        _desktopScaleModeSwitchConfirm.Confirmed += () => EmitSignal(SignalName.DesktopPetScaleModeSwitchRequested);
        _desktopPetScaleApplyButton.Text = L10n.Tr(L10nKey.Settings_DesktopPetScaleApply);
        RefreshDesktopPetScaleApplyState();
        _otherUiScaleValueLabel = GetNode<Label>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/OtherUiScaleHeader/OtherUiScaleValueLabel");
        _otherUiScaleSlider = GetNode<HSlider>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/OtherUiScaleControl/ControlRow/Slider");
        _otherUiScaleApplyButton = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/OtherUiScaleControl/ControlRow/ApplyButton");
        _otherUiScaleConfirm = GetNode<ConfirmOverlayController>("OtherUiScaleConfirm");
        _confirmedOtherUiScaleStep = SettingsManager.LoadOtherUiScaleStep();
        _otherUiScaleSlider.SetValueNoSignal(_confirmedOtherUiScaleStep);
        _otherUiScaleSlider.ValueChanged += _ => RefreshOtherUiScaleApplyState();
        _otherUiScaleApplyButton.Pressed += ApplySelectedOtherUiScale;
        _otherUiScaleConfirm.Confirmed += ConfirmOtherUiScale;
        _otherUiScaleConfirm.Canceled += RestoreOtherUiScale;
        _otherUiScaleApplyButton.Text = L10n.Tr(L10nKey.Settings_DesktopPetScaleApply);
        RefreshOtherUiScaleApplyState();
        _armAppearanceOption.GetPopup().AddThemeConstantOverride("icon_max_width", 32);
        var closeBtn = GetNode<Button>("Panel/RootVBox/TitleRow/CloseBtn");
        var quitBtn = GetNode<Button>("Panel/RootVBox/SettingsActionRow/QuitBtn");

        BuildLanguageOptions();

        BuildDisplayOptions();
        BuildPokerFrameRateOptions();
        _vsyncToggle.ButtonPressed = SettingsManager.LoadVsyncEnabled();

#if DEBUG
        _saveDataModeOption = GetNode<OptionButton>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/SaveDataModeRow/SaveDataModeOption");
        _saveDataModeOption.AddItem("调试全道具", (int)SettingsManager.SaveDataMode.DebugAllItems);
        _saveDataModeOption.AddItem("本地存档", (int)SettingsManager.SaveDataMode.LocalSave);
        _saveDataModeOption.Select(BuildInfo.IsDebugDemo || BuildInfo.IsRecording
            ? (int)SettingsManager.SaveDataMode.LocalSave
            : (int)SettingsManager.LoadSaveDataMode());
        _saveDataModeOption.Disabled = BuildInfo.IsDebugDemo || BuildInfo.IsRecording;
#endif

        RefreshAudioControlsFromStorage();

        var autoHideToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/AutoHideRow/AutoHideToggle");
        autoHideToggle.ButtonPressed = SettingsManager.LoadAutoHidePanel();
        autoHideToggle.Toggled += enabled => SettingsManager.SaveAutoHidePanel(enabled);

        var tongueImmediateToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/TongueImmediateRow/TongueImmediateToggle");
        tongueImmediateToggle.ButtonPressed = SettingsManager.LoadDesktopTongueImmediateMode();
        tongueImmediateToggle.Toggled += enabled => SettingsManager.SaveDesktopTongueImmediateMode(enabled);

        _blindBoxBubbleToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/BlindBoxBubbleRow/BlindBoxBubbleToggle");
        var blindBoxBubbleRow = GetNode<Control>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/BlindBoxBubbleRow");
        blindBoxBubbleRow.Visible = BuildCapabilities.BlindBoxes;
        if (BuildCapabilities.BlindBoxes)
        {
            _blindBoxBubbleToggle.ButtonPressed = SettingsManager.LoadAlwaysShowBlindBoxBubble();
            _blindBoxBubbleToggle.Toggled += OnAlwaysShowBlindBoxBubbleToggled;
        }

        var showFullscreenToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/ShowFullscreenRow/ShowFullscreenToggle");
        showFullscreenToggle.ButtonPressed = SettingsManager.LoadShowOverFullscreenApps();
        showFullscreenToggle.Toggled += enabled => SettingsManager.SaveShowOverFullscreenApps(enabled);

        var enhancedTopmostToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/EnhancedTopmostRow/EnhancedTopmostToggle");
        enhancedTopmostToggle.ButtonPressed = SettingsManager.LoadEnhancedTopmostMode();
        enhancedTopmostToggle.Toggled += enabled => SettingsManager.SaveEnhancedTopmostMode(enabled);

        var proactiveInteractionHintsToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/ProactiveInteractionHintsRow/ProactiveInteractionHintsToggle");
        proactiveInteractionHintsToggle.ButtonPressed = SettingsManager.LoadProactiveInteractionHints();
        proactiveInteractionHintsToggle.Toggled += enabled => SettingsManager.SaveProactiveInteractionHints(enabled);

        _quickStartAfterWinToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/QuickStartAfterWinRow/QuickStartAfterWinToggle");
        _quickStartAfterWinToggle.ButtonPressed = SettingsManager.LoadQuickStartAfterWin();
        _quickStartAfterWinToggle.Toggled += SettingsManager.SaveQuickStartAfterWin;


        _autoEquipToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/AutoEquipRow/AutoEquipToggle");
        _autoEquipToggle.ButtonPressed = SettingsManager.LoadAutoEquipNewOutfits();
        _autoEquipToggle.Toggled += enabled => SettingsManager.SaveAutoEquipNewOutfits(enabled);
#if !DEMO_BUILD && !RECORDING_BUILD
        _autoChatToggle.SetPressedNoSignal(SettingsManager.LoadAutoChat());
        _autoChatToggle.Toggled += SettingsManager.SaveAutoChat;
#else
        _onlineSettingsLabel.Hide();
        _onlineSettingsSeparator.Hide();
        _autoChatRow.Hide();
#endif

        _taskbarSnapToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/TaskbarSnapRow/TaskbarSnapToggle");
        _taskbarSnapToggle.ButtonPressed = SettingsManager.LoadSnapToWindowsTaskbar();
        _taskbarSnapToggle.Toggled += enabled =>
        {
            SettingsManager.SaveSnapToWindowsTaskbar(enabled);
            EmitSignal(SignalName.CounterLayoutChanged);
        };

        var streamerSafeToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/StreamerSafeRow/StreamerSafeToggle");
        streamerSafeToggle.ButtonPressed = SettingsManager.LoadStreamerSafeMode();
        streamerSafeToggle.Toggled += enabled =>
        {
            SettingsManager.SaveStreamerSafeMode(enabled);
            L10n.SetSafeMode(enabled);
            RefreshLocalizedOptionText();
        };

        var counterCenterToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/CounterCenterRow/CounterCenterToggle");
        counterCenterToggle.ButtonPressed = SettingsManager.LoadCenterCounterOnTaskbar();
        counterCenterToggle.Toggled += enabled =>
        {
            SettingsManager.SaveCenterCounterOnTaskbar(enabled);
            EmitSignal(SignalName.CounterLayoutChanged);
        };

        var autoHideCounterToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/AutoHideCounterRow/AutoHideCounterToggle");
        autoHideCounterToggle.ButtonPressed = SettingsManager.LoadAutoHideCounter();
        autoHideCounterToggle.Toggled += enabled => SettingsManager.SaveAutoHideCounter(enabled);

        closeBtn.Pressed += Close;
        quitBtn.Pressed += () => EmitSignal(SignalName.QuitRequested);
        _updateAndRestartButton.Pressed += UpdateAndRestart;
        _updateAndRestartButton.Resized += RefreshUpdateGameButtonText;
        _exportDiagnosticsButton.Pressed += () => ExportDiagnostics();
        RefreshUpdateAndRestartAvailability();
        Callable.From(RefreshUpdateGameButtonText).CallDeferred();

        _switchToPlayBtn = GetNode<Button>("Panel/RootVBox/SettingsActionRow/SwitchToPlayBtn");
        _switchToBossKeyBtn = GetNode<Button>("Panel/RootVBox/SettingsActionRow/SwitchToBossKeyBtn");
        _switchToPlayBtn.Pressed += () => EmitSignal(SignalName.SwitchToPlayRequested);
        _switchToBossKeyBtn.Pressed += () => EmitSignal(SignalName.SwitchToBossKeyRequested);
        RefreshModeButtonText();

        _sfxVolumeSlider.ValueChanged += OnSfxVolumeChanged;
        _bgmVolumeSlider.ValueChanged += OnBgmVolumeChanged;
        _desktopBgmToggle.Toggled += OnDesktopBgmToggled;
        _rightClickQuickModeSwitchToggle.ButtonPressed = SettingsManager.LoadRightClickQuickModeSwitch();
        _rightClickQuickModeSwitchToggle.Toggled += enabled => SettingsManager.SaveRightClickQuickModeSwitch(enabled);
        _preventAccidentalDragToggle.ButtonPressed = SettingsManager.LoadPreventAccidentalDrag();
        _preventAccidentalDragToggle.Toggled += enabled => SettingsManager.SavePreventAccidentalDrag(enabled);
        _languageOption.ItemSelected += OnLanguageSelected;
        _displayOption.ItemSelected += OnDisplayModeChanged;
        _pokerFrameRateOption.ItemSelected += OnPokerFrameRateSelected;
        _vsyncToggle.Toggled += SettingsManager.SaveVsyncEnabled;
        _armAppearanceOption.ItemSelected += OnArmAppearanceSelected;
#if DEBUG
        _saveDataModeOption.ItemSelected += OnSaveDataModeChanged;
#endif
        L10n.Changed += RefreshLocalizedOptionText;

#if DEBUG
        // === Debug 页 ===
        _seedLabel = GetNode<Label>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/SeedRow/SeedLabel");
        _playTimeLabel = GetNode<Label>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/PlayTimeLabel");
        _luckyDealBuffLabel = GetNode<Label>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/LuckyDealBuffLabel");
        _blindBoxDebugToggle = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/BlindBoxDebugToggle");
        _blindBoxDebugContent = GetNode<Control>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/BlindBoxDebugContent");
        _blindBoxDebugLabel = GetNode<Label>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/BlindBoxDebugContent/BlindBoxDebugLabel");
        _blindBoxPaymentSourceLabelsToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/BlindBoxDebugContent/BlindBoxPaymentSourceLabelsRow/BlindBoxPaymentSourceLabelsToggle");
        _blindBoxLocalTestModeToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/BlindBoxDebugContent/BlindBoxLocalTestModeRow/BlindBoxLocalTestModeToggle");
        _blindBoxLocalTestPreparedRewardCount = GetNode<Label>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/BlindBoxDebugContent/BlindBoxLocalTestPreparedRewardRow/BlindBoxLocalTestPreparedRewardCount");
        _blindBoxLocalTestPreparedRewardDecrease = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/BlindBoxDebugContent/BlindBoxLocalTestPreparedRewardRow/BlindBoxLocalTestPreparedRewardDecrease");
        _blindBoxLocalTestPreparedRewardIncrease = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/BlindBoxDebugContent/BlindBoxLocalTestPreparedRewardRow/BlindBoxLocalTestPreparedRewardIncrease");
        _blindBoxLocalTestAdvance = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/BlindBoxDebugContent/BlindBoxLocalTestActionRow/BlindBoxLocalTestAdvance");
        _blindBoxLocalTestClear = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/BlindBoxDebugContent/BlindBoxLocalTestActionRow/BlindBoxLocalTestClear");
        _playerProgressDebugLabel = GetNode<Label>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/PlayerProgressDebugLabel");
        _playerProgressMultiplierOption = GetNode<OptionButton>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/PlayerProgressMultiplierRow/PlayerProgressMultiplierOption");
        var seedCopyBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/SeedRow/SeedCopyBtn");
        _seedInput = GetNode<LineEdit>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/SeedInput");
        var grantChipsBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/GrantChipsBtn");
        var grantLuckyDealsBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/GrantLuckyDealsBtn");
        var steamMockPanelToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/LinkTreeSyncSimulationRow/LinkTreeSyncSimulationToggle");
        _showDeveloperLauncherNextStartupToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/DeveloperLauncherRow/DeveloperLauncherToggle");
        _replayFirstUseGuidanceOnStartupToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/FirstUseGuidanceReplayRow/FirstUseGuidanceReplayToggle");
        _wishlistPageOpenedDebugToggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/WishlistPageOpenedDebugRow/WishlistPageOpenedDebugToggle");
        var wishlistPageOpenedDebugRow = GetNode<Control>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/WishlistPageOpenedDebugRow");
        var resetSettingsBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/ResetSettingsBtn");
        var resetPokerQuickBarDiscoveryBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/ResetPokerQuickBarDiscoveryBtn");
        var resetSaveBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/ResetSaveBtn");
        GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/OpenSaveParentFolderBtn")
            .Pressed += OpenSaveParentFolder;
        var resetPlayerProgressBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/ResetPlayerProgressBtn");
        var resetDemoExperienceBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/ResetDemoExperienceBtn");
        var randomizeSceneBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/RandomizeSceneBtn");
        var randomizeDogBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/RandomizeDogBtn");
        var randomAcquireItemBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/RandomAcquireItemBtn");
        var hideDebugTabBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/HideDebugTabBtn");
        _reactionOption = GetNode<OptionButton>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/ReactionRow/ReactionOption");
        var playReactionBtn = GetNode<Button>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/ReactionRow/PlayReactionBtn");

        seedCopyBtn.Pressed += () => DisplayServer.ClipboardSet(_currentSeed.ToString());
        grantChipsBtn.Pressed += () => EmitSignal(SignalName.DebugGrantChipsRequested);
        grantLuckyDealsBtn.Pressed += () =>
        {
            EmitSignal(SignalName.DebugGrantLuckyDealsRequested);
            RefreshDebugPlayTime();
        };
        steamMockPanelToggle.SetPressedNoSignal(false);
        steamMockPanelToggle.GetParent<Control>().Visible = !BuildInfo.IsRecording;
        _showDeveloperLauncherNextStartupToggle.GetParent<Control>().Visible = !BuildInfo.IsRecording;
        steamMockPanelToggle.Toggled += visible =>
            EmitSignal(SignalName.SteamMockPanelVisibilityChanged, visible);
        _showDeveloperLauncherNextStartupToggle.ButtonPressed = SettingsManager.LoadShowDeveloperLauncherOnStartup();
        _showDeveloperLauncherNextStartupToggle.Toggled += SettingsManager.SaveShowDeveloperLauncherOnStartup;
        _mischiefPokerEntryToggle.GetParent<Control>().Visible = BuildCapabilities.SteamRooms;
        _mischiefPokerEntryToggle.SetPressedNoSignal(SettingsManager.LoadMischiefPokerEntry());
        _mischiefPokerEntryToggle.Toggled += SettingsManager.SaveMischiefPokerEntry;
        _replayFirstUseGuidanceOnStartupToggle.SetPressedNoSignal(SettingsManager.LoadReplayFirstUseGuidanceOnStartup());
        _replayFirstUseGuidanceOnStartupToggle.Toggled += SettingsManager.SaveReplayFirstUseGuidanceOnStartup;
        wishlistPageOpenedDebugRow.Visible = BuildCapabilities.CollectionEvents;
        _wishlistPageOpenedDebugToggle.Toggled += opened =>
            _gameData?.SetPurchaseCallToActionVisited(opened);
        RefreshWishlistPageOpenedDebugToggle();
        _disableGlobalMouseListeningToggle.SetPressedNoSignal(false);
        _disableGlobalMouseListeningToggle.Toggled += disabled =>
            EmitSignal(SignalName.GlobalMouseListeningDisabledChanged, disabled);
        resetSettingsBtn.Pressed += ResetSettingsToDefaults;
        resetPokerQuickBarDiscoveryBtn.Pressed += () => EmitSignal(SignalName.DebugPokerQuickBarDiscoveryResetRequested);
        _resetSaveConfirm = GetNode<ConfirmOverlayController>("ResetSaveConfirm");
        resetSaveBtn.Pressed += ConfirmResetSave;
        _resetSaveConfirm.Confirmed += OnResetConfirmed;
#endif

        _linkTreeRewardsOverlay = GetNode<RecoveredItemsOverlayController>("LinkTreeRewardsOverlay");
        _linkTreeRewardsOverlay.Confirmed += ConfirmLinkTreeRewards;
        _participationNotice = GetNode<ConfirmOverlayController>("ParticipationNotice");
        _participationNotice.Confirmed += OpenParticipationTrial;
        _participationNotice.Canceled += () => _participationTrialEntry = null;
        _participationNotice.VisibilityChanged += ResetPanelScrollDrag;
        _recoveredItemsOverlay = GetNode<RecoveredItemsOverlayController>("RecoveredItemsOverlay");
        _recoveredItemsOverlay.Confirmed += OnRecoveredItemsConfirmed;
#if DEBUG
        _playerProgressMultiplierOption.AddItem("统计 x1", 1);
        _playerProgressMultiplierOption.AddItem("统计 x10", 10);
        _playerProgressMultiplierOption.AddItem("统计 x100", 100);
        _playerProgressMultiplierOption.AddItem("统计 x1000", 1000);
        _playerProgressMultiplierOption.Select(0);
        _playerProgressMultiplierOption.ItemSelected += _ =>
            _gameData.SetPlayerProgressDebugMultiplier(_playerProgressMultiplierOption.GetSelectedId());
        resetPlayerProgressBtn.Pressed += ConfirmResetPlayerProgress;
        resetDemoExperienceBtn.Visible = BuildInfo.IsDebugDemo;
        resetDemoExperienceBtn.Pressed += ConfirmResetDemoExperience;
        _blindBoxDebugToggle.Pressed += ToggleBlindBoxDebug;
        RefreshBlindBoxLocalTestControls();
        _blindBoxLocalTestModeToggle.Toggled += enabled =>
        {
            if (_gameData == null)
                return;

            if (!_gameData.SetBlindBoxLocalTestMode(enabled))
                _blindBoxLocalTestModeToggle.SetPressedNoSignal(_gameData.IsBlindBoxLocalTestMode);
            RefreshBlindBoxLocalTestControls();
            RefreshBlindBoxDebugStatus();
        };
        _blindBoxLocalTestPreparedRewardDecrease.Pressed += () =>
        {
            _gameData?.AdjustBlindBoxLocalTestPreparedRewardCount(-1);
            RefreshBlindBoxLocalTestControls();
            RefreshBlindBoxDebugStatus();
        };
        _blindBoxLocalTestPreparedRewardIncrease.Pressed += () =>
        {
            _gameData?.AdjustBlindBoxLocalTestPreparedRewardCount(1);
            RefreshBlindBoxLocalTestControls();
            RefreshBlindBoxDebugStatus();
        };
        _blindBoxLocalTestAdvance.Pressed += () =>
        {
            _gameData?.AdvanceBlindBoxLocalTestPresentation();
            RefreshBlindBoxDebugStatus();
        };
        _blindBoxLocalTestClear.Pressed += () =>
        {
            _gameData?.ClearBlindBoxLocalTestPresentation();
            RefreshBlindBoxDebugStatus();
        };
        BalloonHintController.ShowPaymentSourceLabels = false;
        _blindBoxPaymentSourceLabelsToggle.SetPressedNoSignal(false);
        _blindBoxPaymentSourceLabelsToggle.Toggled += enabled =>
        {
            BalloonHintController.ShowPaymentSourceLabels = enabled;
            EmitSignal(SignalName.BlindBoxBubbleVisibilityChanged);
        };
        randomizeSceneBtn.Pressed += () => EmitSignal(SignalName.RandomizeRequested);
        randomizeDogBtn.Pressed += () => EmitSignal(SignalName.RandomizeDogRequested);
        randomAcquireItemBtn.Pressed += () => EmitSignal(SignalName.RandomAcquireItemRequested);
        hideDebugTabBtn.Pressed += HideDebugTabForSession;
        BuildReactionOptions();
        playReactionBtn.Pressed += () =>
            EmitSignal(SignalName.DogReactionRequested, _reactionOption.GetSelectedId());
#endif

        // === Wardrobe 页 ===
        _wardrobeGrid = GetNode<GridContainer>("Panel/RootVBox/Scroll/ContentVBox/WardrobeContent/WardrobeScroll/WardrobeGrid");
        _typeFilterRow = GetNode<HBoxContainer>("Panel/RootVBox/Scroll/ContentVBox/WardrobeContent/TypeFilterRow");
        _emptyWardrobeCenter = GetNode<Control>("Panel/RootVBox/Scroll/ContentVBox/WardrobeContent/WardrobeScroll/EmptyWardrobeCenter");
        _emptyWardrobeLabel = GetNode<Label>("Panel/RootVBox/Scroll/ContentVBox/WardrobeContent/WardrobeScroll/EmptyWardrobeCenter/EmptyWardrobeLabel");

        _panel.Visible = false;
#if DEBUG
        RefreshDebugPlayTime();
#endif
    }

#if DEBUG
    public void SetSteamMockPanelToggle(bool visible)
    {
        if (!IsNodeReady())
            return;
        var toggle = GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/DebugContent/LinkTreeSyncSimulationRow/LinkTreeSyncSimulationToggle");
        toggle.SetPressedNoSignal(visible);
    }

    public void SetSteamMockActive(bool active)
    {
        _steamMockActive = active;
        _saveDataModeOption.Disabled = active || BuildInfo.IsDebugDemo || BuildInfo.IsRecording;
        _saveDataModeOption.Select(active || BuildInfo.IsDebugDemo || BuildInfo.IsRecording
            ? (int)SettingsManager.SaveDataMode.LocalSave
            : (int)SettingsManager.LoadSaveDataMode());
        foreach (var entry in _linkTreeRewardEntries)
            entry.DebugIdLabel.Visible = active;
        if (active)
            ResetSteamMockLinkTreeState();
        RefreshLinkTreePagePresentation();
        RefreshBlindBoxLocalTestControls();
        RefreshBlindBoxDebugStatus();
    }

    public void ResetSteamMockLinkTreeState()
    {
        if (!IsNodeReady())
            return;

        SuspendLinkTreeRewards();
        foreach (var entry in _linkTreeRewardEntries)
        {
            entry.RewardFeedbackTween?.Kill();
            entry.RewardFeedbackPending = false;
            entry.RewardFeedbackPlaying = false;
            entry.ClaimPending = false;
            entry.State = LinkTreeRewardState.Unopened;
            entry.RewardVisualRoot.Visible = false;
            RefreshLinkTreeRewardEntry(entry);
        }
        _refreshLinkTreeSelectionOnNextInventorySnapshot = true;
        RefreshLinkTreeVisibleEntries();
        RefreshLinkTreePageFromPlatformState();
    }

    private void ConfigureSteamMockLinkTreeGrants()
    {
        if (_platformService is not IDebugSteamMockController controller || _linkTreeRewardEntries.Count == 0)
            return;

        var grants = _linkTreeRewardEntries.Select(entry =>
        {
            int[] rewardItemDefIds = entry.Data.HasFixedItemReward
                ? entry.Data.FixedRewardItemIds.Select(id => LubanData.Tables.TbItem.Get(id).SteamItemDefId).ToArray()
                : [];
            return new DebugSteamLinkTreeGrant(
                entry.Data.SteamClaimBundleItemDefId,
                entry.Data.SteamReceiptItemDefId,
                rewardItemDefIds);
        }).ToArray();
        controller.ConfigureLinkTreeGrants(grants);
    }
#endif

    public override void _ExitTree()
    {
        ResetPanelScrollDrag();
        L10n.Changed -= RefreshLocalizedOptionText;
        if (_collectionEventContent != null)
        {
            _collectionEventContent.RewardsRevealed -= OnCollectionEventRewardsRevealed;
            _collectionEventContent.VictoryRewardClaimRequested -= OnCollectionEventVictoryRewardClaimRequested;
            _collectionEventContent.VictoryRewardClaimed -= OnCollectionEventVictoryRewardClaimed;
            _collectionEventContent.CelebrationTestRequested -= OnCollectionEventCelebrationTestRequested;
            _collectionEventContent.BackToTopRequested -= OnCollectionEventBackToTopRequested;
        }
    }

    public override void _Process(double delta)
    {
#if !DEMO_BUILD && !RECORDING_BUILD
        // Invitations can arrive before the room tab has ever been opened.
        // Create its controller without changing the selected tab or opening the panel.
        if (_roomPreview == null && BuildCapabilities.SteamRooms && _roomTabIndex >= 0
            && (_platformService as Rooms.IPlatformRoomServiceProvider)?.RoomService
                is Rooms.IRoomInviteService { HasPendingJoinRequest: true })
            EnsureRoomPreview();
#endif
        if (_panelScrollDragPotential && !Input.IsMouseButtonPressed(MouseButton.Left))
            ResetPanelScrollDrag();

        ProcessLinkTreeInventoryRecheck(delta);

        if (_linkTreePageState == LinkTreePageState.Loading && !_linkTreeShowRecoveryAdvice)
        {
            _linkTreeLoadingElapsedSeconds += delta;
            if (_linkTreeLoadingElapsedSeconds >= LinkTreeRecoveryAdviceDelaySeconds
                && _recoverablePlatformService?.ConnectionState == PlatformConnectionState.Unavailable)
            {
                _linkTreeShowRecoveryAdvice = true;
                if (_linkTreeContent.Visible)
                    RefreshLinkTreePagePresentation();
            }
        }

#if DEBUG
        if (_gameData == null || !_debugContent.Visible)
            return;

        _debugTimeRefreshTimer -= delta;
        if (_debugTimeRefreshTimer > 0)
            return;

        _debugTimeRefreshTimer = 1.0;
        RefreshDebugPlayTime();
#endif
    }

    public override void _Input(InputEvent @event)
    {
        if (!_panel.Visible || _wishlistCallToActionOverlay?.Visible == true || _displayedLinkTreeReward != null
#if !DEMO_BUILD && !RECORDING_BUILD
            || HasRoomModal
#endif
            )
        {
            ResetPanelScrollDrag();
            return;
        }

        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left } mouseButton)
        {
            if (mouseButton.Pressed)
                BeginPanelScrollDrag(mouseButton.Position);
            else
                EndPanelScrollDrag();
            return;
        }

        if (@event is not InputEventMouseMotion mouseMotion || !_panelScrollDragPotential)
            return;

        var delta = mouseMotion.Position - _panelScrollDragStartPosition;
        if (!_panelScrollDragging)
        {
            if (Mathf.Abs(delta.Y) < PanelScrollDragThreshold
                || Mathf.Abs(delta.Y) <= Mathf.Abs(delta.X))
            {
                return;
            }

            _panelScrollDragging = true;
            if (IsLiveScrollButton(_panelScrollPressedButton) && !_panelScrollPressedButton.Disabled)
            {
                _panelScrollPressedButton.Disabled = true;
                _panelScrollDisabledPressedButton = true;
            }
        }

        _panelScroll.ScrollVertical = _panelScrollDragStartValue - Mathf.RoundToInt(delta.Y);
        GetViewport().SetInputAsHandled();
    }

    private void BeginPanelScrollDrag(Vector2 mousePosition)
    {
        ResetPanelScrollDrag();
        if (!_panelScroll.GetGlobalRect().HasPoint(mousePosition))
            return;

        var verticalScrollBar = _panelScroll.GetVScrollBar();
        if (verticalScrollBar.MaxValue <= verticalScrollBar.Page)
            return;

        var hoveredControl = GetViewport().GuiGetHoveredControl();
        if (FindControlAncestor<Godot.Range>(hoveredControl, _panelScroll) != null
            || FindControlAncestor<LineEdit>(hoveredControl, _panelScroll) != null)
        {
            return;
        }

        _panelScrollDragPotential = true;
        _panelScrollDragging = false;
        _panelScrollDragStartPosition = mousePosition;
        _panelScrollDragStartValue = _panelScroll.ScrollVertical;
        _panelScrollPressedButton = FindControlAncestor<BaseButton>(hoveredControl, _panelScroll);
        if (_panelScrollPressedButton?.Disabled == true)
            _panelScrollPressedButton = null;
    }

    private void EndPanelScrollDrag()
    {
        if (!_panelScrollDragPotential)
            return;

        if (_panelScrollDragging)
            GetViewport().SetInputAsHandled();
        ResetPanelScrollDrag();
    }

    private void ResetPanelScrollDrag()
    {
        var pressedButton = _panelScrollPressedButton;
        bool restoreButton = _panelScrollDisabledPressedButton;
        // Clear ownership before touching a dynamic control: its row may have
        // disappeared since mouse-down, and must never leave dragging latched.
        _panelScrollPressedButton = null;
        _panelScrollDisabledPressedButton = false;
        _panelScrollDragPotential = false;
        _panelScrollDragging = false;
        if (restoreButton && IsLiveScrollButton(pressedButton)) pressedButton.Disabled = false;
    }

    private static bool IsLiveScrollButton(BaseButton button) => GodotObject.IsInstanceValid(button)
        && !button.IsQueuedForDeletion() && button.IsInsideTree();

    private static T FindControlAncestor<T>(Control control, Control boundary) where T : Control
    {
        for (var current = control; current != null && current != boundary; current = current.GetParent() as Control)
        {
            if (current is T match)
                return match;
        }

        return null;
    }

    public void ShowSettingsPage()
    {
        SwitchTab(4);
        if (!IsOpen)
            Open();
    }

    private void SwitchTab(int index)
    {
        if (index != _roomTabIndex) _demoRoomPreview?.CloseMenus();
        if (index != 1)
            SuspendLinkTreeRewards();
        RememberCollectionEventVisit();
#if !DEMO_BUILD && !RECORDING_BUILD
        if (index == _roomTabIndex) EnsureRoomPreview();
        else
        {
            _roomPreview?.CloseRoomDropdowns();
            _roomPreview?.CancelKickConfirmation();
            _roomPreview?.DismissJoinFailureNotice();
            _roomPreview?.HideGamePauseConfirmation();
            _roomPreview?.HideGameProposal();
        }
#endif
        for (int i = 0; i < _tabs.Count; i++)
        {
            _tabContents[i].Visible = i == index;
            _tabs[i].ThemeTypeVariation = i == index ? PanelTopTabSelectedStyle : PanelTopTabStyle;
        }
        _settingsActionTopGap.Visible = index == 4;
        _settingsActionRow.Visible = index == 4;
        _settingsActionBottomGap.Visible = index == 4;
        _settingsActionSep.Visible = index == 4;
        if (index == 0 && _gameData != null)
        {
            BuildWardrobe();
            RefreshRecoveredItemsOverlay();
        }
        else
        {
#if DEBUG
            _recoveredItemsMockPreviewActive = false;
#endif
            _recoveredItemsOverlay?.HideOverlay();
        }
        if (index == 1)
        {
            RefreshLinkTreeVisibleEntries();
            _refreshLinkTreeSelectionOnNextInventorySnapshot = true;
            RefreshLinkTreePageFromPlatformState();
            _recoverablePlatformService?.RequestReconnect();
            TryPlayPendingLinkTreeRewardFeedbacks();
        }
        if (index == 2)
            RebuildOutfitPresetSlots();
        if (index == 3)
        {
            _collectionEventContent.NotifyPageEntered();
            Callable.From(ApplyCollectionEventEntryScroll).CallDeferred();
            Callable.From(TryShowCollectionCompletedWishlistCallToAction).CallDeferred();
        }
        #if DEBUG
        if (index == 5)
            RefreshDebugPlayTime();
        #endif
    }

#if !DEMO_BUILD && !RECORDING_BUILD
    public bool ShowRoomPage()
    {
        if (_roomTabIndex < 0 || !BuildCapabilities.SteamRooms) return false;
        SwitchTab(_roomTabIndex);
        if (!IsOpen) Open();
        return true;
    }

    public bool TryShowPendingRoomGameProposal()
    {
        if (!HasPendingRoomGameProposal || !ShowRoomPage()) return false;
        return _roomPreview.TryShowPendingGameProposal();
    }

    public bool TryShowPendingRoomJoinFailure()
    {
        if (!HasPendingRoomJoinFailure || !ShowRoomPage()) return false;
        return _roomPreview.TryShowPendingJoinFailureNotice();
    }

    public Rooms.RoomDisplayMode RoomDisplayPreference => _roomPreview?.SelectedDisplayMode
        ?? SettingsManager.LoadRoomDisplayMode();

    private void EnsureRoomPreview()
    {
        if (!BuildCapabilities.SteamRooms || _roomPreview != null || _roomContent == null) return;
        _roomPreview = GD.Load<PackedScene>("res://Scenes/Rooms/InGameRoomPage.tscn")
            .Instantiate<Rooms.InGameRoomPreview>();
        _roomKickConfirm = GD.Load<PackedScene>("res://Scenes/Prefabs/ConfirmOverlay.tscn")
            .Instantiate<ConfirmOverlayController>();
        _roomKickConfirm.Name = "RoomKickConfirm";
        AddChild(_roomKickConfirm);
        _roomKickConfirm.Scale = _panel.Scale;
        _roomKickConfirm.SetOverlayRect(_panel.Position, PanelDesignSize);
        _roomKickConfirm.VisibilityChanged += ResetPanelScrollDrag;
        _roomPreview.BindKickConfirmation(_roomKickConfirm);
        _roomJoinFailureNotice = GD.Load<PackedScene>("res://Scenes/Prefabs/ConfirmOverlay.tscn")
            .Instantiate<ConfirmOverlayController>();
        _roomJoinFailureNotice.Name = "RoomJoinFailureNotice";
        AddChild(_roomJoinFailureNotice);
        _roomJoinFailureNotice.Scale = _panel.Scale;
        _roomJoinFailureNotice.SetOverlayRect(_panel.Position, PanelDesignSize);
        _roomJoinFailureNotice.VisibilityChanged += ResetPanelScrollDrag;
        _roomPreview.BindJoinFailureNotice(_roomJoinFailureNotice);
        _roomGamePauseConfirm = GD.Load<PackedScene>("res://Scenes/Prefabs/ConfirmOverlay.tscn")
            .Instantiate<ConfirmOverlayController>();
        _roomGamePauseConfirm.Name = "RoomGamePauseConfirm";
        AddChild(_roomGamePauseConfirm);
        _roomGamePauseConfirm.Scale = _panel.Scale;
        _roomGamePauseConfirm.SetOverlayRect(_panel.Position, PanelDesignSize);
        _roomGamePauseConfirm.VisibilityChanged += ResetPanelScrollDrag;
        _roomPreview.BindGamePauseConfirmation(_roomGamePauseConfirm);
        _roomGameProposal = GD.Load<PackedScene>("res://Scenes/Rooms/RoomGameProposalOverlay.tscn")
            .Instantiate<Rooms.RoomGameProposalOverlay>();
        AddChild(_roomGameProposal);
        _roomGameProposal.Scale = _panel.Scale;
        _roomGameProposal.SetOverlayRect(_panel.Position, PanelDesignSize);
        _roomGameProposal.VisibilityChanged += ResetPanelScrollDrag;
        _roomPreview.BindGameProposal(_roomGameProposal);
        _roomPreview.Configure(_platformService, _gameData);
        _roomPreview.ClientChanged += client => RoomPreviewCreated?.Invoke(client);
        _roomPreview.PokerPreviewRequested += client => RoomPokerPreviewRequested?.Invoke(client);
        _roomPreview.PageChanged += () =>
        {
            // Background invitation handling must not scroll the active settings page.
            if (_roomContent.IsVisibleInTree()) _panelScroll.ScrollVertical = 0;
        };
        _roomContent.AddChild(_roomPreview);
        ApplyPopupRenderQuality(_roomPreview);
        ApplyPopupRenderQuality(_roomKickConfirm);
        ApplyPopupRenderQuality(_roomJoinFailureNotice);
        ApplyPopupRenderQuality(_roomGamePauseConfirm);
        ApplyPopupRenderQuality(_roomGameProposal);
        // Only reset scrolling when the player is actually viewing this page.
        if (_roomContent.Visible) _panelScroll.ScrollVertical = 0;
    }
#endif

    private void ConfigureRoomTab()
    {
        var tab = GetNodeOrNull<Button>("Panel/RootVBox/TitleRow/RoomTab");
        var content = GetNodeOrNull<VBoxContainer>("Panel/RootVBox/Scroll/ContentVBox/RoomContent");
        if (tab == null || content == null) return;
        if (BuildCapabilities.SteamRooms || BuildCapabilities.DemoRoomPreview)
        {
            _roomTab = tab;
            // The room catalog is registered lazily when its page opens. The
            // tab must already have a localized tooltip on the very first hover.
            tab.TooltipText = RoomUiText.Translate("Rooms_Online");
            _roomContent = content;
            _roomTabIndex = _tabs.Count;
            _tabs.Add(tab);
            _tabContents.Add(content);
            tab.Visible = true;
            tab.Pressed += () => SwitchTab(_roomTabIndex);
            if (BuildCapabilities.DemoRoomPreview)
            {
                _demoRoomPreview = new DemoRoomPreviewController { Name = "DemoRoomPreview" };
                _demoRoomPreview.PurchaseRequested += () => ShowWishlistCallToAction(WishlistCallToActionReason.Multiplayer);
                content.AddChild(_demoRoomPreview);
                ApplyPopupRenderQuality(_demoRoomPreview);
            }
            return;
        }
        tab.Free();
        content.Free();
    }

    private void FitTopTabs()
    {
        // 7 tabs (Dev Demo) + Close + gaps fit within the existing 420px panel.
        // Preserve the icon sizes and the 44px-high click targets.
        var count = _tabs.Count(button => button.Visible);
        var width = count >= 7 ? 46f : count >= 6 ? 56f : 68f;
        foreach (var button in _tabs)
            button.CustomMinimumSize = new Vector2(width, 44f);
    }

    private void EnsureCurrentTabReady()
    {
        if (_gameData == null)
            return;

        if (_wardrobeContent?.Visible == true)
            BuildWardrobe();
        if (_outfitPresetContent?.Visible == true)
            RebuildOutfitPresetSlots();
        if (_collectionEventContent?.Visible == true)
        {
            _collectionEventContent.NotifyPageEntered();
            Callable.From(ApplyCollectionEventEntryScroll).CallDeferred();
            Callable.From(TryShowCollectionCompletedWishlistCallToAction).CallDeferred();
        }
#if DEBUG
        if (_debugContent?.Visible == true)
        {
            RefreshDebugPlayTime();
            RefreshWishlistPageOpenedDebugToggle();
        }
#endif
    }

    private void ConfigureCollectionEventPage()
    {
        if (!BuildCapabilities.CollectionEvents || _collectionEventContent == null || _gameData == null)
            return;

        _collectionEventContent.Configure(
            _gameData,
            CreateCurrentCollectionEventDefinition(),
            () => _platformService?.PersonaName ?? string.Empty);
#if DEBUG
        _collectionEventContent.ScreenshotServiceProvider = () =>
            _gameData.IsBlindBoxLocalTestMode || _gameData.IsSteamMockSimulationActive
                ? null : _platformService as IPlatformScreenshotService;
#else
        _collectionEventContent.ScreenshotServiceProvider = () =>
            _platformService as IPlatformScreenshotService;
#endif
        _collectionEventContent.PreparePendingRevealAsync = () =>
            PositionCollectionEventEntryAsync(CollectionEventEntryScrollTarget.Collection);
    }

    private async void ApplyCollectionEventEntryScroll()
    {
        if (_collectionEventContent?.Visible != true)
            return;

        // Capture before the reveal changes the persisted entry target.
        var target = _collectionEventContent.GetEntryScrollTarget();
        await PositionCollectionEventEntryAsync(target);
    }

    private async Task PositionCollectionEventEntryAsync(CollectionEventEntryScrollTarget target)
    {
        // Tab visibility and panel opening both enqueue container layout passes.
        // Wait through a full layout frame before reading anchors and scroll limits.
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!_panel.Visible || !_collectionEventContent.IsVisibleInTree())
            return;

        _collectionEventRewardScrollTween?.Kill();
        // Pending rewards should show the whole collection from the page top.
        if (target is CollectionEventEntryScrollTarget.Default or CollectionEventEntryScrollTarget.Collection)
        {
            _panelScroll.ScrollVertical = 0;
            return;
        }

        _panelScroll.ScrollVertical = CalculateCollectionEventScroll(target);
    }

    private void OnCollectionEventBackToTopRequested()
    {
        _collectionEventRewardScrollTween?.Kill();
        _collectionEventRewardScrollTween = CreateTween()
            .SetTrans(Tween.TransitionType.Cubic)
            .SetEase(Tween.EaseType.Out);
        _collectionEventRewardScrollTween.TweenProperty(
            _panelScroll,
            "scroll_vertical",
            0,
            0.35);
        _collectionEventRewardScrollTween.TweenCallback(
            Callable.From(() => _collectionEventRewardScrollTween = null));
    }

    private int CalculateCollectionEventScroll(CollectionEventEntryScrollTarget target)
    {
        var anchor = _collectionEventContent.GetScrollAnchor(target);
        // Use an absolute position in the scroll content. Multiple entry callbacks
        // can run before ScrollContainer applies its new offset; adding the current
        // scroll value to a stale global position would scroll twice.
        var content = _panelScroll.GetNode<Control>("ContentVBox");
        var localAnchor = content.GetGlobalTransform().AffineInverse()
                          * anchor.GetGlobalTransform().Origin;
        var targetScroll = Mathf.RoundToInt(localAnchor.Y);
        var verticalScrollBar = _panelScroll.GetVScrollBar();
        var maximumScroll = Mathf.Max(
            0,
            Mathf.RoundToInt(verticalScrollBar.MaxValue - verticalScrollBar.Page));
        return Mathf.Clamp(targetScroll, 0, maximumScroll);
    }

    private static CollectionEventDefinition CreateCurrentCollectionEventDefinition()
    {
        const string eventId = DemoGraduationRewards.EventId;
        const int grandPrizeBlindBoxId = 2003;
        const int collectionBlindBoxId = 2002;
        var enabledWeights = LubanData.Tables.TbBlindBoxItemWeight.DataList
            .Where(weight => weight.IsEnabled && weight.Weight > 0)
            .ToList();
        var grandPrizePoolItemIds = enabledWeights
            .Where(weight => weight.BlindBoxId == grandPrizeBlindBoxId)
            .Select(weight => weight.ItemId)
            .Distinct()
            .ToArray();
        var rankedGrandPrizeItemIds = grandPrizePoolItemIds
            .Select(itemId => LubanData.Tables.TbItem.GetOrDefault(itemId))
            .Where(item => item?.ItemType == EItemType.Dog)
            .OrderBy(item => LubanData.GetRaritySortOrder(item!.ItemRarity))
            .ThenByDescending(item => item!.SortOrder)
            .ThenBy(item => item!.Id)
            .Select(item => item!.Id)
            .ToArray();
        var grandPrizeItemIds = rankedGrandPrizeItemIds.Length >= 3
            ? new[]
            {
                rankedGrandPrizeItemIds[1],
                rankedGrandPrizeItemIds[0],
                rankedGrandPrizeItemIds[2],
            }
            : rankedGrandPrizeItemIds;
        var grandPrizeSet = grandPrizeItemIds.ToHashSet();
        var collectionItemIds = enabledWeights
            .Where(weight => weight.BlindBoxId == collectionBlindBoxId
                             || weight.BlindBoxId == grandPrizeBlindBoxId)
            .Select(weight => weight.ItemId)
            .Where(itemId => !grandPrizeSet.Contains(itemId))
            .Distinct()
            .ToArray();

        return new CollectionEventDefinition(
            eventId,
            [collectionBlindBoxId, grandPrizeBlindBoxId],
            grandPrizeItemIds,
            collectionItemIds,
            VictoryRewardItemId: 9004,
            VictoryRewardQuantity: 7,
            VictoryHeadwearItemId: DemoGraduationRewards.HeadwearItemId,
            VictoryPawAccessoryItemId: DemoGraduationRewards.PawAccessoryItemId);
    }

    public bool TryHandleCollectionEventBlindBoxReward(
        int blindBoxId,
        int itemId,
        bool firstOwnership)
    {
        if (!BuildCapabilities.CollectionEvents
            || !firstOwnership
            || _gameData == null
            || !_collectionEventContent.ContainsBlindBox(blindBoxId)
            || !_collectionEventContent.ContainsRewardItem(itemId)
            || LubanData.Tables.TbItem.GetOrDefault(itemId)?.ItemType != EItemType.Dog)
            return false;

        return _gameData.TryQueueCollectionEventFirstDogCallToAction(
            _collectionEventContent.EventId,
            itemId);
    }

    public bool DidBlindBoxRewardCompleteCollectionEvent(
        int blindBoxId,
        int itemId,
        bool firstOwnership) =>
        BuildCapabilities.CollectionEvents
        && firstOwnership
        && _gameData != null
        && _collectionEventContent.ContainsBlindBox(blindBoxId)
        && _collectionEventContent.ContainsRewardItem(itemId)
        && _collectionEventContent.AreAllRewardItemsOwned();

    public bool HasPendingCollectionEventFirstDogCallToAction() =>
        BuildCapabilities.CollectionEvents
        && _gameData != null
        && _gameData.GetPendingCollectionEventFirstDogItemId(
            _collectionEventContent.EventId) > 0;

    public bool ShouldShowCollectionEventProgressReminder(int blindBoxId, int completedSequenceStep) =>
        BuildCapabilities.CollectionEvents
        && completedSequenceStep == CollectionEventReminderSequenceStep
        && _gameData != null
        && _collectionEventContent.ContainsBlindBox(blindBoxId)
        && !_gameData.IsCollectionEventVictoryRewardClaimed(_collectionEventContent.EventId)
        && !HasPendingCollectionEventFirstDogCallToAction()
        && !(IsOpen && _collectionEventContent.Visible)
        && Time.GetTicksMsec() / 1000.0 - _collectionEventLastVisitEndedAtSeconds
            >= CollectionEventRecentVisitSeconds;

    private void RememberCollectionEventVisit()
    {
        if (IsOpen && _collectionEventContent.Visible)
            _collectionEventLastVisitEndedAtSeconds = Time.GetTicksMsec() / 1000.0;
    }

    public void ShowCollectionEventPage()
    {
        if (!BuildCapabilities.CollectionEvents)
            return;

        SwitchTab(3);
        if (!_panel.Visible)
            Open();
        Callable.From(TryHandlePendingFirstDogProgressNotice).CallDeferred();
    }

    public bool TryShowWishlistCallToActionForExit()
    {
        if (!BuildCapabilities.CollectionEvents
            || _gameData == null)
            return false;
        if (_wishlistCallToActionOverlay.Visible)
            return _wishlistCallToActionReason == WishlistCallToActionReason.Exit;
        if (_gameData.WishlistExitCallToActionSuppressed
            || !_gameData.IsWishlistCallToActionCooldownReady(
                WishlistCallToAction.CooldownSeconds))
            return false;

        ShowWishlistCallToAction(WishlistCallToActionReason.Exit);
        return true;
    }

    private void OnCollectionEventRewardsRevealed(IReadOnlyList<int> itemIds)
    {
        var pendingDogItemId = _gameData?.GetPendingCollectionEventFirstDogItemId(
            _collectionEventContent.EventId) ?? 0;
        if (pendingDogItemId > 0 && itemIds.Contains(pendingDogItemId))
            HandleFirstDogProgressNotice(pendingDogItemId);
    }

    private async void OnCollectionEventVictoryRewardClaimRequested()
    {
        if (_collectionEventRewardClaimInProgress || _collectionEventCelebrationTestInProgress)
            return;

        _collectionEventRewardClaimInProgress = true;
        try
        {
            await ScrollCollectionEventToCelebrationPositionAsync();
            _collectionEventContent.CompleteVictoryRewardClaim();
        }
        finally
        {
            _collectionEventRewardClaimInProgress = false;
        }
    }

    private void OnCollectionEventVictoryRewardClaimed()
    {
        _collectionCelebrationConfetti?.Play();
        EmitSignal(SignalName.CollectionVictoryCelebrated);
    }

    private async void OnCollectionEventCelebrationTestRequested()
    {
        if (_collectionEventCelebrationTestInProgress || _collectionEventRewardClaimInProgress)
            return;

        _collectionEventCelebrationTestInProgress = true;
        try
        {
            await ScrollCollectionEventToCelebrationPositionAsync();
            _collectionCelebrationConfetti?.TryPlay();
        }
        finally
        {
            _collectionEventCelebrationTestInProgress = false;
        }
    }

    private async Task ScrollCollectionEventToCelebrationPositionAsync()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var targetScroll = CalculateCollectionEventScroll(
            CollectionEventEntryScrollTarget.Collection);
        if (Math.Abs(_panelScroll.ScrollVertical - targetScroll) > 1)
        {
            _collectionEventRewardScrollTween?.Kill();
            _collectionEventRewardScrollTween = CreateTween()
                .SetTrans(Tween.TransitionType.Cubic)
                .SetEase(Tween.EaseType.Out);
            _collectionEventRewardScrollTween.TweenProperty(
                _panelScroll,
                "scroll_vertical",
                targetScroll,
                0.35);
            await ToSignal(_collectionEventRewardScrollTween, Tween.SignalName.Finished);
            _collectionEventRewardScrollTween = null;
        }

        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void TryHandlePendingFirstDogProgressNotice()
    {
        if (_gameData == null || !_collectionEventContent.Visible)
            return;

        var pendingDogItemId = _gameData.GetPendingCollectionEventFirstDogItemId(
            _collectionEventContent.EventId);
        if (pendingDogItemId > 0 && _collectionEventContent.IsItemRevealed(pendingDogItemId))
            HandleFirstDogProgressNotice(pendingDogItemId);
    }

    private void HandleFirstDogProgressNotice(int pendingDogItemId)
    {
        // Poker acknowledges from the dialog, independently of collection-page reveals.
        if (!_isBossKeyMode || _gameData == null || pendingDogItemId <= 0)
            return;

        AcknowledgeFirstDogProgressNotice();
    }

    public void AcknowledgeFirstDogProgressNotice()
    {
        if (!HasPendingCollectionEventFirstDogCallToAction())
            return;
        _gameData.MarkCollectionEventFirstDogCallToActionShown(
            _collectionEventContent.EventId);
    }

    private void TryShowCollectionCompletedWishlistCallToAction()
    {
        if (_gameData == null
            || !_collectionEventContent.Visible
            || !_collectionEventContent.IsVictoryRewardClaimed()
            || !_gameData.IsWishlistCallToActionCooldownReady(
                WishlistCallToAction.CooldownSeconds))
            return;

        ShowWishlistCallToAction(WishlistCallToActionReason.CollectionCompleted);
    }

    private void ShowWishlistCallToAction(WishlistCallToActionReason reason)
    {
        if (_gameData == null || reason == WishlistCallToActionReason.None)
            return;
        if (reason == WishlistCallToActionReason.CollectionCompleted && _gameData.PurchaseCallToActionVisited)
            return;
        if (_wishlistCallToActionOverlay.Visible)
            return;

        _wishlistCallToActionReason = reason;
        _demoRoomPreview?.CloseMenus();
        ResetPanelScrollDrag();
        _gameData.MarkWishlistCallToActionShown();
        _wishlistCallToActionOverlay.ShowCallToAction(
            isExitPrompt: reason == WishlistCallToActionReason.Exit,
            titleKey: reason == WishlistCallToActionReason.Multiplayer
                ? L10nKey.PurchaseCallToAction_MultiplayerTitle
                : L10nKey.WishlistCallToAction_Title);
    }

    private void OnWishlistCallToActionPrimaryPressed(bool suppressFutureExitPrompts)
    {
        FinishWishlistCallToAction(suppressFutureExitPrompts, openWishlist: true);
    }

    private void OnWishlistCallToActionSecondaryPressed(bool suppressFutureExitPrompts)
    {
        FinishWishlistCallToAction(suppressFutureExitPrompts, openWishlist: false);
    }

    private void OnWishlistCallToActionClosed()
    {
        _wishlistCallToActionReason = WishlistCallToActionReason.None;
    }

    private void FinishWishlistCallToAction(bool suppressFutureExitPrompts, bool openWishlist)
    {
        var reason = _wishlistCallToActionReason;
        _wishlistCallToActionReason = WishlistCallToActionReason.None;
        if (reason == WishlistCallToActionReason.Exit && suppressFutureExitPrompts)
            _gameData?.SetWishlistExitCallToActionSuppressed(true);
        if (openWishlist)
        {
            var result = WishlistCallToAction.OpenConfiguredUrl("dialog", StoreCallToActionPurpose.Purchase);
            if (reason != WishlistCallToActionReason.Exit)
                _gameData?.BeginStoreVisit(StoreCallToActionPurpose.Purchase, result);
        }
        if (reason == WishlistCallToActionReason.Exit)
        {
            _gameData?.ClearPendingStoreVisits();
            EmitSignal(SignalName.QuitAfterWishlistRequested);
        }
    }

    private void OnChipsChangedForGlobalInputLabel(int _)
    {
        // GlobalInputTracker records the progress statistic immediately after changing
        // the chip balance, so refresh after the current call stack has completed.
        Callable.From(RefreshGlobalInputChipsEarnedLabel).CallDeferred();
    }

    private void OnSharedInventoryTransactionStateChanged()
    {
        if (_linkTreeContent?.Visible == true)
            RefreshLinkTreePageFromPlatformState();
    }

    private void RefreshGlobalInputChipsEarnedLabel()
    {
        if (_globalInputChipsEarnedLabel == null || _gameData == null)
            return;

        _globalInputChipsEarnedLabel.Text = _gameData.GlobalInputChipsEarned.ToString("N0", CultureInfo.InvariantCulture);
    }

    private enum LinkTreeRewardState
    {
        Unopened,
        OpenedAwaitingReturn,
        ReadyToClaim,
        Claimed,
    }

    private enum LinkTreePageState
    {
        Loading,
        Ready,
        Unavailable,
    }

    private sealed class LinkTreeRewardEntry
    {
        public Button Banner = null!;
        public TextureRect BannerImage = null!;
        public TextureRect GiftBadge = null!;
        public LoadingIndicatorController LoadingIndicator = null!;
        public Control RewardVisualRoot = null!;
        public TextureRect RewardCellShadow = null!;
        public ItemCellController RewardCell = null!;
        public Label RewardAmountLabel = null!;
        public Label DebugIdLabel = null!;
        public VBoxContainer ParticipationCaption;
        public Label ParticipationTitle;
        public Label ParticipationSubtitle;
        public LinkTree Data = null!;
        public bool IsQualifiedGift => Data.Group == ELinkTreeGroup.QualifiedGift;
        public LinkTreeRewardState State;
        public bool SelectedForDisplay;
        public bool ClaimPending;
        public bool RewardFeedbackPending;
        public bool RewardFeedbackPlaying;
        public Tween RewardFeedbackTween = null!;
    }

    private VBoxContainer AddLinkTreeGroup(string name)
    {
        var group = new VBoxContainer { Name = name, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        group.AddThemeConstantOverride("separation", _linkTreeContent.GetThemeConstant("separation"));
        _linkTreeContent.AddChild(group);
        return group;
    }

    private void BuildLinkTree()
    {
        SuspendLinkTreeRewards();
        foreach (var entry in _linkTreeRewardEntries)
        {
            entry.RewardFeedbackTween?.Kill();
            entry.Banner.GetParent().RemoveChild(entry.Banner);
            entry.Banner.QueueFree();
        }

        _linkTreeRewardEntries.Clear();

        var entries = LubanData.Tables.TbLinkTree.DataList
            .Where(entry => entry.IsEnabled && (BuildCapabilities.LocalLinkTreeRewards
                ? entry.BuildChannelMask == EBuildChannelMask.Demo
                : entry.BuildChannelMask != EBuildChannelMask.Demo
                    && BuildInfo.IncludesCurrentChannel(entry.BuildChannelMask)))
            .OrderBy(entry => entry.SortOrder)
            .ThenBy(entry => entry.Id);

        foreach (var data in entries)
            AddLinkTreeBanner(data);

#if DEBUG
        ConfigureSteamMockLinkTreeGrants();
#endif
        RefreshLinkTreeVisibleEntries();
    }

    private void AddLinkTreeBanner(LinkTree data)
    {
        var banner = _linkTreeBannerScene.Instantiate<Button>();
        banner.Name = string.IsNullOrWhiteSpace(data.Key) ? $"LinkTree_{data.Id}" : data.Key;
        banner.TooltipText = ResolveLinkTreeTooltip(data);
        ApplyLinkTreeTexture(banner.GetNode<TextureRect>("BannerImage"), data.BannerTexturePath);
        ApplyLinkTreeTexture(banner.GetNode<TextureRect>("GiftBadge"), data.BadgeTexturePath);
        var isGift = data.Group == ELinkTreeGroup.QualifiedGift;
        if (isGift)
            banner.CustomMinimumSize = new Vector2(banner.CustomMinimumSize.X, _qualifiedGiftBannerHeight);
        (isGift ? _qualifiedGiftGroup : _externalLinkGroup).AddChild(banner);

        var entry = new LinkTreeRewardEntry
        {
            Banner = banner,
            BannerImage = banner.GetNode<TextureRect>("BannerImage"),
            GiftBadge = banner.GetNode<TextureRect>("GiftBadge"),
            LoadingIndicator = banner.GetNode<LoadingIndicatorController>("LoadingIndicator"),
            RewardVisualRoot = banner.GetNode<Control>("RewardVisualRoot"),
            RewardCellShadow = banner.GetNode<TextureRect>("RewardVisualRoot/RewardCellShadow"),
            RewardCell = banner.GetNode<ItemCellController>("RewardVisualRoot/RewardCell"),
            RewardAmountLabel = banner.GetNode<Label>("RewardVisualRoot/RewardAmountLabel"),
            DebugIdLabel = banner.GetNode<Label>("DebugIdLabel"),
            Data = data,
            State = LinkTreeRewardState.Unopened,
        };
        entry.DebugIdLabel.Text = data.Id.ToString();
        if (isGift)
        {
            var caption = entry.BannerImage.GetNode<VBoxContainer>("ParticipationCaption");
            entry.ParticipationCaption = caption;
            caption.Visible = true;
            entry.ParticipationTitle = caption.GetNode<Label>("Title");
            entry.ParticipationSubtitle = caption.GetNode<Label>("Subtitle");
        }
#if DEBUG
        entry.DebugIdLabel.Visible = _steamMockActive;
#endif
        _linkTreeRewardEntries.Add(entry);
        banner.Visible = false;
        banner.Pressed += () => OnLinkTreeBannerPressed(entry);
        RefreshLinkTreeRewardEntry(entry);
    }

    private void OnLinkTreeBannerPressed(LinkTreeRewardEntry entry)
    {
        if (_displayedLinkTreeReward != null)
            return;
        if (entry.IsQualifiedGift)
        {
            OnParticipationGiftPressed(entry);
            return;
        }
        if (entry.State == LinkTreeRewardState.Claimed)
        {
            OpenLinkTreeUrl(entry.Data.Key, entry.Data.PostClaimUrl);
            return;
        }

        if (entry.State == LinkTreeRewardState.ReadyToClaim)
        {
            ClaimLinkTreeReward(entry);
            return;
        }

        var result = OpenLinkTreeUrl(entry.Data.Key, entry.Data.PreClaimUrl);
        if (IsLinkTreeOpenCheckPassed(entry.Data.OpenCheckType, result))
        {
            if (entry.State == LinkTreeRewardState.Unopened)
            {
                entry.State = LinkTreeRewardState.OpenedAwaitingReturn;
                RefreshLinkTreeRewardEntry(entry);
            }
        }
    }

    public void OnGlobalMousePressed(Vector2I screenPosition, bool clickedOutsideInteractiveContent)
    {
        if (!clickedOutsideInteractiveContent)
            return;

        _gameData?.CompleteStoreVisitsAfterExternalClick();
        if (HasLinkTreeRewardsAwaitingExternalClick())
            MarkOpenedLinkTreeRewardsReadyToClaim();
    }

    private bool HasLinkTreeRewardsAwaitingExternalClick()
    {
        return _linkTreeRewardEntries
            .Any(entry => entry.State == LinkTreeRewardState.OpenedAwaitingReturn);
    }

    private void MarkOpenedLinkTreeRewardsReadyToClaim()
    {
        foreach (var entry in _linkTreeRewardEntries)
        {
            if (entry.State != LinkTreeRewardState.OpenedAwaitingReturn)
                continue;

            entry.State = LinkTreeRewardState.ReadyToClaim;
            RefreshLinkTreeRewardEntry(entry);
        }
    }

    private static bool IsLinkTreeOpenCheckPassed(ELinkTreeOpenCheckType checkType, Error shellOpenResult)
    {
        return checkType switch
        {
            ELinkTreeOpenCheckType.None => true,
            ELinkTreeOpenCheckType.ShellOpenOk => shellOpenResult == Error.Ok,
            ELinkTreeOpenCheckType.SteamClientOk => shellOpenResult == Error.Ok,
            ELinkTreeOpenCheckType.BrowserProcessOk => shellOpenResult == Error.Ok,
            _ => false,
        };
    }

    private static Error OpenLinkTreeUrl(string bannerId, string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            GD.Print($"[LinkTree] {bannerId} clicked, but no URL has been configured yet.");
            return Error.Unconfigured;
        }

        var result = OS.ShellOpen(url);
        if (result == Error.Ok)
            GD.Print($"[LinkTree] Opened {bannerId}: {url}");
        else
            GD.PushWarning($"[LinkTree] Failed to open {bannerId}: {url} ({result}).");

        return result;
    }

    private void ClaimLinkTreeReward(LinkTreeRewardEntry entry)
    {
        if (entry.ClaimPending)
            return;

        if (entry.State == LinkTreeRewardState.Claimed)
        {
            return;
        }

        if (BuildCapabilities.LocalLinkTreeRewards)
        {
            var alreadyApplied = _gameData?.HasAppliedLinkTreeReward(entry.Data.Id) == true;
            if (_gameData?.TryApplyDemoLinkTreeRewardOnce(entry.Data) != true)
            {
                GD.PushWarning($"[LinkTree] Invalid local Demo reward for {entry.Data.Key} ({entry.Data.Id}).");
                return;
            }
            MarkLinkTreeEntryClaimed(entry);
            if (!alreadyApplied)
            {
                SetupLinkTreeRewardPreview(entry);
                QueueLinkTreeRewardFeedback(entry);
            }
            return;
        }

        if (_inventoryService != null)
        {
            entry.ClaimPending = true;
            RefreshLinkTreeInteractionPresentation();
            ClaimSteamLinkTreeReward(entry);
            return;
        }

        GD.PushWarning($"[LinkTree] Steam Inventory unavailable; refusing reward claim for {entry.Data.Key}.");
    }

    private void InitializeLinkTreeInventory()
    {
        if (!IsNodeReady())
            return;

        if (BuildCapabilities.LocalLinkTreeRewards)
        {
            RefreshLinkTreePageFromPlatformState();
            return;
        }
        if (_platformService == null)
        {
            SetLinkTreePageState(LinkTreePageState.Loading);
            return;
        }

        if (_inventoryService == null)
        {
            SetLinkTreePageState(LinkTreePageState.Unavailable);
            return;
        }

        SetLinkTreePageState(LinkTreePageState.Loading);
        _inventoryService.StartInventorySynchronization();
    }

    private void SetLinkTreePageState(LinkTreePageState state)
    {
        if (!IsNodeReady())
            return;

        if (_linkTreePageState != state)
        {
            _linkTreeLoadingElapsedSeconds = 0.0;
            _linkTreeShowRecoveryAdvice = false;
        }
        _linkTreePageState = state;
        RefreshLinkTreePagePresentation();
    }

    private void RefreshLinkTreePagePresentation()
    {
        var state = _linkTreePageState;
        var ready = state == LinkTreePageState.Ready;
        var inlineClaimSync = _linkTreeRewardEntries.Any(IsLinkTreeClaimInventorySyncing);
        var allowOfflinePreview = state == LinkTreePageState.Unavailable && _gameData != null;
        var unavailableText = L10n.Tr(L10nKey.LinkTree_RewardsUnavailable);
        var syncingText = GetLinkTreeSyncStatusText(_linkTreeShowRecoveryAdvice);
        _linkTreeStatusLabel.Text = state switch
        {
            LinkTreePageState.Loading => syncingText,
            LinkTreePageState.Unavailable => unavailableText,
            _ => string.Empty,
        };
        foreach (var entry in _linkTreeRewardEntries)
        {
            RefreshLinkTreeRewardEntry(entry);
            entry.Banner.Visible = (ready || inlineClaimSync || (allowOfflinePreview && UsesSessionParticipationGift(entry)))
                && entry.SelectedForDisplay && (!entry.IsQualifiedGift || CanShowParticipationGift(entry));
        }

        _externalLinkGroup.Visible = _linkTreeRewardEntries.Any(entry => !entry.IsQualifiedGift && entry.Banner.Visible);
        _qualifiedGiftGroup.Visible = _linkTreeRewardEntries.Any(entry => entry.IsQualifiedGift && entry.Banner.Visible);
        _linkTreeDivider.Visible = _externalLinkGroup.Visible && _qualifiedGiftGroup.Visible;
        _linkTreeStatusCenter.Visible = !ready && !inlineClaimSync && !_qualifiedGiftGroup.Visible;
        TryPlayPendingLinkTreeRewardFeedbacks();
    }

    // A normal claim's follow-up read keeps the trusted cache and its inline wait.
    // Unknown or invalidated inventory still requires the full-page recovery state.
    private bool IsLinkTreeClaimInventorySyncing(LinkTreeRewardEntry entry) =>
        (entry.ClaimPending || entry.RewardFeedbackPending)
        && _recoverablePlatformService?.ConnectionState == PlatformConnectionState.InventorySyncing
        && _recoverablePlatformService.InventoryTrustState == PlatformInventoryTrustState.Trusted;

    private static string GetLinkTreeSyncStatusText(bool includeRecoveryAdvice)
    {
        var text = L10n.Tr(L10nKey.LinkTree_SyncingRewards);
        if (includeRecoveryAdvice)
            return text;

        var paragraphBreak = text.IndexOf("\n\n", StringComparison.Ordinal);
        return paragraphBreak >= 0 ? text[..paragraphBreak] : text;
    }

    private bool IsSharedInventoryRevalidationPending()
    {
        if (_inventoryService == null || _recoverablePlatformService == null)
            return false;

        return _recoverablePlatformService.ConnectionState != PlatformConnectionState.Ready
               || _recoverablePlatformService.InventoryTrustState != PlatformInventoryTrustState.Trusted;
    }

    private bool IsSharedInventoryWritePending()
    {
        return _linkTreeRewardEntries.Any(entry => entry.ClaimPending)
               || _gameData?.ActiveBlindBoxPreparationPending == true
               || _gameData?.PendingLinkTreeClaim != null
               || _inventoryService?.IsPromoGrantPending == true
               || _inventoryService?.IsPlaytimeDropPending == true;
    }

    private void RefreshLinkTreePageFromPlatformState()
    {
        if (BuildCapabilities.LocalLinkTreeRewards)
        {
            foreach (var entry in _linkTreeRewardEntries)
            {
                if (_gameData?.HasAppliedLinkTreeReward(entry.Data.Id) == true)
                    entry.State = LinkTreeRewardState.Claimed;
                else if (entry.State == LinkTreeRewardState.Claimed)
                {
                    entry.State = LinkTreeRewardState.Unopened;
                    entry.RewardFeedbackTween?.Kill();
                    entry.RewardFeedbackPending = false;
                    entry.RewardFeedbackPlaying = false;
                    entry.RewardVisualRoot.Visible = false;
                }
            }
            RefreshLinkTreeVisibleEntries();
            SetLinkTreePageState(_gameData != null ? LinkTreePageState.Ready : LinkTreePageState.Loading);
            return;
        }

        if (_inventoryService == null || _recoverablePlatformService == null)
        {
            SetLinkTreePageState(LinkTreePageState.Unavailable);
            return;
        }

        SetLinkTreePageState(IsSharedInventoryRevalidationPending()
            ? LinkTreePageState.Loading
            : LinkTreePageState.Ready);
    }

    private void RefreshLinkTreeVisibleEntries()
    {
        var configuredCount = BuildCapabilities.LocalLinkTreeRewards
            ? _linkTreeRewardEntries.Count
            : LubanData.Tables.TbGameDevelopConfig.DataList.FirstOrDefault()?.LinkTreeVisibleBannerCount ?? 0;
        var visibleCount = configuredCount > 0 ? configuredCount : _linkTreeRewardEntries.Count;
        if (configuredCount <= 0)
            GD.PushWarning("[LinkTree] LinkTreeVisibleBannerCount must be positive; showing all enabled banners.");

        var selected = new HashSet<LinkTreeRewardEntry>();
        var ordinary = _linkTreeRewardEntries.Where(entry => !entry.IsQualifiedGift).ToList();
        foreach (var entry in ordinary.Where(entry => entry.Data.IsPinned))
            selected.Add(entry);

        if (selected.Count > visibleCount)
        {
            GD.PushWarning(
                $"[LinkTree] {selected.Count} pinned banners exceed LinkTreeVisibleBannerCount={visibleCount}; " +
                "showing all pinned banners.");
        }

        AddLinkTreeEntriesUntilFull(
            selected,
            ordinary.Where(entry =>
                !entry.Data.IsPinned && (entry.RewardFeedbackPending || entry.RewardFeedbackPlaying)),
            visibleCount);
        AddLinkTreeEntriesUntilFull(
            selected,
            ordinary.Where(entry => !entry.Data.IsPinned && entry.State != LinkTreeRewardState.Claimed),
            visibleCount);
        AddLinkTreeEntriesUntilFull(
            selected,
            ordinary.Where(entry => !entry.Data.IsPinned && entry.State == LinkTreeRewardState.Claimed),
            visibleCount);

        foreach (var entry in _linkTreeRewardEntries)
            entry.SelectedForDisplay = entry.IsQualifiedGift || selected.Contains(entry);

        RefreshLinkTreePagePresentation();
    }

    private static void AddLinkTreeEntriesUntilFull(
        HashSet<LinkTreeRewardEntry> selected,
        IEnumerable<LinkTreeRewardEntry> candidates,
        int visibleCount)
    {
        foreach (var entry in candidates)
        {
            if (selected.Count >= visibleCount)
                return;

            selected.Add(entry);
        }
    }

    private void ClaimSteamLinkTreeReward(LinkTreeRewardEntry entry)
    {
        var bundleItemDefId = entry.Data.SteamClaimBundleItemDefId;
        var receiptItemDefId = entry.Data.SteamReceiptItemDefId;
        var bundleItemDef = LubanData.Tables.TbSteamItemDef.GetOrDefault(bundleItemDefId);
        var receiptItemDef = LubanData.Tables.TbSteamItemDef.GetOrDefault(receiptItemDefId);
        if (bundleItemDefId <= 0 || receiptItemDefId <= 0
            || bundleItemDef is not { IsEnabled: true, Type: ESteamItemDefType.Bundle }
            || receiptItemDef is not { IsEnabled: true, Type: ESteamItemDefType.Item })
        {
            entry.ClaimPending = false;
            RefreshLinkTreeInteractionPresentation();
            GD.PushWarning(
                $"[LinkTree] Invalid Steam Bundle/receipt for {entry.Data.Key}: " +
                $"Bundle={bundleItemDefId}, Receipt={receiptItemDefId}.");
            return;
        }
        if (!_inventoryService!.IsInventoryReady)
        {
            _recoverablePlatformService?.RequestReconnect();
            GD.Print($"[LinkTree] Steam inventory is not ready; waiting to claim {entry.Data.Key}.");
            return;
        }
        if (_gameData?.IsUsingLocalSave != true)
        {
            entry.ClaimPending = false;
            RefreshLinkTreeInteractionPresentation();
            GD.PushWarning("[LinkTree] Steam-backed rewards require LocalSave mode so the claim transaction can be recovered.");
            return;
        }
        if (_gameData == null || !_gameData.TryBeginLinkTreeClaim(
                entry.Data.Id,
                bundleItemDefId,
                receiptItemDefId))
        {
            entry.ClaimPending = false;
            RefreshLinkTreeInteractionPresentation();
            GD.PushWarning($"[LinkTree] Shared Steam inventory transaction is busy; refusing {entry.Data.Key}.");
            return;
        }
        if (!_inventoryService.TryGrantPromoItem(bundleItemDefId, receiptItemDefId, out var message))
        {
            _gameData.ClearPendingLinkTreeClaim();
            entry.ClaimPending = false;
            ResetLinkTreeInventoryRecheck();
            RefreshLinkTreeInteractionPresentation();
            ShowParticipationClaimNotice(entry, noGrantConfirmed: false);
            GD.PushWarning($"[LinkTree] {message}");
            return;
        }

        ResetLinkTreeInventoryRecheck();
        GD.Print($"[LinkTree] {message}");
    }

    private void OnPlatformInventorySnapshotChanged(PlatformInventorySnapshot snapshot)
    {
        DiagnosticLog.Record("platform_inventory_snapshot", new Dictionary<string, object>
        {
            ["succeeded"] = snapshot.Succeeded,
            ["itemTypeCount"] = snapshot.OwnedItemDefIds.Count,
            ["itemStackCount"] = snapshot.Items.Count,
            ["pendingLinkTreeClaim"] = _gameData?.PendingLinkTreeClaim != null,
        });
        if (!snapshot.Succeeded)
        {
            RefreshLinkTreePageFromPlatformState();
            GD.PushWarning($"[SteamInventory] {snapshot.Message}");
            return;
        }

        if (_gameData?.LinkTreeRewardLedgerInitialized == false)
        {
            var pendingLinkTreeId = _gameData.PendingLinkTreeClaim?.LinkTreeId;
            var baselineIds = _linkTreeRewardEntries
                .Where(entry => !UsesSessionParticipationGift(entry) && snapshot.OwnedItemDefIds.Contains(entry.Data.SteamReceiptItemDefId))
                // A persisted in-flight claim is not historical. If its receipt appeared
                // while the game was closed, the recovery block below must still grant it.
                .Where(entry => entry.Data.Id != pendingLinkTreeId)
                .Select(entry => entry.Data.Id)
                .ToArray();
            _gameData.InitializeLinkTreeRewardLedgerBaseline(baselineIds);
        }

        var pending = _gameData?.PendingLinkTreeClaim;
        var pendingEntry = pending == null
            ? null
            : _linkTreeRewardEntries.FirstOrDefault(entry =>
                entry.Data.Id == pending.LinkTreeId
                && entry.Data.SteamClaimBundleItemDefId == pending.SteamClaimBundleItemDefId
                && entry.Data.SteamReceiptItemDefId == pending.SteamReceiptItemDefId);
        if (pending != null && pendingEntry == null)
        {
            GD.PushWarning($"[LinkTree] Pending claim does not match current LinkTree data: LinkTreeId={pending.LinkTreeId}.");
            _gameData?.ClearPendingLinkTreeClaim();
            ResetLinkTreeInventoryRecheck();
        }
        else if (pendingEntry != null)
        {
            pendingEntry.ClaimPending = true;
            var receiptOwned = snapshot.OwnedItemDefIds.Contains(pending!.SteamReceiptItemDefId);
            if (receiptOwned && IsLinkTreeRewardConfirmedBySnapshot(pendingEntry.Data, snapshot))
            {
                CompleteSteamLinkTreeClaim(pendingEntry, recovered: true, snapshot.Items);
            }
            else if (_inventoryService?.IsPromoGrantPending != true)
            {
                if (pendingEntry.IsQualifiedGift && !receiptOwned)
                {
                    pendingEntry.ClaimPending = false;
                    _gameData.ClearPendingLinkTreeClaim();
                    ResetLinkTreeInventoryRecheck();
                }
                else
                    ScheduleLinkTreeInventoryRecheck(pendingEntry);
            }
        }

        foreach (var entry in _linkTreeRewardEntries)
        {
            if (entry == pendingEntry || UsesSessionParticipationGift(entry)
                || !snapshot.OwnedItemDefIds.Contains(entry.Data.SteamReceiptItemDefId))
                continue;

            // An old participation receipt remains valid if outfits left the inventory later.
            if (!entry.IsQualifiedGift && !IsLinkTreeRewardConfirmedBySnapshot(entry.Data, snapshot))
                continue;

            CompleteSteamLinkTreeClaim(entry, recovered: true, snapshot.Items);
        }

        ResumeWaitingLinkTreeClaims();

        if (_refreshLinkTreeSelectionOnNextInventorySnapshot)
        {
            RefreshLinkTreeVisibleEntries();
            _refreshLinkTreeSelectionOnNextInventorySnapshot = false;
        }
        RefreshLinkTreePageFromPlatformState();
        GD.Print($"[SteamInventory] {snapshot.Message}");
    }

    private void OnPlatformConnectionStateChanged(PlatformConnectionState state)
    {
        RefreshLinkTreePageFromPlatformState();
        RefreshUpdateAndRestartAvailability();
        if (state == PlatformConnectionState.Ready)
            ResumeWaitingLinkTreeClaims();
    }

    private void OnPlatformInventoryTrustStateChanged(PlatformInventoryTrustState _) =>
        RefreshLinkTreePageFromPlatformState();

    private void OnPlatformPromoItemGrantCompleted(PlatformPromoItemGrantResult result)
    {
        var entry = _linkTreeRewardEntries.FirstOrDefault(candidate =>
            candidate.Data.SteamClaimBundleItemDefId == result.PromoItemDefId
            && candidate.Data.SteamReceiptItemDefId == result.ReceiptItemDefId);
        if (entry == null || UsesSessionParticipationGift(entry))
        {
            // Other inventory-backed features share AddPromoItem with LinkTree.
            return;
        }

        if (_gameData?.PendingLinkTreeClaim is not { } pending || pending.LinkTreeId != entry.Data.Id
            || pending.SteamClaimBundleItemDefId != result.PromoItemDefId || pending.SteamReceiptItemDefId != result.ReceiptItemDefId)
            return;
        if (entry.IsQualifiedGift && !result.Succeeded)
        {
            // A transport failure can arrive after Steam has granted the bundle.
            // Keep the transaction until a full inventory can resolve the receipt.
            entry.ClaimPending = true;
            ShowParticipationClaimNotice(entry, noGrantConfirmed: false);
            _inventoryService?.StartInventorySynchronization();
            RefreshLinkTreeInteractionPresentation();
            GD.PushWarning($"[LinkTree] {result.Message}");
            return;
        }
        if (!result.Succeeded || !result.ReceiptOwned)
        {
            entry.ClaimPending = false;
            _gameData?.ClearPendingLinkTreeClaim();
            ResetLinkTreeInventoryRecheck();
            RefreshLinkTreeInteractionPresentation();
            ShowParticipationClaimNotice(entry, noGrantConfirmed: result.Succeeded && !result.ReceiptOwned);
            if (result.Succeeded)
                GD.Print($"[LinkTree] {result.Message}");
            else
                GD.PushWarning($"[LinkTree] {result.Message}");
            return;
        }

        // Synchronize before queuing feedback. Keep normal progress on the Banner,
        // but do not start the reward animation until shared inventory is Ready.
        _inventoryService?.StartInventorySynchronization();

        if (IsLinkTreeRewardConfirmedByItems(entry.Data, result.ChangedItems))
        {
            CompleteSteamLinkTreeClaim(entry, recovered: false, result.ChangedItems);
        }
        else
        {
            entry.ClaimPending = true;
            ScheduleLinkTreeInventoryRecheck(entry);
            RefreshLinkTreeInteractionPresentation();
        }

        GD.Print($"[LinkTree] {result.Message}");
    }

    private void CompleteSteamLinkTreeClaim(
        LinkTreeRewardEntry entry,
        bool recovered,
        IReadOnlyList<PlatformInventoryItem> items)
    {
        if (_gameData?.PendingLinkTreeClaim is { } pending
            && (pending.LinkTreeId != entry.Data.Id
                || pending.SteamClaimBundleItemDefId != entry.Data.SteamClaimBundleItemDefId
                || pending.SteamReceiptItemDefId != entry.Data.SteamReceiptItemDefId))
        {
            GD.PushWarning($"[LinkTree] Refusing mismatched pending reward completion for {entry.Data.Key}.");
            return;
        }

        bool wasAlreadyApplied = _gameData?.HasAppliedLinkTreeReward(entry.Data.Id) == true;
        if (wasAlreadyApplied)
        {
            if (entry.State != LinkTreeRewardState.Claimed
                || entry.ClaimPending
                || _gameData?.PendingLinkTreeClaim?.LinkTreeId == entry.Data.Id)
            {
                MarkLinkTreeEntryClaimed(entry);
            }
            return;
        }

        if (entry.Data.HasFixedItemReward)
        {
            // The reward is a known Steam increase. Persist that attribution before the
            // LinkTree transaction is cleared so a later full snapshot cannot present the
            // same item as an unknown recovery.
            foreach (var itemId in entry.Data.FixedRewardItemIds)
            {
                int count = recovered ? GetLinkTreeRewardItemCount(itemId, items)
                    : GetConfirmedPromoRewardItemCount(itemId, items);
                _gameData?.RegisterKnownPlatformItemCount(itemId, count);
            }
        }

        var showFeedback = !entry.IsQualifiedGift || !recovered
            || _gameData?.PendingLinkTreeClaim?.LinkTreeId == entry.Data.Id;
        if (!TryGrantLinkTreeReward(entry.Data))
        {
            GD.PushError($"[LinkTree] Steam receipt exists but local reward failed for {entry.Data.Key}.");
            return;
        }

        MarkLinkTreeEntryClaimed(entry);
        _gameData?.RecordPlaytestLinkTreeRewardClaimed();
        if (showFeedback)
        {
            SetupLinkTreeRewardPreview(entry);
            QueueLinkTreeRewardFeedback(entry);
        }
        GD.Print($"[LinkTree] {(recovered ? "Recovered" : "Completed")} Steam-backed reward for {entry.Data.Key} ({entry.Data.Id}).");
        DiagnosticLog.Record("linktree_reward_completed", new Dictionary<string, object>
        {
            ["linkTreeId"] = entry.Data.Id,
            ["rewardType"] = entry.Data.RewardType.ToString(),
            ["rewardChips"] = entry.Data.RewardChips,
            ["rewardItemId"] = entry.Data.RewardItemId,
            ["recovered"] = recovered,
            ["wasAlreadyApplied"] = wasAlreadyApplied,
            ["chips"] = _gameData.Chips,
        });
    }

    private bool TryGrantLinkTreeReward(LinkTree data)
    {
        switch (data.RewardType)
        {
            case ELinkTreeRewardType.None:
                return true;

            case ELinkTreeRewardType.FixedItem:
            case ELinkTreeRewardType.FixedItemList:
                if (data.FixedRewardItemIds.Count == 0 || data.FixedRewardItemIds.Any(id => LubanData.Tables.TbItem.GetOrDefault(id) == null))
                {
                    GD.PushWarning($"[LinkTree] A reward item is missing for {data.Key} ({data.Id}).");
                    return false;
                }
                // Full snapshot confirmation happens before this method. Record the local
                // application ledger without fabricating another copy of the Steam item.
#if DEBUG
                if (_steamMockActive && _gameData?.HasAppliedLinkTreeReward(data.Id) != true)
                {
                    foreach (var id in data.FixedRewardItemIds)
                        _gameData?.AddItem(id, source: PlayerProgressSource.Debug);
                }
#endif
                return _gameData?.TryApplyLinkTreeRewardOnce(data.Id, 0) == true;

            case ELinkTreeRewardType.FixedChips:
                if (_gameData == null)
                    return false;

                return _gameData.TryApplyLinkTreeRewardOnce(data.Id, data.RewardChips);

            case ELinkTreeRewardType.SequentialPack:
                GD.PushWarning($"[LinkTree] SequentialPack reward is not implemented yet: {data.Key} ({data.Id}).");
                return false;

            default:
                GD.PushWarning($"[LinkTree] Unknown reward type for {data.Key} ({data.Id}): {data.RewardType}.");
                return false;
        }
    }

    private static bool IsLinkTreeRewardConfirmedBySnapshot(
        LinkTree data,
        PlatformInventorySnapshot snapshot)
    {
        if (!data.HasFixedItemReward)
            return true;

        return data.FixedRewardItemIds.All(id => LubanData.Tables.TbItem.GetOrDefault(id) is { SteamItemDefId: > 0 } item
            && snapshot.OwnedItemDefIds.Contains(item.SteamItemDefId));
    }

    private static bool IsLinkTreeRewardConfirmedByItems(
        LinkTree data,
        IReadOnlyList<PlatformInventoryItem> items)
    {
        if (!data.HasFixedItemReward)
            return true;

        return data.FixedRewardItemIds.All(id => LubanData.Tables.TbItem.GetOrDefault(id) is { SteamItemDefId: > 0 } item
            && items.Any(changed => changed.ItemDefId == item.SteamItemDefId && changed.Quantity > 0));
    }

    private static int GetLinkTreeRewardItemCount(
        int itemId,
        IReadOnlyList<PlatformInventoryItem> items)
    {
        var item = LubanData.Tables.TbItem.GetOrDefault(itemId);
        if (item == null || item.SteamItemDefId <= 0)
            return 0;

        return checked((int)items
            .Where(platformItem =>
                platformItem.ItemDefId == item.SteamItemDefId
                && platformItem.Quantity > 0)
            .Sum(platformItem => (long)platformItem.Quantity));
    }

    private int GetConfirmedPromoRewardItemCount(
        int itemId,
        IReadOnlyList<PlatformInventoryItem> changedItems)
    {
        var cachedCount = GetLinkTreeRewardItemCount(
            itemId,
            _inventoryService?.InventoryItems ?? []);
        var item = LubanData.Tables.TbItem.GetOrDefault(itemId);
        if (item == null || item.SteamItemDefId <= 0)
            return cachedCount;

        var changedRewardItems = changedItems
            .Where(changedItem =>
                changedItem.ItemDefId == item.SteamItemDefId
                && changedItem.Quantity > 0)
            .ToArray();
        if (changedRewardItems.Length == 0)
            return cachedCount;

        var cacheAlreadyContainsChanges = changedRewardItems.All(changedItem =>
            (_inventoryService?.InventoryItems ?? []).Any(cachedItem =>
                cachedItem.InstanceId == changedItem.InstanceId
                && cachedItem.ItemDefId == changedItem.ItemDefId
                && cachedItem.Quantity >= changedItem.Quantity));
        return cacheAlreadyContainsChanges
            ? cachedCount
            : checked(cachedCount + 1);
    }

    private void MarkLinkTreeEntryClaimed(LinkTreeRewardEntry entry)
    {
        var presentationChanged = entry.ClaimPending || entry.State != LinkTreeRewardState.Claimed;
        entry.ClaimPending = false;
        entry.State = LinkTreeRewardState.Claimed;
        if (_gameData?.PendingLinkTreeClaim?.LinkTreeId == entry.Data.Id)
        {
            _gameData.ClearPendingLinkTreeClaim();
            ResetLinkTreeInventoryRecheck();
        }
        if (presentationChanged)
            RefreshLinkTreeInteractionPresentation();
    }

    private void ScheduleLinkTreeInventoryRecheck(LinkTreeRewardEntry entry)
    {
        if (_linkTreeInventoryRecheckRemainingSeconds >= 0.0)
            return;

        if (_linkTreeInventoryRecheckAttemptCount >= LinkTreeInventoryRecheckDelaysSeconds.Length)
        {
            entry.ClaimPending = false;
            _gameData?.ClearPendingLinkTreeClaim();
            ResetLinkTreeInventoryRecheck();
            RefreshLinkTreeInteractionPresentation();
            GD.PushWarning(
                $"[LinkTree] Steam inventory did not confirm {entry.Data.Key} after bounded rechecks; "
                + "stopped recovery without resubmitting the Bundle. The player may retry manually.");
            return;
        }

        _linkTreeInventoryRecheckRemainingSeconds =
            LinkTreeInventoryRecheckDelaysSeconds[_linkTreeInventoryRecheckAttemptCount];
    }

    private void ProcessLinkTreeInventoryRecheck(double delta)
    {
        if (_linkTreeInventoryRecheckRemainingSeconds < 0.0)
            return;

        if (_gameData?.PendingLinkTreeClaim == null)
        {
            ResetLinkTreeInventoryRecheck();
            return;
        }

        _linkTreeInventoryRecheckRemainingSeconds -= delta;
        if (_linkTreeInventoryRecheckRemainingSeconds > 0.0)
            return;

        _linkTreeInventoryRecheckRemainingSeconds = -1.0;
        _linkTreeInventoryRecheckAttemptCount++;
        _inventoryService?.StartInventorySynchronization();
    }

    private void ResetLinkTreeInventoryRecheck()
    {
        _linkTreeInventoryRecheckRemainingSeconds = -1.0;
        _linkTreeInventoryRecheckAttemptCount = 0;
    }

    private void ResumeWaitingLinkTreeClaims()
    {
        if (_inventoryService?.IsInventoryReady != true || _gameData?.PendingLinkTreeClaim != null)
            return;

        var waitingEntry = _linkTreeRewardEntries.FirstOrDefault(entry =>
            entry.ClaimPending && entry.State == LinkTreeRewardState.ReadyToClaim);
        if (waitingEntry != null)
            ClaimSteamLinkTreeReward(waitingEntry);
    }

    private void RefreshLinkTreeInteractionPresentation()
    {
        foreach (var entry in _linkTreeRewardEntries)
            RefreshLinkTreeRewardEntry(entry);
    }

    private void RefreshLinkTreeRewardEntry(LinkTreeRewardEntry entry)
    {
        var claimed = entry.IsQualifiedGift ? HasClaimedParticipationGift(entry) : entry.State == LinkTreeRewardState.Claimed;
        var showLoading = (entry.ClaimPending && entry.State != LinkTreeRewardState.Claimed)
            || IsLinkTreeClaimInventorySyncing(entry);
        var inventoryWritePending = !BuildCapabilities.LocalLinkTreeRewards
            && (IsSharedInventoryWritePending() || IsSharedInventoryRevalidationPending());
        entry.Banner.Disabled = inventoryWritePending || (entry.IsQualifiedGift && !CanRequestParticipationGift(entry, claimed));
        entry.BannerImage.Modulate = inventoryWritePending ? LinkTreeBusyImageModulate : Colors.White;
        entry.LoadingIndicator.SetLoading(showLoading);
        entry.GiftBadge.Visible = !claimed && !showLoading;
        var giftBadgeColor = entry.State switch
        {
            _ when UsesSessionParticipationGift(entry) => LinkTreeGiftReadyColor,
            LinkTreeRewardState.Unopened => LinkTreeGiftLockedColor,
            LinkTreeRewardState.OpenedAwaitingReturn => LinkTreeGiftLockedColor,
            LinkTreeRewardState.ReadyToClaim => LinkTreeGiftReadyColor,
            _ => LinkTreeGiftClaimedColor,
        };
        entry.GiftBadge.Modulate = inventoryWritePending
            ? new Color(
                giftBadgeColor.R * LinkTreeBusyImageModulate.R,
                giftBadgeColor.G * LinkTreeBusyImageModulate.G,
                giftBadgeColor.B * LinkTreeBusyImageModulate.B,
                giftBadgeColor.A)
            : giftBadgeColor;
        if (entry.IsQualifiedGift)
        {
            // Loading and reward visuals overlay the banner without changing its text layout.
            RefreshParticipationCaption(entry);
        }
    }

    private static void SetupLinkTreeRewardPreview(LinkTreeRewardEntry entry)
    {
        switch (entry.Data.RewardType)
        {
            case ELinkTreeRewardType.FixedItem:
            case ELinkTreeRewardType.FixedItemList:
                var item = LubanData.Tables.TbItem.GetOrDefault(entry.Data.FixedRewardItemIds.FirstOrDefault());
                if (item != null)
                {
                    entry.RewardCell.Visible = true;
                    entry.RewardCellShadow.Visible = true;
                    entry.RewardAmountLabel.Visible = false;
                    entry.RewardCell.Setup(item, isEquipped: false, count: 1, isNew: false);
                }
                break;

            case ELinkTreeRewardType.FixedChips:
                entry.RewardCell.Visible = false;
                entry.RewardCellShadow.Visible = false;
                entry.RewardAmountLabel.Text = FormatSignedLinkTreeRewardAmount(entry.Data.RewardChips);
                entry.RewardAmountLabel.Visible = true;
                break;

            default:
                entry.RewardCell.Visible = false;
                entry.RewardCellShadow.Visible = false;
                entry.RewardAmountLabel.Visible = false;
                break;
        }
    }

    private void PlayLinkTreeRewardFeedback(LinkTreeRewardEntry entry)
    {
        entry.RewardFeedbackPending = false;
        entry.RewardFeedbackPlaying = true;
        entry.RewardFeedbackTween?.Kill();

        if (entry.Data.RewardType == ELinkTreeRewardType.FixedItemList && entry.Data.RewardItemIds.Count > 1)
        {
            _displayedLinkTreeReward = entry;
            _linkTreeRewardsOverlay.ShowRewards(entry.Data.FixedRewardItemIds);
            return;
        }

        entry.RewardVisualRoot.Visible = true;
        if (entry.IsQualifiedGift)
            RefreshLinkTreeRewardEntry(entry);
        // Restoring the groups after a full-page inventory wait can reset the scroll position.
        GetTree().Connect(SceneTree.SignalName.ProcessFrame, Callable.From(() =>
        {
            if (IsInstanceValid(entry.Banner) && entry.RewardFeedbackPlaying && entry.Banner.IsVisibleInTree())
                _panelScroll.EnsureControlVisible(entry.Banner);
        }), (uint)ConnectFlags.OneShot);
        entry.RewardVisualRoot.Scale = LinkTreeRewardFeedbackStartScale;
        entry.RewardVisualRoot.Modulate = new Color(1f, 1f, 1f, 0f);

        entry.RewardFeedbackTween = CreateTween();
        entry.RewardFeedbackTween.TweenProperty(entry.RewardVisualRoot, "scale", LinkTreeRewardFeedbackRestScale, 0.18)
            .SetTrans(Tween.TransitionType.Back)
            .SetEase(Tween.EaseType.Out);
        entry.RewardFeedbackTween.Parallel().TweenProperty(entry.RewardVisualRoot, "modulate:a", 1f, 0.12)
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(Tween.EaseType.Out);

        entry.RewardFeedbackTween.TweenInterval(LinkTreeRewardFeedbackHoldSeconds);

        entry.RewardFeedbackTween.TweenProperty(entry.RewardVisualRoot, "scale", LinkTreeRewardFeedbackEndScale, 0.14)
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(Tween.EaseType.In);
        entry.RewardFeedbackTween.Parallel().TweenProperty(entry.RewardVisualRoot, "modulate:a", 0f, 0.14)
            .SetTrans(Tween.TransitionType.Quad)
            .SetEase(Tween.EaseType.In);

        entry.RewardFeedbackTween.TweenCallback(Callable.From(() =>
        {
            entry.RewardFeedbackPlaying = false;
            entry.RewardVisualRoot.Visible = false;
            RefreshLinkTreeVisibleEntries();
        }));
    }

    private void ConfirmLinkTreeRewards()
    {
        if (_displayedLinkTreeReward == null) return;
        _displayedLinkTreeReward.RewardFeedbackPlaying = false;
        _displayedLinkTreeReward = null;
        _linkTreeRewardsOverlay.HideOverlay();
        RefreshLinkTreeVisibleEntries();
    }

    private void SuspendLinkTreeRewards()
    {
        _participationNotice?.Hide();
        _participationTrialEntry = null;
        if (_displayedLinkTreeReward == null) return;
        _displayedLinkTreeReward.RewardFeedbackPlaying = false;
        _displayedLinkTreeReward.RewardFeedbackPending = true;
        _displayedLinkTreeReward = null;
        _linkTreeRewardsOverlay.HideOverlay();
    }

    private void QueueLinkTreeRewardFeedback(LinkTreeRewardEntry entry)
    {
        entry.RewardFeedbackPending = true;
        if (entry.IsQualifiedGift || IsLinkTreeClaimInventorySyncing(entry))
            RefreshLinkTreePagePresentation();
        TryPlayPendingLinkTreeRewardFeedback(entry);
    }

    private void TryPlayPendingLinkTreeRewardFeedbacks()
    {
        foreach (var entry in _linkTreeRewardEntries)
            TryPlayPendingLinkTreeRewardFeedback(entry);
    }

    private void TryPlayPendingLinkTreeRewardFeedback(LinkTreeRewardEntry entry)
    {
        if (!entry.RewardFeedbackPending
            || _closingPanel || _displayedLinkTreeReward != null
            || (_linkTreePageState != LinkTreePageState.Ready && !UsesSessionParticipationGift(entry))
            || _linkTreeStatusCenter.Visible
            || !_linkTreeContent.Visible
            || !entry.SelectedForDisplay
            || !entry.Banner.IsVisibleInTree())
        {
            return;
        }

        PlayLinkTreeRewardFeedback(entry);
    }

    private static string FormatSignedLinkTreeRewardAmount(int amount)
    {
        return amount >= 0
            ? $"+ {amount}"
            : $"- {Math.Abs(amount)}";
    }

    private static void ApplyLinkTreeTexture(TextureRect rect, string tablePath)
    {
        var path = ToLinkTreeResPath(tablePath);
        rect.Texture = !string.IsNullOrWhiteSpace(path) && ResourceLoader.Exists(path)
            ? GD.Load<Texture2D>(path)
            : null;
    }

    private static string ToLinkTreeResPath(string tablePath)
    {
        if (string.IsNullOrWhiteSpace(tablePath))
            return string.Empty;

        var normalized = tablePath.Replace('\\', '/');
        if (normalized.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
            return normalized;

        return normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
            ? $"res://{normalized}"
            : $"res://Assets/{normalized}";
    }

    private static string ResolveLinkTreeTooltip(LinkTree data)
    {
        if (string.IsNullOrWhiteSpace(data.TooltipKey))
            return data.Key;

        var translated = L10n.Tr(data.TooltipKey);
        return translated == data.TooltipKey ? data.TooltipKey : translated;
    }

#if DEBUG
    private void OpenSaveParentFolder()
    {
        // Resolve the already-bound save path, including this package's user:// root
        // and account identity. profile_0.json -> saves -> account -> provider directory.
        var directory = new System.IO.FileInfo(SaveManager.AbsoluteSavePath).Directory?.Parent?.Parent?.FullName;
        if (string.IsNullOrEmpty(directory))
        {
            GD.PushError("[Debug] Cannot resolve the parent of the current save folder.");
            return;
        }

        var error = DirAccess.MakeDirRecursiveAbsolute(directory);
        if (error == Error.Ok)
            error = OS.ShellOpen(directory);
        if (error != Error.Ok)
            GD.PushError($"[Debug] Cannot open save parent folder: {directory} ({error}).");
    }

    private void RefreshDebugPlayTime()
    {
        if (_playTimeLabel == null || _gameData == null)
            return;

        var total = TimeSpan.FromSeconds(_gameData.TotalPlaySeconds);
        _playTimeLabel.Text = $"Play Time: {total:hh\\:mm\\:ss} ({_gameData.TotalPlaySeconds:0.0}s)";
        _luckyDealBuffLabel.Text = $"Lucky Deal Buff: {_gameData.LuckyDealRemainingHands} hands remaining";
        _playerProgressDebugLabel.Text = _gameData.GetPlayerProgressDebugStatus();
        RefreshBlindBoxLocalTestControls();
        RefreshBlindBoxDebugStatus();
    }

    private void ToggleBlindBoxDebug()
    {
        _blindBoxDebugContent.Visible = !_blindBoxDebugContent.Visible;
        _blindBoxDebugToggle.Text = _blindBoxDebugContent.Visible
            ? "▼ BlindBox Debug"
            : "▶ BlindBox Debug";
        RefreshBlindBoxDebugStatus();
    }

    private void HideDebugTabForSession()
    {
        // 仅用于录制前清理界面：不写入设置或存档，重启游戏后调试页签会自然恢复。
        _debugTab.Visible = false;
        FitTopTabs();
        SwitchTab(0);
    }

    private void RefreshBlindBoxDebugStatus()
    {
        if (_blindBoxDebugLabel == null || _gameData == null)
            return;

        _blindBoxDebugLabel.Text = _gameData.GetBlindBoxDebugStatus();
    }

    private void RefreshBlindBoxLocalTestControls()
    {
        if (_blindBoxLocalTestModeToggle == null || _gameData == null)
            return;

        var mockActive = _gameData.IsSteamMockSimulationActive;
        var enabled = _gameData.IsBlindBoxLocalTestMode;
        _blindBoxLocalTestModeToggle.SetPressedNoSignal(enabled);
        _blindBoxLocalTestModeToggle.Disabled = mockActive;
        _blindBoxLocalTestModeToggle.TooltipText = mockActive
            ? "Steam Mock 已启用；准备奖励和网络阶段请使用上方面板。"
            : string.Empty;
        _blindBoxLocalTestPreparedRewardCount.Text = mockActive
            ? "—"
            : _gameData.BlindBoxLocalTestPreparedRewardCount.ToString();
        _blindBoxLocalTestPreparedRewardDecrease.Disabled = mockActive || !enabled;
        _blindBoxLocalTestPreparedRewardIncrease.Disabled = mockActive || !enabled;
        var sandboxActive = mockActive || enabled;
        _blindBoxLocalTestAdvance.Disabled = !sandboxActive
                                             || _gameData.SteamMockPresentationAdvancePending;
        _blindBoxLocalTestAdvance.TooltipText = _gameData.SteamMockPresentationAdvancePending
            ? "正在等待当前 Schedule 的 Steam Mock 奖励准备完成。"
            : string.Empty;
        _blindBoxLocalTestClear.Disabled = !sandboxActive;
    }
#endif

    // ===== Wardrobe 页 =====

    private bool _wardrobeBuilt;

    private void BuildWardrobe()
    {
        if (!_wardrobeBuilt)
        {
            BuildTypeFilters();
            _wardrobeBuilt = true;
        }
        if (_selectedTab != null)
            PopulateWardrobeGrid(_selectedTab);
    }

    private void BuildTypeFilters()
    {
        foreach (var child in _typeFilterRow.GetChildren())
            child.QueueFree();
        _filterTabs.Clear();
        _typeFilterButtons.Clear();

        var tabs = LubanData.Tables.TbTabGroup.DataList
            .OrderBy(t => t.SortOrder);

        var selectedTabId = _selectedTab?.Id;
        foreach (var tab in tabs)
        {
            var btn = new Button();
            btn.CustomMinimumSize = new Vector2(0, 28);
            btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            btn.TooltipText = GetWardrobeTabTooltip(tab);
            if (TabIconsByGroupId.TryGetValue(tab.Id, out var icon))
                btn.Icon = icon;
            btn.IconAlignment = HorizontalAlignment.Center;
            btn.VerticalIconAlignment = VerticalAlignment.Center;
            btn.ThemeTypeVariation = CategoryTabStyle;
            btn.Pressed += () =>
            {
                _selectedTab = tab;
                UpdateFilterButtonStyles(tab.Id);
                PopulateWardrobeGrid(tab);
            };
            _filterTabs[btn] = tab;
            _typeFilterRow.AddChild(btn);
            _typeFilterButtons.Add(btn);
        }

        if (_typeFilterButtons.Count > 0)
        {
            _selectedTab = tabs.FirstOrDefault(t => t.Id == selectedTabId) ?? tabs.First();
            UpdateFilterButtonStyles(_selectedTab.Id);
        }
    }

    private void UpdateFilterButtonStyles(int activeTabId)
    {
        foreach (var (btn, tab) in _filterTabs)
            btn.ThemeTypeVariation = tab.Id == activeTabId ? CategoryTabSelectedStyle : CategoryTabStyle;
    }

    private void PopulateWardrobeGrid(TabGroup tab)
    {
        foreach (var child in _wardrobeGrid.GetChildren())
        {
            child.QueueFree();
        }

        var items = tab.TabItemTypeList
            .SelectMany(type => _gameData.Inventory.GetOwnedOfType(type))
            .Where(ItemAvailability.IsVisibleInBag)
            .OrderBy(item => LubanData.GetRaritySortOrder(item.ItemRarity))
            .ThenBy(item => (int)item.ItemType)
            .ThenByDescending(item => item.SortOrder)
            .ThenBy(item => item.Id)
            .ToList();

        _wardrobeGrid.Visible = items.Count > 0;
        _emptyWardrobeCenter.Visible = items.Count == 0;
        if (items.Count == 0)
            return;

        foreach (var item in items)
            _wardrobeGrid.AddChild(CreateItemCell(item));
    }

    private static string GetWardrobeTabTooltip(TabGroup tab)
    {
        var key = tab.Id switch
        {
            1001 => L10nKey.Wardrobe_Tab_Dog,
            1002 => L10nKey.Wardrobe_Tab_Hat,
            1004 => L10nKey.Wardrobe_Tab_Player,
            1005 => L10nKey.Wardrobe_Tab_Theme,
            1006 => L10nKey.Wardrobe_Tab_Refreshment,
            _ => null,
        };

        return key == null ? tab.TabName : L10n.Tr(key);
    }

    private void RefreshWardrobeGrid()
    {
        if (_wardrobeContent.Visible && _selectedTab != null)
            PopulateWardrobeGrid(_selectedTab);
    }

    private void RefreshRecoveredItemsOverlay()
    {
        if (_recoveredItemsOverlay == null || _gameData == null)
            return;
#if DEBUG
        if (_recoveredItemsMockPreviewActive)
            return;
#endif

        if (!_panel.Visible || !_wardrobeContent.Visible || !_gameData.HasRecoveredItems)
        {
            _recoveredItemsOverlay.HideOverlay();
            return;
        }

        _recoveredItemsOverlay.ShowItems(_gameData.GetRecoveredItemCounts());
    }

    private void OnRecoveredItemsConfirmed()
    {
#if DEBUG
        if (_recoveredItemsMockPreviewActive)
        {
            _recoveredItemsMockPreviewActive = false;
            _recoveredItemsOverlay.HideOverlay();
            RefreshWardrobeGrid();
            RefreshRecoveredItemsOverlay();
            return;
        }
#endif
        _gameData?.ConfirmRecoveredItems();
        _recoveredItemsOverlay.HideOverlay();
        RefreshWardrobeGrid();
    }

    // ===== 装扮预设页 =====

    private void RebuildOutfitPresetSlots()
    {
        if (_outfitPresetSlots == null || _gameData == null)
            return;

        foreach (var child in _outfitPresetSlots.GetChildren())
            child.QueueFree();

        var slots = _gameData.GetOutfitPresetSlots();
        foreach (var slot in slots)
        {
            _outfitPresetSlots.AddChild(CreateOutfitPresetRow(slot));
            if (slot.SlotIndex < OutfitPresetCloudSynchronizer.SlotCount - 1)
            {
                var separatorMargin = new MarginContainer
                {
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                separatorMargin.AddThemeConstantOverride(
                    "margin_right", Mathf.RoundToInt(OutfitPresetSeparatorRightInset));
                var separator = new HSeparator
                {
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                separatorMargin.AddChild(separator);
                _outfitPresetSlots.AddChild(separatorMargin);
            }
        }
    }

    private Control CreateOutfitPresetRow(OutfitPresetSlotSnapshot slot)
    {
        var row = new HBoxContainer
        {
            CustomMinimumSize = new Vector2(0f, OutfitPresetRowHeight),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        row.AddThemeConstantOverride("separation", 4);

        var presetButton = new Button
        {
            CustomMinimumSize = new Vector2(0f, OutfitPresetRowHeight),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Flat = true,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            TooltipText = L10n.Tr(slot.IsOccupied
                ? L10nKey.OutfitPreset_ApplySlot
                : L10nKey.OutfitPreset_SaveEmptySlot),
        };
        if (slot.IsOccupied)
        {
            AddOutfitPresetIcons(presetButton, slot.EquippedItemIdsByType);
            presetButton.Pressed += () => HandleApplyOutfitPreset(slot.SlotIndex);
        }
        else
        {
            var addLabel = new Label
            {
                Text = "+",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            addLabel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            addLabel.AddThemeFontSizeOverride("font_size", 30);
            addLabel.AddThemeColorOverride("font_color", new Color("d7edf0"));
            addLabel.AddThemeColorOverride("font_outline_color", new Color("173f47"));
            addLabel.AddThemeConstantOverride("outline_size", 2);
            addLabel.AddThemeFontOverride("font",
                GD.Load<Font>("res://Assets/Fonts/MiSans/otf/MiSans-Bold.otf"));
            presetButton.AddChild(addLabel);
            presetButton.Pressed += () => HandleSaveOutfitPreset(slot.SlotIndex);
        }
        row.AddChild(presetButton);

        if (slot.IsOccupied)
        {
            var deleteButton = new TextureButton
            {
                CustomMinimumSize = new Vector2(
                    OutfitPresetDeleteButtonSize,
                    OutfitPresetDeleteButtonSize),
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                TextureNormal = OutfitPresetDeleteIcon,
                IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Pass,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand,
                TooltipText = L10n.Tr(L10nKey.OutfitPreset_DeleteSlot),
            };
            deleteButton.MouseEntered += () => deleteButton.Modulate = new Color(1.15f, 1.15f, 1.15f);
            deleteButton.MouseExited += () => deleteButton.Modulate = Colors.White;
            deleteButton.Pressed += () => HandleDeleteOutfitPreset(slot.SlotIndex);
            row.AddChild(deleteButton);
        }
        else
        {
            row.AddChild(new Control
            {
                CustomMinimumSize = new Vector2(
                    OutfitPresetDeleteButtonSize,
                    OutfitPresetDeleteButtonSize),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            });
        }

        // Keep the icon clear of the shared vertical scrollbar, including on empty rows.
        row.AddChild(new Control
        {
            CustomMinimumSize = new Vector2(8f, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });

        return row;
    }

    private static void AddOutfitPresetIcons(
        Button presetButton,
        IReadOnlyDictionary<string, int> equippedItemIdsByType)
    {
        var margin = new MarginContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 6);
        margin.AddThemeConstantOverride("margin_right", 6);
        margin.AddThemeConstantOverride("margin_top", 8);
        margin.AddThemeConstantOverride("margin_bottom", 8);

        var iconRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Begin,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        iconRow.AddThemeConstantOverride("separation", 2);
        margin.AddChild(iconRow);
        presetButton.AddChild(margin);

        var orderedTypes = LubanData.Tables.TbEquipmentSlotConfig.DataList
            .Select(slot => slot.ItemType)
            .Where(PlayerInventory.IsOutfitPresetType)
            .Distinct();
        foreach (var type in orderedTypes)
        {
            if (!equippedItemIdsByType.TryGetValue(type.ToString(), out var itemId))
                continue;
            var item = LubanData.Tables.TbItem.GetOrDefault(itemId);
            if (!ItemAvailability.IsVisibleInBag(item))
                continue;

            iconRow.AddChild(CreateOutfitPresetItemCell(item));
        }
    }

    private static Control CreateOutfitPresetItemCell(Item item)
    {
        var cell = new Control
        {
            CustomMinimumSize = new Vector2(
                OutfitPresetItemCellSize,
                OutfitPresetItemCellSize),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        AddOutfitPresetItemCellLayer(
            cell,
            $"res://Assets/UI/ItemUI/Plate_{item.ItemRarity}.png");
        AddOutfitPresetItemCellLayer(
            cell,
            item.IconPath,
            useFallback: true);
        AddOutfitPresetItemCellLayer(
            cell,
            $"res://Assets/UI/ItemUI/Frame_{item.ItemRarity}.png");
        return cell;
    }

    private static void AddOutfitPresetItemCellLayer(
        Control cell,
        string texturePath,
        bool useFallback = false)
    {
        var texture = useFallback
            ? PlayerInventory.LoadItemIconOrFallback(texturePath)
            : ResourceLoader.Exists(texturePath) ? GD.Load<Texture2D>(texturePath) : null;
        if (texture == null)
            return;

        var layer = new TextureRect
        {
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        layer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        cell.AddChild(layer);
    }

    private void HandleSaveOutfitPreset(int slotIndex)
    {
        if (!_gameData.TrySaveCurrentOutfitPreset(slotIndex, out var message))
            GD.PushWarning($"[OutfitPresetUI] {message}");
        else
            GD.Print($"[OutfitPresetUI] {message}");
    }

    private void HandleApplyOutfitPreset(int slotIndex)
    {
        if (!_gameData.TryApplyOutfitPreset(slotIndex, out var message))
            GD.PushWarning($"[OutfitPresetUI] {message}");
        else
            GD.Print($"[OutfitPresetUI] {message}");
    }

    private void HandleDeleteOutfitPreset(int slotIndex)
    {
        if (!_gameData.TryDeleteOutfitPreset(slotIndex, out var message))
            GD.PushWarning($"[OutfitPresetUI] {message}");
        else
            GD.Print($"[OutfitPresetUI] {message}");
    }

    private static readonly PackedScene ItemCellScene = GD.Load<PackedScene>("res://Scenes/Prefabs/ItemCell.tscn");

    private Node CreateItemCell(Item item)
    {
        var cell = ItemCellScene.Instantiate<ItemCellController>();
        var isSelected = item.ItemType == EItemType.Refreshment
            ? _gameData.IsTableRefreshmentSelected(item.Id)
            : _gameData.Inventory.IsEquipped(item.Id);
        cell.Setup(
            item,
            isSelected,
            _gameData.Inventory.GetCount(item.Id),
            _gameData.Inventory.IsNew(item.Id));
        cell.Pressed += () => _gameData.ToggleEquipItem(item.Id);
        return cell;
    }

    // ===== 公共 API =====

    public void Toggle() { if (_panel.Visible) Close(); else Open(); }

    public void SetCurrentMode(bool isBossKeyMode)
    {
        _isBossKeyMode = isBossKeyMode;
        RefreshDesktopPetScaleApplyState();
        RefreshOtherUiScaleApplyState();
        if (_switchToPlayBtn == null || _switchToBossKeyBtn == null)
            return;

        _switchToPlayBtn.Visible = isBossKeyMode;
        _switchToBossKeyBtn.Visible = !isBossKeyMode;
    }

    public void Open()
    {
        _closingPanel = false;
        if (_tween != null && _tween.IsRunning()) _tween.Kill();
        EnsureCurrentTabReady();
        _panel.Modulate = Colors.White with { A = 0f };
        _panel.Visible = true;
        RefreshRecoveredItemsOverlay();
        EmitSignal(SignalName.OpenStateChanged, true);
        Callable.From(TryPlayPendingLinkTreeRewardFeedbacks).CallDeferred();
        _tween = CreateTween();
        _tween.TweenProperty(_panel, "modulate:a", 1f, 0.15f).SetEase(Tween.EaseType.Out);
    }

#if DEBUG
    public void ShowRecoveredItemsMockPreview(int requestedItemCount)
    {
        var itemCounts = LubanData.Tables.TbItem.DataList
            .Where(item => ItemAvailability.IsVisibleInBag(item)
                           && item.AcquisitionType != EAcquisitionType.Initial
                           && ItemAvailability.CanAcquire(item)
                           && !string.IsNullOrWhiteSpace(item.IconPath))
            .OrderBy(item => item.ItemType)
            .ThenBy(item => LubanData.GetRaritySortOrder(item.ItemRarity))
            .ThenBy(item => item.SortOrder)
            .ThenBy(item => item.Id)
            .Take(Math.Max(1, requestedItemCount))
            .ToDictionary(item => item.Id, _ => 1);

        if (itemCounts.Count == 0)
        {
            GD.PushWarning("[Recovered Items Mock] 没有可用于预览的可见非初始物品。");
            return;
        }

        _recoveredItemsMockPreviewActive = true;
        SwitchTab(0);
        if (!_panel.Visible)
            Open();
        _recoveredItemsOverlay.ShowItems(itemCounts);
    }
#endif

    public void SetPanelPosition(Vector2 pos)
    {
        _panel.Position = pos;
#if !DEMO_BUILD && !RECORDING_BUILD
        _roomKickConfirm?.SetOverlayRect(pos, PanelDesignSize);
        _roomJoinFailureNotice?.SetOverlayRect(pos, PanelDesignSize);
        _roomGamePauseConfirm?.SetOverlayRect(pos, PanelDesignSize);
        _roomGameProposal?.SetOverlayRect(pos, PanelDesignSize);
#endif
        _desktopScaleConfirm?.SetOverlayRect(pos, PanelDesignSize);
        _desktopScaleModeSwitchConfirm?.SetOverlayRect(pos, PanelDesignSize);
        _otherUiScaleConfirm?.SetOverlayRect(pos, PanelDesignSize);
        _recoveredItemsOverlay?.SetOverlayRect(pos, PanelDesignSize);
        _linkTreeRewardsOverlay?.SetOverlayRect(pos, PanelDesignSize);
        _participationNotice?.SetOverlayRect(pos, PanelDesignSize);
        if (_collectionCelebrationConfetti != null)
            _collectionCelebrationConfetti.Position = pos;
        _wishlistCallToActionOverlay?.SetOverlayRect(pos, PanelDesignSize);
#if DEBUG
        _resetSaveConfirm?.SetOverlayRect(pos, PanelDesignSize);
#endif
    }

    public void SetRenderScale(float scale)
    {
        _renderScale = Mathf.Max(0.01f, scale);
        var value = Vector2.One * _renderScale;
        _panel.Scale = value;
#if !DEMO_BUILD && !RECORDING_BUILD
        if (_roomKickConfirm != null)
        {
            _roomKickConfirm.Scale = value;
            ApplyPopupRenderQuality(_roomKickConfirm);
        }
        if (_roomGamePauseConfirm != null)
        {
            _roomGamePauseConfirm.Scale = value;
            ApplyPopupRenderQuality(_roomGamePauseConfirm);
        }
        if (_roomJoinFailureNotice != null)
        {
            _roomJoinFailureNotice.Scale = value;
            ApplyPopupRenderQuality(_roomJoinFailureNotice);
        }
        if (_roomGameProposal != null)
        {
            _roomGameProposal.Scale = value;
            ApplyPopupRenderQuality(_roomGameProposal);
        }
#endif
        _desktopScaleConfirm.Scale = value;
        _desktopScaleModeSwitchConfirm.Scale = value;
        _otherUiScaleConfirm.Scale = value;
        _recoveredItemsOverlay.Scale = value;
        _linkTreeRewardsOverlay.Scale = value;
        _participationNotice.Scale = value;
        _collectionCelebrationConfetti.Scale = value;
        _wishlistCallToActionOverlay.Scale = value;
#if DEBUG
        _resetSaveConfirm.Scale = value;
#endif
        ApplyPopupRenderQuality(_panel);
        SetPanelPosition(_panel.Position);
    }

    private void ApplyPopupRenderQuality(Node node)
    {
        if (node is BaseButton button)
            ApplyButtonFontRenderQuality(button);

        PopupMenu popup = node switch
        {
            OptionButton optionButton => optionButton.GetPopup(),
            LineEdit { ContextMenuEnabled: true } input => input.GetMenu(),
            _ => null,
        };
        if (popup != null)
        {
            var oversampling = Math.Max(1, Mathf.CeilToInt(_renderScale));
            popup.OversamplingOverride = oversampling;
            _popupSourceFont ??= popup.GetThemeFont("font");
            if (!_popupFontsByOversampling.TryGetValue(oversampling, out var font))
            {
                font = DuplicateFontForOversampling(_popupSourceFont, oversampling);
                AppendKoreanSystemFallback(font, oversampling);
                _popupFontsByOversampling[oversampling] = font;
            }
            popup.AddThemeFontOverride("font", font);
        }

        foreach (var child in node.GetChildren())
            ApplyPopupRenderQuality(child);
    }

    private void ApplyButtonFontRenderQuality(BaseButton button)
    {
        var instanceId = button.GetInstanceId();
        if (!_buttonSourceFonts.TryGetValue(instanceId, out var sourceFont))
        {
            sourceFont = button.GetThemeFont("font");
            _buttonSourceFonts[instanceId] = sourceFont;
        }

        var oversampling = Math.Max(1, Mathf.CeilToInt(_renderScale));
        var cacheKey = $"{sourceFont.GetInstanceId()}:{oversampling}";
        if (!_buttonFontsBySourceAndOversampling.TryGetValue(cacheKey, out var font))
        {
            font = DuplicateFontForOversampling(sourceFont, oversampling);
            AppendKoreanSystemFallback(font, oversampling);
            _buttonFontsBySourceAndOversampling[cacheKey] = font;
        }

        button.AddThemeFontOverride("font", font);
    }

    private static Font DuplicateFontForOversampling(Font source, float oversampling)
    {
        var copy = (Font)source.Duplicate();
        if (copy is FontFile fontFile)
            fontFile.Oversampling = oversampling;
        else if (copy is SystemFont systemFont)
            systemFont.Oversampling = oversampling;

        if (copy is FontVariation variation && variation.BaseFont != null)
            variation.BaseFont = DuplicateFontForOversampling(variation.BaseFont, oversampling);

        if (source.Fallbacks.Count > 0)
        {
            var fallbacks = new Godot.Collections.Array<Font>();
            foreach (var fallback in source.Fallbacks)
                fallbacks.Add(DuplicateFontForOversampling(fallback, oversampling));
            copy.Fallbacks = fallbacks;
        }

        return copy;
    }

    private static void AppendKoreanSystemFallback(Font font, float oversampling)
    {
        var fallbacks = new Godot.Collections.Array<Font>();
        foreach (var fallback in font.Fallbacks)
            fallbacks.Add(fallback);
        fallbacks.Add(CreateKoreanSystemFallback(oversampling));
        font.Fallbacks = fallbacks;
    }

    private static SystemFont CreateKoreanSystemFallback(float oversampling)
    {
        return new SystemFont
        {
            FontNames =
            [
                "Malgun Gothic",
                "Apple SD Gothic Neo",
                "Noto Sans CJK KR",
                "Noto Sans KR",
            ],
            FontWeight = 700,
            Oversampling = oversampling,
        };
    }

    public void Close()
    {
        _demoRoomPreview?.CloseMenus();
        _closingPanel = true;
        SuspendLinkTreeRewards();
        RememberCollectionEventVisit();
#if !DEMO_BUILD && !RECORDING_BUILD
        _roomPreview?.CloseRoomDropdowns();
        _roomPreview?.CancelKickConfirmation();
        _roomPreview?.DismissJoinFailureNotice();
        _roomPreview?.HideGamePauseConfirmation();
        _roomPreview?.HideGameProposal();
#endif
        CancelPendingDesktopPetScaleChange();
        CancelPendingOtherUiScaleChange();
        _desktopScaleModeSwitchConfirm?.Hide();
#if DEBUG
        if (_resetSaveConfirm != null)
            _resetSaveConfirm.Visible = false;
        _recoveredItemsMockPreviewActive = false;
#endif
        if (_tween != null && _tween.IsRunning()) _tween.Kill();
        _recoveredItemsOverlay?.HideOverlay();
        _collectionCelebrationConfetti?.Stop();
        _wishlistCallToActionOverlay?.HideOverlay();
        _wishlistCallToActionReason = WishlistCallToActionReason.None;
        _tween = CreateTween();
        _tween.TweenProperty(_panel, "modulate:a", 0f, 0.1f).SetEase(Tween.EaseType.In);
        _tween.TweenCallback(Callable.From(() =>
        {
            _panel.Visible = false;
            EmitSignal(SignalName.OpenStateChanged, false);
        }));
    }

    public void CloseImmediate()
    {
        _demoRoomPreview?.CloseMenus();
        _closingPanel = true;
        SuspendLinkTreeRewards();
        RememberCollectionEventVisit();
#if !DEMO_BUILD && !RECORDING_BUILD
        _roomPreview?.CloseRoomDropdowns();
        _roomPreview?.CancelKickConfirmation();
        _roomPreview?.DismissJoinFailureNotice();
        _roomPreview?.HideGamePauseConfirmation();
        _roomPreview?.HideGameProposal();
#endif
        bool wasOpen = _panel.Visible;
        CancelPendingDesktopPetScaleChange();
        CancelPendingOtherUiScaleChange();
        _desktopScaleModeSwitchConfirm?.Hide();
#if DEBUG
        if (_resetSaveConfirm != null)
            _resetSaveConfirm.Visible = false;
        _recoveredItemsMockPreviewActive = false;
#endif
        if (_tween != null && _tween.IsRunning()) _tween.Kill();
        _recoveredItemsOverlay?.HideOverlay();
        _collectionCelebrationConfetti?.Stop();
        _wishlistCallToActionOverlay?.HideOverlay();
        _wishlistCallToActionReason = WishlistCallToActionReason.None;
        _panel.Modulate = Colors.White with { A = 0f };
        _panel.Visible = false;
        if (wasOpen)
            EmitSignal(SignalName.OpenStateChanged, false);
    }

    private void UpdateAndRestart()
    {
        if (_platformService is not IPlatformUpdateService updateService
            || !updateService.CanUpdateAndRestart
            || _platformService.AppId == 0)
        {
            ShowUpdateAndRestartFailure(L10n.Tr(L10nKey.Settings_UpdateAndRestartUnavailable));
            return;
        }

        var appId = _platformService.AppId;
        _updateAndRestartButton.Disabled = true;
        _updateAndRestartStatusLabel.Modulate = new Color(0.62f, 0.68f, 0.7f);
        _updateAndRestartStatusLabel.Text = L10n.Tr(L10nKey.Settings_UpdateAndRestartPreparing);
        _updateAndRestartStatusLabel.Visible = true;

        _gameData?.SaveImmediatelyIfUsingLocalSave();
        if (!updateService.TryMarkContentCorrupt(missingFilesOnly: false, out var steamMessage))
        {
            ShowUpdateAndRestartFailure(
                L10n.Format(L10nKey.Settings_UpdateAndRestartFailed, steamMessage));
            return;
        }

        DiagnosticLog.Record("steam_update_and_restart_requested", new Dictionary<string, object>
        {
            ["appId"] = appId,
            ["missingFilesOnly"] = false,
        });

        SingleInstanceGuard.ReleaseForRestart();
        var launchError = OS.ShellOpen($"steam://run/{appId}");
        if (launchError != Error.Ok)
        {
            SingleInstanceGuard.ReacquireAfterFailedRestart();
            ShowUpdateAndRestartFailure(
                L10n.Format(L10nKey.Settings_UpdateAndRestartFailed, launchError.ToString()));
            return;
        }

        GD.Print($"[SteamUpdate] Marked full content verification and opened steam://run/{appId}.");
        GetTree().Quit();
    }

    private void RefreshUpdateAndRestartAvailability()
    {
        if (_updateAndRestartButton == null || _updateAndRestartStatusLabel == null)
            return;

        var available = _platformService is IPlatformUpdateService updateService
            && updateService.CanUpdateAndRestart
            && _platformService.AppId > 0;
        _updateAndRestartButton.Disabled = !available;
        _updateAndRestartStatusLabel.Visible = !available;
        _updateAndRestartStatusLabel.Modulate = new Color(0.62f, 0.68f, 0.7f);
        _updateAndRestartStatusLabel.Text = available
            ? string.Empty
            : L10n.Tr(L10nKey.Settings_UpdateAndRestartUnavailable);
    }

    private void ShowUpdateAndRestartFailure(string message)
    {
        _updateAndRestartButton.Disabled = false;
        _updateAndRestartStatusLabel.Modulate = new Color(0.82f, 0.25f, 0.25f);
        _updateAndRestartStatusLabel.Text = message;
        _updateAndRestartStatusLabel.Visible = true;
        GD.PushWarning($"[SteamUpdate] {message}");
    }

    public string ExportDiagnostics(bool revealInExplorer = true)
    {
        try
        {
            _exportDiagnosticsButton.Disabled = true;
            _exportDiagnosticsStatusLabel.Text = string.Empty;
            _exportDiagnosticsStatusLabel.Visible = false;
            var path = DiagnosticLog.ExportPackage(_gameData, _platformService);
            _exportDiagnosticsStatusLabel.Modulate = new Color(0.24f, 0.68f, 0.42f);
            _exportDiagnosticsStatusLabel.Text = L10n.Format(L10nKey.Settings_ExportDiagnosticsSuccess, path);
            _exportDiagnosticsStatusLabel.TooltipText = path;
            _exportDiagnosticsStatusLabel.Visible = true;
            if (revealInExplorer)
            {
                try
                {
                    DiagnosticLog.RevealInExplorer(path);
                }
                catch (Exception exception)
                {
                    GD.PushWarning($"[Diagnostics] Export succeeded, but Explorer could not reveal the file: {exception.Message}");
                }
            }
            GD.Print($"[Diagnostics] Exported diagnostic package: {path}");
            return path;
        }
        catch (Exception exception)
        {
            GD.PushError($"[Diagnostics] Export failed: {exception}");
            _exportDiagnosticsStatusLabel.Modulate = new Color(0.82f, 0.25f, 0.25f);
            _exportDiagnosticsStatusLabel.Text = L10n.Tr(L10nKey.Settings_ExportDiagnosticsFailed);
            _exportDiagnosticsStatusLabel.TooltipText = exception.Message;
            _exportDiagnosticsStatusLabel.Visible = true;
            return string.Empty;
        }
        finally
        {
            _exportDiagnosticsButton.Disabled = false;
        }
    }

    public bool ContainsPoint(Vector2 windowPosition)
    {
        if (!_panel.Visible) return false;
        return new Rect2(_panel.Position, PanelSize).HasPoint(windowPosition)
            || (_desktopScaleConfirm.Visible && new Rect2(_desktopScaleConfirm.Position, PanelSize).HasPoint(windowPosition))
            || (_otherUiScaleConfirm.Visible && new Rect2(_otherUiScaleConfirm.Position, PanelSize).HasPoint(windowPosition))
            || (_recoveredItemsOverlay.Visible && new Rect2(_recoveredItemsOverlay.Position, PanelSize).HasPoint(windowPosition))
            || (_linkTreeRewardsOverlay.Visible && new Rect2(_linkTreeRewardsOverlay.Position, PanelSize).HasPoint(windowPosition))
            || (_participationNotice.Visible && new Rect2(_participationNotice.Position, PanelSize).HasPoint(windowPosition))
            || (_wishlistCallToActionOverlay.Visible && new Rect2(_wishlistCallToActionOverlay.Position, PanelSize).HasPoint(windowPosition))
#if DEBUG
            || (_resetSaveConfirm.Visible && new Rect2(_resetSaveConfirm.Position, PanelSize).HasPoint(windowPosition))
#endif
            || PopupContainsPoint(_languageOption.GetPopup(), windowPosition)
            || PopupContainsPoint(_displayOption.GetPopup(), windowPosition)
            || PopupContainsPoint(_armAppearanceOption.GetPopup(), windowPosition)
            || PopupContainsPoint(_demoRoomPreview?.DisplayMenu, windowPosition)
            || PopupContainsPoint(_demoRoomPreview?.NameMenu, windowPosition)
            || PopupContainsPoint(_demoRoomPreview?.CodeMenu, windowPosition)
#if !DEMO_BUILD && !RECORDING_BUILD
            || PopupContainsPoint(_roomPreview?.DisplayModePopup, windowPosition)
            || PopupContainsPoint(_roomPreview?.AccessPopup, windowPosition)
            || PopupContainsPoint(_roomPreview?.GamePopup, windowPosition)
            || RoomInputMenuContainsPoint(windowPosition)
#endif
#if DEBUG
            || PopupContainsPoint(_reactionOption.GetPopup(), windowPosition)
            || PopupContainsPoint(_playerProgressMultiplierOption.GetPopup(), windowPosition)
#endif
            ;
    }

    // Opening an embedded dropdown transfers focus away from the host Window.
    // That is still interaction with this panel, including keyboard-only use.
    public bool HasOpenDropdown => HasVisibleDropdown(_panel);

    private static bool HasVisibleDropdown(Node node)
    {
        if (node is OptionButton option && option.GetPopup().Visible) return true;
        if (node is LineEdit input && input.IsMenuVisible()) return true;
        foreach (var child in node.GetChildren())
            if (HasVisibleDropdown(child)) return true;
        return false;
    }

    private static bool PopupContainsPoint(PopupMenu popup, Vector2 windowPosition)
    {
        if (popup == null || !popup.Visible)
            return false;

        var popupRect = new Rect2(popup.Position, popup.Size);
        if (popupRect.HasPoint(windowPosition))
            return true;

        var screenRelativePosition = popup.Position - DisplayServer.WindowGetPosition();
        return new Rect2(screenRelativePosition, popup.Size).HasPoint(windowPosition);
    }

#if !DEMO_BUILD && !RECORDING_BUILD
    private bool RoomInputMenuContainsPoint(Vector2 windowPosition)
    {
        if (_roomPreview == null) return false;
        foreach (var menu in _roomPreview.InputMenus)
            if (PopupContainsPoint(menu, windowPosition)) return true;
        return false;
    }
#endif

#if DEBUG
    public void UpdateSeed(int seed)
    {
        _currentSeed = seed;
        _seedLabel.Text = $"Seed: {seed}";
    }

    public bool TryGetFixedSeed(out int seed)
    {
        seed = 0;
        return _seedInput.Text.Length > 0 && int.TryParse(_seedInput.Text, out seed);
    }

    private void BuildReactionOptions()
    {
        _reactionOption.Clear();

        var triggers = LubanData.Tables.TbDogReaction.DataList
            .Select(reaction => reaction.DogReactionTrigger)
            .Where(trigger => trigger != EDogReactionTrigger.None && trigger != EDogReactionTrigger.Bespoke)
            .Distinct()
            .OrderBy(trigger => (int)trigger);

        foreach (var trigger in triggers)
            _reactionOption.AddItem($"{trigger} ({(int)trigger})", (int)trigger);

        if (_reactionOption.ItemCount > 0)
            _reactionOption.Select(0);
    }
#endif

    // ===== 设置回调 =====

    private void BuildLanguageOptions()
    {
        _languageOption.Clear();
        var savedLocale = SettingsManager.LoadLocale();
        var selectedIndex = 0;
        for (int i = 0; i < LocaleOptions.Length; i++)
        {
            var locale = LocaleOptions[i];
            _languageOption.AddItem(L10n.GetDisplayName(locale), i);
            if (locale == savedLocale)
                selectedIndex = i;
        }

        _languageOption.Select(selectedIndex);
    }

    private void BuildDisplayOptions()
    {
        _displayOption.Clear();
        _displayOption.AddItem(L10n.Tr(L10nKey.Settings_CounterDisplay_Clock), (int)SettingsManager.DisplayMode.Clock);
        _displayOption.AddItem(L10n.Tr(L10nKey.Settings_CounterDisplay_Chips), (int)SettingsManager.DisplayMode.Chips);
        _displayOption.AddItem(L10n.Tr(L10nKey.Settings_CounterDisplay_Nickname), (int)SettingsManager.DisplayMode.Nickname);
        _displayOption.AddItem(L10n.Tr(L10nKey.Settings_CounterDisplay_Hidden), (int)SettingsManager.DisplayMode.Hidden);
        SelectDisplayModeOption(SettingsManager.LoadDisplayMode());
    }

    private void SelectDisplayModeOption(SettingsManager.DisplayMode mode)
    {
        for (var i = 0; i < _displayOption.ItemCount; i++)
        {
            if (_displayOption.GetItemId(i) != (int)mode)
                continue;

            _displayOption.Select(i);
            return;
        }

        _displayOption.Select(0);
    }

    private void BuildPokerFrameRateOptions()
    {
        _pokerFrameRateOption.Clear();
        var savedFrameRate = SettingsManager.LoadPokerFrameRate();
        var selectedIndex = 0;
        for (int i = 0; i < PokerFrameRateOptions.Length; i++)
        {
            var frameRate = PokerFrameRateOptions[i];
            _pokerFrameRateOption.AddItem($"{frameRate} FPS", frameRate);
            if (frameRate == savedFrameRate)
                selectedIndex = i;
        }

        _pokerFrameRateOption.Select(selectedIndex);
    }

    private void BuildArmAppearanceOptions()
    {
        if (_armAppearanceOption == null || _gameData == null)
            return;

        _refreshingArmAppearanceOption = true;
        _armAppearanceOption.Clear();

        var armItems = LubanData.Tables.TbItem.DataList
            .Where(item => item.ItemType == EItemType.Arm
                && item.AcquisitionType == EAcquisitionType.Initial
                && _gameData.Inventory.Owns(item.Id))
            .OrderBy(item => item.Id)
            .ToList();

        _armAppearanceOption.Disabled = armItems.Count == 0;

        for (int i = 0; i < armItems.Count; i++)
        {
            var item = armItems[i];
            var label = L10n.Format(L10nKey.Settings_ArmAppearance_Tone, i + 1);
            var icon = LoadArmAppearanceIcon(item);
            if (icon != null)
                _armAppearanceOption.AddIconItem(icon, label, item.Id);
            else
            {
                _armAppearanceOption.AddItem(label, item.Id);
            }
        }

        RefreshArmAppearanceSelection();
        _refreshingArmAppearanceOption = false;
    }

    private static Texture2D LoadArmAppearanceIcon(Item item)
    {
        if (item.AssetPathList.Count > 0)
        {
            var normalizedAssetPath = item.AssetPathList[0].Replace('\\', '/');
            var fileName = normalizedAssetPath.Split('/').Last();
            var extensionIndex = fileName.LastIndexOf('.');
            var assetName = extensionIndex > 0 ? fileName[..extensionIndex] : fileName;
            var colorChipPath = $"{ArmColorChipPathPrefix}{assetName}.svg";
            if (ResourceLoader.Exists(colorChipPath))
                return GD.Load<Texture2D>(colorChipPath);

            GD.PushWarning(
                $"[Settings] Arm color-chip icon could not be loaded: item {item.Id}, {colorChipPath}; " +
                "falling back to the generic item icon.");
        }

        return PlayerInventory.LoadItemIconOrFallback(item.IconPath);
    }

    private void RefreshArmAppearanceSelection()
    {
        if (_armAppearanceOption == null || _gameData == null)
            return;

        var equippedId = _gameData.Inventory.GetEquipped(EItemType.Arm)?.Id ?? 0;
        for (int i = 0; i < _armAppearanceOption.ItemCount; i++)
        {
            if (_armAppearanceOption.GetItemId(i) != equippedId)
                continue;

            _armAppearanceOption.Select(i);
            return;
        }
    }

    private void RefreshLocalizedOptionText()
    {
        if (_roomTab != null) _roomTab.TooltipText = RoomUiText.Translate("Rooms_Online");
#if !DEMO_BUILD && !RECORDING_BUILD
        _onlineSettingsLabel.Text = Rooms.InGameRoomPreview.ChatText("Rooms_Settings_OnlineFeatures");
        _autoChatLabel.Text = Rooms.InGameRoomPreview.ChatText("Rooms_Settings_DogAutoChat");
        _autoChatRow.TooltipText = Rooms.InGameRoomPreview.ChatText("Rooms_Settings_DogAutoChatHint");
#endif
        if (_languageOption == null)
            return;

        SetLinkTreePageState(_linkTreePageState);

        var selected = _languageOption.GetSelectedId();
        for (int i = 0; i < LocaleOptions.Length; i++)
            _languageOption.SetItemText(i, L10n.GetDisplayName(LocaleOptions[i]));
        if (selected >= 0)
            _languageOption.Select(selected);

        if (_displayOption != null)
        {
            for (var i = 0; i < _displayOption.ItemCount; i++)
            {
                var mode = (SettingsManager.DisplayMode)_displayOption.GetItemId(i);
                _displayOption.SetItemText(i, mode switch
                {
                    SettingsManager.DisplayMode.Clock => L10n.Tr(L10nKey.Settings_CounterDisplay_Clock),
                    SettingsManager.DisplayMode.Chips => L10n.Tr(L10nKey.Settings_CounterDisplay_Chips),
                    SettingsManager.DisplayMode.Nickname => L10n.Tr(L10nKey.Settings_CounterDisplay_Nickname),
                    SettingsManager.DisplayMode.Hidden => L10n.Tr(L10nKey.Settings_CounterDisplay_Hidden),
                    _ => mode.ToString(),
                });
            }
        }

        if (_armAppearanceOption != null)
        {
            for (int i = 0; i < _armAppearanceOption.ItemCount; i++)
                _armAppearanceOption.SetItemText(i, L10n.Format(L10nKey.Settings_ArmAppearance_Tone, i + 1));
        }

        RefreshModeButtonText();
        if (_desktopPetScaleApplyButton != null)
            _desktopPetScaleApplyButton.Text = L10n.Tr(L10nKey.Settings_DesktopPetScaleApply);
        if (_otherUiScaleApplyButton != null)
            _otherUiScaleApplyButton.Text = L10n.Tr(L10nKey.Settings_DesktopPetScaleApply);
        RefreshUpdateGameButtonText();
        RefreshUpdateAndRestartAvailability();

        foreach (var (button, tab) in _filterTabs)
            button.TooltipText = GetWardrobeTabTooltip(tab);
        foreach (var entry in _linkTreeRewardEntries)
        {
            if (entry.IsQualifiedGift)
                RefreshParticipationCaption(entry);
            else
                entry.Banner.TooltipText = ResolveLinkTreeTooltip(entry.Data);
        }
        if (_outfitPresetTab != null)
            _outfitPresetTab.TooltipText = L10n.Tr(L10nKey.Settings_Tab_OutfitPresets);
        if (_outfitPresetContent?.Visible == true)
            RebuildOutfitPresetSlots();
        _recoveredItemsOverlay?.RefreshLocalizedText();
        _linkTreeRewardsOverlay?.RefreshLocalizedText();
    }

    private void RefreshModeButtonText()
    {
        if (_switchToPlayBtn == null || _switchToBossKeyBtn == null)
            return;

        RefreshModeButtonText(_switchToPlayBtn, L10nKey.Common_Play);
        RefreshModeButtonText(_switchToBossKeyBtn, L10nKey.Common_Desktop);
    }

    private static void RefreshModeButtonText(Button button, string key)
    {
        var showText = L10n.CurrentLocale == L10n.SimplifiedChineseLocale;
        button.Text = showText ? L10n.Tr(key) : string.Empty;
        button.IconAlignment = showText ? HorizontalAlignment.Left : HorizontalAlignment.Center;
    }

    private void OnLanguageSelected(long index)
    {
        var i = Mathf.Clamp((int)index, 0, LocaleOptions.Length - 1);
        L10n.SetLocale(LocaleOptions[i]);
        RefreshLocalizedOptionText();
    }

    private void OnSfxVolumeChanged(double value)
    {
        var volume = (float)value;
        SettingsManager.SaveSfxVolume(volume);
        AudioManager.Instance.SetSfxVolume(volume);
        RefreshVolumeLabel(_sfxVolumeValueLabel, volume);
    }

    private void OnBgmVolumeChanged(double value)
    {
        var volume = (float)value;
        SettingsManager.SaveBgmVolume(volume);
        AudioManager.Instance.SetBgmVolume(volume);
        RefreshVolumeLabel(_bgmVolumeValueLabel, volume);
    }

    private void OnDesktopBgmToggled(bool enabled)
    {
        SettingsManager.SavePlayBgmInDesktop(enabled);
        EmitSignal(SignalName.DesktopBgmPlaybackChanged, enabled);
    }

    private void OnAlwaysShowBlindBoxBubbleToggled(bool enabled)
    {
        SettingsManager.SaveAlwaysShowBlindBoxBubble(enabled);
        EmitSignal(SignalName.BlindBoxBubbleVisibilityChanged);
    }

    private void OnDisplayModeChanged(long index)
    {
        var selectedId = _displayOption.GetSelectedId();
        if (selectedId >= 0)
            SettingsManager.SaveDisplayMode((SettingsManager.DisplayMode)selectedId);
    }

    private void ApplySelectedDesktopPetScale()
    {
        if (_pendingDesktopPetScaleStep >= 0)
            return;

        var selectedStep = Mathf.Clamp(
            Mathf.RoundToInt(_desktopPetScaleSlider.Value),
            SettingsManager.DesktopPetScaleStepMin,
            SettingsManager.DesktopPetScaleStepMax);
        if (selectedStep == _confirmedDesktopPetScaleStep)
            return;

        if (!_isBossKeyMode)
        {
            _desktopScaleModeSwitchConfirm.SetOverlayRect(_panel.Position, PanelDesignSize);
            _desktopScaleModeSwitchConfirm.ShowConfirmKey(
                L10nKey.Settings_DesktopPetScaleSwitchModeTitle,
                L10nKey.Settings_DesktopPetScaleSwitchModeMessage,
                L10nKey.Settings_DesktopPetScaleSwitchModeNow,
                L10nKey.Common_Cancel);
            return;
        }

        _pendingDesktopPetScaleStep = selectedStep;
        EmitSignal(SignalName.DesktopPetScalePreviewRequested, selectedStep);
        _desktopScaleConfirm.SetOverlayRect(_panel.Position, PanelDesignSize);
        _desktopScaleConfirm.ShowTimedConfirmKey(
            L10nKey.Settings_DesktopPetScaleConfirmTitle,
            L10nKey.Settings_DesktopPetScaleConfirmMessage,
            L10nKey.Settings_DesktopPetScaleKeep,
            L10nKey.Settings_DesktopPetScaleRestore,
            timeoutSeconds: 10.0);
        RefreshDesktopPetScaleApplyState();
    }

    private void ConfirmDesktopPetScale()
    {
        if (_pendingDesktopPetScaleStep < 0)
            return;

        _confirmedDesktopPetScaleStep = _pendingDesktopPetScaleStep;
        _pendingDesktopPetScaleStep = -1;
        SettingsManager.SaveDesktopPetScaleStep(_confirmedDesktopPetScaleStep);
        _desktopPetScaleSlider.SetValueNoSignal(_confirmedDesktopPetScaleStep);
        EmitSignal(SignalName.DesktopPetScaleConfirmed, _confirmedDesktopPetScaleStep);
        RefreshDesktopPetScaleApplyState();
    }

    private void RestoreDesktopPetScale()
    {
        if (_pendingDesktopPetScaleStep < 0)
            return;

        _pendingDesktopPetScaleStep = -1;
        _desktopPetScaleSlider.SetValueNoSignal(_confirmedDesktopPetScaleStep);
        EmitSignal(SignalName.DesktopPetScaleCanceled);
        RefreshDesktopPetScaleApplyState();
    }

    public bool CancelPendingDesktopPetScaleChange()
    {
        if (_pendingDesktopPetScaleStep < 0)
            return false;

        if (!_desktopScaleConfirm.CancelIfPending())
            RestoreDesktopPetScale();
        return true;
    }

    private void RefreshDesktopPetScaleApplyState()
    {
        if (_desktopPetScaleSlider == null || _desktopPetScaleApplyButton == null)
            return;

        var selectedStep = Mathf.RoundToInt(_desktopPetScaleSlider.Value);
        RefreshScaleValueLabel(
            _desktopPetScaleValueLabel,
            SettingsManager.GetDesktopPetScaleFactor(selectedStep),
            selectedStep == _confirmedDesktopPetScaleStep);
        var confirmationPending = _pendingDesktopPetScaleStep >= 0;
        _desktopPetScaleSlider.Editable = !confirmationPending;
        _desktopPetScaleApplyButton.Disabled = confirmationPending
            || selectedStep == _confirmedDesktopPetScaleStep;
    }

    private void ApplySelectedOtherUiScale()
    {
        if (_pendingOtherUiScaleStep >= 0)
            return;

        var selectedStep = Mathf.Clamp(
            Mathf.RoundToInt(_otherUiScaleSlider.Value),
            SettingsManager.OtherUiScaleStepMin,
            SettingsManager.OtherUiScaleStepMax);
        if (selectedStep == _confirmedOtherUiScaleStep)
            return;

        _pendingOtherUiScaleStep = selectedStep;
        EmitSignal(SignalName.OtherUiScalePreviewRequested, selectedStep);
        _otherUiScaleConfirm.SetOverlayRect(_panel.Position, PanelDesignSize);
        _otherUiScaleConfirm.ShowTimedConfirmKey(
            L10nKey.Settings_OtherUiScaleConfirmTitle,
            L10nKey.Settings_OtherUiScaleConfirmMessage,
            L10nKey.Settings_DesktopPetScaleKeep,
            L10nKey.Settings_DesktopPetScaleRestore,
            timeoutSeconds: 10.0);
        RefreshOtherUiScaleApplyState();
    }

    private void ConfirmOtherUiScale()
    {
        if (_pendingOtherUiScaleStep < 0)
            return;

        _confirmedOtherUiScaleStep = _pendingOtherUiScaleStep;
        _pendingOtherUiScaleStep = -1;
        SettingsManager.SaveOtherUiScaleStep(_confirmedOtherUiScaleStep);
        _otherUiScaleSlider.SetValueNoSignal(_confirmedOtherUiScaleStep);
        EmitSignal(SignalName.OtherUiScaleConfirmed, _confirmedOtherUiScaleStep);
        RefreshOtherUiScaleApplyState();
    }

    private void RestoreOtherUiScale()
    {
        if (_pendingOtherUiScaleStep < 0)
            return;

        _pendingOtherUiScaleStep = -1;
        _otherUiScaleSlider.SetValueNoSignal(_confirmedOtherUiScaleStep);
        EmitSignal(SignalName.OtherUiScaleCanceled);
        RefreshOtherUiScaleApplyState();
    }

    public bool CancelPendingOtherUiScaleChange()
    {
        if (_pendingOtherUiScaleStep < 0)
            return false;

        if (!_otherUiScaleConfirm.CancelIfPending())
            RestoreOtherUiScale();
        return true;
    }

    private void RefreshOtherUiScaleApplyState()
    {
        if (_otherUiScaleSlider == null || _otherUiScaleApplyButton == null)
            return;

        var selectedStep = Mathf.RoundToInt(_otherUiScaleSlider.Value);
        RefreshScaleValueLabel(
            _otherUiScaleValueLabel,
            SettingsManager.GetOtherUiScaleFactor(selectedStep),
            selectedStep == _confirmedOtherUiScaleStep);
        var confirmationPending = _pendingOtherUiScaleStep >= 0;
        _otherUiScaleSlider.Editable = !confirmationPending;
        _otherUiScaleApplyButton.Disabled = confirmationPending
            || selectedStep == _confirmedOtherUiScaleStep;
    }

    private static void RefreshScaleValueLabel(Label label, float scale, bool isCurrent)
    {
        if (label == null)
            return;

        label.Text = $"{scale.ToString("0.##", CultureInfo.InvariantCulture)}x";
        label.Modulate = isCurrent ? Colors.White : PendingScaleValueColor;
    }

    private void RefreshUpdateGameButtonText()
    {
        if (_updateAndRestartButton == null)
            return;

        var fullText = L10n.Tr(L10nKey.Settings_UpdateGame);
        var shortText = L10n.Tr(L10nKey.Settings_Update);
        _updateAndRestartButton.TooltipText = fullText;

        var font = _updateAndRestartButton.GetThemeFont("font");
        var fontSize = _updateAndRestartButton.GetThemeFontSize("font_size");
        var styleMinimumWidth = _updateAndRestartButton.GetThemeStylebox("normal").GetMinimumSize().X;
        var availableTextWidth = Mathf.Max(0f, _updateAndRestartButton.Size.X - styleMinimumWidth - 6f);
        var fullTextWidth = font.GetStringSize(
            fullText,
            HorizontalAlignment.Left,
            -1f,
            fontSize).X;
        _updateAndRestartButton.Text = fullTextWidth <= availableTextWidth ? fullText : shortText;
    }

    private void OnPokerFrameRateSelected(long index)
    {
        var itemIndex = (int)index;
        if (itemIndex < 0 || itemIndex >= _pokerFrameRateOption.ItemCount)
            return;

        SettingsManager.SavePokerFrameRate(_pokerFrameRateOption.GetItemId(itemIndex));
    }

    private void OnArmAppearanceSelected(long index)
    {
        if (_refreshingArmAppearanceOption || _gameData == null)
            return;

        var itemIndex = (int)index;
        if (itemIndex < 0 || itemIndex >= _armAppearanceOption.ItemCount)
            return;

        _gameData.EquipItem(_armAppearanceOption.GetItemId(itemIndex));
    }

#if DEBUG
    private void OnSaveDataModeChanged(long index)
    {
        _gameData.SetSaveDataMode((SettingsManager.SaveDataMode)(int)index);
        _wardrobeBuilt = false;
        if (_wardrobeContent.Visible)
            BuildWardrobe();
    }
#endif

#if DEBUG
    private void ConfirmResetSave()
    {
        _resetConfirmation = DebugResetConfirmation.Save;
        _resetSaveConfirm.ShowConfirmKey(
            L10nKey.Settings_ResetSaveData,
            L10nKey.Settings_ResetSaveMessage,
            L10nKey.Settings_ResetSaveConfirm,
            L10nKey.Common_Cancel);
    }

    private void OnResetSaveConfirmed()
    {
        _gameData.ResetLocalSave();
        _wardrobeBuilt = false;
        if (_wardrobeContent.Visible)
            BuildWardrobe();
    }
#endif

#if DEBUG
    private void ConfirmResetPlayerProgress()
    {
        _resetConfirmation = DebugResetConfirmation.PlayerProgress;
        _resetSaveConfirm.ShowConfirm(
            "重置本地成就与统计？",
            "仅清空当前帐号目录中的 player_progress_0.json。不会影响筹码、背包、装备或游戏存档。",
            "重置",
            "取消");
    }

    private void ConfirmResetDemoExperience()
    {
        if (!BuildInfo.IsDebugDemo)
            return;

        _resetConfirmation = DebugResetConfirmation.DemoExperience;
        _resetSaveConfirm.ShowConfirm(
            "重置 Demo 试玩流程？",
            "将盲盒进度、已抽取记录、背包、装备、筹码、消耗品状态和新手引导恢复到 Demo 初始状态。不会重置系统设置、LinkTree 或玩家统计。",
            "重置",
            "取消");
    }
#endif

#if DEBUG
    private void OnResetConfirmed()
    {
        if (_resetConfirmation == DebugResetConfirmation.PlayerProgress)
        {
            _resetConfirmation = DebugResetConfirmation.Save;
            _gameData.ResetPlayerProgress();
            RefreshGlobalInputChipsEarnedLabel();
            RefreshDebugPlayTime();
            return;
        }

        if (_resetConfirmation == DebugResetConfirmation.DemoExperience)
        {
            _resetConfirmation = DebugResetConfirmation.Save;
            EmitSignal(SignalName.DebugDemoExperienceResetRequested);
            _wardrobeBuilt = false;
            if (_wardrobeContent.Visible)
                BuildWardrobe();
            RefreshBlindBoxLocalTestControls();
            RefreshBlindBoxDebugStatus();
            RefreshDebugPlayTime();
            RefreshWishlistPageOpenedDebugToggle();
            return;
        }
        OnResetSaveConfirmed();
    }
#endif

#if DEBUG
    private void RefreshWishlistPageOpenedDebugToggle()
    {
        _wishlistPageOpenedDebugToggle?.SetPressedNoSignal(
            _gameData?.PurchaseCallToActionVisited ?? false);
    }

    private void ResetSettingsToDefaults()
    {
        SettingsManager.ResetToDefaults();
        L10n.SetSafeMode(SettingsManager.LoadStreamerSafeMode(), notify: false);
        L10n.SetLocale(SettingsManager.LoadLocale(), save: false);

        RefreshSettingsControlsFromStorage();
        RefreshAudioControlsFromStorage();
        EmitSignal(SignalName.DesktopBgmPlaybackChanged, _desktopBgmToggle.ButtonPressed);
        _gameData.SetSaveDataMode(SettingsManager.LoadSaveDataMode());
        EmitSignal(SignalName.BlindBoxBubbleVisibilityChanged);
        EmitSignal(SignalName.CounterLayoutChanged);
        _confirmedDesktopPetScaleStep = SettingsManager.LoadDesktopPetScaleStep();
        _desktopPetScaleSlider.SetValueNoSignal(_confirmedDesktopPetScaleStep);
        EmitSignal(SignalName.DesktopPetScalePreviewRequested, _confirmedDesktopPetScaleStep);
        EmitSignal(SignalName.DesktopPetScaleConfirmed, _confirmedDesktopPetScaleStep);
        RefreshDesktopPetScaleApplyState();
        _confirmedOtherUiScaleStep = SettingsManager.LoadOtherUiScaleStep();
        _otherUiScaleSlider.SetValueNoSignal(_confirmedOtherUiScaleStep);
        EmitSignal(SignalName.OtherUiScalePreviewRequested, _confirmedOtherUiScaleStep);
        EmitSignal(SignalName.OtherUiScaleConfirmed, _confirmedOtherUiScaleStep);
        RefreshOtherUiScaleApplyState();
    }
#endif

    private void RefreshSettingsControlsFromStorage()
    {
        RefreshAudioControlsFromStorage();
        GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/AutoHideRow/AutoHideToggle")
            .SetPressedNoSignal(SettingsManager.LoadAutoHidePanel());
        GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/TongueImmediateRow/TongueImmediateToggle")
            .SetPressedNoSignal(SettingsManager.LoadDesktopTongueImmediateMode());
        _blindBoxBubbleToggle.SetPressedNoSignal(SettingsManager.LoadAlwaysShowBlindBoxBubble());
        GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/ShowFullscreenRow/ShowFullscreenToggle")
            .SetPressedNoSignal(SettingsManager.LoadShowOverFullscreenApps());
        GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/EnhancedTopmostRow/EnhancedTopmostToggle")
            .SetPressedNoSignal(SettingsManager.LoadEnhancedTopmostMode());
        GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/ProactiveInteractionHintsRow/ProactiveInteractionHintsToggle")
            .SetPressedNoSignal(SettingsManager.LoadProactiveInteractionHints());
        _quickStartAfterWinToggle.SetPressedNoSignal(SettingsManager.LoadQuickStartAfterWin());
        _rightClickQuickModeSwitchToggle.SetPressedNoSignal(SettingsManager.LoadRightClickQuickModeSwitch());
        _autoEquipToggle.SetPressedNoSignal(SettingsManager.LoadAutoEquipNewOutfits());
#if !DEMO_BUILD && !RECORDING_BUILD
        _autoChatToggle.SetPressedNoSignal(SettingsManager.LoadAutoChat());
#endif
        _taskbarSnapToggle.SetPressedNoSignal(SettingsManager.LoadSnapToWindowsTaskbar());
        GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/StreamerSafeRow/StreamerSafeToggle")
            .SetPressedNoSignal(SettingsManager.LoadStreamerSafeMode());
        GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/CounterCenterRow/CounterCenterToggle")
            .SetPressedNoSignal(SettingsManager.LoadCenterCounterOnTaskbar());
        GetNode<CheckButton>("Panel/RootVBox/Scroll/ContentVBox/SettingsContent/AutoHideCounterRow/AutoHideCounterToggle")
            .SetPressedNoSignal(SettingsManager.LoadAutoHideCounter());
        _confirmedDesktopPetScaleStep = SettingsManager.LoadDesktopPetScaleStep();
        _pendingDesktopPetScaleStep = -1;
        _desktopPetScaleSlider.SetValueNoSignal(_confirmedDesktopPetScaleStep);
        RefreshDesktopPetScaleApplyState();
        _confirmedOtherUiScaleStep = SettingsManager.LoadOtherUiScaleStep();
        _pendingOtherUiScaleStep = -1;
        _otherUiScaleSlider.SetValueNoSignal(_confirmedOtherUiScaleStep);
        RefreshOtherUiScaleApplyState();
        BuildPokerFrameRateOptions();
        _vsyncToggle.SetPressedNoSignal(SettingsManager.LoadVsyncEnabled());

        BuildLanguageOptions();
        BuildDisplayOptions();
#if DEBUG
        _saveDataModeOption.Select(BuildInfo.IsDebugDemo || BuildInfo.IsRecording
            ? (int)SettingsManager.SaveDataMode.LocalSave
            : (int)SettingsManager.LoadSaveDataMode());
        _showDeveloperLauncherNextStartupToggle.SetPressedNoSignal(
            SettingsManager.LoadShowDeveloperLauncherOnStartup());
        _mischiefPokerEntryToggle.SetPressedNoSignal(SettingsManager.LoadMischiefPokerEntry());
        _replayFirstUseGuidanceOnStartupToggle.SetPressedNoSignal(SettingsManager.LoadReplayFirstUseGuidanceOnStartup());
#endif
        RefreshLocalizedOptionText();
    }

    private void RefreshAudioControlsFromStorage()
    {
        var sfxVolume = SettingsManager.LoadSfxVolume();
        var bgmVolume = SettingsManager.LoadBgmVolume();
        _sfxVolumeSlider.SetValueNoSignal(sfxVolume);
        _bgmVolumeSlider.SetValueNoSignal(bgmVolume);
        _desktopBgmToggle.SetPressedNoSignal(SettingsManager.LoadPlayBgmInDesktop());
        RefreshVolumeLabel(_sfxVolumeValueLabel, sfxVolume);
        RefreshVolumeLabel(_bgmVolumeValueLabel, bgmVolume);
        AudioManager.Instance.SetSfxVolume(sfxVolume);
        AudioManager.Instance.SetBgmVolume(bgmVolume);
    }

    private static void RefreshVolumeLabel(Label label, float volume)
    {
        label.Text = $"{Mathf.RoundToInt(Mathf.Clamp(volume, 0f, 1f) * 100f)}%";
    }
}
