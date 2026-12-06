using System;
using System.Linq;
using System.Reflection;
using System.Globalization;
using DataTables;
using Godot;

namespace LuckyDogRise;

public enum BuildChannel
{
    Dev,
    Playtest,
    PlaytestRecording,
    Demo,
    Release,
}

public static class BuildInfo
{
    private const string PlaytestFeature = "lucky_playtest";
    private const string PlaytestRecordingFeature = "lucky_playtest_recording";
    private const string DemoFeature = "lucky_demo";
    private const string ReleaseFeature = "lucky_release";
    public const uint PlaytestSteamAppId = 4972240;
    public const uint DemoSteamAppId = 5220880;
    public const uint ReleaseSteamAppId = 2583700;

    public static BuildChannel Channel
    {
        get
        {
#if RECORDING_BUILD
            return BuildChannel.PlaytestRecording;
#elif DEBUG
            return BuildChannel.Dev;
#else
            if (OS.HasFeature(PlaytestRecordingFeature))
                return BuildChannel.PlaytestRecording;
            if (OS.HasFeature(PlaytestFeature))
                return BuildChannel.Playtest;
            return OS.HasFeature(DemoFeature) ? BuildChannel.Demo : BuildChannel.Release;
#endif
        }
    }

#if DEBUG
    public static DebugGameplayChannel SelectedDebugGameplayChannel { get; private set; } =
        DebugGameplayChannel.Standard;
    public static bool IsDebugDemo => SelectedDebugGameplayChannel == DebugGameplayChannel.Demo;
    public static bool IsDebugRecording => SelectedDebugGameplayChannel == DebugGameplayChannel.Recording;
    public static bool IsDebugRelease => SelectedDebugGameplayChannel == DebugGameplayChannel.Release;

    public static void ConfigureDebugGameplayChannel(DebugGameplayChannel channel)
    {
        SelectedDebugGameplayChannel = channel;
        GD.Print($"[Build] Debug gameplay channel: {channel}.");
    }
#endif

#if DEBUG
    public const bool IsDevelopment = true;
#else
    public const bool IsDevelopment = false;
#endif

    public static string BuildCommit { get; } = ReadAssemblyMetadata("BuildCommit", "unknown");
    public static bool IsRecording
    {
        get
        {
#if DEBUG
            if (IsDebugRecording)
                return true;
#endif
            return Channel == BuildChannel.PlaytestRecording;
        }
    }
    public static string ValidationError { get; private set; } = string.Empty;
    public static uint ExpectedSteamAppId =>
#if DEBUG
        IsDebugRelease ? ReleaseSteamAppId :
#endif
        Channel switch
    {
        BuildChannel.Playtest => PlaytestSteamAppId,
        BuildChannel.PlaytestRecording => 0,
        BuildChannel.Demo => DemoSteamAppId,
        BuildChannel.Release => ReleaseSteamAppId,
        _ => 0,
    };

    public static bool IncludesCurrentChannel(EBuildChannelMask channelMask)
    {
#if DEBUG
        if (IsDebugRelease)
            return (channelMask & EBuildChannelMask.Release) != 0;
#endif
        if (Channel == BuildChannel.Dev)
            return true;

        var currentChannelMask = Channel switch
        {
            BuildChannel.Playtest => EBuildChannelMask.Playtest,
            BuildChannel.PlaytestRecording => EBuildChannelMask.PlaytestRecording,
            BuildChannel.Demo => EBuildChannelMask.Demo,
            BuildChannel.Release => EBuildChannelMask.Release,
            _ => (EBuildChannelMask)0,
        };
        return (channelMask & currentChannelMask) != 0;
    }

    public static string DisplayVersion
    {
        get
        {
            var version = ProjectSettings.GetSetting("application/config/version", "0.0.0").AsString();
#if DEBUG
            if (IsDebugRelease)
                return $"{version} Dev / Release ({BuildCommit})";
#endif
            return $"{version} {Channel} ({BuildCommit})";
        }
    }

    public static bool ValidateCurrentBuild()
    {
#if DEBUG && !RECORDING_BUILD
        ValidationError = string.Empty;
        return true;
#else
        var playtest = OS.HasFeature(PlaytestFeature);
        var recording = OS.HasFeature(PlaytestRecordingFeature);
        var demo = OS.HasFeature(DemoFeature);
        var release = OS.HasFeature(ReleaseFeature);
#if RECORDING_BUILD
        if (!recording)
        {
            ValidationError = "Recording debug code requires the recording channel tag.";
            return false;
        }
#endif
        if ((Convert.ToInt32(playtest) + Convert.ToInt32(recording)
             + Convert.ToInt32(demo) + Convert.ToInt32(release) != 1)
            || !TryGetSaveHmacKey(out _))
        {
            ValidationError = "This build is missing a valid channel tag or save key.";
            GD.PushError($"[Build] {ValidationError}");
            return false;
        }

        if (playtest && !ValidatePlaytestExpiry())
            return false;
        if (recording && !ValidateRecordingExpiry())
            return false;

        ValidationError = string.Empty;
        return true;
#endif
    }

#if !DEBUG || RECORDING_BUILD
    private static bool ValidatePlaytestExpiry()
    {
        var rawExpiry = ReadAssemblyMetadata("PlaytestExpiresUtc", string.Empty);
        if (!DateTimeOffset.TryParse(
                rawExpiry,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var expiresAt))
        {
            ValidationError = "This Playtest build has no valid expiration date.";
            GD.PushError($"[Build] {ValidationError}");
            return false;
        }

        if (DateTimeOffset.UtcNow < expiresAt)
            return true;

        ValidationError = $"This Playtest build expired at {expiresAt:yyyy-MM-dd HH:mm} UTC. Please request a newer build.";
        GD.PushError($"[Build] {ValidationError}");
        return false;
    }

    private static bool ValidateRecordingExpiry()
    {
        var rawExpiry = ReadAssemblyMetadata("RecordingExpiresUtc", string.Empty);
        if (!DateTimeOffset.TryParse(rawExpiry, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var expiresAt))
        {
            ValidationError = "This recording build has no valid expiration date.";
            return false;
        }
        if (DateTimeOffset.UtcNow < expiresAt)
            return true;
        ValidationError = $"This recording build expired on {expiresAt:yyyy-MM-dd}.";
        return false;
    }
#endif

    internal static bool TryGetSaveHmacKey(out byte[] key)
    {
#if DEBUG && !RECORDING_BUILD
        key = Convert.FromHexString("55B20C7B4E336E69F563BC01EA16CE2ABFAE4304534D7698C64D3F87681A2B44");
        return true;
#else
        var value = ReadAssemblyMetadata("SaveHmacKey", string.Empty);
        if (value.Length == 64)
        {
            try
            {
                key = Convert.FromHexString(value);
                return key.Length == 32;
            }
            catch (FormatException)
            {
            }
        }

        key = Array.Empty<byte>();
        return false;
#endif
    }

    private static string ReadAssemblyMetadata(string key, string fallback)
    {
        return Assembly.GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => string.Equals(attribute.Key, key, StringComparison.Ordinal))
            ?.Value ?? fallback;
    }
}

public static class BuildCapabilities
{
    private static bool IsPackagedDemo => BuildInfo.Channel == BuildChannel.Demo;
    private static bool IsDemoRuntime
    {
        get
        {
#if DEBUG
            if (BuildInfo.IsDebugDemo)
                return true;
#endif
            return IsPackagedDemo;
        }
    }

    public static bool BlindBoxes => true;
    public static bool CollectionEvents => IsDemoRuntime;
    public static bool LinkTree => !BuildInfo.IsRecording;
    public static bool LocalLinkTreeRewards => IsDemoRuntime;
    public static bool SteamInventory => !IsDemoRuntime && !BuildInfo.IsRecording;
    // A storefront preview is separate from permission to start room services.
    public static bool DemoRoomPreview => IsDemoRuntime && !BuildInfo.IsRecording;
    public static bool SteamRooms
    {
        get
        {
#if DEMO_BUILD || RECORDING_BUILD
            return false;
#else
            return !IsDemoRuntime && !BuildInfo.IsRecording;
#endif
        }
    }
    public static bool PlatformStatistics => !IsDemoRuntime && !BuildInfo.IsRecording;
    // Development settings are separate from permission to initiate a test match.
    public static bool CanConfigureMischiefPoker
    {
        get
        {
#if DEBUG && !DEMO_BUILD && !RECORDING_BUILD
            return SteamRooms;
#else
            return false;
#endif
        }
    }
    // Initiation only. Invited retail players still run the full room game,
    // including readiness, recovery and management after becoming the owner.
    public static bool CanInitiateMischiefPoker
    {
        get
        {
#if DEBUG && !DEMO_BUILD && !RECORDING_BUILD
            return SteamRooms && SettingsManager.LoadMischiefPokerEntry();
#else
            return false;
#endif
        }
    }
    public static bool Achievements => !IsDemoRuntime && !BuildInfo.IsRecording;
    // Demo progress is local-only, including consumables and outfit presets.
    public static bool SteamCloud => !IsDemoRuntime && !BuildInfo.IsRecording;
}
