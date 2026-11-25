---
last_editor: Codex
last_edit: 2026-11-25
status: draft
---

# 试玩礼物的 Steam 资格独立验证

本次验证 `played:AppID/2` 的资格与一次性发放行为。独立场景调用真实 `AddPromoItem`，成功时只向测试账号发放专用测试标记；正式礼包 `603001/603002` 保留到完整客户端验收。测试标记也会留在 Steam 库存，消耗的是对应测试礼包的一次性领取记录。

Steam 负责核验 Promo 规则，Promo 可以是 Bundle。接口接受请求或返回成功，均不等于已发奖；结果可能为空。判断时同时保存回调与完整库存证据。[Steam Promo 规则](https://partner.steamgames.com/doc/features/inventory/schema#PromoItems)、[AddPromoItem](https://partner.steamgames.com/doc/api/ISteamInventory#AddPromoItem)。

## 测试配表

工作副本：`G:\Workspace\LuckyDogRise_DigitalDrops\luban-workspace\20261125-participation-promo-test\Items 副本.xlsx`，`SteamItemDef!A103:R106` 为本次新增四行。主人审阅后，已于 2026-11-25 去除本轮深蓝色边框并合入 `luban-excels/xlsx/Items.xlsx`；带框交付版本留存在 `records` 目录。

- `410105`：Demo 测试 Bundle，规则 `played:5220880/2`，内容仅 `410005x1`。
- `410106`：Playtest 测试 Bundle，规则 `played:4972240/2`，内容仅 `410006x1`。
- `410005/410006`：两种独立测试标记；没有 Promo 规则，不能单独领取。
- 四条定义均隐藏、不可交易、不可上市场。未新增 Item 或 LinkTree 条目，不发正式装扮。
- ID 来自当前 `tbsteamitemdefidrange.json` 的 `410000–499999` 新测试区，延续现有 `41000x` 标记和 `41010x` 礼包编号；原有定义与冻结区保持原义。

目前已完成合表与内存转换器校验，尚未执行 Luban 导出或上传 SteamDef。正式表导出后，新定义应仅出现在 Playtest schema，Release schema 不应变化。`records` 目录保留原表指纹、无框副本、带框交付快照、合表记录和校验结果；合表前的正式表备份位于 `luban-excels/bak/20261125-182404-participation-promo/Items.xlsx`。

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

2026-11-25 本地检查：C# 编译通过；上述离线回归通过；进程内截图已检查。四行副本配置通过现有 SteamDef 转换器的内存校验，仅增加四条 Playtest 定义，原有 Playtest 定义及 Release schema 保持一致。真实 Steam 验证尚未开始。
