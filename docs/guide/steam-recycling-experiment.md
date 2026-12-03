---
last_editor: Codex
last_edit: 2026-12-03
status: draft
---

# Steam 回收配方实验

## 当前交付范围

本轮已将审阅通过的副本合入正式 `luban-excels/xlsx/Items.xlsx`，完成 Luban 导出、同步游戏数据并生成 Steam schema。主人已上传 Playtest schema；2026-12-03 独立场景确认读到全部 9 条实验定义，并完成第一阶段 9 项真实兑换检查。第二阶段“旧实例后补标签”尚未执行。回收界面和正式玩家入口留待后续开发。

审阅副本：`G:\Workspace\LuckyDogRise_DigitalDrops\luban-workspace\20261202-recycling-experiment\Items - 副本.xlsx`。主人已选择无框审阅。起始正式表、无框快照与交付快照保存在同目录 `records` 中。

- `Item` 的既有 `SteamTags`（AB 列）：106 条装扮追加回收标签，AB3 补充填写规则。品质分布为优秀 27、稀有 31、史诗 26、传说 22；当前没有符合投入条件的普通品质物品。
- `SteamItemDef` 新增 S 列 `Exchange` 和 T 列 `Tags`；第 107–115 行新增 9 条实验定义。
- 转换器读取 `EquipmentSlotConfig` 判定装备类型，校验回收资格、品质、标签和配方引用。`Item.SteamTags` 仍是明确配置；不自动把空值改为可回收。
- 本地单元测试及审阅数据投影校验不证明 Steam 实际兑换成功。只读投影也不是 Luban 正式导出。

2026-12-02 正式导出校验通过：Playtest 234 条、Release 187 条，0 个错误；12 条警告均为保留但停用的历史定义。56 项转换器测试通过。相对上传前基线，新增 9 条实验定义、修改 106 条普通物品的标签，当时预计 `Modified 115/234 item definitions`；缓存刷新结果由 Steam 决定。旧文件快照保留在转换器 `generated/history/`。主人于 2026-12-02 22:58 确认上传后，本地 Playtest 上传基线已更新，与本次生成文件的 SHA-256 一致；此记录不代替真实兑换验证。

本次交给主人上传的文件为 `lucky-steamworks/steam-item-def/generated/steam-itemdefs.playtest.json`（AppID `4972240`）。Release 文件同时生成，但不包含这 9 条测试定义，也未上传。

## 定义与隔离

编号依据当前 `tbsteamitemdefidrange.json` 的 1011 行。`400000–409999` 冻结；既有 `410xxx` 定义保留。本实验使用以下 9 个未占用 ID，全部位于 Playtest 专用区，Release 输出会剔除。

- `411001`：蓝色材料 A，不堆叠；`rarity:rare;recycle_test:rare`。
- `411002`：蓝色材料 B，堆叠；同上标签，用于跨品种及堆叠数量验证。
- `411003`：普通品质材料；`rarity:common;recycle_test:common`，用于错误品质验证。
- `411004`：蓝色但无回收资格的材料；只有 `rarity:rare`，模拟饮品排除。
- `411005`：旧实例对照材料；第一阶段只有 `rarity:rare`，先获得再改定义。
- `411011`、`411012`：两种紫色测试结果，各只有 `rarity:epic`。
- `411101`：标签配方 `recycle_test:rare*10`，结果池 `411011x1;411012x1`。
- `411102`：ID 配方对照 `411001x10`，与上一条使用相同结果池。

普通装扮配置 `recycle:<品质>`，实验材料使用 `recycle_test:<品质>`，避免实验配方匹配真实装扮。不向测试 Generator 填标签，避免生成结果继承投入资格。全部实验定义禁止交易、禁止市场出售、仅游戏内且商店隐藏，无 Promo、无游玩投放。

## 第一阶段：配方与排除规则

正式表合入、Luban 导出、Playtest schema 上传及客户端读取已经完成。上传、客户端读到定义、兑换入账分别核对；不直接上传从审阅表投影得到的校验材料。

2026-12-03 只读核对使用 `TestSteamInventory.tscn -- --recycling-check`，AppID `4972240`，账号 Seanan。全部 9 条定义存在，类型、标签和两条 `exchange` 配方匹配。客户端读取 `411101/411102.bundle` 均返回空值，当时将结果池记为未验证，不据此判定服务器结果池缺失；后续真实兑换已确认产出属于该结果池。只读检查没有库存写操作，日志位于 `.local-build/recycling-preflight/20261203-definitions-confirmed.log`。

诊断入口复用 `TestSteamInventory.tscn`，已增加“回收配方实验”区，按精确材料实例与数量调用 Exchange，不使用主游戏背包模拟消耗。真实操作前记录 SteamID、AppID、定义的 Tags/Exchange/Bundle、完整库存基线，排除同账号其它实例的后台掉落干扰。

开发者账号可使用 `GenerateItems` 准备实验材料；该能力仅用于准备材料，不证明普通玩家有发奖权限。只选择上述测试定义的实例，不调用独立 ConsumeItem，也不消耗任何正式装扮。每次 Exchange 请求仅生成 1 个目标、数量为 1，由 Steam 原子消耗并展开 Generator。

应覆盖：

1. `411102` 收取 10 件 A，得到恰好一件紫色测试结果，作为接口对照。
2. `411101` 分别收取 10 件 A、5 件 A + 5 件 B、单个 B 堆叠的 10 件，均应成功；验证跨品种及堆叠数量。
3. 只有 9 件、掺入 `411003` 或 `411004` 均应失败，前后库存不能发生消耗或发奖。
4. 第一阶段先获得至少 10 件 `411005`，记录每件实例 ID 并保留。其无回收标签时应不能满足 `411101`。
5. 核对每次回调、材料数量变化和结果增量；随机结果必须属于 `411011/411012`，少量样本不作为等概率统计证明。
6. 四项失败用例之后再提交一次合法的 10 件 A 兑换，作为后置对照；整套共 9 项检查。通用失败码不能单独证明排除规则正确。

发生超时或断线时保存请求信息，先复查完整库存，不盲目重复提交。完成读取后销毁 Result Handle。

### 独立场景操作

- 打开 `Scenes/Dev/Tests/TestSteamInventory.tscn`，确认上方为预期 Steam 账号和 AppID `4972240`。
- “只读核对定义与库存”不会发放或消耗物品。
- 勾选当前账号确认后，“准备缺少的测试材料”仅补足 A 44 件、B 15 件、错误品质 1 件、无标签材料 1 件、旧实例材料 10 件。已有数量会扣除，不重复补发全量。
- 再次确认后，“执行第一阶段兑换”按固定 9 项用例运行。开始前检查全部材料足够；只允许 5 个材料 ID 和两个实验配方。其它测试功能在运行期间锁定。
- “只读复查未决请求”核对已有请求与当前完整库存；匹配才解除写入阻止，不重新提交原请求。库存不匹配、账号变化或结果未知时保持停止。

命令行复用同一场景，Godot 参数 `--` 后添加 `--recycling-action=inventory|prepare|test|reconcile`，一次只选一个操作，并指定 `--recycling-steamid=<当前测试账号>`。账号不匹配时在写入前停止。`--disable-steam --recycling-self-test` 执行离线选材、库存差分与句柄复用检查。

请求、原始返回、完整库存及差分逐项保存到 `.local-build/recycling-experiment/<SteamID>/<时间>-<操作>.jsonl`。写入前保存 `pending.json`，验证通过后才删除；场景中断后仍保留阻止重复写入。`legacy-materials.json` 单独保存原始 10 件 `411005` 实例，已有记录不得被新实例覆盖。以上均为诊断文件，不读写主游戏存档。

本次观察到成功发放后短时间内 `GetAllItems` 仍可能返回旧数量，查询时间戳更新也不能替代库存差分。工具只退避重读，无法确认时留下未决请求；此等待策略是工具设置，不是 Steam 的固定延迟承诺。生成堆叠材料的返回中，同一实例可能重复出现并逐步增加数量，因此发放核对使用完整库存差分，不累计回调行数量。

### 2026-12-03 第一阶段结果

环境为开发环境独立场景、真实 Steam Playtest AppID `4972240`，账号 Seanan（`76561199543680302`）。本次该账号成功使用 `GenerateItems` 准备材料；不将此结果推广为普通玩家具有直接发物权限，也不代替正式回收 UI 或普通玩家端到端验收。

- 5 项成功兑换：ID 配方 10A、标签配方 10A、标签配方 5A+5B、单个 B 堆叠扣 10 件，以及失败用例后的合法 10A 对照。每项均实际扣除指定 10 件材料、增加恰好 1 件紫色测试结果，且没有其它库存变化。
- 4 项失败兑换：9A、9A+错误品质、9A+无标签蓝色材料、10 件未补标签旧实例。均返回 `k_EResultFail`，完整库存前后完全一致。前后合法对照成功，不能仅凭这个通用错误码判断其它请求失败原因。
- 最终完整测试套件产出 `411011` 1 件、`411012` 4 件。连同前一轮诊断对照，实验账号累计保留 9 件紫色测试结果；样本不用于证明等概率分布。
- 与本轮实验开始前对比，原有 101 个非实验库存实例的 ID、定义与数量均未改变。原始 10 件 `411005` 实例完整保留，未被重发替换；没有遗留 `pending.json`，测试进程已退出。
- 编译通过，15 项离线安全检查通过，已有 `SteamInventoryPromoSmoke` 离线回归通过。句柄编号复用后会重新归属普通请求，避免后续 Promo/库存按钮丢失回调。

最终报告：`.local-build/recycling-experiment/76561199543680302/20261203-141424-506-test.jsonl`。原始材料清单：同目录 `legacy-materials.json`。运行日志：`.local-build/recycling-preflight/20261203-test-final.log`。首次发材料时曾因完整库存尚未更新而停止，随后通过只读复查确认入账，没有重复提交该请求。

## 第二阶段：旧实例后补标签

在保留第一阶段实例的前提下，只给 `411005.Tags` 追加 `recycle_test:rare`，保留同一 ID、身份和其它规则，按配表流程导出并再次上传 Playtest schema。

当前 10 件旧实例已准备并保留；该行标签尚未修改，第二次上传尚未进行。第一阶段入口会检查旧标签状态，避免在第二阶段配置下误跑旧用例。

客户端确认读取到新标签后，使用第一阶段记录的同一批实例调用 `411101`；再使用后补标签之后新生成的实例对照。记录定义标签、实例属性、回调及完整库存变化。不能删除旧材料重发后声称旧物品兼容，也不能把 GetResultItemProperty 未返回定义级标签单独作为失败依据。

结果将决定正式版已有物品补标签的兼容方案。当前不对这一平台行为下结论。

## 依据

- [Steam Inventory 配方语法](https://partner.steamgames.com/doc/features/inventory/schema#exchange-formulas)
- [ExchangeItems 原子兑换](https://partner.steamgames.com/doc/api/ISteamInventory#ExchangeItems)
- [Item Tags：定义标签与实例标签](https://partner.steamgames.com/doc/features/inventory/itemtags)
- [GenerateItems 开发者限制](https://partner.steamgames.com/doc/api/ISteamInventory#GenerateItems)
