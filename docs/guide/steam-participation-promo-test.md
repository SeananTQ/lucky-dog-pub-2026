---
last_editor: Codex
last_edit: 2026-11-27
status: draft
---

# 试玩礼物的 Steam 资格独立验证

本次验证 `played:AppID/2` 的资格与一次性发放行为。独立场景调用真实 `AddPromoItem`，成功时只向测试账号发放专用测试标记；正式礼包 `603001/603002` 保留到完整客户端验收。测试标记也会留在 Steam 库存，消耗的是对应测试礼包的一次性领取记录。

Steam 负责核验 Promo 规则，Promo 可以是 Bundle。接口接受请求或返回成功，均不等于已发奖；结果可能为空。判断时同时保存回调与完整库存证据。[Steam Promo 规则](https://partner.steamgames.com/doc/features/inventory/schema#PromoItems)、[AddPromoItem](https://partner.steamgames.com/doc/api/ISteamInventory#AddPromoItem)。

## 验收分工

主人已取消“打包后退出重进即可再次领取同一礼包”的测试需求。视觉表现与动画细节在编辑器中使用 Steam Mock 反复验收。

打包后使用与玩家一致的真实流程，验证领取资格、发放奖品、网络延迟下的库存同步及发奖中断后的恢复。沿用现有“小狗帮忙找回物品”流程；本次调整验收范围，不新增或改造领奖恢复机制。

## 测试配表

工作副本：`G:\Workspace\LuckyDogRise_DigitalDrops\luban-workspace\20261125-participation-promo-test\Items 副本.xlsx`，`SteamItemDef!A103:R106` 为本次新增四行。主人审阅后，已于 2026-11-25 去除本轮深蓝色边框并合入 `luban-excels/xlsx/Items.xlsx`；带框交付版本留存在 `records` 目录。

- `410105`：Demo 测试 Bundle，规则 `played:5220880/2`，内容仅 `410005x1`。
- `410106`：Playtest 测试 Bundle，规则 `played:4972240/2`，内容仅 `410006x1`。
- `410005/410006`：两种独立测试标记；没有 Promo 规则，不能单独领取。
- 四条定义均隐藏、不可交易、不可上市场。未新增 Item 或 LinkTree 条目，不发正式装扮。
- ID 来自当前 `tbsteamitemdefidrange.json` 的 `410000–499999` 新测试区，延续现有 `41000x` 标记和 `41010x` 礼包编号；原有定义与冻结区保持原义。

已完成合表、正式 Luban 导出和 SteamDef 转换。主人于 2026-11-25 上传了 `lucky-steamworks/steam-item-def/generated/steam-itemdefs.playtest.json`，对应 AppID `4972240`，并提供后台 `410106` 的原始定义截图。独立场景随后从 Steam 客户端读到了两条测试 Bundle，规则与配方均匹配。相较上一份本地生成文件，只增加上述四条测试定义；其余 Playtest 定义及 Release schema 均保持一致。转换器为 0 错误，12 条历史停用定义提醒与上次相同。`records` 目录保留原表指纹、无框副本、带框交付快照、合表记录和校验结果；合表前的正式表备份位于 `luban-excels/bak/20261125-182404-participation-promo/Items.xlsx`。

## 独立场景

入口：`lucky-dog-rise/Scenes/Dev/Tests/TestSteamInventory.tscn`。场景直接使用 Steam Inventory 诊断入口，不创建主游戏 GameData，不运行盲盒调度，不读写玩家游戏存档。

- 默认仅列测试段的显式 Promo，支持 `manual` 和 `played:`。取消过滤才显示正式定义，并标记“正式”。
- 界面分别显示本地规则、配方和 Steam 客户端实际返回的属性。`<不可读/未设置>` 不表示该属性已匹配，必要时以 Steamworks 后台发布记录核对。
- Promo 只要求选中的定义已被 Steam 返回；其他未发布的正式定义不会阻止该项独立测试。
- 请求前必须完成一次完整库存读取；请求及后续库存复查期间锁住 Promo 选择与库存写操作。自动复查失败时，可以再次点击“读取玩家库存”，不会自动重复领奖。
- 日志包含 AppID、SteamID、礼包 ID、规则、回调结果和实例数量前后变化，同时写入 Godot 标准日志。界面日志保留最近 200 行且可复制。

## 真实验证步骤

1. 审阅并导出四条测试定义后，由主人将生成的 Playtest SteamDef 上传并发布到 AppID `4972240`。核对上述四个 ID、两条规则和配方。
2. Steam 登录用于测试的账号，关闭同一账号正在运行的主游戏，避免后台掉落混入库存差分。在 Godot 打开独立场景并单独运行。开发 AppID 来自 `lucky-dog-rise/steam_appid.dev.txt`；以场景显示的“实际 AppID”和 SteamID 为准，确认使用 Playtest 库存。
3. 点击“加载 ItemDef”和“读取玩家库存”。保留默认的测试段过滤，选择 `410105` 或 `410106`，核对规则与测试标记。
4. 由主人确定本次账号属于哪种前置条件，再勾选确认并点击“核验资格并请求所选 Promo”。每次请求后等完整库存复查结束，保留完整日志。

需要记录的三种结果：

- **首次请求时尚未达到条件**：使用此前没有领取过该测试礼包、且对应游戏时长不足的账号。记录请求结果及完整库存；预期没有测试标记增量。单看空结果不能证明原因一定是资格不足。
- **补玩后再次请求**：同一账号游玩对应 Demo 或 Playtest，达到 Steam 规则要求后再次请求同一测试礼包。预期测试标记新增一件，并在完整库存中可见。Steam 尚未确认时长时，记录实际结果，不能把客户端计时直接当成服务器资格证据。
- **成功后重复请求**：再次请求刚才成功的同一测试礼包。预期测试标记总量不再增加。删除标记、删除本地存档或重启均不能作为重置领取记录的方法。

已有足够游玩时长的账号可以验证成功和防重复，不能补出“未满足条件 → 补玩后满足”的证据。两种礼包分别记录；某个分支缺少合适账号时标记未测。

## 本地验收与证据边界

`SteamInventoryPromoSmoke.tscn` 必须带 `--disable-steam`，自动操作实际诊断界面，使用内存测试定义及受控结果检查筛选、选中定义就绪、空结果、首次新增、重复空结果和堆叠数量变化。临时定义只在该测试进程存在，不替换 Luban 导出数据。

带 `--steam-inventory-capture` 且启用渲染时，按[进程内自动化验收方法](../methodology/Godot进程内自动化验收方法.md)从视口保存截图到 `.local-build/steam-promo-capture`。该结果只证明测试工具的界面和记录逻辑，不证明真实 Steam 资格或发放已经通过。

2026-11-25 本地检查：C# 编译通过；上述离线回归通过；进程内截图已检查。四行配置已从正式 Excel 通过 Luban 导出并同步到游戏 JSON，生成代码和其他表保持一致；转换结果仅增加四条 Playtest 定义，原有 Playtest 定义及 Release schema 保持一致。

## 2026-11-25 真实 Steam 结果

独立场景通过进程内按钮信号驱动，以真实 Steam 客户端运行。此次为无头 API 与库存验证，不新增视觉验收结论。驱动脚本和完整证据位于 `.local-build/steam-promo-live/`，该目录不进入发布包。

- 普通账号 Colin Morgan（SteamID 尾号 `0275`）成功读取 54 个库存实例，但 `LoadItemDefinitions` 未完成。Steam 自身的 `inventory_service_log.txt` 在本次请求记录了 `Inventory.GetItemDefMeta#1: Access Denied`；历史日志也有同类记录。测试工具的定义门槛阻止了领取，未向该账号提交本次 Promo。不能把定义读取失败推断为领取接口也失败，后台具体权限设置尚未核对。
- 主人切到开发者账号 Seanan（SteamID 尾号 `0302`）后，客户端返回 204 条可枚举定义，本地 192 条可枚举定义全部匹配。`410105/410106` 的 `type`、`promo`、`bundle`、`granted_manually` 已实际读回。PlaytimeGenerator 不属于此次枚举验证范围。
- 初始库存 99 个实例，没有 `410005/410006`。`AddPromoItem(410106)` 返回 `410006 × 1`，实例为 `510757218748371064`；延后完整库存读取确认到账。再次请求后，数量仍为 1。
- `AddPromoItem(410105)` 返回 `410005 × 1`，实例为 `510757218748373391`。间隔 65 秒后再次完整读取，确认到账；再请求同一礼包，数量仍为 1。
- 最终库存 101 个实例。与初始完整库存逐实例比较，只增加上述两个测试标记，原有 99 个实例未变化。未请求正式礼包、永久回执、装扮、PlaytimeGenerator，也未调用库存维护操作。

两次首次领取都出现了“Promo 回调已有标记，紧接着的完整库存仍未包含标记”的现象，延后读取才同步。官方说明 `GetAllItems` 受限频影响，频繁调用可能返回缓存；本次不把 65 秒作为 Steam 的固定同步承诺。[GetAllItems](https://partner.steamgames.com/doc/api/ISteamInventory#GetAllItems)

重复请求不能只检查“回调是否为空”：立即重复 Playtest 请求曾返回同一个已发放实例；稍后重复请求返回了一条 `ItemDef=0 / Instance=0 / Qty=0` 的无效条目。两者都没有库存增量。诊断工具已避免把 ID 0 匹配到无 Steam 回执的 LinkTree 行，增加结果时间戳记录，并按 `GetResultItems` 实际返回数量裁剪缓冲区；本次真实重复请求中未观察到两次查询数量不同，零值条目仍按原样记录为无效结果。修改后 C# 编译为 0 警告、0 错误，Demo 实测确认日志不再误标回执。该轮独立场景验证未修改正式平台服务，后续修正见下一节。

证据目录：`developer-baseline`、`0302-playtest`、`0302-playtest-recheck`、`0302-playtest-repeat`、`0302-demo` 各含 `godot.log` 和 `evidence.json`；`verification.json` 保存完整库存差分及防重复检查结果。`0275-read-check` 与 `steam-definition-access-denied.txt` 保留普通账号的读取限制证据。

当前已验证开发者账号的两种礼包首次发放与防重复；“未玩过 → 补玩后满足资格”、普通账号的实际领取、打包后的玩家入口、断线恢复及小狗找回流程尚未在真实 Steam 中验证。

主人目前没有“从未玩过 Demo、但能启动 Playtest”的可用账号，该资格变化分支暂缓，不为此次验收要求立即准备新账号。现有成功结果不能替代该分支。

## 2026-11-25 正式领取流程修正与离线回归

根据上述真实返回形态，直接回放到正式平台服务和库存对账方法，先复现、再修正两处问题：

- `SteamGamePlatformService` 原先把全零条目计入变化物品，完整库存也没有回执时误报网络失败。现在忽略没有有效定义、实例或数量的条目，继续完整库存复查；确认没有回执后按“请求成功但未发奖”处理。结果数组也按 API 实际返回数量裁剪。
- `GameData` 原先在完整库存数量未变化时清掉已确认奖励的待同步记录，后续到账会再次触发小狗找回。现在保留这条记录，直到真正的库存增量抵扣它；记录仍通过现有存档字段保存。其他未识别的新增物品继续走原有找回流程。

`DemoLinkTreeSmoke.SteamResults.cs` 在禁用 Steam、隔离内存数据的条件下调用正式处理方法，覆盖全零回调、连续旧库存、已确认奖励记录的 JSON 保存与重载、首次拥有和已有两件时的到账、重复完整库存，以及同种物品后来多出一件时的小狗找回。没有调用 Steam 原生接口或读写玩家存档。界面回归另行验证相同实例的重复领奖回调不会重播奖励或增加数量。

检查结果：C# 编译 0 警告、0 错误；`DemoLinkTreeSmoke.tscn` 完整回归通过，包括慢速成功、领奖后库存同步延迟、断线后恢复、两种参与礼物无发奖后重试、历史回执、渠道隔离及原有 LinkTree 奖励。日志中的 `transport failure` 是测试主动注入的网络失败分支。已查看库存检查遮罩、Playtest 单件奖励表演及 Demo 未发奖提示的进程内截图。

证据位于 `.local-build/linktree-boundaries-before.log`（修正前复现）、`.local-build/linktree-boundaries-final.log`（修正后完整通过）及 `.local-build/linktree-capture/`。这些结果证明正式处理方法和 Mock 界面回归通过，不替代打包后真实账号的资格与发奖验收。本轮没有再请求任何真实 Steam 礼包。

## 本地 Playtest 候选包

2026-11-25 使用 `Build/Build-WindowsPackage.ps1 -Channel Playtest` 生成 `GameBuild/LuckyDogRise-0.6.12-playtest-win-x64.zip`，版本保持 `0.6.12`，构建标识为 `3c54163-dirty`，包含上述未提交修正。文件大小 149,224,279 字节，SHA-256 为 `F7D518FA9A3710BE30829804B9602324CFF85A18E3AB98CFDAB5BBD5F3CCDB79`。同名旧包已保留在 `.local-build/package-backups/20261125-participation-gifts/`。

加密导出、混淆、产物检查和包内启动检查均通过；包内检查禁用 Steam 并使用独立存档目录，同时通过现有筹码、房间页面、牌桌布局及诊断导出回归。沿用当前脚本到期时间：香港时间 2026-12-07 00:00。构建日志为 `.local-build/participation-playtest-package.log`，包内检查日志为 `.local-build/runtime-smoke/`。

候选包尚未上传 Steam，也未执行包内真实领奖。下一轮使用普通玩家流程核对资格、正式回执、奖品到账和延迟同步；已有回执账号先验证不可重复领取，缺少账号的资格变化分支继续暂缓。SteamPipe 的上传内容来自 `.local-build/staging/playtest/`，ZIP 用于保留和分发完整本地产物。

## 2026-11-27 普通账号实测与等待表现

主人通过 Steam 运行 `0.6.13 Playtest (14dbe70-dirty)`，使用 Colin Morgan（尾号 `0275`）完成新版 Demo 和 Playtest 礼包的实际领取。两次请求分别为 `603001 → 503001`、`603002 → 503002`；完整库存依次从 54 增至 71、再增至 73 个实例。Demo 的 16 件装扮数量分别增加 1；主人确认 Demo 重启后入口隐藏、Playtest 单件奖励正确到账。Playtest 领取后的后续启动日志仍读取到 73 个实例，但两个入口同时隐藏尚无单独人工验收记录。

此前该小号持有的是旧回执 `501012/501013`。`d5d031f` 按当时确认的安排更换礼包和回执编号，旧编号保留为墓碑，新入口不继承旧回执；因此不能用旧礼包已领状态要求新版入口隐藏。该原因已对照原对话、历史领取日志、11 月 25 日库存和当前配置核实，证据保存在 `.local-build/participation-claim-audit-20261127-0275/`。

主人反馈正常 Playtest 领取出现“小转圈 → 整页大转圈 → 奖励”。本次日志中没有发奖失败，回执确认后约 1 秒完成完整库存同步。原因是界面把正常的 `InventorySyncing + Trusted` 也统一显示成整页等待。现已调整显示规则：正常领奖及其后续复查继续使用入口小转圈，其他入口保持压暗和禁用，库存就绪后才播放奖励；初次加载和失去库存可信状态时仍使用整页恢复提示。Steam 请求、永久回执及小狗找回机制保持原有处理流程。

本轮不新增 Steam 定义、不再次请求真实礼包、不打包。C# 编译为 0 警告、0 错误；禁用 Steam 的 `DemoLinkTreeSmoke.tscn` 完整回归通过，包含两种礼包各 3 秒的领奖后库存延迟、同步过程中库存转为不可信、断线恢复、无发奖结果及防重复。已查看正常等待、单件奖励和断线状态的进程内截图。证据目录为 `.local-build/claim-sync-ui-20261127/`，通过日志为 `mock-regression-final.log`；界面修正尚未在新的 Steam 包中验收。
