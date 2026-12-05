# Lucky Dog Rise 玩家统计分析工具

这是一个独立的 .NET 8 工具，不依赖或扩展项目中的现有编辑器。它把 Steam Web API 的累计 JSON 保存为可审计快照，再自动计算策划指标、检查指标关系，并用 WPF 表格和历史折线展示结果。

## 项目组成

- `LuckyStats.Core`：从 `tbplayerstatistic.json` 动态读取全部平台统计定义、解析 Steam JSON，并执行留存、履历、筹码账本等派生公式与关系校验。
- `LuckyStats.Infrastructure`：Steam Web API、SQLite 快照、CSV/JSON 导出。
- `LuckyStats.Desktop`：Windows WPF 图形界面。
- `LuckyStats.Cli`：供 Codex、脚本和自动化任务调用的纯 JSON 命令行接口。
- `LuckyStats.SmokeTests`：不访问 Steam 的固定样本测试。

## 启动

```powershell
dotnet run --project .\src\LuckyStats.Desktop\LuckyStats.Desktop.csproj
```

程序会向上定位工作区，并直接读取：

- `lucky-dog-rise/Data/Json/tbplayerstatistic.json`
- `.local-build/player-statistic-2583700-webapi.txt`
- `lucky-dog-rise/Build/Developer/steam-account-allowlist.json` 中 `enabled=true` 的开发帐号

Web API Key 只通过 `x-webapi-key` 请求头发送，不写入 SQLite、导出文件、界面或命令行输出。

## CLI

```powershell
dotnet run --project .\src\LuckyStats.Cli\LuckyStats.Cli.csproj -- sync
dotnet run --project .\src\LuckyStats.Cli\LuckyStats.Cli.csproj -- report
dotnet run --project .\src\LuckyStats.Cli\LuckyStats.Cli.csproj -- user --steamid 7656119xxxxxxxxxx
dotnet run --project .\src\LuckyStats.Cli\LuckyStats.Cli.csproj -- history --stat STAT_COHORT_MEMBER
dotnet run --project .\src\LuckyStats.Cli\LuckyStats.Cli.csproj -- export
```

成功命令的 stdout 是稳定 JSON，诊断写入 stderr。自动化无需重新在 Excel 中实现公式。

## 留存口径

### 渠道与停用项

默认读取 Release（2583700）。CLI 可在任意命令后追加 `--channel Playtest`，例如 `report --channel Playtest`；桌面工具启动前可设置环境变量 `LUCKY_STATS_APP_ID=4972240`。窗口标题和配置页会显示当前 AppID。

Release 的默认密钥文件为 `.local-build/player-statistic-2583700-webapi.txt`，需要另行配置，不会自动复用 Playtest 密钥。两个渠道的数据库和导出目录分别使用 `analytics-v2/<AppID>/`；旧 PT1 数据库保留在原处，不迁移。覆盖 `LUCKY_STATS_DATABASE` 时，工具拒绝包含另一 AppID 或旧 PT1 样本统计的文件。切换渠道后需重新启动工具。

定义加载只包含 `IsEnabled=true` 且 `SyncToPlatform=true` 的项目。旧引导三项停用并导出后，报告不再显示其完成率、平均耗时和平均局数。八项有效分析统计改用不带 `PT1_` 的名称；旧 Playtest 分析历史不作为新版数据的连续基线。正式版是运营分析主体，Playtest 仅供小规模验证。

`SteamStats_Config.csv` 对应已合表导出的 13 项有效配置。`SteamStats_Playtest_Config.csv` 仅为旧 PT1 历史留档，不再作为新后台配置依据；不可再次照旧文件补建旧项。2026-12-05，正式版后台八项通用名称与 13 项有效配置已核对，三项旧 PT1 引导统计已删除，主人已发布。`0.6.17 Release` 实测确认统计持久化和重启读回首轮进度正常；这不代表本分析工具的线上 Web API 拉取、全部统计 Flag 或跨设备恢复已经验收，也不表示 Playtest 后台已同步修改。详见[正式版候选验收](../../docs/guide/steam-release-upload-for-owner.md#2026-12-05-正式版候选验收)。

新手奖励和循环奖励显示的是领取玩家占比，不能解释成 Steam 请求成功率。

工具不会用“当前回访人数 ÷ 当前 cohort”冒充留存率。24/72/168 小时留存分母来自本地历史中，截止时点之前最近一次快照的净 cohort；尚未积累足够早的快照时显示“数据不足”。因此第一份同步是统计基线，之后应定期同步。

这里的回访为达到阈值之后曾独立启动过，不是严格的 D1/D3/D7 留存；持续运行不计为回访。

## 本地数据

默认数据库与导出位于：

```text
%LOCALAPPDATA%\LuckyDogRise\PlayerStatisticAnalyzer\analytics-v2\<AppID>\
```

可通过 `LUCKY_STATS_DEFINITIONS`、`LUCKY_STATS_KEY_FILE`、`LUCKY_STATS_DATABASE`、`LUCKY_STATS_EXPORT_DIR` 覆盖路径。
