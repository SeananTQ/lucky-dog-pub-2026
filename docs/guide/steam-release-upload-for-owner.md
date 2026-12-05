---
last_editor: Codex
last_edit: 2026-12-05
status: revised
---

# Steam 正式版上传指南（主人版）

## 固定应用信息

正式版上传链路固定绑定：

- Lucky Dog Rise AppID：`2583700`
- Windows Content Depot ID：`2583701`
- 构建渠道：`Release`
- 本地 staging：`.local-build\staging\release\`
- SteamPipe 中间文件：`.local-build\steampipe\release\`

脚本会同时校验渠道、AppID 和 Depot ID。Playtest 的 AppID `4972240`、Depot ID `4972241` 无法通过正式版入口上传。

## Steamworks 后台准备

正式版 Windows Depot 应保持为“所有语言”。当前游戏把全部本地化内容放在同一个 Windows 包中，不使用语言专属 Depot。

正式版 Developer Comp 程序包需要包含 Depot `2583701`，否则开发者账号可能看到游戏却无法安装完整内容。

首次验收建议在 Steamworks 创建密码保护的 `internal` 分支。正式版 Build 先进入后台，再由主人将 Build 指派给 `internal` 分支。通过 Steam 客户端验收后，才能考虑指派给 `default` 并提交生成版本审核。

## 第一次使用前配置

复制：

```text
lucky-dog-rise\Build\SteamReleasePipeConfig.example.psd1
```

将副本命名为：

```text
lucky-dog-rise\Build\SteamReleasePipeConfig.psd1
```

保留固定 ID，只填写有正式版上传权限的 Steamworks 账号名：

```powershell
@{
    AppId = 2583700
    DepotId = 2583701
    SteamAccount = 'Steamworks账号名'
}
```

该本地配置已被 Git 忽略。密码和 Steam Guard 验证码不能写入文件，只能在 SteamCMD 交互提示中输入。

## 生成并检查正式版

Release 构建要求 Git 工作区完全干净。完成计划发布的提交后，在工作区根目录执行：

```powershell
.\lucky-dog-rise\Build\Publish-SteamRelease.ps1 -Action Generate
```

该命令会生成受保护的 Release 包，验证输出文件，并生成 SteamPipe VDF；不会启动 SteamCMD，也不会上传内容。

如果当前代码对应的 Release staging 已经成功生成，可以只重建 VDF：

```powershell
.\lucky-dog-rise\Build\Publish-SteamRelease.ps1 -Action Generate -SkipPackageBuild
```

`-SkipPackageBuild` 只能用于确认 staging 与当前提交完全对应的情况。

## 执行 SteamPipe Preview

```powershell
.\lucky-dog-rise\Build\Publish-SteamRelease.ps1 -Action Preview -SkipPackageBuild
```

Preview 会连接 Steamworks，检查账号权限、App、Depot 和文件映射，但不上传游戏内容。

## 上传但不改变任何分支

主人明确批准真实上传后执行：

```powershell
.\lucky-dog-rise\Build\Publish-SteamRelease.ps1 -Action Upload -SkipPackageBuild
```

该命令只在 Steamworks 后台创建新 Build，不会自动改变 `internal` 或 `default` 分支。

正式版首次上传推荐采用这种方式。上传成功后，由主人在 Steamworks 后台检查 Build ID、Depot 清单和内部注释，再手动指派给 `internal`。

## internal 分支验收

Steam 客户端切换到密码保护的 `internal` 分支后，至少检查：

- 能安装并从 Steam 客户端启动正式版 AppID `2583700`。
- Steam Overlay、玩家身份、成就和统计初始化正常。
- Debug 页签和开发入口不可见。
- 桌宠透明窗口、全局输入、扑克模式、音频和盲盒正常。
- 设置页显示 `Release` 渠道和正确版本、提交号。
- 新建存档、重启保留、重置存档均正常。
- Release 存档不读取 Playtest 存档。
- 退出后 Steam 正确恢复为“开始游戏”。

验收通过后，主人可以在 Steamworks 后台将同一 Build 指派给 `default`，再从发行进度页面提交游戏生成版本审核。

## 2026-12-05 正式版候选验收

本轮候选为 `0.6.17 Release`，构建提交 `19850ff3`，Steam Build ID `27161157`，AppID `2583700` / Depot `2583701`。本地产物为 `GameBuild/LuckyDogRise-0.6.17-release-win-x64.zip`，SHA-256：`4AB53A5287DC341AB7BA46D6F9549C627737EB092912D2118A5074826139C051`。上传命令未传入 `SetLiveBranch`，上传操作没有设置 Live。

### 构建检查

- 通过正式构建脚本完成加密导出、C# 混淆及产物校验；未包含开发 AppID 文件、PDB 或开发者账号白名单，也未携带 Playtest 到期限制。
- 导出后运行检查使用隔离存档并禁用 Steam，筹码奖励、联机页面资源与绑定、联机扑克资源及布局、诊断导出均通过。
- Godot 导出日志中的 Wick `6505` 端口占用为本机编辑器桥接诊断；构建脚本按已知规则处理，导出及包内检查通过。

### 真实 Steam 实测

主人使用 Seanan（账号尾号 `0302`）测试并确认商店、社区 LinkTree 入口由 Steam 客户端打开，盲盒获得帽子并自动穿戴、联机及重启均正常。AI 核对了香港时间 17:49～18:00 的 `0.6.17` 会话日志和退出后存档：

- Schedule `1002` 的绿色贝雷帽（Item `2001`）只领取一次，来源为 `PreparedSteam`；灰色软呢帽（Item `2003`）仍为 2 件，未发现误扣或异常找回记录。
- 17:52 重启时通过主存档完整性校验，本地与 Steam 读回的首轮进度均为 `2000`。
- 后续自然等待并领取 Schedule `1003` 的凉白开（Item `9009`，`ScheduledLocal`），进度推进至 `3000`；下一步已准备奖励保存到存档，尚未领取。
- Steam Stats 多次返回持久化成功；进度 `2000` 的重启读回，以及后续 `3000` 的提交均有日志证据。退出时本地筹码累计收入 `8821` 减累计支出 `3250` 等于余额 `5571`，无待提交的本地筹码账本增量。具体统计配置见[成就与玩家统计表说明](../numerical/成就与玩家统计表说明.md#正式版统计适配已发布并完成本轮同步回归)。

日志证据位于本机 Release 用户目录的 `diagnostics/events-20261205-174939-493aa9b952f1.jsonl`、`diagnostics/events-20261205-175200-36b484051bb2.jsonl`，对应 Godot 日志为 `logs/godot2026-12-05T17.51.59.log` 和本轮退出时的 `logs/godot.log`。存档位于同一目录下 `accounts/steam/<SteamID64>/saves/profile_0.json` 与 `player_progress_0.json`；这些运行文件会轮换或更新，不提交玩家存档到 Git。

### 结论与未覆盖项

本轮常规回归通过。此结论对应上述构建、人工操作和日志核对，不表示以下分支已经完成真实验收：

- “已有同款装扮 + Steam 返回旧库存”的特殊时序本轮没有明确命中。修复已有离线乱序回归覆盖，但本轮无异常不能替代该时序的真实复现；跨重连、跨重启的实例缓存保护也不能据此认定通过。
- 未执行跨设备恢复或删档重建；同机重启读回 Steam Stats 不等于完整换机恢复。
- 本轮未逐一验证 LinkTree 未领取入口、所有统计 Flag 触发和 24/72/168 小时回访统计；本次客户端打开链接的实测不能替代 Demo、Playtest 两个渠道的分别验收。

验收结果不改变公开分支状态，公开发布仍由主人安排。

### 雷克沙核心补充测试暴露的问题

随后雷克沙核心的新账号测试暴露了第一次修复（`3e988cbf`，已进入 `0.6.17`）仍未解决的特殊时序问题：Schedule `1002` 已确认的常青厅（Item `7008`）又在 Schedule `1004` 明确空回包后的库存复查中被登记为提前暂存奖励，同时加入找回列表。异常发生在退出前，重启展示已保存的提示，错误暂扣还使背包只显示 1 件。该路径存在已拥有物品不可见的实质性回归，不能用前面的常规测试通过结论覆盖。

第二次源码修复（`ad7ce0dd`）区分明确空回包与结果未知，按堆叠数量标记待揭晓奖励，并加入账号内库存观察记录和旧暂存占位的兼容恢复。迁移不操作 Steam 发奖或销毁接口，背包数量取实际库存；具体规则见[盲盒系统设计](../game-design/盲盒系统设计.md#空回包堆叠数量与旧存档恢复)。

使用雷克沙核心香港时间 18:31:20 退出后的最新存档副本完成离线回归，分别模拟 Steam 持有 1、2、3 件常青厅；迁移和再次加载后数量均与输入一致，无重复占位，其他物品、筹码、装备、调度进度和资格起点保持。原存档未改写。备份及回归日志位于本机忽略目录 `luban-excels/bak/auto/20261205-release-lexar-recovery/`，不提交玩家存档到 Git。

上述存档副本测试属于离线证据；随后使用第二次修复候选完成了下节记录的真实 Steam 回归。模拟的 1/2/3 件输入与真实服务器数量的核对分别记录，不能相互替代。

## 2026-12-05 0.6.18 第二次修复验收

第二次修复提交为 `ad7ce0dd`；候选为 `0.6.18 Release`，构建提交 `7b866fa5`，Steam Build ID `27165489`，AppID `2583700` / Depot `2583701`。本地产物为 `GameBuild/LuckyDogRise-0.6.18-release-win-x64.zip`，SHA-256：`340A55ED5A03C5CA2FB56AABFD0F886C3A57079846425F1523D04EC14BB91C32`。加密导出、混淆、包内检查及禁用 Steam 的隔离启动检查通过；上传未传入 `SetLiveBranch`，上传操作没有设置 Live。

主人使用雷克沙核心（账号尾号 `7312`）的原异常存档完成测试，AI 核对香港时间 19:20～19:36 的日志与存档：

- 19:20 首次启动新包，旧暂存占位解除。Steam 明确返回常青厅 2 件，背包恢复为 2 件且未弹找回；来源为 Demo 资格礼包 1 件及此前 Schedule `1002` 已领取的 1 件，没有通过迁移请求补发。
- Schedule `1003` 正常领取消耗品（Item `9003`），进度推进到 `3000`。Schedule `1004` 的真实 Steam 回包将维京帽（Item `2029`）从 1 件增加到 2 件；19:33 揭晓并领取一次，背包显示 2 件，没有误报找回。期间 Schedule `1005` 的预热为空，没有把已有装扮再次登记为待揭晓奖励。
- 19:35:35 重启，原主存档通过完整性校验，本地及 Steam 进度均为 `4000`。Steam 回包、本地存档和主人看到的背包均为维京帽 2 件、常青厅 2 件；未重复执行旧档迁移、结算旧奖励或加入找回列表，穿戴保持。
- 重启后 Schedule `1005` 正常确认一份新实例奖励，未复用上述两种已有物品。截至本轮核对时，该奖励处于正常待揭晓状态，尚未领取，不计作已完成第 5 次开盒验收。

**第二次修复已通过雷克沙核心的“旧异常存档恢复 → 自然领取消耗品 → 获得重复装扮 → 重启保持数量”真实 Steam 回归测试。** 本结论不扩展为所有旧档、合法旧暂存奖励的展示时机、全部旧库存乱序、断线重连或跨设备恢复均已验收，也不代表公开发布授权。

证据位于本机 Release 用户目录的 `diagnostics/events-20261205-192012-33f8a94e5df4.jsonl` 与 `diagnostics/events-20261205-193535-ec2aef9ec96d.jsonl`，存档为该账号的 `accounts/steam/<SteamID64>/saves/profile_0.json`。本节以 19:36 的核对为截止；运行文件后续会更新，不将玩家存档或日志提交到 Git。

## 2026-12-05 0.6.18 跨设备恢复分项验收

本轮继续使用上述 `0.6.18 Release` 候选（Steam Build `27165489`）和雷克沙核心账号。测试路径为：在从未安装正式版的笔记本上安装 QA 分支、游玩并领取消耗品，再回到台式机启动及重启。AI 核对了台式机香港时间 20:06～20:10 的日志、本地存档和消耗品云端镜像，并随后取得笔记本诊断导出 `inbox/LDR_Diagnostics_Lexar-Core_20261205-202041`。

### 已通过的部分

- **消耗品新增数量跨设备同步**：笔记本自然开盒获得子弹杯（Item `9005`）并保留未使用，回到台式机后背包中存在该饮品。台式机消耗品镜像及主存档均记录 `9005: 1`。
- **装扮预设恢复**：主人确认两端预设正常，笔记本首次启动时小狗已有穿搭，表现符合新建本地存档应用首个可用预设的规则。本轮没有逐项验证预设修改、删除墓碑和冲突合并。
- **已有装扮数量保持**：主人确认笔记本维京帽和常青厅各为 2 件；台式机启动及重启后的 Steam 库存、本地存档也均为维京帽（Item `2029`）2 件、常青厅（Item `7008`）2 件，未发现这两种物品丢失或重复增加。
- **筹码与已完成盲盒进度恢复**：主人反馈笔记本筹码正常；台式机日志确认首轮进度从本地 `5000` 合并到 Steam 的 `6000`，对应第 6 步完成。重启后本地与 Steam 均保持 `6000`，主存档完整性校验通过。筹码恢复属于 Steam Stats 累计账本，装扮归属属于 Steam Inventory，不能把这两项记为整个存档文件已通过 Steam Cloud 同步。
- **返回台式机后重启**：主人未发现新增异常；日志未再次加入纯青色桌布的找回提示，上述重复装扮数量保持。

### 待揭晓奖励跨设备问题仍未通过

20:06:09 台式机首次库存同步已包含纯青色桌布（Item `6010` / ItemDef `106010`），随后以 `platform_inventory_positive_delta` 加入找回列表；20:06:10 台式机才提交 Schedule `1007` 的请求，返回空结果。因此该桌布在本次台式机请求前已经进入 Steam 库存，并非该请求新生成的奖励。

笔记本日志确认：19:53:27，Schedule `1007` / Generator `700107` 提前生成桌布，实例为 `499498854399247227`，先记为 `DeferredReward`；20:03:28 开启第 6 步饮品时将它提升为 `PreparedReward`。20:03:37 领取子弹杯后进度为 `6000`，没有领取第 7 步桌布。台式机 20:06:09 找回的是同一实例。两端装扮库存一致，但待揭晓关联仅在笔记本，导致物品在两端可见性不同。这是已确认的本地展示状态问题，不是云端重复发奖。

台式机证据为 Release 用户目录下的 `diagnostics/events-20261205-200608-651b801a9d91.jsonl`、`diagnostics/events-20261205-200944-dc8b009c6dbb.jsonl`，以及该账号的 `saves/profile_0.json` 与 `consumables_v1.local.json`。运行文件会继续更新，不提交玩家存档或日志到 Git。

### 启动恢复源码回归

2026-12-05 已实现启动时释放旧 `PreparedReward` / `DeferredReward`，可信库存同步后进入找回，原尚未开启的展示机会保留倒计时并改为饮品。未决旧请求确认实际奖励后同样处理；明确空回包不得认领无关增量。已付费表演中断继续直接结算，不再补饮品机会。具体规则见[盲盒系统设计](../game-design/盲盒系统设计.md#启动时恢复尚未开盒的装扮)。

Debug、隔离输出的 ExportRelease 编译与 `BlindBoxRegressionSmoke` 离线回归通过，包括新手/循环、未来步骤、迟到奖励、同款叠加、未决请求、表演中断、饮品扣费一次、重复启动及迟到回调不能重新暂扣已交付物品。台式机存档仅以副本读取；笔记本没有原始存档，按诊断日志在内存重放具体桌布实例。两种已有装扮仍各 2 件，桌布找回后为 1 件，前面的第 6 步保留，第 7 步改为饮品。未连接 Steam 发奖接口，未改写真实存档。

本机证据保存在忽略目录 `luban-excels/bak/auto/20261205-startup-recovery/`，包含账号备份、隔离回归日志。最终回归退出码为 0；受沙箱限制，Godot 启动仍报告无法读取系统根证书，离线断言全部通过，不把它记作网络或真实 Steam 验收。ExportRelease 编译保留现有 `SteamInventoryTestController.RecyclingRunner.cs` 的一条不可达代码警告，没有编译错误。此次尚未打包、上传或变更 Live，新包需在保留旧待揭晓状态的笔记本验证找回、下一次饮品及两端重启数量稳定。

## 安全边界

- 正式版入口固定拒绝其它 AppID 和 Depot ID。
- Release 构建拒绝 dirty worktree。
- `steam_appid.txt`、PDB、源码、本地配置和混淆映射不得进入 Depot。
- `Generate` 和 `Preview` 不会上传内容。
- `Upload` 默认不改变任何分支。
- 脚本拒绝通过 `SetLiveBranch` 自动设置 `default`；默认分支必须由主人在 Steamworks 后台手动操作。
- 密码与 Steam Guard 验证码不会写入配置、日志或 Git。
