#if DEBUG
using System;
using Godot;

namespace LuckyDogRise;

public enum DebugRuntimeEnvironment
{
    IntegratedDebug,
    SteamMock,
}

public enum DebugGameplayChannel
{
    Standard,
    Demo,
    Recording,
    Release,
}

public readonly record struct DebugLaunchSelection(
    DebugRuntimeEnvironment Environment,
    DebugSteamScenario SteamScenario,
    DebugGameplayChannel GameplayChannel = DebugGameplayChannel.Standard);

public partial class DeveloperLauncherController : CanvasLayer
{
    [Signal]
    public delegate void LaunchRequestedEventHandler(int environment, int scenario, int gameplayChannel);
    public event Action LayoutChanged = null!;

    [Export] private OptionButton _environmentOption = null!;
    [Export] private OptionButton _gameplayChannelOption = null!;
    [Export] private VBoxContainer _mockScenarioSection = null!;
    [Export] private OptionButton _scenarioOption = null!;
    [Export] private Label _environmentHint = null!;
    [Export] private Button _launchButton = null!;
    [Export] private Button _quitButton = null!;

    public override void _Ready()
    {
        _environmentOption.AddItem("综合调试环境", (int)DebugRuntimeEnvironment.IntegratedDebug);
        _environmentOption.AddItem("Steam 模拟环境", (int)DebugRuntimeEnvironment.SteamMock);

        _gameplayChannelOption.AddItem(
            "常规 Debug / Playtest",
            (int)DebugGameplayChannel.Standard);
        _gameplayChannelOption.AddItem(
            "Release 正式版调试（独立本地存档）",
            (int)DebugGameplayChannel.Release);
        _gameplayChannelOption.AddItem(
            "Demo 调试渠道（独立存档）",
            (int)DebugGameplayChannel.Demo);
        _gameplayChannelOption.AddItem(
            "Playtest 录屏模式（独立本地存档）",
            (int)DebugGameplayChannel.Recording);

        _scenarioOption.AddItem("正常掉落规则：按游玩资格与窗口返回奖励或空结果", (int)DebugSteamScenario.NormalSuccess);
        _scenarioOption.AddItem("强制快速成功：每次请求都生成奖励", (int)DebugSteamScenario.ForcedSuccess);
        _scenarioOption.AddItem("请求前不可用：不提交 Steam 请求", (int)DebugSteamScenario.UnavailableBeforeOpen);
        _scenarioOption.AddItem("慢响应：提交后等待 3 秒成功", (int)DebugSteamScenario.SlowSuccess);
        _scenarioOption.AddItem("LinkTree 动画验收：领奖后全页同步 3 秒", (int)DebugSteamScenario.LinkTreePostClaimSyncDelay);
        _scenarioOption.AddItem("LinkTree 不发奖：正常回应，不发奖品或回执", (int)DebugSteamScenario.LinkTreeNoGrant);
        _scenarioOption.AddItem("请求超时：等待 10 秒，复查 10 秒后确认成功", (int)DebugSteamScenario.TimeoutVerifiedSuccess);
        _scenarioOption.AddItem("请求无回执：复查库存后未发现新奖励", (int)DebugSteamScenario.TimeoutVerifiedFallback);
        _scenarioOption.AddItem("提交后持续断联：1 秒后断线，等待手动恢复", (int)DebugSteamScenario.DisconnectAfterSubmit);
        _scenarioOption.AddItem("断联后恢复：断线 10 秒，复查 10 秒后成功", (int)DebugSteamScenario.DisconnectRecoverSuccess);

        _environmentOption.ItemSelected += _ => RefreshEnvironmentControls();
        _gameplayChannelOption.ItemSelected += _ => RefreshEnvironmentControls();
        _launchButton.Pressed += OnLaunchPressed;
        _quitButton.Pressed += () => GetTree().Quit();
        RefreshEnvironmentControls();
    }

    private void RefreshEnvironmentControls()
    {
        var environment = (DebugRuntimeEnvironment)_environmentOption.GetSelectedId();
        var gameplayChannel = (DebugGameplayChannel)_gameplayChannelOption.GetSelectedId();
        if (gameplayChannel == DebugGameplayChannel.Recording
            && environment == DebugRuntimeEnvironment.SteamMock)
        {
            _environmentOption.Select(0);
            environment = DebugRuntimeEnvironment.IntegratedDebug;
        }
        _environmentOption.Disabled = gameplayChannel == DebugGameplayChannel.Recording;
        _mockScenarioSection.Visible = environment == DebugRuntimeEnvironment.SteamMock;
        _environmentHint.Text = gameplayChannel == DebugGameplayChannel.Recording
            ? "录屏模式使用 Playtest 录屏调度、独立本地存档和离线平台；到点后按导播键才显示盲盒气球。"
            : gameplayChannel == DebugGameplayChannel.Demo
                                && environment == DebugRuntimeEnvironment.SteamMock
            ? "Demo 调度将在 Steam Mock 独立内存沙箱中运行；退出进程即恢复，不写入任何真实存档或 Steam 服务。"
            : gameplayChannel == DebugGameplayChannel.Demo
            ? "Demo 调试渠道使用独立持久化存档，并关闭 Playtest 库存、Cloud、统计与成就连接；盲盒使用 3001–3016 调度。"
            : environment == DebugRuntimeEnvironment.SteamMock
            ? "Steam 模拟环境使用独立内存沙箱，不创建真实 Steam 会话，也不写入真实存档。"
            : gameplayChannel == DebugGameplayChannel.Release
            ? "连接正式版 Steam（2583700）的真实库存与房间；使用独立调试存档，保留 Debug 工具。"
            : "综合调试环境使用当前真实 Steam 与本地存档，并保留完整 Debug 工具。";
        CallDeferred(nameof(NotifyLayoutChanged));
    }

    public Vector2 GetPanelMinimumSize()
    {
        var panel = GetNode<PanelContainer>("Backdrop/Center/Panel");
        return panel.GetCombinedMinimumSize();
    }

    private void NotifyLayoutChanged() => LayoutChanged?.Invoke();

    private void OnLaunchPressed()
    {
        _launchButton.Disabled = true;
        _environmentOption.Disabled = true;
        _gameplayChannelOption.Disabled = true;
        _scenarioOption.Disabled = true;
        EmitSignal(
            SignalName.LaunchRequested,
            _environmentOption.GetSelectedId(),
            _scenarioOption.GetSelectedId(),
            _gameplayChannelOption.GetSelectedId());
    }
}
#endif
