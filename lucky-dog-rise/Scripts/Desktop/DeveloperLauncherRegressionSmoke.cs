#if DEBUG
using System;
using DataTables;
using Godot;

namespace LuckyDogRise;

internal static class DeveloperLauncherRegressionSmoke
{
    public static void Run(Node host)
    {
        var original = BuildInfo.SelectedDebugGameplayChannel;
        var oldApp = System.Environment.GetEnvironmentVariable("SteamAppId");
        var oldGame = System.Environment.GetEnvironmentVariable("SteamGameId");
        DeveloperLauncherController launcher = null;
        try
        {
            launcher = GD.Load<PackedScene>("res://Scenes/Dev/Debug/DeveloperLauncher.tscn")
                .Instantiate<DeveloperLauncherController>();
            host.AddChild(launcher);
            const string content = "Backdrop/Center/Panel/Margin/Content/";
            var channel = launcher.GetNode<OptionButton>(content + "GameplayChannelOption");
            var environment = launcher.GetNode<OptionButton>(content + "EnvironmentOption");
            var hint = launcher.GetNode<Label>(content + "EnvironmentHint");
            Assert(channel.ItemCount == 4, "Missing or duplicate launcher option.");
            Assert(channel.GetSelectedId() == (int)DebugGameplayChannel.Standard, "Default channel changed.");
            foreach (var selection in Enum.GetValues<DebugGameplayChannel>())
                Assert(channel.GetItemIndex((int)selection) >= 0, $"Missing channel {selection}.");
            channel.Select(channel.GetItemIndex((int)DebugGameplayChannel.Release));
            channel.EmitSignal(OptionButton.SignalName.ItemSelected, channel.Selected);
            Assert(hint.Text.Contains("2583700"), "Release identity hint missing.");
            int launchedChannel = -1;
            launcher.LaunchRequested += (_, _, selected) => launchedChannel = selected;
            launcher.GetNode<Button>(content + "Actions/LaunchButton").EmitSignal(Button.SignalName.Pressed);
            Assert(launchedChannel == (int)DebugGameplayChannel.Release, "Index used instead of channel ID.");

            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Release);
            Assert(BuildInfo.Channel == BuildChannel.Dev && BuildInfo.IsDevelopment, "Debug boundary lost.");
            Assert(BuildInfo.ExpectedSteamAppId == 2583700, "Wrong expected AppID.");
            Assert(SteamworksRuntime.ApplyDevelopmentAppId() == 2583700
                && System.Environment.GetEnvironmentVariable("SteamAppId") == "2583700"
                && System.Environment.GetEnvironmentVariable("SteamGameId") == "2583700", "Wrong Steam environment.");
            Assert(BuildInfo.IncludesCurrentChannel(EBuildChannelMask.Release)
                && !BuildInfo.IncludesCurrentChannel(EBuildChannelMask.Playtest), "Wrong content mask.");
            Assert(BuildCapabilities.SteamRooms && BuildCapabilities.SteamInventory, "Release services disabled.");
            var standard = AccountStorageContext.ForSteam("76561198000000001");
            var release = AccountStorageContext.ForSteamReleaseDebug("76561198000000001");
            Assert(standard.RootPath == "user://accounts/steam/76561198000000001", "Existing save path changed.");
            Assert(release.RootPath == "user://debug-release/accounts/steam/76561198000000001"
                && release.SavePath != standard.SavePath
                && release.ConsumableCloudLocalPath != standard.ConsumableCloudLocalPath
                && release.OutfitPresetCloudLocalPath != standard.OutfitPresetCloudLocalPath
                && release.PlayerProgressPath != standard.PlayerProgressPath, "Debug saves are not isolated.");
            Assert(release.Owns("steam", standard.AccountId)
                && !release.Owns("steam", "76561198000000002"), "Steam ownership boundary changed.");
            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Demo);
            Assert(BuildCapabilities.DemoRoomPreview && !BuildCapabilities.SteamRooms, "Demo isolation changed.");
            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Recording);
            Assert(BuildInfo.IsRecording && !BuildCapabilities.SteamInventory, "Recording isolation changed.");
            BuildInfo.ConfigureDebugGameplayChannel(DebugGameplayChannel.Standard);
            Assert(BuildInfo.ExpectedSteamAppId == 0 && !BuildInfo.IsDebugRelease, "Standard override leaked.");
            Assert(SteamworksRuntime.ApplyDevelopmentAppId() == BuildInfo.PlaytestSteamAppId,
                "Standard no longer reads the Playtest development AppID.");
            environment.Select(environment.GetItemIndex((int)DebugRuntimeEnvironment.SteamMock));
            environment.EmitSignal(OptionButton.SignalName.ItemSelected, environment.Selected);
            Assert(launcher.GetNode<Control>(content + "MockScenarioSection").Visible
                && !hint.Text.Contains("2583700"), "Mock UI claims a real Release connection.");
            GD.Print("[DeveloperLauncherRegressionSmoke] PASS: launcher IDs, AppID selection, masks, save isolation and Demo/recording/Mock boundaries. No Steam session created.");
        }
        finally
        {
            BuildInfo.ConfigureDebugGameplayChannel(original);
            System.Environment.SetEnvironmentVariable("SteamAppId", oldApp);
            System.Environment.SetEnvironmentVariable("SteamGameId", oldGame);
            launcher?.QueueFree();
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
