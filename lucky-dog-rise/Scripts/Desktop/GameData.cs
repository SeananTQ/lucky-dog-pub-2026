using Godot;
using DataTables;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace LuckyDogRise;

public partial class GameData : Node
{
#if DEBUG
    public bool StartInSteamMockSimulation { get; set; }
#endif
    public const int StartingChips = 500;
#if DEBUG
    public const int DebugAllItemsStartingChips = 36500;
#endif

    [Signal] public delegate void ChipsChangedEventHandler(int chips);
    [Signal] public delegate void HandResolvedEventHandler(EHandRank rank, int payout);
    [Signal] public delegate void NewHandStartedEventHandler();
    [Signal] public delegate void EquipmentChangedEventHandler();
    [Signal] public delegate void InventoryChangedEventHandler();
    [Signal] public delegate void RecoveredItemsChangedEventHandler();
    [Signal] public delegate void OutfitPresetsChangedEventHandler();
    [Signal] public delegate void CollectionEventStateChangedEventHandler(string eventId);
    [Signal] public delegate void BlindBoxRewardClaimedEventHandler(
        int blindBoxId,
        int itemId,
        bool firstOwnership,
        int completedSequenceStep);
    [Signal] public delegate void BlindBoxStateChangedEventHandler();
    [Signal] public delegate void RefreshmentStateChangedEventHandler();
    [Signal] public delegate void RefreshmentSelectionRefusedEventHandler();

    public void EmitHandResolved(EHandRank rank, int payout)
    {
        EmitSignal(SignalName.HandResolved, (int)rank, payout);
    }

    public void EmitNewHandStarted()
    {
        EmitSignal(SignalName.NewHandStarted);
    }

    public PlayerInventory Inventory { get; } = new();
    public int Chips { get; private set; } = StartingChips;
    public double TotalPlaySeconds { get; private set; }
    // Read/write compatibility only: never changes based on new gameplay.
    public bool LegacyNeedsPokerBasicsGuidance { get; private set; }
    public bool HasEnteredPokerMode { get; private set; }
    public bool HasOpenedDesktopMenu { get; private set; }

    public void MarkDesktopMenuOpened()
    {
#if DEBUG
        if (_blindBoxLocalTestMode || _steamMockSimulationActive
            || _saveDataMode != SettingsManager.SaveDataMode.LocalSave)
            return;
#endif
        if (HasOpenedDesktopMenu)
            return;
        HasOpenedDesktopMenu = true;
        SaveImmediatelyIfUsingLocalSave();
    }

    public void MarkPokerModeEntered()
    {
#if DEBUG
        if (_blindBoxLocalTestMode || _steamMockSimulationActive
            || _saveDataMode != SettingsManager.SaveDataMode.LocalSave)
            return;
#endif
        if (HasEnteredPokerMode)
            return;
        HasEnteredPokerMode = true;
        SaveImmediatelyIfUsingLocalSave();
    }
    public PendingBlindBoxReward PendingBlindBoxReward { get; private set; }
    public bool HasRecoveredItems => _recoveredItemCounts.Count > 0;
    public int PendingBlindBoxCompletionReceiptItemDefId =>
        ActivePendingBlindBoxCompletionReceiptItemDefId;
    public bool ActiveBlindBoxPreparationPending =>
        IsBlindBoxPreparationBlockingInventoryWrites(ActiveBlindBoxRuntimeState.PendingPreparation)
        || GetGeneratorActivationState(ActiveBlindBoxRuntimeState).PendingActivation != null
        || _platformInventoryService?.IsPlaytimeDropPending == true;
    public int BetAmount => 50;
    public ProgressionManager Progression { get; private set; } = null!;
    public PlayerProgress PlayerProgress { get; private set; } = null!;
    public long GlobalInputChipsEarned => PlayerProgress?.GlobalInputChipsEarned ?? 0L;

    private BlindBoxRuntimeState _blindBoxRuntimeState = new();
    private LuckyDealBuffState _luckyDealBuffState = new();
    private RefreshmentRuntimeState _refreshmentRuntimeState = new();
    public PendingLinkTreeClaim PendingLinkTreeClaim { get; private set; }
    private readonly HashSet<int> _appliedLinkTreeRewardIds = new();
    // This ledger belongs to the current account session and is deliberately absent from SaveProfile.
    private readonly HashSet<int> _sessionParticipationGifts = new();
    public bool HasSessionParticipationGift(int id) => _sessionParticipationGifts.Contains(id);

    public bool TryGrantSessionParticipationGift(LinkTree data)
    {
        if (BuildInfo.Channel != BuildChannel.Dev
            || _accountStorageFrozen || !data.IsEnabled || data.Group != ELinkTreeGroup.QualifiedGift
            || !_sessionParticipationGifts.Add(data.Id))
            return false;
        foreach (var itemId in data.FixedRewardItemIds)
            AddItem(itemId, source: PlayerProgressSource.Debug);
        return true;
    }
    private readonly Dictionary<string, HashSet<int>> _collectionEventRevealedItemIdsByEvent =
        new(StringComparer.Ordinal);
    private readonly HashSet<string> _collectionEventVictoryRewardClaimedEventIds =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _collectionEventVictoryCompletedAtUnixSecondsByEvent =
        new(StringComparer.Ordinal);
    private readonly HashSet<string> _collectionEventFirstDogCallToActionShownEventIds =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _collectionEventPendingFirstDogItemIdsByEvent =
        new(StringComparer.Ordinal);
    public long WishlistCallToActionLastShownAtUnixSeconds { get; private set; }
    public bool WishlistExitCallToActionSuppressed { get; private set; }
    public bool WishlistCallToActionPageOpened { get; private set; }
    public bool PurchaseCallToActionVisited { get; private set; }
    private bool _wishlistVisitAwaitingExternalClick;
    private bool _purchaseVisitAwaitingExternalClick;
    private Dictionary<int, int> _recoveredItemCounts = new();
    private Dictionary<int, int> _expectedPlatformItemIncreaseCounts = new();
    public bool LinkTreeRewardLedgerInitialized { get; private set; } = true;
    private BlindBoxService _blindBoxService;
    private IPlatformInventoryService _platformInventoryService;
    private IRecoverablePlatformService _recoverablePlatformService;
    private ConsumableCloudSynchronizer _consumableCloudSynchronizer;
    private OutfitPresetCloudSynchronizer _outfitPresetCloudSynchronizer;
    private double _nextPlatformPlaytimeDropAttemptAtSeconds;
    private int _pendingBlindBoxCompletionReceiptItemDefId;
    private int _observedPlatformSequenceProgressCheckpoint;
    private string _observedPlatformSequenceProgressSource = string.Empty;
#if DEBUG
    private bool _blindBoxLocalTestMode;
    private bool _steamMockSimulationActive;
    private DebugBlindBoxProgressMode _steamMockProgressMode = DebugBlindBoxProgressMode.Loop;
    private bool _steamMockPresentationAdvancePending;
    private BlindBoxRuntimeState _blindBoxLocalTestRuntimeState = new();
    private int _blindBoxLocalTestPreparedRewardCount;
    private int _blindBoxLocalTestSavedChips;
    private double _blindBoxLocalTestSavedTotalPlaySeconds;
    private Dictionary<int, int> _blindBoxLocalTestSavedInventoryCounts = new();
    private Dictionary<string, int> _blindBoxLocalTestSavedEquippedItems = new();
    private List<int> _blindBoxLocalTestSavedNewItemIds = new();
    private SaveProfile _blindBoxLocalTestSavedCollectionEventState = new();
    private Dictionary<int, int> _blindBoxLocalTestSavedRecoveredItemCounts = new();
    private LuckyDealBuffState _blindBoxLocalTestSavedLuckyDealBuffState = new();
    private RefreshmentRuntimeState _blindBoxLocalTestSavedRefreshmentRuntimeState = new();
    private HashSet<int> _blindBoxLocalTestSavedLinkTreeRewardIds = [];
    private bool _blindBoxLocalTestSavedLinkTreeLedgerInitialized;
    private double _blindBoxLocalTestSavedNextPlatformPlaytimeDropAttemptAtSeconds;
    private int _blindBoxLocalTestPendingCompletionReceiptItemDefId;
    private int _blindBoxLocalTestObservedSequenceProgressCheckpoint;
    private bool _suppressRecoveredItemsOnNextPlatformReconciliation;
#endif
    private SettingsManager.SaveDataMode _saveDataMode;
    private bool _saveDirty;
    private double _saveTimer;
    private double _blindBoxTickTimer;
    private double _profileAutosaveTimer;
    private double _playerProgressSaveTimer;
    private bool _loadedExistingLocalSave;
    private bool _pendingFreshSaveOutfitPresetRestore;
    private bool _shutdownFlushCompleted;
    private AccountStorageContext _storageContext = null!;
    private bool _accountStorageFrozen;
    private const double SaveDebounceSeconds = 0.75;
    private const double ProfileAutosaveSeconds = 60.0;
    private const double PlayerProgressAutosaveSeconds = 60.0;
    private const double BlindBoxTickSeconds = 1.0;
    private BlindBoxRuntimeState ActiveBlindBoxRuntimeState
    {
        get
        {
#if DEBUG
            if (_blindBoxLocalTestMode)
                return _blindBoxLocalTestRuntimeState;
#endif
            return _blindBoxRuntimeState;
        }
    }

    private static PlaytimeGeneratorActivationState GetGeneratorActivationState(
        BlindBoxRuntimeState state) =>
        state.GeneratorActivation ??= new PlaytimeGeneratorActivationState();

    private int ActivePendingBlindBoxCompletionReceiptItemDefId
    {
        get
        {
#if DEBUG
            if (_blindBoxLocalTestMode)
                return _blindBoxLocalTestPendingCompletionReceiptItemDefId;
#endif
            return _pendingBlindBoxCompletionReceiptItemDefId;
        }
        set
        {
#if DEBUG
            if (_blindBoxLocalTestMode)
            {
                _blindBoxLocalTestPendingCompletionReceiptItemDefId = value;
                return;
            }
#endif
            _pendingBlindBoxCompletionReceiptItemDefId = value;
        }
    }

    private int ActiveObservedPlatformSequenceProgressCheckpoint
    {
        get
        {
#if DEBUG
            if (_blindBoxLocalTestMode)
                return _blindBoxLocalTestObservedSequenceProgressCheckpoint;
#endif
            return _observedPlatformSequenceProgressCheckpoint;
        }
        set
        {
#if DEBUG
            if (_blindBoxLocalTestMode)
            {
                _blindBoxLocalTestObservedSequenceProgressCheckpoint = value;
                return;
            }
#endif
            _observedPlatformSequenceProgressCheckpoint = value;
        }
    }

    private static bool IsBlindBoxPreparationBlockingInventoryWrites(
        PendingBlindBoxPreparation pending) =>
        pending != null
        && (pending.StopRetryAfterFallback
            || pending.Phase != BlindBoxPreparationPhase.RetryWaiting);

    public void ConfigureStorage(AccountStorageContext storageContext)
    {
        if (IsInsideTree())
            throw new InvalidOperationException("Account storage must be configured before GameData enters the scene tree.");
        _storageContext = storageContext ?? throw new ArgumentNullException(nameof(storageContext));
        SaveManager.Configure(storageContext);
        Progression = new ProgressionManager(storageContext);
    }

    public void FreezeAccountStorage(string reason)
    {
        if (_accountStorageFrozen)
            return;
        _accountStorageFrozen = true;
        _saveDirty = false;
        PlayerProgress?.FreezeWrites(reason);
        Progression?.FreezeWrites();
        GD.PushError($"[AccountStorage] Writes frozen for {_storageContext}: {reason}");
    }

    public override void _Ready()
    {
        if (_storageContext == null)
            throw new InvalidOperationException("GameData account storage was not configured.");
        ValidateRefreshmentConfigs();
        _blindBoxService = new BlindBoxService(this);
#if DEBUG
        _saveDataMode = BuildInfo.IsDebugDemo || BuildInfo.IsRecording || StartInSteamMockSimulation
            ? SettingsManager.SaveDataMode.LocalSave
            : SettingsManager.LoadSaveDataMode();
#else
        _saveDataMode = BuildInfo.IsRecording
            ? SettingsManager.SaveDataMode.LocalSave
            : SettingsManager.LoadSaveDataMode();
#endif
        PlayerProgress = new PlayerProgress(_storageContext);
        _profileAutosaveTimer = ProfileAutosaveSeconds;
        _playerProgressSaveTimer = PlayerProgressAutosaveSeconds;
        LoadDataForCurrentMode();
        if (BuildCapabilities.BlindBoxes)
            PrepareInitialRewardSequenceProgress();
        PrepareOrRecoverChipLedger();
        Inventory.EquipmentChanged += OnInventoryEquipmentChanged;
        Inventory.InventoryChanged += OnInventoryChanged;
#if DEBUG
        if (StartInSteamMockSimulation && !SetSteamMockSimulationActive(true))
            GD.PushError("[Steam Mock] Failed to enter the startup Debug sandbox.");
#endif
        EmitSignal(SignalName.ChipsChanged, Chips);
        EmitSignal(SignalName.EquipmentChanged);
        EmitSignal(SignalName.RefreshmentStateChanged);
        if (CanRecordPlayerProgress)
        {
            PlayerProgress.BackfillExternalInventory(Inventory);
            PlayerProgress.RecordAppLaunch();
            PlayerProgress.RecordAnalyticsLaunch(DateTimeOffset.UtcNow);
        }
    }

    public override void _Process(double delta)
    {
        _consumableCloudSynchronizer?.Process();
        _outfitPresetCloudSynchronizer?.Process();
        TotalPlaySeconds += delta;
        if (BuildCapabilities.BlindBoxes)
            _blindBoxService.AdvanceScheduleClock(ActiveBlindBoxRuntimeState, delta);
        if (CanRecordPlayerProgress)
            PlayerProgress.RecordDuration("GameRuntimeSeconds", delta, PlayerProgressSource.Gameplay);
        if (BuildCapabilities.BlindBoxes)
        {
            _blindBoxTickTimer -= delta;
            if (_blindBoxTickTimer <= 0.0)
            {
                _blindBoxTickTimer = BlindBoxTickSeconds;
#if DEBUG
                if (_steamMockPresentationAdvancePending
                    && _steamMockSimulationActive
                    && (_recoverablePlatformService?.ConnectionState == PlatformConnectionState.Unavailable
                        || (GetGeneratorActivationState(ActiveBlindBoxRuntimeState).PendingActivation == null
                            && _platformInventoryService?.IsPlaytimeDropPending != true
                            && _platformInventoryService?.IsPromoGrantPending != true)))
                {
                    CompleteDeferredSteamMockPresentationAdvance();
                }
#endif
                MaintainLoopPresentation();
                MaintainBlindBoxCompletionReceiptGrant();
                MaintainSteamPlaytimeDrops();
                EmitSignal(SignalName.BlindBoxStateChanged);
            }
        }

        _profileAutosaveTimer -= delta;
        if (_profileAutosaveTimer <= 0.0)
        {
            _profileAutosaveTimer = ProfileAutosaveSeconds;
            QueueSaveIfUsingLocalSave();
        }

        if (_saveDirty)
        {
            _saveTimer -= delta;
            if (_saveTimer <= 0.0)
                FlushSave();
        }

        if (PlayerProgress.RequiresImmediateSave)
        {
            PlayerProgress.SaveIfDirty();
            _playerProgressSaveTimer = PlayerProgressAutosaveSeconds;
        }
        else if (PlayerProgress.IsDirty)
        {
            _playerProgressSaveTimer -= delta;
            if (_playerProgressSaveTimer <= 0.0)
            {
                PlayerProgress.SaveIfDirty();
                _playerProgressSaveTimer = PlayerProgressAutosaveSeconds;
            }
        }
    }

    public override void _ExitTree()
    {
#if DEBUG
        EndBlindBoxLocalTestMode(force: true, synchronizeInventory: false);
#endif
        FlushForShutdown();
        UnbindPlatformInventoryService();
    }

    public void BindPlatformInventoryService(IGamePlatformService platformService)
    {
        UnbindPlatformInventoryService();
        if (BuildCapabilities.SteamCloud
            && platformService is IPlatformCloudStorageService cloudStorage
            && _storageContext.Provider == "steam"
            && _saveDataMode == SettingsManager.SaveDataMode.LocalSave)
        {
            _consumableCloudSynchronizer = new ConsumableCloudSynchronizer(
                cloudStorage,
                _storageContext,
                Inventory,
                trustCurrentLocalCounts: _loadedExistingLocalSave);
        }
        _outfitPresetCloudSynchronizer = new OutfitPresetCloudSynchronizer(
            BuildCapabilities.SteamCloud ? platformService as IPlatformCloudStorageService : null,
            _storageContext,
            Inventory);
        _outfitPresetCloudSynchronizer.Changed += OnOutfitPresetsChanged;
        _outfitPresetCloudSynchronizer.Reconciled += OnOutfitPresetsReconciled;
        _platformInventoryService = BuildCapabilities.SteamInventory
            ? platformService as IPlatformInventoryService
            : null;
        _recoverablePlatformService = BuildCapabilities.SteamInventory
            ? platformService as IRecoverablePlatformService
            : null;
        TryAutoRestoreFirstAvailableOutfitPreset();
        if (_platformInventoryService == null)
            return;

        _platformInventoryService.InventorySnapshotChanged += OnPlatformInventorySnapshotChanged;
        _platformInventoryService.PromoItemGrantCompleted += OnPlatformPromoItemGrantCompleted;
        _platformInventoryService.PlaytimeDropCompleted += OnPlatformPlaytimeDropCompleted;
#if DEBUG
        if (_steamMockSimulationActive)
            ConfigureSteamMockBlindBox();
#endif
        _platformInventoryService.StartInventorySynchronization();

        if (_platformInventoryService.IsInventoryReady)
        {
            OnPlatformInventorySnapshotChanged(new PlatformInventorySnapshot(
                true,
                "Steam 库存已同步。",
                _platformInventoryService.InventoryItems.Select(item => item.ItemDefId).ToHashSet(),
                _platformInventoryService.InventoryItems.ToArray()));
        }
    }

    public void FlushForShutdown()
    {
        if (_shutdownFlushCompleted)
            return;

        var stopwatch = Stopwatch.StartNew();
        SaveImmediatelyIfUsingLocalSave();
        GD.Print($"[Shutdown] Profile save completed in {stopwatch.ElapsedMilliseconds} ms.");

        stopwatch.Restart();
        _consumableCloudSynchronizer?.FlushForShutdown();
        GD.Print($"[Shutdown] Consumable cloud flush completed in {stopwatch.ElapsedMilliseconds} ms.");

        stopwatch.Restart();
        _outfitPresetCloudSynchronizer?.FlushForShutdown();
        GD.Print($"[Shutdown] Outfit preset cloud flush completed in {stopwatch.ElapsedMilliseconds} ms.");

        stopwatch.Restart();
        PlayerProgress?.FlushSession();
        GD.Print($"[Shutdown] Player progress save completed in {stopwatch.ElapsedMilliseconds} ms.");
        _shutdownFlushCompleted = true;
    }

    public void EquipItem(int itemId)
    {
        Inventory.Equip(itemId);
    }

    public void ToggleEquipItem(int itemId)
    {
        var item = LubanData.Tables.TbItem.GetOrDefault(itemId);
        if (item != null && item.ItemType == EItemType.Refreshment)
        {
            TrySelectTableRefreshment(itemId);
            return;
        }

        Inventory.ToggleEquip(itemId);
    }

    public IReadOnlyList<OutfitPresetSlotSnapshot> GetOutfitPresetSlots() =>
        _outfitPresetCloudSynchronizer?.GetSlots()
        ?? Enumerable.Range(0, OutfitPresetCloudSynchronizer.SlotCount)
            .Select(index => new OutfitPresetSlotSnapshot(
                index,
                false,
                new Dictionary<string, int>()))
            .ToArray();

    public bool TrySaveCurrentOutfitPreset(int slotIndex, out string message)
    {
        if (_outfitPresetCloudSynchronizer != null)
            return _outfitPresetCloudSynchronizer.TrySaveCurrentToEmptySlot(slotIndex, out message);
        message = "装扮预设服务尚未初始化。";
        return false;
    }

    public bool TryApplyOutfitPreset(int slotIndex, out string message)
    {
        if (_outfitPresetCloudSynchronizer != null)
            return _outfitPresetCloudSynchronizer.TryApplySlot(slotIndex, out message);
        message = "装扮预设服务尚未初始化。";
        return false;
    }

    public bool TryDeleteOutfitPreset(int slotIndex, out string message)
    {
        if (_outfitPresetCloudSynchronizer != null)
            return _outfitPresetCloudSynchronizer.TryDeleteSlot(slotIndex, out message);
        message = "装扮预设服务尚未初始化。";
        return false;
    }

    public void AddItem(int itemId, int count = 1, bool markNew = true, PlayerProgressSource source = PlayerProgressSource.Gameplay)
    {
        var item = LubanData.Tables.TbItem.GetOrDefault(itemId);
        if (!ItemAvailability.CanAcquire(item))
            return;
        // Debug 发放只用于调整/录制，不应改变玩家当前的真实穿搭。
        var autoEquipNewOutfit = source != PlayerProgressSource.Debug
            && item is not { ItemType: EItemType.Refreshment }
            && SettingsManager.LoadAutoEquipNewOutfits();
        Inventory.AddItem(itemId, count, markNew, autoEquipNewOutfit);
        if (CanRecordPlayerProgress && source != PlayerProgressSource.Debug)
        {
            if (item != null)
                PlayerProgress.RecordExternalItemAcquired(item, count, source);
        }

        if (item is { ItemType: EItemType.Refreshment }
            && _refreshmentRuntimeState.Status == TableRefreshmentStatus.Empty
            && _luckyDealBuffState.RemainingHands <= 0)
            SetTableRefreshment(item.Id);
        QueueSaveIfUsingLocalSave();
    }

    public BlindBox GetNextAvailableBlindBox()
    {
        MaintainLoopPresentation();
        return _blindBoxService.GetNextAvailableBox(
            ActiveBlindBoxRuntimeState,
            PendingBlindBoxReward);
    }

    public int GetBlindBoxDisplayCost(BlindBox box)
    {
        return _blindBoxService.GetDisplayCost(box);
    }

#if DEBUG
    public string GetBlindBoxDebugStatus()
    {
        MaintainLoopPresentation();
        var activation = GetGeneratorActivationState(ActiveBlindBoxRuntimeState);
        var activatedGeneratorIds = activation.ActivatedAtTotalPlaySecondsByGenerator.Keys
            .OrderBy(id => id)
            .ToArray();
        var nextActivation = _blindBoxService.GetGeneratorActivationOrder(ActiveBlindBoxRuntimeState)
            .FirstOrDefault(schedule =>
                !activation.ActivatedAtTotalPlaySecondsByGenerator.ContainsKey(
                    schedule.SteamPlaytimeGeneratorItemDefId));
        var debugStatus = _blindBoxService.BuildDebugStatus(
            TotalPlaySeconds,
            ActiveBlindBoxRuntimeState,
            PendingBlindBoxReward);
        var simulationText = _steamMockSimulationActive
            ? "Steam Mock: 开启（网络与准备状态以上方面板为准）"
            : _blindBoxLocalTestMode
                ? $"本地测试: 开启，虚拟待揭晓奖励 x{_blindBoxLocalTestPreparedRewardCount}"
                : "本地测试: 关闭（使用真实 Steam/离线流程）";
        return $"{simulationText}\n{debugStatus}\n待补交进度回执: "
               + $"{ActivePendingBlindBoxCompletionReceiptItemDefId}\n"
               + $"平台确认的首轮进度值: {ActiveObservedPlatformSequenceProgressCheckpoint}\n"
               + $"Generator已激活: {(activatedGeneratorIds.Length == 0 ? "无" : string.Join(",", activatedGeneratorIds))}\n"
               + $"下一预热: {nextActivation?.SteamPlaytimeGeneratorItemDefId.ToString() ?? "无"}\n"
               + $"激活事务: {activation.PendingActivation?.GeneratorItemDefId.ToString() ?? "无"}\n"
               + $"激活意外奖励: {activation.DeferredReward?.ScheduleId.ToString() ?? "无"}\n"
               + $"入口最终状态: {GetBlindBoxHintState().Status}";
    }

    public bool IsBlindBoxLocalTestMode => _blindBoxLocalTestMode && !_steamMockSimulationActive;
    public bool IsSteamMockSimulationActive => _steamMockSimulationActive;
    public DebugBlindBoxProgressMode SteamMockProgressMode => _steamMockProgressMode;
    public int BlindBoxLocalTestPreparedRewardCount =>
        _steamMockSimulationActive ? 0 : _blindBoxLocalTestPreparedRewardCount;
    public string SteamMockBlindBoxBusinessPhase =>
        ActiveBlindBoxRuntimeState.PendingPreparation?.Phase.ToString()
        ?? (ActiveBlindBoxRuntimeState.PreparedReward != null ? "Prepared" : "Idle");
    public bool SteamMockBlindBoxRewardIsLate =>
        ActiveBlindBoxRuntimeState.PendingPreparation?.IsLate == true
        || ActiveBlindBoxRuntimeState.PreparedReward?.IsLate == true;
    public bool SteamMockPresentationAdvancePending => _steamMockPresentationAdvancePending;

    public bool SetBlindBoxLocalTestMode(bool enabled)
    {
        if (BuildInfo.Channel != BuildChannel.Dev)
            return false;
        if (_steamMockSimulationActive)
            return false;
        if (enabled == _blindBoxLocalTestMode)
            return true;
        return enabled ? BeginBlindBoxLocalTestMode() : EndBlindBoxLocalTestMode();
    }

    public bool SetSteamMockSimulationActive(bool enabled)
    {
        if (BuildInfo.Channel != BuildChannel.Dev)
            return false;
        if (enabled == _steamMockSimulationActive)
            return true;

        if (!enabled)
        {
            _steamMockSimulationActive = false;
            return EndBlindBoxLocalTestMode(force: true);
        }

        if (_blindBoxLocalTestMode || !BeginBlindBoxLocalTestMode())
            return false;
        _steamMockSimulationActive = true;
        _steamMockPresentationAdvancePending = false;
        _blindBoxLocalTestPreparedRewardCount = 0;
        _blindBoxLocalTestRuntimeState = CreateSteamMockRuntimeState();
        ResetPlaytimeDropTransientState();
        ConfigureSteamMockBlindBox();
        if (_platformInventoryService is IDebugSteamMockController startupController)
            startupController.ResetScenario();
        MaintainLoopPresentation();
        EmitSignal(SignalName.BlindBoxStateChanged);
        DiagnosticLog.Record("steam_mock_sandbox_entered");
        return true;
    }

    public bool ResetSteamMockSimulation()
    {
        if (!_steamMockSimulationActive)
            return false;

        PendingBlindBoxReward = null;
        _recoveredItemCounts.Clear();
        PendingLinkTreeClaim = null;
        _blindBoxLocalTestPendingCompletionReceiptItemDefId = 0;
        _blindBoxLocalTestObservedSequenceProgressCheckpoint = 0;
        _appliedLinkTreeRewardIds.Clear();
        Chips = _blindBoxLocalTestSavedChips;
        TotalPlaySeconds = _blindBoxLocalTestSavedTotalPlaySeconds;
        RestoreCollectionEventSimulationSnapshot();
        Inventory.LoadState(
            _blindBoxLocalTestSavedInventoryCounts,
            _blindBoxLocalTestSavedEquippedItems,
            _blindBoxLocalTestSavedNewItemIds,
            emitChanged: true);
        _luckyDealBuffState = new LuckyDealBuffState
        {
            RemainingHands = _blindBoxLocalTestSavedLuckyDealBuffState.RemainingHands,
            TriggerChance = _blindBoxLocalTestSavedLuckyDealBuffState.TriggerChance,
            LuckyDealMode = _blindBoxLocalTestSavedLuckyDealBuffState.LuckyDealMode,
        };
        _refreshmentRuntimeState = CloneRefreshmentRuntimeState(_blindBoxLocalTestSavedRefreshmentRuntimeState);
        _blindBoxLocalTestPreparedRewardCount = 0;
        _steamMockPresentationAdvancePending = false;
        _blindBoxLocalTestRuntimeState = CreateSteamMockRuntimeState();
        ResetPlaytimeDropTransientState();
        ConfigureSteamMockBlindBox();
        if (_platformInventoryService is IDebugSteamMockController controller)
            controller.ResetScenario();
        MaintainLoopPresentation();
        EmitSignal(SignalName.ChipsChanged, Chips);
        EmitSignal(SignalName.BlindBoxStateChanged);
        EmitSignal(SignalName.RefreshmentStateChanged);
        EmitSignal(SignalName.CollectionEventStateChanged, string.Empty);
        DiagnosticLog.Record("steam_mock_sandbox_reset");
        return true;
    }

    public void SetSteamMockProgressMode(DebugBlindBoxProgressMode mode)
    {
        if (!Enum.IsDefined(mode) || _steamMockProgressMode == mode)
            return;
        _steamMockProgressMode = mode;
        DiagnosticLog.Record("steam_mock_progress_mode_selected", new Dictionary<string, object>
        {
            ["mode"] = mode.ToString(),
            ["appliesAfterReset"] = true,
        });
    }

    private BlindBoxRuntimeState CreateSteamMockRuntimeState() => new()
    {
        SequenceIndex = _steamMockProgressMode == DebugBlindBoxProgressMode.Loop
            ? GetEnabledSequenceSchedules().Count
            : 0,
    };

    private void ConfigureSteamMockBlindBox()
    {
        BlindBoxSchedule schedule = null;
        BlindBox box = null;
        if (_steamMockProgressMode == DebugBlindBoxProgressMode.BeginnerSequence)
        {
            schedule = GetEnabledSequenceSchedules().ElementAtOrDefault(
                Math.Max(0, _blindBoxLocalTestRuntimeState.SequenceIndex));
            box = schedule == null
                ? null
                : LubanData.Tables.TbBlindBox.GetOrDefault(schedule.BlindBoxId);
        }
        else if (_blindBoxService.TryGetLoopSchedule(out var loopSchedule, out var loopBox))
        {
            schedule = loopSchedule;
            box = loopBox;
        }

        if (schedule != null && box != null)
            ConfigureSteamMockBlindBox(schedule, box);
    }

    private void ConfigureSteamMockBlindBox(BlindBoxSchedule schedule, BlindBox box)
    {
        if (_platformInventoryService is not IDebugSteamMockController controller)
        {
            return;
        }

        var reward = LubanData.Tables.TbItem.DataList
            .Where(item => item.SteamItemDefId > 0 && _blindBoxService.IsRewardCandidate(box, item))
            .OrderBy(item => item.Id)
            .FirstOrDefault();
        if (reward == null)
        {
            if (box.IsPlatformInventoryRequired)
                GD.PushError($"[Steam Mock] Blind box {box.Id} has no valid Steam reward candidate.");
            return;
        }

        DebugSteamPlaytimeDropRule dropRule = null;
        if (schedule.SteamDropIntervalSeconds > 0)
        {
            var intervalSeconds = Math.Max(
                60.0,
                Math.Ceiling(schedule.SteamDropIntervalSeconds / 60.0) * 60.0);
            var windowSeconds = schedule.SteamDropWindowSeconds <= 0
                ? 0.0
                : Math.Max(
                    60.0,
                    Math.Ceiling(schedule.SteamDropWindowSeconds / 60.0) * 60.0);
            dropRule = new DebugSteamPlaytimeDropRule(
                schedule.SteamPlaytimeGeneratorItemDefId,
                intervalSeconds,
                windowSeconds,
                schedule.SteamDropMaxPerWindow);
        }
        controller.ConfigureBlindBox(box.Id, reward.SteamItemDefId, dropRule);
    }

    private static List<BlindBoxSchedule> GetEnabledSequenceSchedules() =>
        BlindBoxService.GetSequenceSchedules();

    public void AdjustBlindBoxLocalTestPreparedRewardCount(int delta)
    {
        if (!_blindBoxLocalTestMode || _steamMockSimulationActive || delta == 0)
            return;

        _blindBoxLocalTestPreparedRewardCount = Math.Clamp(
            _blindBoxLocalTestPreparedRewardCount + delta,
            0,
            1);
        if (_blindBoxLocalTestPreparedRewardCount == 0)
            _blindBoxLocalTestRuntimeState.PreparedReward = null;
        else
            EnsureLocalTestPreparedReward();
        EmitSignal(SignalName.BlindBoxStateChanged);
    }

    public bool AdvanceBlindBoxLocalTestPresentation()
    {
        if (!_blindBoxLocalTestMode
            || PendingBlindBoxReward != null
            || _steamMockPresentationAdvancePending)
            return false;

        MaintainLoopPresentation();
        var state = _blindBoxLocalTestRuntimeState;
        if (state.LockedPresentation != null)
            return false;

        var sequence = GetEnabledSequenceSchedules().ElementAtOrDefault(Math.Max(0, state.SequenceIndex));
        if (_steamMockSimulationActive)
        {
            // Once this presentation's request has been revalidated as empty, the manual
            // advance must lock its Fallback. Retrying here would start another Mock
            // transaction and prevent the presentation clock from ever advancing.
            var hasEmptyPreparationReadyForFallback = state.PendingPreparation?.Phase
                                                      == BlindBoxPreparationPhase.RetryWaiting;
            if (!hasEmptyPreparationReadyForFallback)
            {
                _nextPlatformPlaytimeDropAttemptAtSeconds = 0.0;
                MaintainSteamPlaytimeDrops();
            }

            var currentNeedsSteam = sequence?.SteamPlaytimeGeneratorItemDefId > 0
                                    || sequence == null;
            var activation = GetGeneratorActivationState(state);
            var connectionUnavailable = _recoverablePlatformService?.ConnectionState
                                        == PlatformConnectionState.Unavailable;
            if (currentNeedsSteam && activation.PendingActivation != null && !connectionUnavailable)
            {
                _steamMockPresentationAdvancePending = true;
                EmitSignal(SignalName.BlindBoxStateChanged);
                return true;
            }

            AdvanceSteamMockPlaytimeToNextPresentation(state);
            hasEmptyPreparationReadyForFallback = state.PendingPreparation?.Phase
                                                  == BlindBoxPreparationPhase.RetryWaiting;
            if (!hasEmptyPreparationReadyForFallback)
            {
                _nextPlatformPlaytimeDropAttemptAtSeconds = 0.0;
                MaintainSteamPlaytimeDrops();
            }
            if (currentNeedsSteam
                && !connectionUnavailable
                && (activation.PendingActivation != null
                    || IsBlindBoxPreparationBlockingInventoryWrites(state.PendingPreparation)
                    || _platformInventoryService?.IsPlaytimeDropPending == true))
            {
                _steamMockPresentationAdvancePending = true;
                EmitSignal(SignalName.BlindBoxStateChanged);
                return true;
            }
        }

        AdvanceSteamMockPresentationClock(state);
        MaintainLoopPresentation();
        EmitSignal(SignalName.BlindBoxStateChanged);
        return true;
    }

    private static void AdvanceSteamMockPresentationClock(BlindBoxRuntimeState state)
    {
        var sequence = GetEnabledSequenceSchedules().ElementAtOrDefault(Math.Max(0, state.SequenceIndex));
        if (sequence != null)
        {
            var presentationSeconds = BlindBoxService.GetSequencePresentationReadyAtSeconds(state, sequence);
            state.ScheduleSeconds = Math.Max(state.ScheduleSeconds, presentationSeconds);
            return;
        }

        state.ScheduleSeconds = Math.Max(state.ScheduleSeconds, state.NextLoopPresentationSeconds);
    }

    private void AdvanceSteamMockPlaytimeToNextPresentation(BlindBoxRuntimeState state)
    {
        if (_platformInventoryService is not IDebugSteamMockController controller)
            return;

        var sequence = GetEnabledSequenceSchedules().ElementAtOrDefault(Math.Max(0, state.SequenceIndex));
        var targetScheduleSeconds = sequence != null
            ? BlindBoxService.GetSequencePresentationReadyAtSeconds(state, sequence)
            : state.NextLoopPresentationSeconds;
        var deltaScheduleSeconds = Math.Max(0.0, targetScheduleSeconds - state.ScheduleSeconds);
        if (deltaScheduleSeconds <= 0.0)
            return;

        var realSeconds = deltaScheduleSeconds;
        TotalPlaySeconds += realSeconds;
        controller.AdvanceSimulatedPlaytime(realSeconds);
    }

    private void CompleteDeferredSteamMockPresentationAdvance()
    {
        if (!_steamMockPresentationAdvancePending || !_steamMockSimulationActive)
            return;
        _steamMockPresentationAdvancePending = false;
        AdvanceBlindBoxLocalTestPresentation();
    }

    public bool ClearBlindBoxLocalTestPresentation()
    {
        if (!_blindBoxLocalTestMode || PendingBlindBoxReward != null)
            return false;

        _blindBoxLocalTestRuntimeState.LockedPresentation = null;
        EmitSignal(SignalName.BlindBoxStateChanged);
        return true;
    }

    private bool BeginBlindBoxLocalTestMode()
    {
        if (_saveDataMode != SettingsManager.SaveDataMode.LocalSave)
        {
            GD.PushWarning("[BlindBox] Local test mode requires the local-save inventory source.");
            return false;
        }

        // A dormant production preparation (for example RetryWaiting or
        // RevalidationRequired) remains in _blindBoxRuntimeState while the Debug
        // sandbox uses its separate runtime state. It is safe to preserve and resume
        // that preparation after leaving Mock. Only an operation that is actually in
        // flight must prevent the platform decorator from changing scenarios.
        if (PendingBlindBoxReward != null
            || PendingLinkTreeClaim != null
            || _platformInventoryService?.IsPlaytimeDropPending == true
            || _platformInventoryService?.IsPromoGrantPending == true)
        {
            GD.PushWarning("[BlindBox] Cannot enter local test mode while a reveal, LinkTree claim, or Steam inventory write is active.");
            return false;
        }

        FlushSave();
        if (!PlayerProgress.BeginDebugSimulation())
            return false;

        _blindBoxLocalTestSavedChips = Chips;
        _blindBoxLocalTestSavedTotalPlaySeconds = TotalPlaySeconds;
        _blindBoxLocalTestSavedInventoryCounts = Inventory.GetOwnedItemCounts();
        _blindBoxLocalTestSavedEquippedItems = Inventory.GetEquippedIdsByTypeName();
        _blindBoxLocalTestSavedNewItemIds = Inventory.GetNewItemIds().ToList();
        _blindBoxLocalTestSavedCollectionEventState = CaptureCollectionEventSimulationSnapshot();
        ClearPendingStoreVisits();
        _blindBoxLocalTestSavedRecoveredItemCounts = new Dictionary<int, int>(_recoveredItemCounts);
        _recoveredItemCounts.Clear();
        _blindBoxLocalTestSavedLuckyDealBuffState = new LuckyDealBuffState
        {
            RemainingHands = _luckyDealBuffState.RemainingHands,
            TriggerChance = _luckyDealBuffState.TriggerChance,
            LuckyDealMode = _luckyDealBuffState.LuckyDealMode,
        };
        _blindBoxLocalTestSavedRefreshmentRuntimeState = CloneRefreshmentRuntimeState(_refreshmentRuntimeState);
        _blindBoxLocalTestSavedLinkTreeRewardIds = _appliedLinkTreeRewardIds.ToHashSet();
        _blindBoxLocalTestSavedLinkTreeLedgerInitialized = LinkTreeRewardLedgerInitialized;
        _blindBoxLocalTestSavedNextPlatformPlaytimeDropAttemptAtSeconds =
            _nextPlatformPlaytimeDropAttemptAtSeconds;
        _appliedLinkTreeRewardIds.Clear();
        LinkTreeRewardLedgerInitialized = true;
        _blindBoxLocalTestRuntimeState = new BlindBoxRuntimeState
        {
            SequenceIndex = BlindBoxService.GetSequenceSchedules().Count,
        };
        _blindBoxLocalTestPendingCompletionReceiptItemDefId = 0;
        _blindBoxLocalTestObservedSequenceProgressCheckpoint = 0;
        _blindBoxLocalTestPreparedRewardCount = 1;
        _blindBoxLocalTestMode = true;

        MaintainBlindBoxLocalTestPresentation();
        _blindBoxLocalTestRuntimeState.ScheduleSeconds =
            _blindBoxLocalTestRuntimeState.NextLoopPresentationSeconds;
        MaintainBlindBoxLocalTestPresentation();
        _saveDirty = false;
        _saveTimer = 0.0;
        GD.Print("[BlindBox] Entered explicit in-memory local test mode; Steam blind-box writes and real save writes are disabled.");
        EmitSignal(SignalName.BlindBoxStateChanged);
        return true;
    }

    private bool EndBlindBoxLocalTestMode(bool force = false, bool synchronizeInventory = true)
    {
        if (!_blindBoxLocalTestMode)
            return true;
        if (!force && PendingBlindBoxReward != null)
        {
            GD.PushWarning("[BlindBox] Finish or claim the current simulated reward before leaving local test mode.");
            return false;
        }

        PendingBlindBoxReward = null;
        Chips = _blindBoxLocalTestSavedChips;
        TotalPlaySeconds = _blindBoxLocalTestSavedTotalPlaySeconds;
        RestoreCollectionEventSimulationSnapshot();
        Inventory.LoadState(
            _blindBoxLocalTestSavedInventoryCounts,
            _blindBoxLocalTestSavedEquippedItems,
            _blindBoxLocalTestSavedNewItemIds,
            emitChanged: true);
        _recoveredItemCounts = new Dictionary<int, int>(_blindBoxLocalTestSavedRecoveredItemCounts);
        _luckyDealBuffState = _blindBoxLocalTestSavedLuckyDealBuffState;
        _refreshmentRuntimeState = _blindBoxLocalTestSavedRefreshmentRuntimeState;
        _appliedLinkTreeRewardIds.Clear();
        _appliedLinkTreeRewardIds.UnionWith(_blindBoxLocalTestSavedLinkTreeRewardIds);
        LinkTreeRewardLedgerInitialized = _blindBoxLocalTestSavedLinkTreeLedgerInitialized;
        _nextPlatformPlaytimeDropAttemptAtSeconds =
            _blindBoxLocalTestSavedNextPlatformPlaytimeDropAttemptAtSeconds;
        PendingLinkTreeClaim = null;
        PlayerProgress.EndDebugSimulation();

        _blindBoxLocalTestMode = false;
        _steamMockSimulationActive = false;
        _steamMockPresentationAdvancePending = false;
        _blindBoxLocalTestRuntimeState = new BlindBoxRuntimeState();
        _blindBoxLocalTestPreparedRewardCount = 0;
        _blindBoxLocalTestSavedInventoryCounts = new Dictionary<int, int>();
        _blindBoxLocalTestSavedEquippedItems = new Dictionary<string, int>();
        _blindBoxLocalTestSavedNewItemIds = new List<int>();
        _blindBoxLocalTestSavedCollectionEventState = new SaveProfile();
        _blindBoxLocalTestSavedRecoveredItemCounts = new Dictionary<int, int>();
        _blindBoxLocalTestSavedLuckyDealBuffState = new LuckyDealBuffState();
        _blindBoxLocalTestSavedRefreshmentRuntimeState = new RefreshmentRuntimeState();
        _blindBoxLocalTestSavedLinkTreeRewardIds = [];
        _blindBoxLocalTestSavedLinkTreeLedgerInitialized = false;
        _blindBoxLocalTestSavedNextPlatformPlaytimeDropAttemptAtSeconds = 0.0;
        _blindBoxLocalTestPendingCompletionReceiptItemDefId = 0;
        _blindBoxLocalTestObservedSequenceProgressCheckpoint = 0;
        _saveDirty = false;
        _saveTimer = 0.0;
        EmitSignal(SignalName.ChipsChanged, Chips);
        EmitSignal(SignalName.BlindBoxStateChanged);
        EmitSignal(SignalName.RefreshmentStateChanged);
        EmitSignal(SignalName.RecoveredItemsChanged);
        EmitSignal(SignalName.CollectionEventStateChanged, string.Empty);
        if (synchronizeInventory)
            _platformInventoryService?.StartInventorySynchronization();
        GD.Print("[BlindBox] Left local test mode and restored the real local/Steam-backed state.");
        return true;
    }

    // Reuse the save-state loader, but keep this detached snapshot strictly in memory.
    // It covers the whole celebration so reset/exit cannot leak a simulated graduation.
    private SaveProfile CaptureCollectionEventSimulationSnapshot() => new()
    {
        CollectionEventRevealedItemIdsByEvent = _collectionEventRevealedItemIdsByEvent
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToList(), StringComparer.Ordinal),
        CollectionEventVictoryRewardClaimedEventIds = _collectionEventVictoryRewardClaimedEventIds.ToList(),
        CollectionEventVictoryCompletedAtUnixSecondsByEvent =
            new Dictionary<string, long>(_collectionEventVictoryCompletedAtUnixSecondsByEvent, StringComparer.Ordinal),
        CollectionEventFirstDogCallToActionShownEventIds = _collectionEventFirstDogCallToActionShownEventIds.ToList(),
        CollectionEventPendingFirstDogItemIdsByEvent =
            new Dictionary<string, int>(_collectionEventPendingFirstDogItemIdsByEvent, StringComparer.Ordinal),
        WishlistCallToActionLastShownAtUnixSeconds = WishlistCallToActionLastShownAtUnixSeconds,
        WishlistExitCallToActionSuppressed = WishlistExitCallToActionSuppressed,
        WishlistCallToActionPageOpened = WishlistCallToActionPageOpened,
        PurchaseCallToActionVisited = PurchaseCallToActionVisited,
    };

    private void RestoreCollectionEventSimulationSnapshot()
    {
        LoadCollectionEventState(_blindBoxLocalTestSavedCollectionEventState);
        // Disk loads reset this session-only cooldown, but leaving a sandbox must restore it.
        WishlistCallToActionLastShownAtUnixSeconds =
            _blindBoxLocalTestSavedCollectionEventState.WishlistCallToActionLastShownAtUnixSeconds;
    }

    private void MaintainBlindBoxLocalTestPresentation()
    {
        if (!_blindBoxLocalTestMode
            || _steamMockSimulationActive
            || !_blindBoxService.TryGetLoopSchedule(out _, out var decorationBox)
            || decorationBox == null)
        {
            return;
        }

        EnsureLocalTestPreparedReward();
        _blindBoxService.MaintainPresentation(_blindBoxLocalTestRuntimeState);
    }

    private void EnsureLocalTestPreparedReward()
    {
        if (_blindBoxLocalTestPreparedRewardCount <= 0
            || _blindBoxLocalTestRuntimeState.PreparedReward != null
            || !_blindBoxService.TryGetLoopSchedule(out var schedule, out var box)
            || schedule == null || box == null)
            return;

        var item = LubanData.Tables.TbItem.DataList
            .Where(candidate => candidate.SteamItemDefId > 0 && _blindBoxService.IsRewardCandidate(box, candidate))
            .OrderBy(candidate => candidate.Id)
            .FirstOrDefault();
        if (item == null)
            return;

        _blindBoxLocalTestRuntimeState.PreparedReward = new PreparedBlindBoxReward
        {
            ScheduleId = schedule.Id,
            BlindBoxId = box.Id,
            PlatformInstanceId = ulong.MaxValue,
            SteamItemDefId = item.SteamItemDefId,
            ItemId = item.Id,
        };
    }
#endif

    public BlindBoxHintState GetBlindBoxHintState()
    {
        MaintainLoopPresentation();
        return _blindBoxService.GetHintState(
            ActiveBlindBoxRuntimeState,
            PendingBlindBoxReward);
    }

    public PendingBlindBoxReward TryOpenBlindBox()
    {
        MaintainLoopPresentation();
        if (PendingBlindBoxReward != null)
            return PendingBlindBoxReward;

        if (!_blindBoxService.TryGetLockedPresentation(
                ActiveBlindBoxRuntimeState,
                out var schedule,
                out var box,
                out var presentation)
            || schedule == null || box == null || presentation == null)
            return null;

        if (presentation.Kind is LockedBlindBoxPresentationKind.PreparedSteam
            or LockedBlindBoxPresentationKind.LateSteam
            or LockedBlindBoxPresentationKind.DeferredSequenceSteam)
        {
            return FinalizePreparedBlindBoxOpen(schedule, box, presentation);
        }

        var result = _blindBoxService.TryOpenNext(TotalPlaySeconds, ActiveBlindBoxRuntimeState);
        return result == null ? null : FinalizeLocalBlindBoxOpen(result);
    }

    private PendingBlindBoxReward FinalizeLocalBlindBoxOpen(BlindBoxOpenResult result)
    {
        var presentationKind = ActiveBlindBoxRuntimeState.LockedPresentation?.Kind
                               ?? LockedBlindBoxPresentationKind.ScheduledLocal;
        PendingBlindBoxReward = result.PendingReward;
        PendingBlindBoxReward.CompletesSchedule =
            _blindBoxService.ConsumeOpenedPresentation(ActiveBlindBoxRuntimeState);
        if (CanRecordPlayerProgress)
        {
            PlayerProgress.RecordBlindBoxOpened(PlayerProgressSource.BlindBox);
            PlayerProgress.RecordBlindBoxChipsSpent(
                _blindBoxService.ResolvePrice(result.Schedule, result.Box, useScheduleOverride: true).ActualCost,
                PlayerProgressSource.BlindBox);
        }
        DiagnosticLog.Record("blindbox_opened", new Dictionary<string, object>
        {
            ["source"] = presentationKind.ToString(),
            ["fallbackReason"] = presentationKind == LockedBlindBoxPresentationKind.Fallback
                ? ActiveBlindBoxRuntimeState.PendingPreparation?.Phase.ToString()
                  ?? "no_prepared_reward_at_presentation"
                : string.Empty,
            ["scheduleId"] = result.Schedule.Id,
            ["boxId"] = result.Box.Id,
            ["rewardItemId"] = result.Item.Id,
            ["completesSchedule"] = PendingBlindBoxReward.CompletesSchedule,
        });
        GD.Print(
            $"[BlindBox] 开盒确认 Schedule={result.Schedule.Id}, 来源={presentationKind}, "
            + $"BlindBox={result.Box.Id}, Item={result.Item.Id}, Steam实例=无, "
            + $"推进调度={PendingBlindBoxReward.CompletesSchedule}。");
        EmitSignal(SignalName.BlindBoxStateChanged);
        SaveImmediatelyIfUsingLocalSave();
        return PendingBlindBoxReward;
    }

    private PendingBlindBoxReward FinalizePreparedBlindBoxOpen(
        BlindBoxSchedule schedule,
        BlindBox box,
        LockedBlindBoxPresentation presentation)
    {
        var prepared = ActiveBlindBoxRuntimeState.PreparedReward;
        if (prepared == null
            || prepared.PlatformInstanceId != presentation.PreparedPlatformInstanceId
            || prepared.BlindBoxId != box.Id)
            return null;

        var item = LubanData.Tables.TbItem.GetOrDefault(prepared.ItemId);
        if (item == null || !_blindBoxService.IsRewardCandidate(box, item))
            return null;

        var useScheduleOverride = BlindBoxService.UsesSchedulePriceOverride(presentation.Kind);
        var price = _blindBoxService.ResolvePrice(schedule, box, useScheduleOverride);
        if (Chips < price.ActualCost)
            return null;
        if (price.ActualCost > 0)
            ModifyChips(-price.ActualCost, PlayerProgressSource.BlindBox);

        var result = _blindBoxService.CreateOpenResult(
            TotalPlaySeconds,
            schedule,
            box,
            item,
            price.ActualCost,
            prepared.PlatformInstanceId,
            completesSchedule: presentation.Kind != LockedBlindBoxPresentationKind.LateSteam);
        if (result == null)
        {
            if (price.ActualCost > 0)
                ModifyChips(price.ActualCost, PlayerProgressSource.BlindBox);
            return null;
        }

        ActiveBlindBoxRuntimeState.PreparedReward = null;
        PendingBlindBoxReward = result.PendingReward;
        PendingBlindBoxReward.PlatformQuantityAfterGrant = prepared.PlatformQuantityAfterGrant;
        PendingBlindBoxReward.CompletesSchedule =
            _blindBoxService.ConsumeOpenedPresentation(ActiveBlindBoxRuntimeState);
#if DEBUG
        if (_blindBoxLocalTestMode && !_steamMockSimulationActive)
            _blindBoxLocalTestPreparedRewardCount = 0;
#endif
        if (CanRecordPlayerProgress)
        {
            PlayerProgress.RecordBlindBoxOpened(PlayerProgressSource.BlindBox);
            PlayerProgress.RecordBlindBoxChipsSpent(price.ActualCost, PlayerProgressSource.BlindBox);
        }
        DiagnosticLog.Record("blindbox_opened", new Dictionary<string, object>
        {
            ["source"] = presentation.Kind.ToString(),
            ["scheduleId"] = schedule.Id,
            ["boxId"] = box.Id,
            ["rewardItemId"] = item.Id,
            ["platformInstanceId"] = prepared.PlatformInstanceId,
        });
        GD.Print(
            $"[BlindBox] 开盒确认 Schedule={schedule.Id}, 来源={presentation.Kind}, "
            + $"BlindBox={box.Id}, Item={item.Id}, Steam实例={prepared.PlatformInstanceId}, "
            + $"推进调度={PendingBlindBoxReward.CompletesSchedule}。");
        EmitSignal(SignalName.BlindBoxStateChanged);
        SaveImmediatelyIfUsingLocalSave();
        return PendingBlindBoxReward;
    }

    private void MaintainLoopPresentation()
    {
#if DEBUG
        if (_blindBoxLocalTestMode && !_steamMockSimulationActive)
        {
            MaintainBlindBoxLocalTestPresentation();
            return;
        }
#endif
        PromoteDeferredActivationRewardIfEligible();
        if (PendingBlindBoxReward != null)
            return;
        if (_blindBoxService.MaintainPresentation(ActiveBlindBoxRuntimeState))
        {
            if (ActiveBlindBoxRuntimeState.LockedPresentation is { } locked)
            {
                DiagnosticLog.Record("blindbox_presentation_locked", new Dictionary<string, object>
                {
                    ["scheduleId"] = locked.ScheduleId,
                    ["blindBoxId"] = locked.BlindBoxId,
                    ["kind"] = locked.Kind.ToString(),
                    ["preparedPlatformInstanceId"] = locked.PreparedPlatformInstanceId,
                    ["preparationPhase"] = ActiveBlindBoxRuntimeState.PendingPreparation?.Phase.ToString(),
                });
                GD.Print(
                    $"[BlindBox] 展示锁定 Schedule={locked.ScheduleId}, 来源={locked.Kind}, "
                    + $"BlindBox={locked.BlindBoxId}, "
                    + $"Steam实例={(locked.PreparedPlatformInstanceId > 0 ? locked.PreparedPlatformInstanceId.ToString() : "无")}。");
            }
            QueueSaveIfUsingLocalSave();
        }
    }

    private void PromoteDeferredActivationRewardIfEligible()
    {
        var runtimeState = ActiveBlindBoxRuntimeState;
        var deferred = GetGeneratorActivationState(runtimeState).DeferredReward;
        if (deferred == null
            || !_blindBoxService.TryPromoteDeferredActivationReward(runtimeState, out var promotedAsLate))
            return;

        DiagnosticLog.Record("playtime_generator_activation_reward_promoted", new Dictionary<string, object>
        {
            ["scheduleId"] = deferred.ScheduleId,
            ["blindBoxId"] = deferred.BlindBoxId,
            ["platformInstanceId"] = deferred.PlatformInstanceId,
            ["steamItemDefId"] = deferred.SteamItemDefId,
            ["isLate"] = promotedAsLate,
            ["currentSequenceIndex"] = runtimeState.SequenceIndex,
        });
        if (promotedAsLate)
        {
            GD.Print(
                $"[BlindBox] 迟到预热奖励进入后续展示队列 Schedule={deferred.ScheduleId}, "
                + $"Steam实例={deferred.PlatformInstanceId}, 当前新手进度索引={runtimeState.SequenceIndex}；"
                + "领取时不会推进当前调度。");
        }
        SaveImmediatelyIfUsingLocalSave();
    }

    private void MaintainBlindBoxCompletionReceiptGrant()
    {
        if (!IsUsingLocalSave)
            return;
#if DEBUG
        if (_blindBoxLocalTestMode && !_steamMockSimulationActive)
            return;
#endif
        TryApplyObservedPlatformSequenceProgress();

        var receiptItemDefId = ActivePendingBlindBoxCompletionReceiptItemDefId;
        if (receiptItemDefId <= 0 || _platformInventoryService?.IsInventoryReady != true)
            return;

        if (_platformInventoryService.InventoryItems.Any(item =>
                item.ItemDefId == receiptItemDefId && item.Quantity > 0))
        {
            CompleteBlindBoxCompletionReceipt(receiptItemDefId, "inventory_already_owned");
            return;
        }

        if (PendingLinkTreeClaim != null
            || IsBlindBoxPreparationBlockingInventoryWrites(ActiveBlindBoxRuntimeState.PendingPreparation)
            || GetGeneratorActivationState(ActiveBlindBoxRuntimeState).PendingActivation != null
            || _platformInventoryService.IsPlaytimeDropPending
            || _platformInventoryService.IsPromoGrantPending)
            return;

        if (!_platformInventoryService.TryGrantPromoItem(
                receiptItemDefId,
                receiptItemDefId,
                out var message))
        {
            _recoverablePlatformService?.RequestReconnect();
            return;
        }

        DiagnosticLog.Record("blindbox_completion_receipt_submitted", new Dictionary<string, object>
        {
            ["receiptItemDefId"] = receiptItemDefId,
            ["message"] = message,
        });
        GD.Print($"[BlindBox] Completion receipt: {message}");
    }

    private void MaintainSteamPlaytimeDrops()
    {
#if DEBUG
        if (_blindBoxLocalTestMode && !_steamMockSimulationActive)
            return;
#endif
        if (_platformInventoryService?.IsInventoryReady != true
            || PendingLinkTreeClaim != null
            || ActivePendingBlindBoxCompletionReceiptItemDefId > 0
            || _platformInventoryService.IsPlaytimeDropPending
            || _platformInventoryService.IsPromoGrantPending)
            return;

        var runtimeState = ActiveBlindBoxRuntimeState;
        PromoteDeferredActivationRewardIfEligible();
        var activation = GetGeneratorActivationState(runtimeState);
        if (activation.PendingActivation != null)
        {
            _platformInventoryService.StartInventorySynchronization();
            return;
        }
        if (activation.DeferredReward != null)
            return;

        var pending = runtimeState.PendingPreparation;
        BlindBoxSchedule schedule = null;
        BlindBox box = null;
        var isRetry = false;
        if (pending != null)
        {
            if (pending.StopRetryAfterFallback)
            {
                // The skipped Schedule may still have one request in flight or awaiting
                // inventory revalidation. Do not submit it again while it settles.
                _platformInventoryService.StartInventorySynchronization();
                return;
            }

            if (pending.Phase != BlindBoxPreparationPhase.RetryWaiting)
            {
                _platformInventoryService.StartInventorySynchronization();
                return;
            }

            if (TotalPlaySeconds < pending.RetryNotBeforeTotalPlaySeconds)
                return;

            if (BlindBoxService.HasRecoveryFallback(runtimeState, pending.ScheduleId))
                return;

            schedule = LubanData.Tables.TbBlindBoxSchedule.GetOrDefault(pending.ScheduleId);
            box = LubanData.Tables.TbBlindBox.GetOrDefault(pending.BlindBoxId);
            if (schedule == null
                || box == null
                || schedule.SteamPlaytimeGeneratorItemDefId != pending.GeneratorItemDefId)
            {
                GD.PushError(
                    $"[BlindBox] Cannot retry pending preparation Schedule={pending.ScheduleId}, "
                    + $"BlindBox={pending.BlindBoxId}, Generator={pending.GeneratorItemDefId}: definition mismatch.");
                return;
            }

            // A retry is only valid while this Schedule has not been skipped by a claimed
            // Fallback. Skipped preparations are handled by the guard above.
            isRetry = true;
        }
        else
        {
            if (_blindBoxService.TryGetPreparationCandidate(
                    runtimeState,
                    out var candidateSchedule,
                    out var candidateBox)
                && candidateSchedule != null
                && candidateBox != null
                && candidateSchedule.SteamPlaytimeGeneratorItemDefId > 0
                && IsActivatedGeneratorReadyForPreparation(runtimeState, candidateSchedule))
            {
                schedule = candidateSchedule;
                box = candidateBox;
            }
        }

        var now = Time.GetTicksMsec() / 1000.0;
        if (now < _nextPlatformPlaytimeDropAttemptAtSeconds)
            return;

        if (schedule == null || box == null)
        {
            TryStartNextPlaytimeGeneratorActivation(runtimeState, now);
            return;
        }

        var baseline = BuildBlindBoxInventoryBaseline(_platformInventoryService.InventoryItems);
#if DEBUG
        if (_steamMockSimulationActive)
            ConfigureSteamMockBlindBox(schedule, box);
#endif
        if (!_platformInventoryService.TryTriggerPlaytimeDrop(schedule.SteamPlaytimeGeneratorItemDefId, out var message))
        {
            _nextPlatformPlaytimeDropAttemptAtSeconds = now + 5.0;
            if (isRetry)
            {
                pending!.RetryNotBeforeTotalPlaySeconds = Math.Max(
                    pending.RetryNotBeforeTotalPlaySeconds,
                    TotalPlaySeconds + 5.0);
                SaveImmediatelyIfUsingLocalSave();
            }
            _recoverablePlatformService?.RequestReconnect();
            return;
        }

        _nextPlatformPlaytimeDropAttemptAtSeconds = now
            + BlindBoxService.SteamPlaytimeDropMinimumAttemptIntervalSeconds;
        if (isRetry)
        {
            pending!.EmptyResultConfirmed = false;
            pending.RecoverOnConfirmation = false;
            pending.Phase = BlindBoxPreparationPhase.Submitted;
            pending.SubmittedAtTotalPlaySeconds = TotalPlaySeconds;
            pending.RetryNotBeforeTotalPlaySeconds = 0.0;
            pending.InventoryQuantitiesBeforeRequest = baseline;
        }
        else
        {
            runtimeState.PendingPreparation = new PendingBlindBoxPreparation
            {
                ScheduleId = schedule.Id,
                BlindBoxId = box.Id,
                GeneratorItemDefId = schedule.SteamPlaytimeGeneratorItemDefId,
                Phase = BlindBoxPreparationPhase.Submitted,
                SubmittedAtTotalPlaySeconds = TotalPlaySeconds,
                InventoryQuantitiesBeforeRequest = baseline,
            };
            _blindBoxService.MarkPreparationRequestAccepted(runtimeState, schedule);
        }
        SaveImmediatelyIfUsingLocalSave();
        DiagnosticLog.Record("blindbox_preparation_submitted", new Dictionary<string, object>
        {
            ["scheduleId"] = schedule.Id,
            ["blindBoxId"] = box.Id,
            ["generatorItemDefId"] = schedule.SteamPlaytimeGeneratorItemDefId,
            ["baselineInstances"] = baseline.Count,
            ["totalPlaySeconds"] = TotalPlaySeconds,
            ["scheduleSeconds"] = runtimeState.ScheduleSeconds,
            ["isRetry"] = isRetry,
            ["isLate"] = runtimeState.PendingPreparation?.IsLate == true,
        });
        GD.Print(
            $"[BlindBox] Preparation{(isRetry ? " retry" : "")} Schedule={schedule.Id}"
            + $"{(runtimeState.PendingPreparation?.IsLate == true ? " (late)" : "")}: {message}");
        EmitSignal(SignalName.BlindBoxStateChanged);
    }

    private bool IsActivatedGeneratorReadyForPreparation(
        BlindBoxRuntimeState runtimeState,
        BlindBoxSchedule schedule)
    {
        if (!GetGeneratorActivationState(runtimeState).ActivatedAtTotalPlaySecondsByGenerator.TryGetValue(
                schedule.SteamPlaytimeGeneratorItemDefId,
                out var activatedAtTotalPlaySeconds))
            return false;

        var requiredPlaySeconds = _blindBoxService.GetSteamEligibilityRealSeconds(schedule);
        return TotalPlaySeconds + 0.001 >= activatedAtTotalPlaySeconds + requiredPlaySeconds;
    }

    private bool TryStartNextPlaytimeGeneratorActivation(
        BlindBoxRuntimeState runtimeState,
        double now)
    {
        var activation = GetGeneratorActivationState(runtimeState);
        if (activation.PendingActivation != null || activation.DeferredReward != null)
            return false;

        var schedule = _blindBoxService.GetGeneratorActivationOrder(runtimeState)
            .FirstOrDefault(candidate =>
                !activation.ActivatedAtTotalPlaySecondsByGenerator.ContainsKey(
                    candidate.SteamPlaytimeGeneratorItemDefId));
        if (schedule == null)
            return false;

        var box = LubanData.Tables.TbBlindBox.GetOrDefault(schedule.BlindBoxId);
        if (box is not { IsEnabled: true, IsPlatformInventoryRequired: true })
            return false;

        var baseline = BuildBlindBoxInventoryBaseline(_platformInventoryService!.InventoryItems);
#if DEBUG
        if (_steamMockSimulationActive)
            ConfigureSteamMockBlindBox(schedule, box);
#endif
        if (!_platformInventoryService.TryTriggerPlaytimeDrop(
                schedule.SteamPlaytimeGeneratorItemDefId,
                out var message))
        {
            _nextPlatformPlaytimeDropAttemptAtSeconds = now + 5.0;
            _recoverablePlatformService?.RequestReconnect();
            return false;
        }

        activation.PendingActivation = new PendingPlaytimeGeneratorActivation
        {
            ScheduleId = schedule.Id,
            BlindBoxId = box.Id,
            GeneratorItemDefId = schedule.SteamPlaytimeGeneratorItemDefId,
            SubmittedAtTotalPlaySeconds = TotalPlaySeconds,
            InventoryQuantitiesBeforeRequest = baseline,
        };
        _nextPlatformPlaytimeDropAttemptAtSeconds = now
            + BlindBoxService.SteamPlaytimeDropMinimumAttemptIntervalSeconds;
        SaveImmediatelyIfUsingLocalSave();
        DiagnosticLog.Record("playtime_generator_activation_submitted", new Dictionary<string, object>
        {
            ["scheduleId"] = schedule.Id,
            ["blindBoxId"] = box.Id,
            ["generatorItemDefId"] = schedule.SteamPlaytimeGeneratorItemDefId,
            ["baselineInstances"] = baseline.Count,
            ["totalPlaySeconds"] = TotalPlaySeconds,
        });
        GD.Print(
            $"[BlindBox] 预热提交 Schedule={schedule.Id}, "
            + $"Generator={schedule.SteamPlaytimeGeneratorItemDefId}：{message}");
        return true;
    }

    private void OnPlatformPlaytimeDropCompleted(PlatformPlaytimeDropResult result)
    {
        var runtimeState = ActiveBlindBoxRuntimeState;
        if (GetGeneratorActivationState(runtimeState).PendingActivation is { } activationPending
            && activationPending.GeneratorItemDefId == result.GeneratorItemDefId)
        {
            HandlePlaytimeGeneratorActivationResult(runtimeState, activationPending, result);
            return;
        }

        var pending = runtimeState.PendingPreparation;
        if (pending == null || pending.EmptyResultConfirmed
            || pending.GeneratorItemDefId != result.GeneratorItemDefId)
            return;

        GD.Print($"[BlindBox] {result.Message}");
        if (result.Succeeded && !result.IsInventoryRecheck && result.ChangedItems.Count == 0)
        {
            pending.EmptyResultConfirmed = true;
            pending.Phase = BlindBoxPreparationPhase.RetryWaiting;
            pending.RetryNotBeforeTotalPlaySeconds = Math.Max(TotalPlaySeconds,
                pending.SubmittedAtTotalPlaySeconds + BlindBoxService.SteamPlaytimeDropMinimumAttemptIntervalSeconds);
            if (pending.StopRetryAfterFallback)
                runtimeState.PendingPreparation = null;
            SaveImmediatelyIfUsingLocalSave();
            EmitSignal(SignalName.BlindBoxStateChanged);
            return;
        }
        var resolveReason = "platform_request_failed";
        if (result.Succeeded
            && TryResolvePreparedReward(pending, result.ChangedItems, out var prepared, out resolveReason))
        {
            CompletePreparedReward(runtimeState, pending, prepared);
            return;
        }

        DiagnosticLog.Record("blindbox_preparation_callback_unresolved", new Dictionary<string, object>
        {
            ["scheduleId"] = pending.ScheduleId,
            ["generatorItemDefId"] = pending.GeneratorItemDefId,
            ["succeeded"] = result.Succeeded,
            ["reason"] = resolveReason,
            ["changedItems"] = string.Join(",", result.ChangedItems.Select(item =>
                $"{item.InstanceId}:{item.ItemDefId}x{item.Quantity}")),
        });

        pending.Phase = result.Succeeded && !pending.StopRetryAfterFallback
            ? BlindBoxPreparationPhase.RetryWaiting
            : BlindBoxPreparationPhase.RevalidationRequired;
        pending.RetryNotBeforeTotalPlaySeconds = Math.Max(
            pending.SubmittedAtTotalPlaySeconds
            + BlindBoxService.SteamPlaytimeDropMinimumAttemptIntervalSeconds,
            TotalPlaySeconds + (result.Succeeded ? 0.0 : 5.0));
        SaveImmediatelyIfUsingLocalSave();
        if (!result.Succeeded)
            _recoverablePlatformService?.RequestReconnect();
        _platformInventoryService?.StartInventorySynchronization();
        EmitSignal(SignalName.BlindBoxStateChanged);
    }

    private void OnPlatformInventorySnapshotChanged(PlatformInventorySnapshot snapshot)
    {
        if (!snapshot.Succeeded)
            return;

#if DEBUG
        if (_blindBoxLocalTestMode && !_steamMockSimulationActive)
            return;
#endif
        ReconcileInventorySnapshot(snapshot);
    }

    private void ReconcileInventorySnapshot(PlatformInventorySnapshot snapshot)
    {
        ReconcileLegacyDeferredReward();
        var items = InventoryAccounting.Observe(snapshot.Items, snapshot.ResultTimestamp, TotalPlaySeconds);
        ReconcileBlindBoxCompletionReceipts(snapshot.OwnedItemDefIds);
        ReconcilePendingPlaytimeGeneratorActivation(items);
        ReconcilePendingPreparation(items);
        ReconcilePreparedRewardPresence(items);
        ReconcileDeferredActivationRewardPresence(items);
        var releasedItemId = InventoryAccounting.LegacyReleasedItemId;
        var previousExpected = _expectedPlatformItemIncreaseCounts.GetValueOrDefault(releasedItemId);
        if (releasedItemId > 0)
            _expectedPlatformItemIncreaseCounts[releasedItemId] = previousExpected + 1;
        ReconcilePlatformInventory(items);
        RecordVisibleInventoryUnits(items);
        if (releasedItemId > 0)
        {
            // Migration only suppresses an already known unit on this first trusted sync.
            // An unused allowance must not hide a later, genuine recovered item.
            var remaining = Math.Min(previousExpected,
                _expectedPlatformItemIncreaseCounts.GetValueOrDefault(releasedItemId));
            if (remaining == 0) _expectedPlatformItemIncreaseCounts.Remove(releasedItemId);
            else _expectedPlatformItemIncreaseCounts[releasedItemId] = remaining;
            InventoryAccounting.LegacyReleasedItemId = 0;
        }
        SaveImmediatelyIfUsingLocalSave();
        TryAutoRestoreFirstAvailableOutfitPreset();
    }

    private void ReconcilePendingPlaytimeGeneratorActivation(
        IReadOnlyList<PlatformInventoryItem> platformItems)
    {
        var runtimeState = ActiveBlindBoxRuntimeState;
        var activation = GetGeneratorActivationState(runtimeState);
        var pending = activation.PendingActivation;
        if (pending == null)
            return;

        // Known empty/invalid successful callbacks cannot acquire a reward from an unrelated
        // later inventory delta. This also closes legacy persisted successful empty callbacks.
        if (pending.CallbackCompleted && pending.CallbackSucceeded)
        {
            CompleteActivationWithoutReward(runtimeState, pending);
            return;
        }

        if (!pending.CallbackCompleted)
        {
            if (_platformInventoryService?.IsPlaytimeDropPending == true)
                return;

            // The process may have exited after Steam accepted the activation request but
            // before its callback was persisted. A trusted restart snapshot can still
            // attribute an emitted reward; an empty snapshot treats the accepted request as
            // the activation point rather than submitting a potentially awarding duplicate.
            pending.CallbackCompleted = true;
            pending.CallbackSucceeded = true;
        }

        if (TryResolvePreparedReward(
                CreateActivationAttribution(pending),
                platformItems,
                out var reward,
                out _))
        {
            CompletePlaytimeGeneratorActivation(runtimeState, pending, reward);
            return;
        }

        if (pending.CallbackSucceeded)
        {
            activation.ActivatedAtTotalPlaySecondsByGenerator[
                pending.GeneratorItemDefId] = pending.SubmittedAtTotalPlaySeconds;
            DiagnosticLog.Record("playtime_generator_activation_confirmed", new Dictionary<string, object>
            {
                ["scheduleId"] = pending.ScheduleId,
                ["generatorItemDefId"] = pending.GeneratorItemDefId,
                ["activatedAtTotalPlaySeconds"] = pending.SubmittedAtTotalPlaySeconds,
                ["result"] = "empty_inventory_confirmed",
            });
            GD.Print(
                $"[BlindBox] 预热确认 Schedule={pending.ScheduleId}, "
                + $"Generator={pending.GeneratorItemDefId}：库存复查确认无新增奖励，已登记资格起点。");
        }
        else
        {
            DiagnosticLog.Record("playtime_generator_activation_unconfirmed", new Dictionary<string, object>
            {
                ["scheduleId"] = pending.ScheduleId,
                ["generatorItemDefId"] = pending.GeneratorItemDefId,
            });
        }

        activation.PendingActivation = null;
        SaveImmediatelyIfUsingLocalSave();
        EmitSignal(SignalName.BlindBoxStateChanged);
    }

    private static PendingBlindBoxPreparation CreateActivationAttribution(
        PendingPlaytimeGeneratorActivation pending) => new()
    {
        ScheduleId = pending.ScheduleId,
        BlindBoxId = pending.BlindBoxId,
        GeneratorItemDefId = pending.GeneratorItemDefId,
        SubmittedAtTotalPlaySeconds = pending.SubmittedAtTotalPlaySeconds,
        InventoryQuantitiesBeforeRequest = pending.InventoryQuantitiesBeforeRequest,
    };

    private void CompletePlaytimeGeneratorActivation(
        BlindBoxRuntimeState runtimeState,
        PendingPlaytimeGeneratorActivation pending,
        PlatformInventoryItem reward)
    {
        var item = FindLocalItem(reward.ItemDefId);
        if (item == null)
            return;

        var activation = GetGeneratorActivationState(runtimeState);
        activation.ActivatedAtTotalPlaySecondsByGenerator[
            pending.GeneratorItemDefId] = pending.SubmittedAtTotalPlaySeconds;
        InventoryAccounting.Confirm(reward);
        activation.DeferredReward = new PreparedBlindBoxReward
        {
            ScheduleId = pending.ScheduleId,
            BlindBoxId = pending.BlindBoxId,
            PlatformInstanceId = reward.InstanceId,
            PlatformQuantityAfterGrant = reward.Quantity,
            SteamItemDefId = reward.ItemDefId,
            ItemId = item.Id,
            IsLate = false,
            ConfirmedAtTotalPlaySeconds = TotalPlaySeconds,
        };
        activation.PendingActivation = null;
        if (pending.RecoverOnConfirmation)
        {
            ReleaseUnopenedReward(runtimeState, activation.DeferredReward);
            activation.DeferredReward = null;
        }
        DiagnosticLog.Record(pending.RecoverOnConfirmation
            ? "playtime_generator_activation_reward_recovered"
            : "playtime_generator_activation_reward_deferred", new Dictionary<string, object>
        {
            ["scheduleId"] = pending.ScheduleId,
            ["blindBoxId"] = pending.BlindBoxId,
            ["generatorItemDefId"] = pending.GeneratorItemDefId,
            ["platformInstanceId"] = reward.InstanceId,
            ["platformQuantityAfterGrant"] = reward.Quantity,
            ["steamItemDefId"] = reward.ItemDefId,
            ["itemId"] = item.Id,
        });
        GD.Print(pending.RecoverOnConfirmation
            ? $"[BlindBox] 启动复查确认预热奖励 Schedule={pending.ScheduleId}，交由库存找回，保留饮品机会。"
            : $"[BlindBox] 预热奖励暂存 Schedule={pending.ScheduleId}, "
              + $"Generator={pending.GeneratorItemDefId}：Steam 提前返回装扮奖励，"
              + "已暂存该实例，待该调度展示时揭晓。");
        SaveImmediatelyIfUsingLocalSave();
        EmitSignal(SignalName.BlindBoxStateChanged);
    }

    private void ReconcileBlindBoxCompletionReceipts(IReadOnlySet<int> ownedItemDefIds)
    {
        if (!IsUsingLocalSave)
            return;

        var progressCheckpoint = GetHighestSequenceProgressCheckpoint(ownedItemDefIds);
        if (progressCheckpoint > ActiveObservedPlatformSequenceProgressCheckpoint)
        {
            ActiveObservedPlatformSequenceProgressCheckpoint = progressCheckpoint;
            _observedPlatformSequenceProgressSource = "steam_inventory_receipt";
        }

        var pendingReceiptItemDefId = ActivePendingBlindBoxCompletionReceiptItemDefId;
        if (pendingReceiptItemDefId > 0 && ownedItemDefIds.Contains(pendingReceiptItemDefId))
            CompleteBlindBoxCompletionReceipt(pendingReceiptItemDefId, "trusted_inventory_snapshot");

        TryApplyObservedPlatformSequenceProgress();
    }

    private void OnPlatformPromoItemGrantCompleted(PlatformPromoItemGrantResult result)
    {
        var pendingReceiptItemDefId = ActivePendingBlindBoxCompletionReceiptItemDefId;
        if (pendingReceiptItemDefId <= 0
            || result.PromoItemDefId != pendingReceiptItemDefId
            || result.ReceiptItemDefId != pendingReceiptItemDefId)
            return;

        if (result.Succeeded && result.ReceiptOwned)
        {
            CompleteBlindBoxCompletionReceipt(pendingReceiptItemDefId, "promo_callback_confirmed");
            return;
        }

        DiagnosticLog.Record("blindbox_completion_receipt_unresolved", new Dictionary<string, object>
        {
            ["receiptItemDefId"] = pendingReceiptItemDefId,
            ["succeeded"] = result.Succeeded,
            ["receiptOwned"] = result.ReceiptOwned,
            ["message"] = result.Message,
        });
        _recoverablePlatformService?.RequestReconnect();
        _platformInventoryService?.StartInventorySynchronization();
    }

    private void ReconcilePreparedRewardPresence(IReadOnlyList<PlatformInventoryItem> platformItems)
    {
        var runtimeState = ActiveBlindBoxRuntimeState;
        var prepared = runtimeState.PreparedReward;
        if (prepared == null)
            return;

        // A visible or already-running reveal is immutable. Before that boundary, a trusted
        // full snapshot may revoke a stale prepared slot when its exact Steam instance vanished.
        if (runtimeState.LockedPresentation?.PreparedPlatformInstanceId
                == prepared.PlatformInstanceId
            || PendingBlindBoxReward is
            {
                IsPlatformInventoryReward: true,
                PlatformInstanceId: var pendingInstanceId,
            } && pendingInstanceId == prepared.PlatformInstanceId)
            return;

        var stillExists = platformItems.Any(item =>
            item.InstanceId == prepared.PlatformInstanceId
            && item.ItemDefId == prepared.SteamItemDefId
            && item.Quantity >= Math.Max(1u, prepared.PlatformQuantityAfterGrant));
        if (stillExists)
        {
            if (prepared.MarkPresent())
                SaveImmediatelyIfUsingLocalSave();
            return;
        }

        if (!prepared.MarkMissingAndShouldDiscard(TotalPlaySeconds))
        {
            DiagnosticLog.Record("blindbox_prepared_reward_missing_deferred", new Dictionary<string, object>
            {
                ["scheduleId"] = prepared.ScheduleId,
                ["blindBoxId"] = prepared.BlindBoxId,
                ["platformInstanceId"] = prepared.PlatformInstanceId,
                ["steamItemDefId"] = prepared.SteamItemDefId,
                ["missingSnapshotCount"] = prepared.ConsecutiveMissingInventorySnapshots,
                ["firstMissingAtTotalPlaySeconds"] = prepared.FirstMissingAtTotalPlaySeconds ?? TotalPlaySeconds,
                ["graceSeconds"] = PreparedBlindBoxReward.InventoryVisibilityGraceSeconds,
            });
            SaveImmediatelyIfUsingLocalSave();
            return;
        }

        DiagnosticLog.Record("blindbox_prepared_reward_missing", new Dictionary<string, object>
        {
            ["scheduleId"] = prepared.ScheduleId,
            ["blindBoxId"] = prepared.BlindBoxId,
            ["platformInstanceId"] = prepared.PlatformInstanceId,
            ["steamItemDefId"] = prepared.SteamItemDefId,
        });
        runtimeState.PreparedReward = null;
        SaveImmediatelyIfUsingLocalSave();
        EmitSignal(SignalName.BlindBoxStateChanged);
    }

    private void ReconcileDeferredActivationRewardPresence(
        IReadOnlyList<PlatformInventoryItem> platformItems)
    {
        var runtimeState = ActiveBlindBoxRuntimeState;
        var activation = GetGeneratorActivationState(runtimeState);
        var deferred = activation.DeferredReward;
        if (deferred == null)
            return;

        var stillExists = platformItems.Any(item =>
            item.InstanceId == deferred.PlatformInstanceId
            && item.ItemDefId == deferred.SteamItemDefId
            && item.Quantity >= Math.Max(1u, deferred.PlatformQuantityAfterGrant));
        if (stillExists)
        {
            if (deferred.MarkPresent())
                SaveImmediatelyIfUsingLocalSave();
            return;
        }

        if (!deferred.MarkMissingAndShouldDiscard(TotalPlaySeconds))
        {
            DiagnosticLog.Record("playtime_generator_activation_reward_missing_deferred", new Dictionary<string, object>
            {
                ["scheduleId"] = deferred.ScheduleId,
                ["blindBoxId"] = deferred.BlindBoxId,
                ["platformInstanceId"] = deferred.PlatformInstanceId,
                ["steamItemDefId"] = deferred.SteamItemDefId,
                ["missingSnapshotCount"] = deferred.ConsecutiveMissingInventorySnapshots,
                ["firstMissingAtTotalPlaySeconds"] = deferred.FirstMissingAtTotalPlaySeconds ?? TotalPlaySeconds,
                ["graceSeconds"] = PreparedBlindBoxReward.InventoryVisibilityGraceSeconds,
            });
            SaveImmediatelyIfUsingLocalSave();
            return;
        }

        DiagnosticLog.Record("playtime_generator_activation_reward_missing", new Dictionary<string, object>
        {
            ["scheduleId"] = deferred.ScheduleId,
            ["blindBoxId"] = deferred.BlindBoxId,
            ["platformInstanceId"] = deferred.PlatformInstanceId,
            ["steamItemDefId"] = deferred.SteamItemDefId,
        });
        activation.DeferredReward = null;
        SaveImmediatelyIfUsingLocalSave();
        EmitSignal(SignalName.BlindBoxStateChanged);
    }

    private void UnbindPlatformInventoryService()
    {
        if (_outfitPresetCloudSynchronizer != null)
        {
            _outfitPresetCloudSynchronizer.Changed -= OnOutfitPresetsChanged;
            _outfitPresetCloudSynchronizer.Reconciled -= OnOutfitPresetsReconciled;
            _outfitPresetCloudSynchronizer.Dispose();
            _outfitPresetCloudSynchronizer = null;
        }
        _consumableCloudSynchronizer?.Dispose();
        _consumableCloudSynchronizer = null;
        if (_platformInventoryService != null)
        {
            _platformInventoryService.InventorySnapshotChanged -= OnPlatformInventorySnapshotChanged;
            _platformInventoryService.PromoItemGrantCompleted -= OnPlatformPromoItemGrantCompleted;
            _platformInventoryService.PlaytimeDropCompleted -= OnPlatformPlaytimeDropCompleted;
        }
        _platformInventoryService = null;
        _recoverablePlatformService = null;
    }

    private void OnOutfitPresetsChanged()
    {
        EmitSignal(SignalName.OutfitPresetsChanged);
        TryAutoRestoreFirstAvailableOutfitPreset();
    }

    private void OnOutfitPresetsReconciled()
    {
        TryAutoRestoreFirstAvailableOutfitPreset();
    }

    private void TryAutoRestoreFirstAvailableOutfitPreset()
    {
        if (!_pendingFreshSaveOutfitPresetRestore
            || !IsUsingLocalSave
            || _storageContext.Provider != "steam"
            || _outfitPresetCloudSynchronizer?.IsSessionReconciled != true
            || _platformInventoryService?.IsInventoryReady != true)
            return;

        foreach (var slot in _outfitPresetCloudSynchronizer.GetSlots()
                     .Where(slot => slot.IsOccupied && slot.EquippedItemIdsByType.Count > 0)
                     .OrderBy(slot => slot.SlotIndex))
        {
            if (!Inventory.TryApplyEquipmentPreset(slot.EquippedItemIdsByType, out var message))
            {
                GD.PushWarning(
                    $"[OutfitPresetRestore] Slot {slot.SlotIndex + 1} is not currently usable: {message}");
                continue;
            }

            _pendingFreshSaveOutfitPresetRestore = false;
            SaveImmediatelyIfUsingLocalSave();
            GD.Print($"[OutfitPresetRestore] Applied first available slot {slot.SlotIndex + 1}.");
            DiagnosticLog.Record("outfit_preset_auto_restored", new Dictionary<string, object>
            {
                ["slotIndex"] = slot.SlotIndex,
                ["message"] = message,
            });
            return;
        }

        _pendingFreshSaveOutfitPresetRestore = false;
        GD.Print("[OutfitPresetRestore] Fresh save has no currently usable cloud preset.");
        DiagnosticLog.Record("outfit_preset_auto_restore_skipped", new Dictionary<string, object>
        {
            ["reason"] = "no_usable_preset",
        });
    }

    private void ReconcilePendingPreparation(IReadOnlyList<PlatformInventoryItem> platformItems)
    {
        var runtimeState = ActiveBlindBoxRuntimeState;
        var pending = runtimeState.PendingPreparation;
        if (pending == null)
            return;
        if (pending.EmptyResultConfirmed)
        {
            if (pending.StopRetryAfterFallback)
            {
                runtimeState.PendingPreparation = null;
                SaveImmediatelyIfUsingLocalSave();
            }
            return;
        }

        if (TryResolvePreparedReward(pending, platformItems, out var prepared, out var reason))
        {
            CompletePreparedReward(runtimeState, pending, prepared);
            return;
        }

        if (_platformInventoryService?.IsPlaytimeDropPending == true)
            return;

        if (pending.StopRetryAfterFallback)
        {
            runtimeState.PendingPreparation = null;
            DiagnosticLog.Record("blindbox_preparation_stopped_after_fallback", new Dictionary<string, object>
            {
                ["scheduleId"] = pending.ScheduleId,
                ["generatorItemDefId"] = pending.GeneratorItemDefId,
                ["reason"] = reason,
            });
            SaveImmediatelyIfUsingLocalSave();
            EmitSignal(SignalName.BlindBoxStateChanged);
            return;
        }

        pending.Phase = BlindBoxPreparationPhase.RetryWaiting;
        pending.RetryNotBeforeTotalPlaySeconds = Math.Max(
            pending.SubmittedAtTotalPlaySeconds
            + BlindBoxService.SteamPlaytimeDropMinimumAttemptIntervalSeconds,
            TotalPlaySeconds);
        DiagnosticLog.Record("blindbox_preparation_revalidation_empty", new Dictionary<string, object>
        {
            ["scheduleId"] = pending.ScheduleId,
            ["generatorItemDefId"] = pending.GeneratorItemDefId,
            ["reason"] = reason,
            ["retryAt"] = pending.RetryNotBeforeTotalPlaySeconds,
        });
#if DEBUG
        if (_steamMockPresentationAdvancePending && _steamMockSimulationActive)
            CompleteDeferredSteamMockPresentationAdvance();
#endif
        SaveImmediatelyIfUsingLocalSave();
        EmitSignal(SignalName.BlindBoxStateChanged);
    }

    private bool TryResolvePreparedReward(
        PendingBlindBoxPreparation pending,
        IReadOnlyList<PlatformInventoryItem> platformItems,
        out PlatformInventoryItem reward,
        out string reason)
    {
        reward = default;
        var box = LubanData.Tables.TbBlindBox.GetOrDefault(pending.BlindBoxId);
        if (box == null)
        {
            reason = "blind_box_missing";
            return false;
        }

        var increments = platformItems
            .Where(platformItem =>
            {
                pending.InventoryQuantitiesBeforeRequest.TryGetValue(platformItem.InstanceId, out var before);
                return platformItem.Quantity > Math.Max(before,
                    Math.Max(HighestReservedQuantity(platformItem.InstanceId), HighestVisibleQuantity(platformItem.InstanceId)));
            })
            .GroupBy(platformItem => platformItem.InstanceId)
            .Select(group => group.OrderByDescending(item => item.Quantity).First())
            .ToArray();
        var candidates = increments
            .Where(platformItem =>
            {
                var item = FindLocalItem(platformItem.ItemDefId);
                return item != null && _blindBoxService.IsRewardCandidate(box, item);
            })
            .ToArray();

        if (increments.Length != 1 || candidates.Length != 1)
        {
            reason = increments.Length == 0
                ? "no_inventory_increment"
                : "ambiguous_or_invalid_inventory_increment";
            return false;
        }

        reward = candidates[0];
        reason = "unique_valid_increment";
        return true;
    }

    private void CompletePreparedReward(
        BlindBoxRuntimeState runtimeState,
        PendingBlindBoxPreparation pending,
        PlatformInventoryItem reward)
    {
        var item = FindLocalItem(reward.ItemDefId);
        if (item == null)
            return;

        InventoryAccounting.Confirm(reward);
        runtimeState.PreparedReward = new PreparedBlindBoxReward
        {
            ScheduleId = pending.ScheduleId,
            BlindBoxId = pending.BlindBoxId,
            PlatformInstanceId = reward.InstanceId,
            PlatformQuantityAfterGrant = reward.Quantity,
            SteamItemDefId = reward.ItemDefId,
            ItemId = item.Id,
            IsLate = pending.IsLate,
            ConfirmedAtTotalPlaySeconds = TotalPlaySeconds,
        };
        runtimeState.PendingPreparation = null;
        if (pending.RecoverOnConfirmation)
        {
            ReleaseUnopenedReward(runtimeState, runtimeState.PreparedReward);
            runtimeState.PreparedReward = null;
        }
#if DEBUG
        if (_steamMockPresentationAdvancePending && _steamMockSimulationActive)
            CompleteDeferredSteamMockPresentationAdvance();
#endif
        DiagnosticLog.Record("blindbox_preparation_confirmed", new Dictionary<string, object>
        {
            ["recoverOnConfirmation"] = pending.RecoverOnConfirmation,
            ["scheduleId"] = pending.ScheduleId,
            ["blindBoxId"] = pending.BlindBoxId,
            ["generatorItemDefId"] = pending.GeneratorItemDefId,
            ["platformInstanceId"] = reward.InstanceId,
            ["platformQuantityAfterGrant"] = reward.Quantity,
            ["steamItemDefId"] = reward.ItemDefId,
            ["itemId"] = item.Id,
            ["isLate"] = pending.IsLate,
        });
        SaveImmediatelyIfUsingLocalSave();
        EmitSignal(SignalName.BlindBoxStateChanged);
    }

    private static Dictionary<ulong, uint> BuildInstanceQuantityMap(
        IReadOnlyList<PlatformInventoryItem> platformItems) =>
        platformItems
            .GroupBy(item => item.InstanceId)
            .ToDictionary(
                group => group.Key,
                group => group.Aggregate(0u, (quantity, item) => checked(quantity + item.Quantity)));

    private static Item FindLocalItem(int steamItemDefId) =>
        LubanData.Tables.TbItem.DataList.FirstOrDefault(item => item.SteamItemDefId == steamItemDefId);

    private void ReconcilePlatformInventory(IReadOnlyList<PlatformInventoryItem> platformItems)
    {
#if DEBUG
        // Mock snapshots must drive pending-transaction verification, but they are not
        // authoritative ownership data and must never overwrite the sandbox inventory.
        if (_steamMockSimulationActive)
            return;
#endif

        if (!IsUsingLocalSave)
            return;

        var mappedItems = LubanData.Tables.TbItem.DataList
            // Initial items are permanent local entitlements. Steam owns the quantity of
            // earned decorations only; local Refreshment rewards must survive inventory sync.
            .Where(item => item.SteamItemDefId > 0
                           && item.AcquisitionType != EAcquisitionType.Initial
                           && item.AcquisitionType != EAcquisitionType.RefreshmentBlindBox)
            .ToArray();
        if (mappedItems.Length == 0)
            return;

        var countsByItemDef = platformItems
            .Where(item => item.Quantity > 0)
            .GroupBy(item => item.ItemDefId)
            .ToDictionary(
                group => group.Key,
                group => checked((int)group.Sum(item => (long)item.Quantity)));
        foreach (var reservation in GetReservedInventoryUnits().Distinct())
        {
            var platformItem = platformItems.FirstOrDefault(item => item.InstanceId == reservation.InstanceId);
            if (platformItem.Quantity >= Math.Max(1u, reservation.Quantity)
                && countsByItemDef.TryGetValue(platformItem.ItemDefId, out var count))
                countsByItemDef[platformItem.ItemDefId] = Math.Max(0, count - 1);
        }

        var ownedCounts = Inventory.GetOwnedItemCounts();
        var newItemIds = Inventory.GetNewItemIds().ToHashSet();
        var changed = false;
#if DEBUG
        var suppressRecoveredItems = _suppressRecoveredItemsOnNextPlatformReconciliation;
        _suppressRecoveredItemsOnNextPlatformReconciliation = false;
#else
        const bool suppressRecoveredItems = false;
#endif
        var expectedIncreasesChanged = false;
        foreach (var item in mappedItems)
        {
            var desiredCount = countsByItemDef.GetValueOrDefault(item.SteamItemDefId);
            var previousCount = ownedCounts.GetValueOrDefault(item.Id);
            if (desiredCount == previousCount)
            {
                // A full inventory can still be stale after a confirmed Promo grant.
                // Preserve its known increase until the actual positive delta arrives.
                continue;
            }

            changed = true;
            if (desiredCount > 0)
            {
                ownedCounts[item.Id] = desiredCount;
                if (desiredCount > previousCount && ItemAvailability.IsVisibleInBag(item))
                {
                    // Keep unread markers from the save, but duplicate copies are not new outfits.
                    if (previousCount == 0)
                        newItemIds.Add(item.Id);
                    var positiveDelta = desiredCount - previousCount;
                    var expectedDelta = Math.Min(
                        positiveDelta,
                        _expectedPlatformItemIncreaseCounts.GetValueOrDefault(item.Id));
                    if (expectedDelta > 0)
                    {
                        expectedIncreasesChanged = true;
                        var remainingExpected =
                            _expectedPlatformItemIncreaseCounts[item.Id] - expectedDelta;
                        if (remainingExpected > 0)
                            _expectedPlatformItemIncreaseCounts[item.Id] = remainingExpected;
                        else
                            _expectedPlatformItemIncreaseCounts.Remove(item.Id);
                    }

                    var unknownDelta = positiveDelta - expectedDelta;
                    if (!suppressRecoveredItems
                        && unknownDelta > 0
                        && !IsExpectedPendingLinkTreeItem(item.Id))
                    {
                        QueueRecoveredItem(
                            item.Id,
                            unknownDelta,
                            "platform_inventory_positive_delta");
                    }
                }
            }
            else
            {
                ownedCounts.Remove(item.Id);
                newItemIds.Remove(item.Id);
                if (_expectedPlatformItemIncreaseCounts.Remove(item.Id))
                    expectedIncreasesChanged = true;
            }
        }

        var recoveredItemsChanged = false;
        foreach (var itemId in _recoveredItemCounts.Keys.ToArray())
        {
            var ownedCount = ownedCounts.GetValueOrDefault(itemId);
            var recoveredCount = Math.Min(_recoveredItemCounts[itemId], ownedCount);
            if (recoveredCount == _recoveredItemCounts[itemId])
                continue;

            recoveredItemsChanged = true;
            if (recoveredCount > 0)
                _recoveredItemCounts[itemId] = recoveredCount;
            else
                _recoveredItemCounts.Remove(itemId);
        }

        if (recoveredItemsChanged)
            EmitSignal(SignalName.RecoveredItemsChanged);

        if (!changed && !recoveredItemsChanged && !expectedIncreasesChanged)
            return;

        if (changed || recoveredItemsChanged)
        {
            Inventory.LoadState(
                ownedCounts,
                Inventory.GetEquippedIdsByTypeName(),
                newItemIds,
                emitChanged: true);
        }
        SaveImmediatelyIfUsingLocalSave();
    }

    private static int GetHighestSequenceProgressCheckpoint(IReadOnlySet<int> ownedItemDefIds)
    {
        var sequenceSchedules = BlindBoxService.GetSequenceSchedules();
        var highest = 0;
        foreach (var schedule in sequenceSchedules)
        {
            var receiptItemDefId = schedule.SteamCompletionReceiptItemDefId;
            if (receiptItemDefId > 0 && ownedItemDefIds.Contains(receiptItemDefId))
                highest = Math.Max(highest, schedule.ProgressCheckpoint);
        }
        return highest;
    }

    private static int GetSequenceProgressCheckpointForReceipt(int receiptItemDefId)
    {
        if (receiptItemDefId <= 0)
            return 0;
        var schedule = BlindBoxService.GetSequenceSchedules().FirstOrDefault(schedule =>
            schedule.SteamCompletionReceiptItemDefId == receiptItemDefId);
        return schedule?.ProgressCheckpoint ?? 0;
    }

    private void QueueBlindBoxCompletionReceipt(BlindBoxSchedule schedule, bool completedSchedule)
    {
        if (!IsUsingLocalSave)
            return;

        var receiptItemDefId = schedule.SteamCompletionReceiptItemDefId;
        if (!completedSchedule || receiptItemDefId <= 0)
            return;

        var newProgressCheckpoint = GetSequenceProgressCheckpointForReceipt(receiptItemDefId);
        if (newProgressCheckpoint <= 0)
        {
            GD.PushError(
                $"[BlindBox] Schedule {schedule.Id} references unknown completion receipt {receiptItemDefId}.");
            return;
        }

        var pendingProgressCheckpoint = GetSequenceProgressCheckpointForReceipt(
            ActivePendingBlindBoxCompletionReceiptItemDefId);
        if (newProgressCheckpoint <= pendingProgressCheckpoint)
            return;

        ActivePendingBlindBoxCompletionReceiptItemDefId = receiptItemDefId;
        DiagnosticLog.Record("blindbox_completion_receipt_queued", new Dictionary<string, object>
        {
            ["scheduleId"] = schedule.Id,
            ["receiptItemDefId"] = receiptItemDefId,
            ["progressCheckpoint"] = newProgressCheckpoint,
        });
        SaveImmediatelyIfUsingLocalSave();
    }

    private void CompleteBlindBoxCompletionReceipt(int receiptItemDefId, string reason)
    {
        var progressCheckpoint = GetSequenceProgressCheckpointForReceipt(receiptItemDefId);
        if (progressCheckpoint > ActiveObservedPlatformSequenceProgressCheckpoint)
        {
            ActiveObservedPlatformSequenceProgressCheckpoint = progressCheckpoint;
            _observedPlatformSequenceProgressSource = "steam_inventory_receipt";
        }
        if (ActivePendingBlindBoxCompletionReceiptItemDefId == receiptItemDefId)
            ActivePendingBlindBoxCompletionReceiptItemDefId = 0;

        DiagnosticLog.Record("blindbox_completion_receipt_confirmed", new Dictionary<string, object>
        {
            ["receiptItemDefId"] = receiptItemDefId,
            ["progressCheckpoint"] = progressCheckpoint,
            ["reason"] = reason,
        });
        SaveImmediatelyIfUsingLocalSave();
        TryApplyObservedPlatformSequenceProgress();
    }

    private void TryApplyObservedPlatformSequenceProgress()
    {
        var runtimeState = ActiveBlindBoxRuntimeState;
        var activation = GetGeneratorActivationState(runtimeState);
        _blindBoxService.NormalizeSequenceProgress(runtimeState);
        var targetProgressCheckpoint = ActiveObservedPlatformSequenceProgressCheckpoint;
        if (targetProgressCheckpoint <= runtimeState.SequenceProgressCheckpoint
            || PendingBlindBoxReward != null
            || runtimeState.PendingPreparation != null
            || runtimeState.PreparedReward != null
            || activation.PendingActivation != null
            || activation.DeferredReward != null
            || runtimeState.LockedPresentation != null)
            return;

        if (!_blindBoxService.MergeSequenceProgressCheckpoint(runtimeState, targetProgressCheckpoint))
            return;

        TotalPlaySeconds = Math.Max(
            TotalPlaySeconds,
            _blindBoxService.GetMinimumRealPlaySecondsForSequenceProgress(targetProgressCheckpoint));
        if (CanRecordPlayerProgress)
        {
            PlayerProgress.RecordInitialRewardSequenceProgress(
                targetProgressCheckpoint,
                PlayerProgressSource.Gameplay);
        }
        ResetPlaytimeDropTransientState();
        DiagnosticLog.Record("blindbox_sequence_progress_restored", new Dictionary<string, object>
        {
            ["sequenceIndex"] = runtimeState.SequenceIndex,
            ["progressCheckpoint"] = targetProgressCheckpoint,
            ["source"] = _observedPlatformSequenceProgressSource,
            ["totalPlaySeconds"] = TotalPlaySeconds,
        });
        SaveImmediatelyIfUsingLocalSave();
        EmitSignal(SignalName.BlindBoxStateChanged);
    }

    private void HandlePlaytimeGeneratorActivationResult(
        BlindBoxRuntimeState runtimeState,
        PendingPlaytimeGeneratorActivation pending,
        PlatformPlaytimeDropResult result)
    {
        if (result.Succeeded && !result.IsInventoryRecheck && result.ChangedItems.Count == 0)
        {
            CompleteActivationWithoutReward(runtimeState, pending);
            return;
        }
        var callbackSummary = !result.Succeeded
            ? $"请求未成功（{result.Message}），等待重连或复查。"
            : result.ChangedItems.Count > 0
                ? $"Steam 返回 {result.ChangedItems.Count} 个库存变化，开始确认奖励归属。"
                : "Steam 返回空结果，开始库存复查。";
        GD.Print(
            $"[BlindBox] 预热回执 Schedule={pending.ScheduleId}, "
            + $"Generator={pending.GeneratorItemDefId}：{callbackSummary}");
        var attribution = CreateActivationAttribution(pending);
        if (result.Succeeded
            && TryResolvePreparedReward(
                attribution,
                result.ChangedItems,
                out var reward,
                out _))
        {
            CompletePlaytimeGeneratorActivation(runtimeState, pending, reward);
            return;
        }

        pending.CallbackCompleted = !result.IsInventoryRecheck;
        pending.CallbackSucceeded = result.Succeeded;
        DiagnosticLog.Record("playtime_generator_activation_callback", new Dictionary<string, object>
        {
            ["scheduleId"] = pending.ScheduleId,
            ["generatorItemDefId"] = pending.GeneratorItemDefId,
            ["succeeded"] = result.Succeeded,
            ["changedItems"] = string.Join(",", result.ChangedItems.Select(item =>
                $"{item.InstanceId}:{item.ItemDefId}x{item.Quantity}")),
        });
        SaveImmediatelyIfUsingLocalSave();
        if (!result.Succeeded)
            _recoverablePlatformService?.RequestReconnect();
        _platformInventoryService?.StartInventorySynchronization();
    }

    public void ClaimPendingBlindBoxReward()
    {
        if (PendingBlindBoxReward == null || !PendingBlindBoxReward.RewardShown)
            return;

        CompletePendingBlindBoxReward(recoveredFromInterruptedReveal: false);
    }

    private void CompletePendingBlindBoxReward(bool recoveredFromInterruptedReveal)
    {
        if (PendingBlindBoxReward == null)
            return;

        var itemId = PendingBlindBoxReward.ItemId;
        var blindBoxId = PendingBlindBoxReward.BlindBoxId;
        var scheduleId = PendingBlindBoxReward.ScheduleId;
        var completedSchedule = PendingBlindBoxReward.CompletesSchedule;
        var platformInstanceId = PendingBlindBoxReward.PlatformInstanceId;
        var isPlatformReward = PendingBlindBoxReward.IsPlatformInventoryReward;
        var completedScheduleDefinition = LubanData.Tables.TbBlindBoxSchedule.GetOrDefault(scheduleId);
        var claimSource = isPlatformReward
            ? "Steam"
            : completedScheduleDefinition?.SteamPlaytimeGeneratorItemDefId > 0
                ? "Fallback"
                : "ScheduledLocal";
        var previousProgressCheckpoint = ActiveBlindBoxRuntimeState.SequenceProgressCheckpoint;
        var firstOwnership = !Inventory.Owns(itemId);
        if (isPlatformReward && InventoryAccounting.Instances.TryGetValue(platformInstanceId, out var knownUnit))
            knownUnit.VisibleQuantity = Math.Max(knownUnit.VisibleQuantity, PendingBlindBoxReward.PlatformQuantityAfterGrant);
        PendingBlindBoxReward = null;
        AddItem(itemId, count: 1, markNew: true, source: PlayerProgressSource.BlindBox);
        _blindBoxService.RecordClaimedReward(ActiveBlindBoxRuntimeState, blindBoxId, itemId);
        if (recoveredFromInterruptedReveal)
            QueueRecoveredItem(itemId, 1, "interrupted_blindbox_reveal");
        _blindBoxService.CompleteClaimedPresentation(
            ActiveBlindBoxRuntimeState,
            scheduleId,
            completedSchedule);
        if (completedSchedule
            && completedScheduleDefinition is { IsLoopTrack: false, ProgressCheckpoint: > 0 }
            && CanRecordPlayerProgress)
        {
            PlayerProgress.RecordInitialRewardSequenceProgress(
                completedScheduleDefinition.ProgressCheckpoint,
                PlayerProgressSource.BlindBox);
        }
        var currentProgressCheckpoint = ActiveBlindBoxRuntimeState.SequenceProgressCheckpoint;
        // Report only the sequence step completed by this claim, before any remote
        // progress merge. Late rewards, loop rewards and repeated claims report zero.
        var completedSequenceStep = completedSchedule
            && currentProgressCheckpoint > previousProgressCheckpoint
            && completedScheduleDefinition is { IsLoopTrack: false }
                ? BlindBoxService.GetSequenceSchedules().FindIndex(schedule => schedule.Id == scheduleId) + 1
                : 0;
        if (currentProgressCheckpoint > previousProgressCheckpoint)
        {
            DiagnosticLog.Record("blindbox_sequence_progress_recorded", new Dictionary<string, object>
            {
                ["scheduleId"] = scheduleId,
                ["rewardSource"] = claimSource,
                ["previousProgressCheckpoint"] = previousProgressCheckpoint,
                ["progressCheckpoint"] = currentProgressCheckpoint,
                ["sequenceIndex"] = ActiveBlindBoxRuntimeState.SequenceIndex,
            });
        }
        // Completing the final newcomer presentation can start the loop stage. Promote an
        // activation reward synchronously so the platform-write tick cannot submit another
        // request for the same loop Schedule first.
        PromoteDeferredActivationRewardIfEligible();
        if (completedScheduleDefinition != null)
            QueueBlindBoxCompletionReceipt(completedScheduleDefinition, completedSchedule);
        TryApplyObservedPlatformSequenceProgress();
        DiagnosticLog.Record("blindbox_reward_claimed", new Dictionary<string, object>
        {
            ["scheduleId"] = scheduleId,
            ["rewardItemId"] = itemId,
            ["source"] = claimSource,
            ["platformInstanceId"] = platformInstanceId,
            ["completesSchedule"] = completedSchedule,
            ["recoveredFromInterruptedReveal"] = recoveredFromInterruptedReveal,
        });
        GD.Print(
            $"[BlindBox] 奖励入账 Schedule={scheduleId}, 来源={claimSource}, Item={itemId}, "
            + $"Steam实例={(platformInstanceId > 0 ? platformInstanceId.ToString() : "无")}, "
            + $"推进调度={completedSchedule}。");
        if (CanRecordPlayerProgress)
        {
            PlayerProgress.RecordBlindBoxRewardClaimed(PlayerProgressSource.BlindBox);
            PlayerProgress.RecordSteamBlindBoxClaim(
                scheduleId,
                isPlatformReward,
                completedSchedule);
        }
        EmitSignal(SignalName.BlindBoxRewardClaimed, blindBoxId, itemId, firstOwnership, completedSequenceStep);
        EmitSignal(SignalName.BlindBoxStateChanged);
        if (recoveredFromInterruptedReveal)
            SaveImmediatelyIfUsingLocalSave();
        else
            QueueSaveIfUsingLocalSave();
    }

    public void SetPendingBlindBoxRevealStep(int step)
    {
        if (PendingBlindBoxReward == null)
            return;

        PendingBlindBoxReward.RevealStep = Mathf.Max(0, step);
    }

    public void MarkPendingBlindBoxRewardShown()
    {
        if (PendingBlindBoxReward == null)
            return;

        PendingBlindBoxReward.RewardShown = true;
        EmitSignal(SignalName.BlindBoxStateChanged);
    }

    public void ModifyChips(int delta, PlayerProgressSource source = PlayerProgressSource.Gameplay)
    {
        Chips = checked(Chips + delta);
        if (CanRecordPlayerProgress)
            PlayerProgress.RecordChipBalanceDelta(delta, source);
#if DEBUG
        if (!_blindBoxLocalTestMode)
#endif
        Progression.UpdateHighScore(Chips);
        EmitSignal(SignalName.ChipsChanged, Chips);
        QueueSaveIfUsingLocalSave();
    }

    public IReadOnlyDictionary<int, int> GetRecoveredItemCounts() =>
        new Dictionary<int, int>(_recoveredItemCounts);

    public void ConfirmRecoveredItems()
    {
        if (_recoveredItemCounts.Count == 0)
            return;

        _recoveredItemCounts.Clear();
        DiagnosticLog.Record("recovered_items_acknowledged");
        EmitSignal(SignalName.RecoveredItemsChanged);
        SaveImmediatelyIfUsingLocalSave();
    }

    public void RegisterKnownPlatformItemCount(int itemId, int confirmedPlatformCount)
    {
#if DEBUG
        if (_steamMockSimulationActive)
            return;
#endif
        if (!IsUsingLocalSave || itemId <= 0 || confirmedPlatformCount <= 0)
            return;

        var localCount = Inventory.GetCount(itemId);
        var expectedIncrease = confirmedPlatformCount - localCount;
        if (expectedIncrease <= 0)
            return;

        _expectedPlatformItemIncreaseCounts[itemId] = Math.Max(
            _expectedPlatformItemIncreaseCounts.GetValueOrDefault(itemId),
            expectedIncrease);
        DiagnosticLog.Record("known_platform_item_increase_registered", new Dictionary<string, object>
        {
            ["itemId"] = itemId,
            ["confirmedPlatformCount"] = confirmedPlatformCount,
            ["localCount"] = localCount,
            ["expectedIncrease"] = expectedIncrease,
        });
        SaveImmediatelyIfUsingLocalSave();
    }

    private bool IsExpectedPendingLinkTreeItem(int itemId)
    {
        if (PendingLinkTreeClaim is not { } pending)
            return false;

        var linkTree = LubanData.Tables.TbLinkTree.GetOrDefault(pending.LinkTreeId);
        return linkTree != null
               && linkTree.SteamClaimBundleItemDefId == pending.SteamClaimBundleItemDefId
               && linkTree.SteamReceiptItemDefId == pending.SteamReceiptItemDefId
               && linkTree.HasFixedItemReward
               && linkTree.FixedRewardItemIds.Contains(itemId);
    }

    private void QueueRecoveredItem(int itemId, int count, string reason)
    {
        if (itemId <= 0 || count <= 0 || !ItemAvailability.IsVisibleInBag(LubanData.Tables.TbItem.GetOrDefault(itemId)))
            return;

        _recoveredItemCounts[itemId] = checked(
            _recoveredItemCounts.GetValueOrDefault(itemId) + count);
        DiagnosticLog.Record("recovered_item_queued", new Dictionary<string, object>
        {
            ["itemId"] = itemId,
            ["count"] = count,
            ["reason"] = reason,
        });
        EmitSignal(SignalName.RecoveredItemsChanged);
    }

    public void OnPlatformStatisticsSynchronized()
    {
        var platformProgress = PlayerProgress.InitialRewardSequenceProgress;
        var progressCheckpoint = platformProgress >= int.MaxValue
            ? int.MaxValue
            : (int)Math.Max(0, platformProgress);
        if (progressCheckpoint > ActiveObservedPlatformSequenceProgressCheckpoint)
        {
            ActiveObservedPlatformSequenceProgressCheckpoint = progressCheckpoint;
            _observedPlatformSequenceProgressSource = "steam_stat";
        }
        TryApplyObservedPlatformSequenceProgress();

        if (PlayerProgress.TryCompleteChipLedgerMigration())
            ReconcileChipLedgerBalance();
    }

    private void ReconcileChipLedgerBalance()
    {
        if (!CanRecordPlayerProgress || PlayerProgress == null || !PlayerProgress.IsChipLedgerAvailable)
            return;

        var previousBalance = Chips;
        var recoveredBalance = PlayerProgress.RecoverChipLedgerBalance(previousBalance);
        var restoredBalance = (int)Math.Min(int.MaxValue, recoveredBalance);
        if (restoredBalance == previousBalance)
            return;

        Chips = restoredBalance;
        Progression.UpdateHighScore(Chips);
        EmitSignal(SignalName.ChipsChanged, Chips);
        SaveImmediatelyIfUsingLocalSave();
        DiagnosticLog.Record("chip_ledger_balance_recovered", new Dictionary<string, object>
        {
            ["previousBalance"] = previousBalance,
            ["restoredBalance"] = restoredBalance,
            ["credits"] = PlayerProgress.ChipLedgerCredits,
            ["debits"] = PlayerProgress.ChipLedgerDebits,
        });
        GD.Print($"[ChipLedger] Restored chip balance {previousBalance} -> {restoredBalance}.");
    }

    private void PrepareOrRecoverChipLedger()
    {
        if (!CanRecordPlayerProgress || PlayerProgress == null)
            return;

        PlayerProgress.PrepareChipLedgerMigration(Chips, _loadedExistingLocalSave);
        ReconcileChipLedgerBalance();
    }

    private void PrepareInitialRewardSequenceProgress()
    {
        if (_blindBoxService == null)
            return;

        var progressCheckpoint = _blindBoxService.NormalizeSequenceProgress(_blindBoxRuntimeState);
        if (progressCheckpoint > 0)
        {
            DiagnosticLog.Record("blindbox_sequence_progress_local_loaded", new Dictionary<string, object>
            {
                ["progressCheckpoint"] = progressCheckpoint,
                ["sequenceIndex"] = _blindBoxRuntimeState.SequenceIndex,
            });
        }
        if (progressCheckpoint > 0 && CanRecordPlayerProgress)
        {
            PlayerProgress.RecordInitialRewardSequenceProgress(
                progressCheckpoint,
                PlayerProgressSource.Gameplay);
        }
    }

    public bool TryBeginLinkTreeClaim(
        int linkTreeId,
        int steamClaimBundleItemDefId,
        int steamReceiptItemDefId)
    {
#if DEBUG
        if (_blindBoxLocalTestMode && !_steamMockSimulationActive)
        {
            GD.PushWarning("[LinkTree] Real claims are disabled while blind-box local test mode is active.");
            return false;
        }
#endif
        if (linkTreeId <= 0 || steamClaimBundleItemDefId <= 0 || steamReceiptItemDefId <= 0)
            return false;
        var entry = LubanData.Tables.TbLinkTree.GetOrDefault(linkTreeId);
        if (entry is not { IsEnabled: true }
            || entry.SteamClaimBundleItemDefId != steamClaimBundleItemDefId
            || entry.SteamReceiptItemDefId != steamReceiptItemDefId
            || (entry.HasFixedItemReward && entry.FixedRewardItemIds.Any(id =>
                !ItemAvailability.CanAcquire(LubanData.Tables.TbItem.GetOrDefault(id)))))
            return false;
        if (IsBlindBoxPreparationBlockingInventoryWrites(ActiveBlindBoxRuntimeState.PendingPreparation)
            || GetGeneratorActivationState(ActiveBlindBoxRuntimeState).PendingActivation != null
            || _platformInventoryService?.IsPlaytimeDropPending == true
            || ActivePendingBlindBoxCompletionReceiptItemDefId > 0)
        {
            GD.PushWarning("[LinkTree] A blind-box, progress-receipt, or playtime inventory transaction is pending.");
            return false;
        }
        if (PendingLinkTreeClaim != null)
            return PendingLinkTreeClaim.LinkTreeId == linkTreeId
                && PendingLinkTreeClaim.SteamClaimBundleItemDefId == steamClaimBundleItemDefId
                && PendingLinkTreeClaim.SteamReceiptItemDefId == steamReceiptItemDefId;

        PendingLinkTreeClaim = new PendingLinkTreeClaim
        {
            LinkTreeId = linkTreeId,
            SteamClaimBundleItemDefId = steamClaimBundleItemDefId,
            SteamReceiptItemDefId = steamReceiptItemDefId,
        };
        SaveImmediatelyIfUsingLocalSave();
        return true;
    }

    public void ClearPendingLinkTreeClaim()
    {
        if (PendingLinkTreeClaim == null)
            return;

        PendingLinkTreeClaim = null;
        SaveImmediatelyIfUsingLocalSave();
    }

    public bool TryApplyDemoLinkTreeRewardOnce(LinkTree data)
    {
        // Local rewards are an explicit Demo capability, never a Steam outage fallback.
        if (!BuildCapabilities.LocalLinkTreeRewards || _accountStorageFrozen
            || data == null || data.Id <= 0 || !data.IsEnabled
            || data.BuildChannelMask != EBuildChannelMask.Demo
            || data.SteamReceiptItemDefId != 0 || data.SteamClaimBundleItemDefId != 0)
            return false;

        if (_appliedLinkTreeRewardIds.Contains(data.Id))
            return true;

        switch (data.RewardType)
        {
            case ELinkTreeRewardType.FixedItem:
            case ELinkTreeRewardType.FixedItemList:
                if (data.FixedRewardItemIds.Count == 0 || data.FixedRewardItemIds.Any(id => LubanData.Tables.TbItem.GetOrDefault(id)
                    is not { ItemType: EItemType.Refreshment, AcquisitionType: EAcquisitionType.RefreshmentBlindBox })
                    || data.RewardChips != 0)
                    return false;
                break;
            case ELinkTreeRewardType.FixedChips:
                if (data.RewardChips <= 0 || data.RewardItemId != 0 || data.RewardItemIds.Count != 0)
                    return false;
                break;
            default:
                return false;
        }

        // Mark before notifications can re-enter; flush the reward and ledger together.
        _appliedLinkTreeRewardIds.Add(data.Id);
        if (data.HasFixedItemReward)
        {
            foreach (var itemId in data.FixedRewardItemIds)
                AddItem(itemId);
        }
        else
            ModifyChips(data.RewardChips, PlayerProgressSource.Gameplay);
        SaveImmediatelyIfUsingLocalSave();
        return true;
    }

    public bool TryApplyLinkTreeRewardOnce(int linkTreeId, int chipDelta)
    {
        if (linkTreeId <= 0)
            return false;
        if (_appliedLinkTreeRewardIds.Contains(linkTreeId))
            return true;

        if (chipDelta != 0)
            ModifyChips(chipDelta, PlayerProgressSource.Gameplay);

        _appliedLinkTreeRewardIds.Add(linkTreeId);
        SaveImmediatelyIfUsingLocalSave();
        return true;
    }

    public bool HasAppliedLinkTreeReward(int linkTreeId) =>
        linkTreeId > 0 && _appliedLinkTreeRewardIds.Contains(linkTreeId);

    public void InitializeLinkTreeRewardLedgerBaseline(IEnumerable<int> linkTreeIds)
    {
        if (LinkTreeRewardLedgerInitialized)
            return;

        foreach (var linkTreeId in linkTreeIds.Where(id => id > 0))
            _appliedLinkTreeRewardIds.Add(linkTreeId);
        LinkTreeRewardLedgerInitialized = true;
        SaveImmediatelyIfUsingLocalSave();
        DiagnosticLog.Record("linktree_ledger_baseline_initialized", new Dictionary<string, object>
        {
            ["receiptCount"] = _appliedLinkTreeRewardIds.Count,
            ["chipsGranted"] = 0,
        });
        GD.Print($"[LinkTree] Initialized legacy reward ledger baseline with {_appliedLinkTreeRewardIds.Count} receipt(s); no historical chips were granted.");
    }

    public bool CanAffordBet => Chips >= BetAmount;
    public int LuckyDealRemainingHands => _luckyDealBuffState.RemainingHands;
    public RefreshmentRuntimeState RefreshmentState => _refreshmentRuntimeState;
    public bool IsRefreshmentBuffActive =>
        _refreshmentRuntimeState.Status == TableRefreshmentStatus.BuffActive
        && _luckyDealBuffState.RemainingHands > 0;
    public bool IsUsingLocalSave => _saveDataMode == SettingsManager.SaveDataMode.LocalSave;

    /// <summary>
    /// 背包 E 标记只表示这份消耗品尚未使用、当前正摆在桌上。
    /// BuffActive 中的来源物品已经被消耗，之后新获得的同类物品不能继承 E 标记。
    /// </summary>
    public bool IsTableRefreshmentSelected(int itemId) =>
        itemId > 0
        && _refreshmentRuntimeState.CurrentItemId == itemId
        && _refreshmentRuntimeState.Status == TableRefreshmentStatus.ReadyToUse;

    public bool TrySelectTableRefreshment(int itemId)
    {
        if (_refreshmentRuntimeState.Status == TableRefreshmentStatus.BuffActive)
        {
            // The click still acknowledges the item even when selecting it is
            // refused while another refreshment buff is active.
            Inventory.ClearNew(itemId);
            QueueSaveIfUsingLocalSave();
            EmitSignal(SignalName.RefreshmentSelectionRefused);
            return false;
        }

        var item = LubanData.Tables.TbItem.GetOrDefault(itemId);
        if (item == null
            || item.ItemType != EItemType.Refreshment
            || !Inventory.Owns(itemId)
            || !TryGetUsableRefreshmentConfig(itemId, out _))
            return false;

        SetTableRefreshment(itemId);
        Inventory.ClearNew(itemId);
        QueueSaveIfUsingLocalSave();
        return true;
    }

    public bool TryUseTableRefreshment()
    {
        if (!_refreshmentRuntimeState.IsReadyToUse
            || _luckyDealBuffState.RemainingHands > 0)
            return false;

        var itemId = _refreshmentRuntimeState.CurrentItemId;
        var item = LubanData.Tables.TbItem.GetOrDefault(itemId);
        if (item == null
            || item.ItemType != EItemType.Refreshment
            || !Inventory.Owns(itemId)
            || !TryGetUsableRefreshmentConfig(itemId, out var config))
        {
            ClearTableRefreshment();
            return false;
        }

        var previousState = CloneRefreshmentRuntimeState(_refreshmentRuntimeState);
        var previousRemainingHands = _luckyDealBuffState.RemainingHands;
        var previousTriggerChance = _luckyDealBuffState.TriggerChance;
        var previousLuckyDealMode = _luckyDealBuffState.LuckyDealMode;
        _refreshmentRuntimeState = new RefreshmentRuntimeState
        {
            CurrentItemId = itemId,
            Status = TableRefreshmentStatus.BuffActive,
            BuffSourceItemId = itemId,
            BuffTotalHands = config.DurationHands,
        };
        GrantLuckyDealBuff(
            config.DurationHands,
            config.LuckyDealTriggerChance,
            config.LuckyDealMode);

        // RemoveItem emits InventoryChanged synchronously. Publish the complete Buff state
        // first so inventory observers never see a transient Empty table state.
        if (!Inventory.RemoveItem(itemId, 1))
        {
            _refreshmentRuntimeState = previousState;
            _luckyDealBuffState.RemainingHands = previousRemainingHands;
            _luckyDealBuffState.TriggerChance = previousTriggerChance;
            _luckyDealBuffState.LuckyDealMode = previousLuckyDealMode;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(config.UseSfxCue))
            AudioManager.Instance.PlaySfx(config.UseSfxCue);
        EmitSignal(SignalName.RefreshmentStateChanged);
        QueueSaveIfUsingLocalSave();
        return true;
    }

    private void SetTableRefreshment(int itemId)
    {
        _refreshmentRuntimeState = new RefreshmentRuntimeState
        {
            CurrentItemId = itemId,
            Status = TableRefreshmentStatus.ReadyToUse,
        };
        EmitSignal(SignalName.RefreshmentStateChanged);
    }

    private void ClearTableRefreshment()
    {
        if (_refreshmentRuntimeState.Status == TableRefreshmentStatus.Empty)
            return;

        _refreshmentRuntimeState = new RefreshmentRuntimeState();
        EmitSignal(SignalName.RefreshmentStateChanged);
        QueueSaveIfUsingLocalSave();
    }

    private void SanitizeTableRefreshment()
    {
        if (_refreshmentRuntimeState.Status == TableRefreshmentStatus.Empty)
            return;

        if (_refreshmentRuntimeState.Status == TableRefreshmentStatus.BuffActive)
        {
            if (_luckyDealBuffState.RemainingHands > 0)
                return;

            ClearTableRefreshment();
            return;
        }

        var itemId = _refreshmentRuntimeState.CurrentItemId;
        var item = LubanData.Tables.TbItem.GetOrDefault(itemId);
        if (item == null
            || item.ItemType != EItemType.Refreshment
            || !Inventory.Owns(itemId)
            || !TryGetUsableRefreshmentConfig(itemId, out _))
            ClearTableRefreshment();
    }

    public void RecordTypingInput(int count)
    {
        if (CanRecordPlayerProgress)
            PlayerProgress.RecordInputChips(count, PlayerProgressSource.Gameplay);
    }

    public void RecordDesktopModeSeconds(double delta, bool visible)
    {
        if (visible && CanRecordPlayerProgress)
            PlayerProgress.RecordDuration("DesktopModeSeconds", delta, PlayerProgressSource.Gameplay);
    }

    public void RecordPokerModeSeconds(double delta)
    {
        if (CanRecordPlayerProgress)
            PlayerProgress.RecordDuration("PokerModeSeconds", delta, PlayerProgressSource.Gameplay);
    }

    public void RecordPokerHandStarted(int bet, PlayerProgressSource source)
    {
        if (CanRecordPlayerProgress)
            PlayerProgress.RecordPokerHandStarted(bet, source);
    }

    public void RecordPokerHandResolved(EHandRank rank, int payout, bool askedDogHint, PlayerProgressSource source)
    {
        if (CanRecordPlayerProgress)
            PlayerProgress.RecordPokerHandResolved(rank, payout, askedDogHint, source);
    }

    public void RecordPokerPayoutCollected(int payout, PlayerProgressSource source)
    {
        if (CanRecordPlayerProgress)
            PlayerProgress.RecordPokerPayoutCollected(payout, source);
    }

    public void RecordPlayerProgressEvent(string eventKey, PlayerProgressSource source = PlayerProgressSource.Gameplay)
    {
        if (CanRecordPlayerProgress)
            PlayerProgress.RecordFirstEvent(eventKey, source);
    }

    public void RecordLinkTreeRewardClaimed()
    {
        if (CanRecordPlayerProgress)
            PlayerProgress.RecordLinkTreeRewardClaimed();
    }

#if DEBUG
    public void ResetPlayerProgress()
    {
        PlayerProgress.Reset();
        PrepareOrRecoverChipLedger();
    }
    public void SetPlayerProgressDebugMultiplier(int multiplier) => PlayerProgress.SetDebugMultiplier(multiplier);
    public string GetPlayerProgressDebugStatus() =>
        $"Progress file: {PlayerProgress.AbsoluteSavePath}\n" +
        $"Unlocked: {PlayerProgress.UnlockedAchievementApiNames.Count}\n" +
        $"Platform sync: {(PlayerProgress.IsPlatformSyncAllowed ? "Enabled" : "Paused by DEBUG sandbox/multiplier")}\n" +
        $"Platform-suppressed: {PlayerProgress.PlatformSuppressedAchievementCount}\n" +
        $"Statistics: {PlayerProgress.Statistics.Count}";
#endif

    /// <summary>供未来消耗品和当前 Debug 共用的幸运 Buff 发放接口。</summary>
    public void GrantLuckyDealBuff(
        int turns,
        float triggerChance,
        ELuckyDealMode luckyDealMode = ELuckyDealMode.GuidedDraw)
    {
        if (turns <= 0)
            return;

        _luckyDealBuffState.RemainingHands = checked(_luckyDealBuffState.RemainingHands + turns);
        _luckyDealBuffState.TriggerChance = Mathf.Clamp(triggerChance, 0f, 1f);
        _luckyDealBuffState.LuckyDealMode = luckyDealMode;
        QueueSaveIfUsingLocalSave();
    }

    /// <summary>在一局成功下注时消耗一次 Buff；未触发幸运牌局同样消耗。</summary>
    public bool TryConsumeLuckyDealBuff(out ELuckyDealMode luckyDealMode, out float triggerChance)
    {
        luckyDealMode = ELuckyDealMode.GuidedDraw;
        triggerChance = 0f;
        if (_luckyDealBuffState.RemainingHands <= 0)
            return false;

        _luckyDealBuffState.RemainingHands--;
        luckyDealMode = _luckyDealBuffState.LuckyDealMode;
        triggerChance = _luckyDealBuffState.TriggerChance;
        if (_luckyDealBuffState.RemainingHands <= 0
            && _refreshmentRuntimeState.Status == TableRefreshmentStatus.BuffActive)
        {
            _refreshmentRuntimeState = new RefreshmentRuntimeState();
            EmitSignal(SignalName.RefreshmentStateChanged);
        }
        QueueSaveIfUsingLocalSave();
        return true;
    }

#if DEBUG
    public void ResetToStart()
    {
        EndBlindBoxLocalTestMode(force: true);
        ResetPlaytimeDropTransientState();
        Chips = DebugAllItemsStartingChips;
        TotalPlaySeconds = 0;
        PendingBlindBoxReward = null;
        _recoveredItemCounts.Clear();
        _expectedPlatformItemIncreaseCounts.Clear();
        PendingLinkTreeClaim = null;
        _pendingBlindBoxCompletionReceiptItemDefId = 0;
        _observedPlatformSequenceProgressCheckpoint = 0;
        _observedPlatformSequenceProgressSource = string.Empty;
        _blindBoxRuntimeState = new BlindBoxRuntimeState();
        _luckyDealBuffState = new LuckyDealBuffState();
        _refreshmentRuntimeState = new RefreshmentRuntimeState();
        _collectionEventRevealedItemIdsByEvent.Clear();
        _collectionEventVictoryRewardClaimedEventIds.Clear();
        _collectionEventVictoryCompletedAtUnixSecondsByEvent.Clear();
        _collectionEventFirstDogCallToActionShownEventIds.Clear();
        _collectionEventPendingFirstDogItemIdsByEvent.Clear();
        WishlistCallToActionLastShownAtUnixSeconds = 0;
        WishlistExitCallToActionSuppressed = false;
        WishlistCallToActionPageOpened = false;
        PurchaseCallToActionVisited = false;
        ClearPendingStoreVisits();
        Progression.Reset();
        EmitSignal(SignalName.ChipsChanged, Chips);
        EmitSignal(SignalName.BlindBoxStateChanged);
        EmitSignal(SignalName.RefreshmentStateChanged);
        EmitSignal(SignalName.CollectionEventStateChanged, string.Empty);
        EmitSignal(SignalName.RecoveredItemsChanged);
        QueueSaveIfUsingLocalSave();
    }
#endif

    public void SetSaveDataMode(SettingsManager.SaveDataMode mode)
    {
#if !DEBUG
        mode = SettingsManager.SaveDataMode.LocalSave;
#else
        if (BuildInfo.IsDebugDemo || BuildInfo.IsRecording)
        {
            mode = SettingsManager.SaveDataMode.LocalSave;
        }
        else if (_steamMockSimulationActive)
        {
            GD.PushWarning("[Steam Mock] Inventory source cannot change while the Mock sandbox is active.");
            return;
        }
#endif
        if (_saveDataMode == mode)
            return;

        var previousMode = _saveDataMode;

#if DEBUG
        EndBlindBoxLocalTestMode(force: true);
#endif
        FlushSave();
        _saveDataMode = mode;
#if DEBUG
        _suppressRecoveredItemsOnNextPlatformReconciliation =
            previousMode != SettingsManager.SaveDataMode.LocalSave
            && mode == SettingsManager.SaveDataMode.LocalSave;
#endif
        SettingsManager.SaveSaveDataMode(mode);
        LoadDataForCurrentMode();
        PrepareInitialRewardSequenceProgress();
        if (CanRecordPlayerProgress)
        {
            PrepareOrRecoverChipLedger();
            PlayerProgress.BackfillExternalInventory(Inventory);
        }
        EmitSignal(SignalName.ChipsChanged, Chips);
        EmitSignal(SignalName.EquipmentChanged);
        EmitSignal(SignalName.InventoryChanged);
        EmitSignal(SignalName.RefreshmentStateChanged);
        EmitSignal(SignalName.RecoveredItemsChanged);
        if (mode == SettingsManager.SaveDataMode.LocalSave)
            _platformInventoryService?.StartInventorySynchronization();
    }

#if DEBUG
    public void ResetLocalSave()
    {
        EndBlindBoxLocalTestMode(force: true);
        FlushSave();
        ResetPlaytimeDropTransientState();
        var profile = SaveManager.ResetLocalSave();
        if (_saveDataMode == SettingsManager.SaveDataMode.LocalSave)
        {
            Chips = profile.Chips;
            TotalPlaySeconds = profile.TotalPlaySeconds;
            LoadBlindBoxState(profile);
            LoadLuckyDealBuffState(profile);
            Inventory.LoadState(profile.OwnedItemCounts, profile.EquippedItemIdsByType, profile.NewItemIds, emitChanged: false);
            LoadRefreshmentState(profile);
            LoadLegacyTutorialState(profile);
            LoadRecoveredItemsState(profile);
            LoadCollectionEventState(profile);
            _loadedExistingLocalSave = false;
            _pendingFreshSaveOutfitPresetRestore = true;
            PrepareOrRecoverChipLedger();
            EmitSignal(SignalName.ChipsChanged, Chips);
            EmitSignal(SignalName.EquipmentChanged);
            EmitSignal(SignalName.InventoryChanged);
            EmitSignal(SignalName.BlindBoxStateChanged);
            EmitSignal(SignalName.RefreshmentStateChanged);
            TryAutoRestoreFirstAvailableOutfitPreset();
        }
    }

    public bool ResetDemoExperienceForDebug()
    {
        if (!BuildInfo.IsDebugDemo || _saveDataMode != SettingsManager.SaveDataMode.LocalSave)
        {
            GD.PushWarning("[DemoDebug] Demo experience reset requires the isolated Demo debug channel and local-save mode.");
            return false;
        }

        EndBlindBoxLocalTestMode(force: true, synchronizeInventory: false);
        ResetPlaytimeDropTransientState();
        var defaults = SaveManager.CreateDefaultProfile();

        Chips = defaults.Chips;
        PendingBlindBoxReward = null;
        _blindBoxRuntimeState = new BlindBoxRuntimeState();
        _pendingBlindBoxCompletionReceiptItemDefId = 0;
        _observedPlatformSequenceProgressCheckpoint = 0;
        _observedPlatformSequenceProgressSource = string.Empty;
        _recoveredItemCounts.Clear();
        _expectedPlatformItemIncreaseCounts.Clear();
        _luckyDealBuffState = new LuckyDealBuffState();
        _refreshmentRuntimeState = new RefreshmentRuntimeState();
        _collectionEventRevealedItemIdsByEvent.Clear();
        _collectionEventVictoryRewardClaimedEventIds.Clear();
        _collectionEventVictoryCompletedAtUnixSecondsByEvent.Clear();
        _collectionEventFirstDogCallToActionShownEventIds.Clear();
        _collectionEventPendingFirstDogItemIdsByEvent.Clear();
        WishlistCallToActionLastShownAtUnixSeconds = 0;
        WishlistExitCallToActionSuppressed = false;
        WishlistCallToActionPageOpened = false;
        PurchaseCallToActionVisited = false;
        ClearPendingStoreVisits();
        Inventory.LoadState(
            defaults.OwnedItemCounts,
            defaults.EquippedItemIdsByType,
            defaults.NewItemIds,
            emitChanged: false);
        EnsureDefaultTableRefreshment();
        LegacyNeedsPokerBasicsGuidance = true;
        _pendingFreshSaveOutfitPresetRestore = false;

        EmitSignal(SignalName.ChipsChanged, Chips);
        EmitSignal(SignalName.EquipmentChanged);
        EmitSignal(SignalName.InventoryChanged);
        EmitSignal(SignalName.BlindBoxStateChanged);
        EmitSignal(SignalName.RefreshmentStateChanged);
        EmitSignal(SignalName.RecoveredItemsChanged);
        EmitSignal(SignalName.CollectionEventStateChanged, string.Empty);

        _saveDirty = true;
        _saveTimer = 0.0;
        FlushSave();
        DiagnosticLog.Record("demo_debug_experience_reset", new Dictionary<string, object>
        {
            ["storage"] = _storageContext.ToString(),
            ["chips"] = Chips,
            ["initialItemCount"] = Inventory.GetOwnedItemCounts().Count,
            ["totalPlaySecondsPreserved"] = TotalPlaySeconds,
        });
        return true;
    }
#endif

    private void LoadDataForCurrentMode()
    {
        ResetPlaytimeDropTransientState();
#if !DEBUG
        var loadResult = LoadProfileWithDemoGraduationMigration();
        var profile = loadResult.Profile;
        _loadedExistingLocalSave = IsExistingSave(loadResult.Disposition);
        _pendingFreshSaveOutfitPresetRestore = !_loadedExistingLocalSave;
        Chips = profile.Chips;
        TotalPlaySeconds = profile.TotalPlaySeconds;
        LoadBlindBoxState(profile);
        LoadLuckyDealBuffState(profile);
        Inventory.LoadState(profile.OwnedItemCounts, profile.EquippedItemIdsByType, profile.NewItemIds, emitChanged: false);
        LoadRefreshmentState(profile);
        LoadLegacyTutorialState(profile);
        LoadRecoveredItemsState(profile);
        LoadCollectionEventState(profile);
        QueueSaveIfUsingLocalSave();
#else
        if (_saveDataMode == SettingsManager.SaveDataMode.LocalSave)
        {
            var loadResult = LoadProfileWithDemoGraduationMigration();
            var profile = loadResult.Profile;
            _loadedExistingLocalSave = IsExistingSave(loadResult.Disposition);
            _pendingFreshSaveOutfitPresetRestore = !_loadedExistingLocalSave;
            Chips = profile.Chips;
            TotalPlaySeconds = profile.TotalPlaySeconds;
            LoadBlindBoxState(profile);
            LoadLuckyDealBuffState(profile);
            Inventory.LoadState(profile.OwnedItemCounts, profile.EquippedItemIdsByType, profile.NewItemIds, emitChanged: false);
            LoadRefreshmentState(profile);
            LoadLegacyTutorialState(profile);
            LoadRecoveredItemsState(profile);
            LoadCollectionEventState(profile);
            QueueSaveIfUsingLocalSave();
            return;
        }

        Chips = DebugAllItemsStartingChips;
        _loadedExistingLocalSave = false;
        _pendingFreshSaveOutfitPresetRestore = false;
        TotalPlaySeconds = 0;
        PendingBlindBoxReward = null;
        _recoveredItemCounts.Clear();
        _expectedPlatformItemIncreaseCounts.Clear();
        PendingLinkTreeClaim = null;
        _pendingBlindBoxCompletionReceiptItemDefId = 0;
        _observedPlatformSequenceProgressCheckpoint = 0;
        _observedPlatformSequenceProgressSource = string.Empty;
        _blindBoxRuntimeState = new BlindBoxRuntimeState();
        _luckyDealBuffState = new LuckyDealBuffState();
        _refreshmentRuntimeState = new RefreshmentRuntimeState();
        _collectionEventRevealedItemIdsByEvent.Clear();
        LegacyNeedsPokerBasicsGuidance = false;
        Inventory.ResetToDebugAllItems(emitChanged: false);
        EnsureDefaultTableRefreshment();
        _saveDirty = false;
        _saveTimer = 0.0;
#endif
    }

    private static SaveLoadResult LoadProfileWithDemoGraduationMigration()
    {
        var result = SaveManager.LoadOrCreateDetailed();
        if (result.Profile.DemoGraduationOutfitMigrated)
        {
            // Persist both the removal and replacements together before exposing the inventory.
            // SaveManager keeps the old primary as the normal backup and re-signs the new save.
            SaveManager.Save(result.Profile);
            result.Profile.DemoGraduationOutfitMigrated = false;
            GD.Print("[DemoGraduation] Replaced the legacy combined outfit with the classic cap and champagne bottle.");
        }
        return result;
    }

    private static bool IsExistingSave(SaveLoadDisposition disposition) =>
        disposition is SaveLoadDisposition.Primary or SaveLoadDisposition.BackupRecovered;

    private void ResetPlaytimeDropTransientState()
    {
        _nextPlatformPlaytimeDropAttemptAtSeconds = 0.0;
    }

    private void OnInventoryEquipmentChanged()
    {
        EmitSignal(SignalName.EquipmentChanged);
        QueueSaveIfUsingLocalSave();
    }

    private void OnInventoryChanged()
    {
        SanitizeTableRefreshment();
        ClampRecoveredItemsToInventory();
        EmitSignal(SignalName.InventoryChanged);
        QueueSaveIfUsingLocalSave();
    }

    public IReadOnlySet<int> GetCollectionEventRevealedItemIds(string eventId)
    {
        if (string.IsNullOrWhiteSpace(eventId)
            || !_collectionEventRevealedItemIdsByEvent.TryGetValue(eventId, out var itemIds))
            return new HashSet<int>();

        return itemIds.ToHashSet();
    }

    public bool MarkCollectionEventItemsRevealed(string eventId, IEnumerable<int> itemIds)
    {
        if (string.IsNullOrWhiteSpace(eventId) || itemIds == null)
            return false;
        // Mock/local tests must advance the real reveal state machine. Save helpers
        // already suppress writes, and the sandbox restores this state on reset/exit.
        var normalizedEventId = eventId.Trim();
        if (!_collectionEventRevealedItemIdsByEvent.TryGetValue(normalizedEventId, out var revealedIds))
        {
            revealedIds = new HashSet<int>();
            _collectionEventRevealedItemIdsByEvent[normalizedEventId] = revealedIds;
        }

        var changed = false;
        foreach (var itemId in itemIds.Where(id => id > 0 && Inventory.Owns(id)))
            changed |= revealedIds.Add(itemId);
        if (!changed)
            return false;

        EmitSignal(SignalName.CollectionEventStateChanged, normalizedEventId);
        SaveImmediatelyIfUsingLocalSave();
        return true;
    }

    public bool IsCollectionEventVictoryRewardClaimed(string eventId) =>
        !string.IsNullOrWhiteSpace(eventId)
        && _collectionEventVictoryRewardClaimedEventIds.Contains(eventId.Trim());

    public long GetOrCreateCollectionEventVictoryCompletedAtUnixSeconds(string eventId)
    {
        if (string.IsNullOrWhiteSpace(eventId))
            return 0;

        var normalizedEventId = eventId.Trim();
        if (!_collectionEventVictoryRewardClaimedEventIds.Contains(normalizedEventId))
            return 0;
        if (_collectionEventVictoryCompletedAtUnixSecondsByEvent.TryGetValue(
                normalizedEventId,
                out var completedAtUnixSeconds))
            return completedAtUnixSeconds;

        completedAtUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _collectionEventVictoryCompletedAtUnixSecondsByEvent[normalizedEventId] = completedAtUnixSeconds;
        SaveImmediatelyIfUsingLocalSave();
        return completedAtUnixSeconds;
    }

    public bool TryClaimCollectionEventVictoryReward(
        string eventId,
        int rewardItemId,
        int rewardQuantity,
        int headwearItemId = 0,
        int pawAccessoryItemId = 0)
    {
        if (string.IsNullOrWhiteSpace(eventId)
            || rewardQuantity <= 0
            || LubanData.Tables.TbItem.GetOrDefault(rewardItemId) == null
            || (headwearItemId != 0 && LubanData.Tables.TbItem.GetOrDefault(headwearItemId)?.ItemType != EItemType.Headwear)
            || (pawAccessoryItemId != 0 && LubanData.Tables.TbItem.GetOrDefault(pawAccessoryItemId)?.ItemType != EItemType.PawAccessory))
            return false;

        var normalizedEventId = eventId.Trim();
        if (_collectionEventVictoryRewardClaimedEventIds.Contains(normalizedEventId))
            return false;

        // Mark claimed before inventory callbacks so reentrant UI cannot grant twice.
        _collectionEventVictoryRewardClaimedEventIds.Add(normalizedEventId);
        // The celebration page refreshes on inventory changes. Set the date now so its
        // legacy-date fallback cannot save a claimed event before both outfits arrive.
        _collectionEventVictoryCompletedAtUnixSecondsByEvent[normalizedEventId] =
            DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        AddItem(
            rewardItemId,
            rewardQuantity,
            markNew: true,
            source: PlayerProgressSource.Gameplay);
        if (headwearItemId != 0)
        {
            AddItem(headwearItemId, 1, markNew: true, source: PlayerProgressSource.Gameplay);
            Inventory.Equip(headwearItemId, acknowledgeNew: false);
        }
        if (pawAccessoryItemId != 0)
        {
            AddItem(pawAccessoryItemId, 1, markNew: true, source: PlayerProgressSource.Gameplay);
            // Graduation is an intentional outfit change, including duplicates and when
            // the general auto-equip preference is disabled. Preserve unread New markers.
            Inventory.Equip(pawAccessoryItemId, acknowledgeNew: false);
        }
        EmitSignal(SignalName.CollectionEventStateChanged, normalizedEventId);
        SaveImmediatelyIfUsingLocalSave();
        return true;
    }

    public int GetPendingCollectionEventFirstDogItemId(string eventId)
    {
        if (string.IsNullOrWhiteSpace(eventId))
            return 0;
        return _collectionEventPendingFirstDogItemIdsByEvent.GetValueOrDefault(eventId.Trim());
    }

    public bool TryQueueCollectionEventFirstDogCallToAction(string eventId, int itemId)
    {
        if (string.IsNullOrWhiteSpace(eventId)
            || itemId <= 0
            || !Inventory.Owns(itemId))
            return false;

        var normalizedEventId = eventId.Trim();
        if (_collectionEventFirstDogCallToActionShownEventIds.Contains(normalizedEventId)
            || _collectionEventPendingFirstDogItemIdsByEvent.ContainsKey(normalizedEventId))
            return false;

        _collectionEventPendingFirstDogItemIdsByEvent[normalizedEventId] = itemId;
        EmitSignal(SignalName.CollectionEventStateChanged, normalizedEventId);
        SaveImmediatelyIfUsingLocalSave();
        return true;
    }

    public bool MarkCollectionEventFirstDogCallToActionShown(string eventId)
    {
        if (string.IsNullOrWhiteSpace(eventId))
            return false;

        var normalizedEventId = eventId.Trim();
        var changed = _collectionEventFirstDogCallToActionShownEventIds.Add(normalizedEventId);
        changed |= _collectionEventPendingFirstDogItemIdsByEvent.Remove(normalizedEventId);
        if (!changed)
            return false;

        EmitSignal(SignalName.CollectionEventStateChanged, normalizedEventId);
        SaveImmediatelyIfUsingLocalSave();
        return true;
    }

    public bool IsWishlistCallToActionCooldownReady(int cooldownSeconds)
    {
        if (WishlistCallToActionLastShownAtUnixSeconds <= 0)
            return true;

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return now - WishlistCallToActionLastShownAtUnixSeconds >= Math.Max(0, cooldownSeconds);
    }

    public void MarkWishlistCallToActionShown()
    {
        WishlistCallToActionLastShownAtUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    public void SetWishlistExitCallToActionSuppressed(bool suppressed)
    {
        if (WishlistExitCallToActionSuppressed == suppressed)
            return;

        WishlistExitCallToActionSuppressed = suppressed;
        SaveImmediatelyIfUsingLocalSave();
    }

    public void SetWishlistCallToActionPageOpened(bool opened)
    {
        if (WishlistCallToActionPageOpened == opened)
            return;

        WishlistCallToActionPageOpened = opened;
        SaveImmediatelyIfUsingLocalSave();
    }

    public void BeginStoreVisit(StoreCallToActionPurpose purpose, Error openResult)
    {
        // Like LinkTree: opening alone is not a visit; wait for an external click.
        if (openResult != Error.Ok)
            return;
        if (purpose == StoreCallToActionPurpose.Purchase)
            _purchaseVisitAwaitingExternalClick = !PurchaseCallToActionVisited;
        else
            _wishlistVisitAwaitingExternalClick = !WishlistCallToActionPageOpened;
    }

    public void CompleteStoreVisitsAfterExternalClick()
    {
        var wishlist = _wishlistVisitAwaitingExternalClick;
        var purchase = _purchaseVisitAwaitingExternalClick;
        ClearPendingStoreVisits();
        if (wishlist)
            SetWishlistCallToActionPageOpened(true);
        if (purchase)
            SetPurchaseCallToActionVisited(true);
    }

    public void ClearPendingStoreVisits()
    {
        _wishlistVisitAwaitingExternalClick = false;
        _purchaseVisitAwaitingExternalClick = false;
    }

    public void SetPurchaseCallToActionVisited(bool visited)
    {
        _purchaseVisitAwaitingExternalClick = false;
        if (PurchaseCallToActionVisited == visited)
            return;
        PurchaseCallToActionVisited = visited;
        SaveImmediatelyIfUsingLocalSave();
    }

    private void ClampRecoveredItemsToInventory()
    {
        var changed = false;
        foreach (var itemId in _recoveredItemCounts.Keys.ToArray())
        {
            var recoveredCount = Math.Min(
                _recoveredItemCounts[itemId],
                Inventory.GetCount(itemId));
            if (!ItemAvailability.IsVisibleInBag(LubanData.Tables.TbItem.GetOrDefault(itemId)))
                recoveredCount = 0;
            if (recoveredCount == _recoveredItemCounts[itemId])
                continue;

            changed = true;
            if (recoveredCount > 0)
                _recoveredItemCounts[itemId] = recoveredCount;
            else
                _recoveredItemCounts.Remove(itemId);
        }

        if (changed)
            EmitSignal(SignalName.RecoveredItemsChanged);
    }

    private void QueueSaveIfUsingLocalSave()
    {
#if DEBUG
        if (_blindBoxLocalTestMode)
            return;
#endif
        if (_saveDataMode != SettingsManager.SaveDataMode.LocalSave)
            return;

        _saveDirty = true;
        _saveTimer = SaveDebounceSeconds;
    }

    private bool CanRecordPlayerProgress
    {
        get
        {
#if DEBUG
            return !BuildInfo.IsDebugDemo
                   && _saveDataMode == SettingsManager.SaveDataMode.LocalSave;
#else
            return true;
#endif
        }
    }

    public void SaveImmediatelyIfUsingLocalSave()
    {
        QueueSaveIfUsingLocalSave();
        FlushSave();
    }

    private void FlushSave()
    {
#if DEBUG
        if (_blindBoxLocalTestMode)
            return;
#endif
        if (_accountStorageFrozen || !_saveDirty || _saveDataMode != SettingsManager.SaveDataMode.LocalSave)
            return;

        SaveManager.Save(new SaveProfile
        {
            Chips = Chips,
            TotalPlaySeconds = TotalPlaySeconds,
            OwnedItemIds = Inventory.GetOwnedIds().ToList(),
            OwnedItemCounts = Inventory.GetOwnedItemCounts(),
            EquippedItemIdsByType = Inventory.GetEquippedIdsByTypeName(),
            NewItemIds = Inventory.GetNewItemIds().ToList(),
            RecoveredItemCounts = _recoveredItemCounts.Count == 0
                ? null
                : new Dictionary<int, int>(_recoveredItemCounts),
            ExpectedPlatformItemIncreaseCounts = _expectedPlatformItemIncreaseCounts.Count == 0
                ? null
                : new Dictionary<int, int>(_expectedPlatformItemIncreaseCounts),
            AppliedLinkTreeRewardIds = _appliedLinkTreeRewardIds.OrderBy(id => id).ToList(),
            CollectionEventRevealedItemIdsByEvent = _collectionEventRevealedItemIdsByEvent.Count == 0
                ? null
                : _collectionEventRevealedItemIdsByEvent
                    .Where(pair => pair.Value.Count > 0)
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value.OrderBy(id => id).ToList(),
                        StringComparer.Ordinal),
            CollectionEventVictoryRewardClaimedEventIds =
                _collectionEventVictoryRewardClaimedEventIds.Count == 0
                    ? null
                    : _collectionEventVictoryRewardClaimedEventIds
                        .OrderBy(eventId => eventId, StringComparer.Ordinal)
                        .ToList(),
            CollectionEventVictoryCompletedAtUnixSecondsByEvent =
                _collectionEventVictoryCompletedAtUnixSecondsByEvent.Count == 0
                    ? null
                    : _collectionEventVictoryCompletedAtUnixSecondsByEvent
                        .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
            CollectionEventFirstDogCallToActionShownEventIds =
                _collectionEventFirstDogCallToActionShownEventIds.Count == 0
                    ? null
                    : _collectionEventFirstDogCallToActionShownEventIds
                        .OrderBy(eventId => eventId, StringComparer.Ordinal)
                        .ToList(),
            CollectionEventPendingFirstDogItemIdsByEvent =
                _collectionEventPendingFirstDogItemIdsByEvent.Count == 0
                    ? null
                    : _collectionEventPendingFirstDogItemIdsByEvent
                        .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
            WishlistExitCallToActionSuppressed = WishlistExitCallToActionSuppressed,
            WishlistCallToActionPageOpened = WishlistCallToActionPageOpened,
            PurchaseCallToActionVisited = PurchaseCallToActionVisited,
            LinkTreeRewardLedgerInitialized = LinkTreeRewardLedgerInitialized,
            BlindBoxRuntimeState = _blindBoxRuntimeState,
            PendingBlindBoxReward = PendingBlindBoxReward,
            PendingLinkTreeClaim = PendingLinkTreeClaim,
            PendingBlindBoxCompletionReceiptItemDefId =
                _pendingBlindBoxCompletionReceiptItemDefId,
            LuckyDealBuffState = _luckyDealBuffState,
            RefreshmentRuntimeState = _refreshmentRuntimeState,
            NeedsPokerBasicsGuidance = LegacyNeedsPokerBasicsGuidance,
            HasEnteredPokerMode = HasEnteredPokerMode,
            HasOpenedDesktopMenu = HasOpenedDesktopMenu,
        });
        _saveDirty = false;
        _profileAutosaveTimer = ProfileAutosaveSeconds;
    }

    private void LoadBlindBoxState(SaveProfile profile)
    {
        _blindBoxRuntimeState = profile.BlindBoxRuntimeState ?? new BlindBoxRuntimeState();
        var previousSequenceIndex = _blindBoxRuntimeState.SequenceIndex;
        var previousProgressCheckpoint = _blindBoxRuntimeState.SequenceProgressCheckpoint;
        var progressWasInitialized = _blindBoxRuntimeState.SequenceProgressInitialized;
        _blindBoxService.NormalizeSequenceProgress(_blindBoxRuntimeState);
        if (!progressWasInitialized
            && (previousSequenceIndex > 0 || previousProgressCheckpoint > 0))
        {
            DiagnosticLog.Record("blindbox_sequence_progress_local_migrated", new Dictionary<string, object>
            {
                ["previousSequenceIndex"] = previousSequenceIndex,
                ["previousProgressCheckpoint"] = previousProgressCheckpoint,
                ["progressCheckpoint"] = _blindBoxRuntimeState.SequenceProgressCheckpoint,
                ["sequenceIndex"] = _blindBoxRuntimeState.SequenceIndex,
            });
        }
        PendingBlindBoxReward = profile.PendingBlindBoxReward;
        PendingLinkTreeClaim = profile.PendingLinkTreeClaim;
        _pendingBlindBoxCompletionReceiptItemDefId =
            profile.PendingBlindBoxCompletionReceiptItemDefId;
        _observedPlatformSequenceProgressCheckpoint = 0;
        _observedPlatformSequenceProgressSource = string.Empty;
        _appliedLinkTreeRewardIds.Clear();
        foreach (var linkTreeId in profile.AppliedLinkTreeRewardIds ?? [])
            _appliedLinkTreeRewardIds.Add(linkTreeId);
        LinkTreeRewardLedgerInitialized = profile.LinkTreeRewardLedgerInitialized ?? true;
    }

    private void LoadRecoveredItemsState(SaveProfile profile)
    {
        _expectedPlatformItemIncreaseCounts =
            (profile.ExpectedPlatformItemIncreaseCounts ?? new Dictionary<int, int>())
            .Where(pair => pair.Value > 0 && LubanData.Tables.TbItem.GetOrDefault(pair.Key) != null)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        _recoveredItemCounts = (profile.RecoveredItemCounts ?? new Dictionary<int, int>())
            .Where(pair => pair.Value > 0 && Inventory.GetCount(pair.Key) > 0)
            .ToDictionary(
                pair => pair.Key,
                pair => Math.Min(pair.Value, Inventory.GetCount(pair.Key)));

        ReconcileLegacyDeferredReward();
        RecoverUnopenedRewardsOnStartup();
        if (PendingBlindBoxReward != null)
        {
            // A reveal is presentation only. On a later process launch, settle the selected
            // reward once and let the wardrobe recovery notice replace fragile step-by-step
            // animation restoration across devices and client versions.
            CompletePendingBlindBoxReward(recoveredFromInterruptedReveal: true);
            return;
        }

        if (_recoveredItemCounts.Count > 0)
            EmitSignal(SignalName.RecoveredItemsChanged);
    }

    private void LoadCollectionEventState(SaveProfile profile)
    {
        _collectionEventRevealedItemIdsByEvent.Clear();
        foreach (var (eventId, itemIds) in profile.CollectionEventRevealedItemIdsByEvent
                     ?? new Dictionary<string, List<int>>())
        {
            if (string.IsNullOrWhiteSpace(eventId) || itemIds == null)
                continue;

            _collectionEventRevealedItemIdsByEvent[eventId] = itemIds
                .Where(id => id > 0)
                .ToHashSet();
        }

        _collectionEventVictoryRewardClaimedEventIds.Clear();
        foreach (var eventId in profile.CollectionEventVictoryRewardClaimedEventIds ?? [])
            _collectionEventVictoryRewardClaimedEventIds.Add(eventId);

        _collectionEventVictoryCompletedAtUnixSecondsByEvent.Clear();
        foreach (var (eventId, completedAtUnixSeconds) in
                 profile.CollectionEventVictoryCompletedAtUnixSecondsByEvent
                 ?? new Dictionary<string, long>())
            _collectionEventVictoryCompletedAtUnixSecondsByEvent[eventId] = completedAtUnixSeconds;

        _collectionEventFirstDogCallToActionShownEventIds.Clear();
        foreach (var eventId in profile.CollectionEventFirstDogCallToActionShownEventIds ?? [])
            _collectionEventFirstDogCallToActionShownEventIds.Add(eventId);

        _collectionEventPendingFirstDogItemIdsByEvent.Clear();
        foreach (var (eventId, itemId) in profile.CollectionEventPendingFirstDogItemIdsByEvent
                     ?? new Dictionary<string, int>())
            _collectionEventPendingFirstDogItemIdsByEvent[eventId] = itemId;

        // The shared CTA cooldown is intentionally session-only. The legacy profile
        // field remains in SaveProfile/SaveIntegrity so existing signed saves still load.
        WishlistCallToActionLastShownAtUnixSeconds = 0;
        WishlistExitCallToActionSuppressed = profile.WishlistExitCallToActionSuppressed;
        WishlistCallToActionPageOpened = profile.WishlistCallToActionPageOpened;
        PurchaseCallToActionVisited = profile.PurchaseCallToActionVisited;
        ClearPendingStoreVisits();
    }

    private void LoadLuckyDealBuffState(SaveProfile profile)
    {
        _luckyDealBuffState = profile.LuckyDealBuffState ?? new LuckyDealBuffState();
    }

    private void LoadRefreshmentState(SaveProfile profile)
    {
        _refreshmentRuntimeState = profile.RefreshmentRuntimeState ?? new RefreshmentRuntimeState();
        SanitizeTableRefreshment();
        EnsureDefaultTableRefreshment();
    }

    private void LoadLegacyTutorialState(SaveProfile profile)
    {
        LegacyNeedsPokerBasicsGuidance = profile.NeedsPokerBasicsGuidance;
        HasEnteredPokerMode = profile.HasEnteredPokerMode;
        HasOpenedDesktopMenu = profile.HasOpenedDesktopMenu;
    }

    private void EnsureDefaultTableRefreshment()
    {
        if (_refreshmentRuntimeState.Status != TableRefreshmentStatus.Empty
            || _luckyDealBuffState.RemainingHands > 0)
            return;

        var item = Inventory.GetOwnedOfType(EItemType.Refreshment)
            .FirstOrDefault(item => TryGetUsableRefreshmentConfig(item.Id, out _));
        if (item == null)
            return;

        _refreshmentRuntimeState = new RefreshmentRuntimeState
        {
            CurrentItemId = item.Id,
            Status = TableRefreshmentStatus.ReadyToUse,
        };
    }

    private static RefreshmentRuntimeState CloneRefreshmentRuntimeState(RefreshmentRuntimeState state)
    {
        return new RefreshmentRuntimeState
        {
            CurrentItemId = state.CurrentItemId,
            Status = state.Status,
            BuffSourceItemId = state.BuffSourceItemId,
            BuffTotalHands = state.BuffTotalHands,
        };
    }

    private static void ValidateRefreshmentConfigs()
    {
        foreach (var config in LubanData.Tables.TbRefreshmentConfig.DataList)
            _ = TryGetUsableRefreshmentConfig(config.ItemId, out _, logError: true);

        foreach (var item in LubanData.Tables.TbItem.DataList.Where(item => item.ItemType == EItemType.Refreshment))
        {
            if (LubanData.Tables.TbRefreshmentConfig.GetOrDefault(item.Id) == null)
                GD.PushError($"[RefreshmentConfig] Missing config for Refreshment item {item.Id} ({item.Name}).");
        }
    }

    private static bool TryGetUsableRefreshmentConfig(
        int itemId,
        out RefreshmentConfig config,
        bool logError = false)
    {
        config = LubanData.Tables.TbRefreshmentConfig.GetOrDefault(itemId);
        string error = null;
        if (config == null)
            error = "config is missing";
        else if (config.ItemId_Ref?.ItemType != EItemType.Refreshment)
            error = "referenced Item is not Refreshment";
        else if (config.DurationHands is < 1 or > 99)
            error = $"DurationHands {config.DurationHands} is outside 1-99";
        else if (config.LuckyDealTriggerChance is < 0f or > 1f)
            error = $"LuckyDealTriggerChance {config.LuckyDealTriggerChance} is outside 0-1";
        else if (config.LuckyDealMode != ELuckyDealMode.GuidedDraw)
            error = $"LuckyDealMode '{config.LuckyDealMode}' is not implemented";

        if (error == null)
            return true;

        if (logError)
            GD.PushError($"[RefreshmentConfig] Item {itemId}: {error}.");
        return false;
    }
}
