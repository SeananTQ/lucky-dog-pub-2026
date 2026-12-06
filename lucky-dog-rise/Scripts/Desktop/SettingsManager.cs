using Godot;

namespace LuckyDogRise;

public static class SettingsManager
{
    private const string Path = "user://settings.cfg";
    private const string SectionAudio = "audio";
    private const string SectionSystem = "system";
    private const string SectionDisplay = "display";
    private const string SectionLocalization = "localization";
#if DEBUG
    private const string SectionDebug = "debug";
    // Use a new key because older builds consumed the one-shot value by writing
    // false. Debug now defaults to showing the launcher until explicitly disabled.
    private const string KeyShowDeveloperLauncherOnStartup = "show_developer_launcher_on_startup";
    private const string KeyMischiefPokerEntry = "mischief_poker_entry";
    private static bool? _mischiefPokerEntry;
    private const string KeyReplayFirstUseGuidanceOnStartup = "replay_first_use_guidance_on_startup";
    private const string KeyRepeatPokerWelcomeOnStartup = "repeat_poker_welcome_on_startup";
    private const string KeyRepeatPokerQuickBarDiscoveryOnStartup = "repeat_poker_quick_bar_discovery_on_startup";
#endif
    private const string KeyAudioEnabled = "enabled";
    private const string KeySfxVolume = "sfx_volume";
    private const string KeyBgmVolume = "bgm_volume";
    private const string KeyPlayBgmInDesktop = "play_bgm_in_desktop";
    private const string KeyAlwaysOnTop = "always_on_top";
    private const string KeyTaskbarIcon = "taskbar_icon";
    private const string KeyAutoHidePanel = "auto_hide_panel";
    private const string KeyDesktopTongueImmediateMode = "desktop_tongue_immediate_mode";
    private const string KeyShowOverFullscreenApps = "show_over_fullscreen_apps";
    private const string KeyEnhancedTopmostMode = "enhanced_topmost_mode";
    private const string KeyAlwaysShowBlindBoxBubble = "always_show_blind_box_bubble";
    private const string KeyQuickStartAfterWin = "quick_start_after_win";
    private const string KeyAutoEquipNewOutfits = "auto_equip_new_outfits";
    private const string KeySnapToWindowsTaskbar = "snap_to_windows_taskbar";
    private const string KeyStreamerSafeMode = "streamer_safe_mode";
    private const string KeySaveDataMode = "save_data_mode";
    private const string KeyDisplayMode = "mode";
    private const string KeyPokerFrameRate = "poker_frame_rate";
    private const string LegacyKeyFrameRateLimit = "frame_rate_limit";
    private const string KeyVsyncEnabled = "vsync_enabled";
    private const string KeyCenterCounterOnTaskbar = "center_counter_on_taskbar";
    private const string LegacyKeyDesktopPetScaleStep = "desktop_pet_scale_step";
    private const string KeyDesktopPetScaleStep = "desktop_pet_scale_step_v2";
    private const string KeyOtherUiScaleStep = "other_ui_scale_step";
    private const string KeyAutoHideCounter = "auto_hide_counter";
    private const string KeyProactiveInteractionHints = "proactive_interaction_hints";
    private const string LegacyKeyAvoidObscuringDogEyes = "avoid_obscuring_dog_eyes";
    private const string KeyRightClickQuickModeSwitch = "right_click_quick_mode_switch";
    private const string KeyPreventAccidentalDrag = "prevent_accidental_drag";
    private const string KeyLocale = "locale";
#if !DEMO_BUILD && !RECORDING_BUILD
    private const string KeyRoomCodeHidden = "room_code_hidden";
#if DEBUG
    public static event System.Action<bool> MischiefPokerAutoChatChanged;
#else
    public static event System.Action<bool> MischiefPokerAutoChatChanged { add { } remove { } }
#endif

    public static bool LoadMischiefPokerAutoChat()
    {
#if DEBUG
        if (BuildCapabilities.CanConfigureMischiefPoker)
        {
            var config = Load();
            // Preserve the developer's old preference only in the Dev environment.
            return (bool)config.GetValue(SectionDebug, "mischief_poker_auto_chat",
                config.GetValue(SectionSystem, "auto_chat", true));
        }
#endif
        // Invited retail players always start with auto chat enabled.
        return true;
    }

    public static void SaveMischiefPokerAutoChat(bool enabled)
    {
#if DEBUG
        if (!BuildCapabilities.CanConfigureMischiefPoker) return;
        var config = Load();
        config.SetValue(SectionDebug, "mischief_poker_auto_chat", enabled);
        config.Save(Path);
        MischiefPokerAutoChatChanged?.Invoke(enabled);
#endif
    }
#endif
    public enum DisplayMode
    {
        Clock = 0,
        Chips = 1,
        Hidden = 2,
        Nickname = 3
    }

    public enum SaveDataMode
    {
        DebugAllItems = 0,
        LocalSave = 1
    }

    // === 音频 ===
    public static bool LoadAudioEnabled()
    {
        var config = Load();
        return (bool)config.GetValue(SectionAudio, KeyAudioEnabled, true);
    }

    public static void SaveAudioEnabled(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionAudio, KeyAudioEnabled, enabled);
        config.Save(Path);
    }

    public static float LoadSfxVolume() => LoadAudioVolume(KeySfxVolume, 0.5f, 1f);

    public static float LoadBgmVolume() => LoadAudioVolume(KeyBgmVolume, 0.5f, 0.7f);

    public static void SaveSfxVolume(float volume) => SaveAudioVolume(KeySfxVolume, volume);

    public static void SaveBgmVolume(float volume) => SaveAudioVolume(KeyBgmVolume, volume);

    public static bool LoadPlayBgmInDesktop()
    {
        var config = Load();
        return (bool)config.GetValue(SectionAudio, KeyPlayBgmInDesktop, false);
    }

    public static void SavePlayBgmInDesktop(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionAudio, KeyPlayBgmInDesktop, enabled);
        config.Save(Path);
    }

    private static float LoadAudioVolume(string key, float newUserDefault, float legacyEnabledVolume)
    {
        var config = Load();
        if (config.HasSectionKey(SectionAudio, key))
            return Mathf.Clamp((float)config.GetValue(SectionAudio, key, newUserDefault), 0f, 1f);

        // 旧版只有一个总开关；新用户则采用独立音量的默认值。
        var volume = config.HasSectionKey(SectionAudio, KeyAudioEnabled)
            ? (bool)config.GetValue(SectionAudio, KeyAudioEnabled, true) ? legacyEnabledVolume : 0f
            : newUserDefault;
        config.SetValue(SectionAudio, key, volume);
        config.Save(Path);
        return volume;
    }

    private static void SaveAudioVolume(string key, float volume)
    {
        var config = Load();
        config.SetValue(SectionAudio, key, Mathf.Clamp(volume, 0f, 1f));
        config.Save(Path);
    }

    // === 系统 ===
    public static bool LoadAlwaysOnTop()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyAlwaysOnTop, true);
    }

    public static void SaveAlwaysOnTop(bool on)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyAlwaysOnTop, on);
        config.Save(Path);
    }

    public static bool LoadTaskbarIcon()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyTaskbarIcon, false);
    }

    public static void SaveTaskbarIcon(bool show)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyTaskbarIcon, show);
        config.Save(Path);
    }

    public static bool LoadAutoHidePanel()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyAutoHidePanel, true);
    }

    public static void SaveAutoHidePanel(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyAutoHidePanel, enabled);
        config.Save(Path);
    }

    public static bool LoadDesktopTongueImmediateMode()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyDesktopTongueImmediateMode, false);
    }

    public static void SaveDesktopTongueImmediateMode(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyDesktopTongueImmediateMode, enabled);
        config.Save(Path);
    }

    public static bool LoadAlwaysShowBlindBoxBubble()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyAlwaysShowBlindBoxBubble, true);
    }

    public static void SaveAlwaysShowBlindBoxBubble(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyAlwaysShowBlindBoxBubble, enabled);
        config.Save(Path);
    }

    public static bool LoadShowOverFullscreenApps()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyShowOverFullscreenApps, true);
    }

    public static void SaveShowOverFullscreenApps(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyShowOverFullscreenApps, enabled);
        config.Save(Path);
    }

    public static bool LoadEnhancedTopmostMode()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyEnhancedTopmostMode, true);
    }

    public static void SaveEnhancedTopmostMode(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyEnhancedTopmostMode, enabled);
        config.Save(Path);
    }

    public static bool LoadQuickStartAfterWin()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyQuickStartAfterWin, false);
    }

    public static void SaveQuickStartAfterWin(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyQuickStartAfterWin, enabled);
        config.Save(Path);
    }

    public static bool LoadAutoEquipNewOutfits()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyAutoEquipNewOutfits, true);
    }

    public static void SaveAutoEquipNewOutfits(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyAutoEquipNewOutfits, enabled);
        config.Save(Path);
    }

    public static bool LoadSnapToWindowsTaskbar()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeySnapToWindowsTaskbar, true);
    }

    public static void SaveSnapToWindowsTaskbar(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeySnapToWindowsTaskbar, enabled);
        config.Save(Path);
    }

    public static bool LoadStreamerSafeMode()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyStreamerSafeMode, false);
    }

    public static void SaveStreamerSafeMode(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyStreamerSafeMode, enabled);
        config.Save(Path);
    }

    public static SaveDataMode LoadSaveDataMode()
    {
#if !DEBUG
        return SaveDataMode.LocalSave;
#else
        var config = Load();
        return (SaveDataMode)(int)config.GetValue(SectionSystem, KeySaveDataMode, (int)SaveDataMode.DebugAllItems);
#endif
    }

    public static void SaveSaveDataMode(SaveDataMode mode)
    {
#if !DEBUG
        mode = SaveDataMode.LocalSave;
#endif
        var config = Load();
        config.SetValue(SectionSystem, KeySaveDataMode, (int)mode);
        config.Save(Path);
    }

    // === 显示模式 ===
    public static DisplayMode CurrentDisplayMode { get; private set; } = DisplayMode.Chips;

    public static DisplayMode LoadDisplayMode()
    {
        var config = Load();
        CurrentDisplayMode = (DisplayMode)(int)config.GetValue(SectionDisplay, KeyDisplayMode, (int)DisplayMode.Chips);
        return CurrentDisplayMode;
    }

    public static void SaveDisplayMode(DisplayMode mode)
    {
        CurrentDisplayMode = mode;
        var config = Load();
        config.SetValue(SectionDisplay, KeyDisplayMode, (int)mode);
        config.Save(Path);
    }

    public static int LoadPokerFrameRate()
    {
        var config = Load();
        var value = config.HasSectionKey(SectionDisplay, KeyPokerFrameRate)
            ? (int)config.GetValue(SectionDisplay, KeyPokerFrameRate, 60)
            : (int)config.GetValue(SectionDisplay, LegacyKeyFrameRateLimit, 60);
        return value is 60 or 30 or 20 or 15 ? value : 60;
    }

    public static void SavePokerFrameRate(int frameRate)
    {
        var value = frameRate is 60 or 30 or 20 or 15 ? frameRate : 60;
        var config = Load();
        config.SetValue(SectionDisplay, KeyPokerFrameRate, value);
        config.Save(Path);
        PokerFrameRateChanged?.Invoke(value);
    }

    public static event System.Action<int> PokerFrameRateChanged;

    public static bool LoadVsyncEnabled()
    {
        var config = Load();
        return (bool)config.GetValue(SectionDisplay, KeyVsyncEnabled, false);
    }

    public static void SaveVsyncEnabled(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionDisplay, KeyVsyncEnabled, enabled);
        config.Save(Path);
        ApplyVsync(enabled);
    }

    public static void ApplyDisplayPerformanceSettings()
    {
        // 窗口、输入和系统 UI 始终保持 60 FPS；低帧率选项只控制扑克 SubViewport 的重绘频率。
        Engine.MaxFps = 60;
        ApplyVsync(LoadVsyncEnabled());
    }

    private static void ApplyVsync(bool enabled)
    {
        DisplayServer.WindowSetVsyncMode(enabled
            ? DisplayServer.VSyncMode.Enabled
            : DisplayServer.VSyncMode.Disabled);
    }

    public static bool LoadCenterCounterOnTaskbar()
    {
        var config = Load();
        return (bool)config.GetValue(SectionDisplay, KeyCenterCounterOnTaskbar, false);
    }

    public static bool LoadAutoHideCounter()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyAutoHideCounter, false);
    }

    public static void SaveAutoHideCounter(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyAutoHideCounter, enabled);
        config.Save(Path);
        AutoHideCounterChanged?.Invoke(enabled);
    }

    public static event System.Action<bool> AutoHideCounterChanged;

    // === 扑克 ===
    public static bool LoadProactiveInteractionHints()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyProactiveInteractionHints, true);
    }

    public static void SaveProactiveInteractionHints(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyProactiveInteractionHints, enabled);
        config.Save(Path);
        ProactiveInteractionHintsChanged?.Invoke(enabled);
    }

    public static event System.Action<bool> ProactiveInteractionHintsChanged;

    public const int DesktopPetScaleStepMin = 0;
    public const int DesktopPetScaleStepMax = 5;
    public const int DefaultDesktopPetScaleStep = 2;
    private static readonly float[] DesktopPetScaleFactors = [0.5f, 0.75f, 1f, 2f, 3f, 4f];
    public const int OtherUiScaleStepMin = 0;
    public const int OtherUiScaleStepMax = 4;
    public const int DefaultOtherUiScaleStep = 1;
    private static readonly float[] OtherUiScaleFactors = [0.75f, 1f, 1.25f, 1.5f, 2f];


    public static bool LoadRightClickQuickModeSwitch()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyRightClickQuickModeSwitch, true);
    }

    public static void SaveRightClickQuickModeSwitch(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyRightClickQuickModeSwitch, enabled);
        config.Save(Path);
    }

    public static bool LoadPreventAccidentalDrag()
    {
        var config = Load();
        return (bool)config.GetValue(SectionSystem, KeyPreventAccidentalDrag, false);
    }

    public static void SavePreventAccidentalDrag(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionSystem, KeyPreventAccidentalDrag, enabled);
        config.Save(Path);
    }

    public static void SaveCenterCounterOnTaskbar(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionDisplay, KeyCenterCounterOnTaskbar, enabled);
        config.Save(Path);
    }

    public static int LoadDesktopPetScaleStep()
    {
        var config = Load();
        if (!config.HasSectionKey(SectionDisplay, KeyDesktopPetScaleStep))
        {
            var legacyValue = config.GetValue(
                SectionDisplay,
                LegacyKeyDesktopPetScaleStep,
                -1);
            if (legacyValue.VariantType != Variant.Type.Int)
                return DefaultDesktopPetScaleStep;

            var legacyStep = (int)legacyValue;
            if (legacyStep is < 0 or > 4)
                return DefaultDesktopPetScaleStep;

            // v1 used [0.5, 1, 2, 3, 4]. Keep the selected factor after
            // inserting 0.75 between 0.5 and 1 in the v2 scale list.
            var migratedStep = legacyStep == 0 ? 0 : legacyStep + 1;
            config.SetValue(SectionDisplay, KeyDesktopPetScaleStep, migratedStep);
            config.Save(Path);
            return migratedStep;
        }

        var value = config.GetValue(
            SectionDisplay,
            KeyDesktopPetScaleStep,
            DefaultDesktopPetScaleStep);
        if (value.VariantType != Variant.Type.Int)
            return DefaultDesktopPetScaleStep;

        var step = (int)value;
        return step is >= DesktopPetScaleStepMin and <= DesktopPetScaleStepMax
            ? step
            : DefaultDesktopPetScaleStep;
    }

    public static void SaveDesktopPetScaleStep(int step)
    {
        var config = Load();
        config.SetValue(
            SectionDisplay,
            KeyDesktopPetScaleStep,
            Mathf.Clamp(step, DesktopPetScaleStepMin, DesktopPetScaleStepMax));
        config.Save(Path);
    }

    public static float GetDesktopPetScaleFactor(int step) =>
        DesktopPetScaleFactors[Mathf.Clamp(step, DesktopPetScaleStepMin, DesktopPetScaleStepMax)];

    public static int LoadOtherUiScaleStep()
    {
        var config = Load();
        var value = config.GetValue(
            SectionDisplay,
            KeyOtherUiScaleStep,
            DefaultOtherUiScaleStep);
        if (value.VariantType != Variant.Type.Int)
            return DefaultOtherUiScaleStep;

        var step = (int)value;
        return step is >= OtherUiScaleStepMin and <= OtherUiScaleStepMax
            ? step
            : DefaultOtherUiScaleStep;
    }

    public static void SaveOtherUiScaleStep(int step)
    {
        var config = Load();
        config.SetValue(
            SectionDisplay,
            KeyOtherUiScaleStep,
            Mathf.Clamp(step, OtherUiScaleStepMin, OtherUiScaleStepMax));
        config.Save(Path);
    }

    public static float GetOtherUiScaleFactor(int step) =>
        OtherUiScaleFactors[Mathf.Clamp(step, OtherUiScaleStepMin, OtherUiScaleStepMax)];

#if !DEMO_BUILD && !RECORDING_BUILD
    public static Rooms.RoomDisplayMode LoadRoomDisplayMode()
    {
        string value = (string)Load().GetValue(SectionDisplay, "room_display_mode", "full_screen_free");
        return value == "half_screen_compact" ? Rooms.RoomDisplayMode.HalfScreenCompact
            : Rooms.RoomDisplayMode.FullScreenFree;
    }

    public static void SaveRoomDisplayMode(Rooms.RoomDisplayMode mode)
    {
        var config = Load();
        config.SetValue(SectionDisplay, "room_display_mode", mode == Rooms.RoomDisplayMode.HalfScreenCompact
            ? "half_screen_compact" : "full_screen_free");
        config.Save(Path);
    }

    public static bool LoadRoomCodeHidden()
    {
        var config = Load();
        return (bool)config.GetValue(SectionDisplay, KeyRoomCodeHidden, false);
    }

    public static void SaveRoomCodeHidden(bool hidden)
    {
        var config = Load();
        config.SetValue(SectionDisplay, KeyRoomCodeHidden, hidden);
        config.Save(Path);
    }
#endif

    public static string LoadLocale()
    {
        var config = Load();
        return (string)config.GetValue(SectionLocalization, KeyLocale, L10n.SystemLocale);
    }

    public static void SaveLocale(string locale)
    {
        var config = Load();
        config.SetValue(SectionLocalization, KeyLocale, locale);
        config.Save(Path);
    }

#if DEBUG
    public static bool LoadShowDeveloperLauncherOnStartup()
    {
        var config = Load();
        return (bool)config.GetValue(SectionDebug, KeyShowDeveloperLauncherOnStartup, true);
    }

    public static bool LoadMischiefPokerEntry()
        => _mischiefPokerEntryForChecks ?? (_mischiefPokerEntry ??= (bool)Load().GetValue(SectionDebug, KeyMischiefPokerEntry, false));

    // Main-scene checks must not write the developer's actual preference.
    private static bool? _mischiefPokerEntryForChecks;
    internal static bool? MischiefPokerEntryForChecks
    {
        get => _mischiefPokerEntryForChecks;
        set { _mischiefPokerEntryForChecks = value; MischiefPokerEntryChanged?.Invoke(); }
    }

    public static void SaveMischiefPokerEntry(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionDebug, KeyMischiefPokerEntry, enabled);
        config.Save(Path);
        _mischiefPokerEntry = enabled;
        MischiefPokerEntryChanged?.Invoke();
    }

    public static void SaveShowDeveloperLauncherOnStartup(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionDebug, KeyShowDeveloperLauncherOnStartup, enabled);
        config.Save(Path);
    }

    // Read once during startup: changing these preferences must not reset the
    // current session or overwrite the account's real tutorial progress.
    public static bool LoadReplayFirstUseGuidanceOnStartup()
    {
        var config = Load();
        if (config.HasSectionKey(SectionDebug, KeyReplayFirstUseGuidanceOnStartup))
            return (bool)config.GetValue(SectionDebug, KeyReplayFirstUseGuidanceOnStartup, false);
        // Preserve either old opt-in, but never infer it from the temporary scene default.
        bool enabled = (bool)config.GetValue(SectionDebug, KeyRepeatPokerWelcomeOnStartup, false)
            || (bool)config.GetValue(SectionDebug, KeyRepeatPokerQuickBarDiscoveryOnStartup, false);
        if (config.HasSectionKey(SectionDebug, KeyRepeatPokerWelcomeOnStartup)
            || config.HasSectionKey(SectionDebug, KeyRepeatPokerQuickBarDiscoveryOnStartup))
            SaveReplayFirstUseGuidanceOnStartup(enabled);
        return enabled;
    }

    public static void SaveReplayFirstUseGuidanceOnStartup(bool enabled)
    {
        var config = Load();
        config.SetValue(SectionDebug, KeyReplayFirstUseGuidanceOnStartup, enabled);
        if (config.HasSectionKey(SectionDebug, KeyRepeatPokerWelcomeOnStartup))
            config.EraseSectionKey(SectionDebug, KeyRepeatPokerWelcomeOnStartup);
        if (config.HasSectionKey(SectionDebug, KeyRepeatPokerQuickBarDiscoveryOnStartup))
            config.EraseSectionKey(SectionDebug, KeyRepeatPokerQuickBarDiscoveryOnStartup);
        config.Save(Path);
    }

#endif

    public static void ResetToDefaults()
    {
        CurrentDisplayMode = DisplayMode.Chips;
        var config = new ConfigFile();
        config.Save(Path);
#if DEBUG
        _mischiefPokerEntry = false;
        MischiefPokerEntryChanged?.Invoke();
#endif
        ApplyDisplayPerformanceSettings();
        PokerFrameRateChanged?.Invoke(LoadPokerFrameRate());
        ProactiveInteractionHintsChanged?.Invoke(true);
        AutoHideCounterChanged?.Invoke(false);
    }

    private static ConfigFile Load()
    {
        var config = new ConfigFile();
        config.Load(Path);
        if (config.HasSectionKey(SectionSystem, LegacyKeyAvoidObscuringDogEyes))
        {
            config.EraseSectionKey(SectionSystem, LegacyKeyAvoidObscuringDogEyes);
            config.Save(Path);
        }
        return config;
    }

#if DEBUG
    public static event System.Action MischiefPokerEntryChanged;
#else
    // The initiating preference cannot change in a retail build.
    public static event System.Action MischiefPokerEntryChanged { add { } remove { } }
#endif
}
