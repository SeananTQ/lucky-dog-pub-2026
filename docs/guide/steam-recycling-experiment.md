---
last_editor: Codex
last_edit: 2026-12-04
status: draft
---

# Steam 回收配方实验

## 当前交付范围

本轮已将审阅通过的副本合入正式 `luban-excels/xlsx/Items.xlsx`，完成 Luban 导出、同步游戏数据并生成 Steam schema。2026-12-03 已完成两轮 Playtest schema 上传与独立场景实测：第一阶段 9 项兑换检查通过，第二阶段原始旧实例与新增实例对照均兑换成功，确认本实验的定义级回收标签可后补并作用于既有物品。回收界面和正式玩家入口留待后续开发。

审阅副本：`G:\Workspace\LuckyDogRise_DigitalDrops\luban-workspace\20261202-recycling-experiment\Items - 副本.xlsx`。主人已选择无框审阅。起始正式表、无框快照与交付快照保存在同目录 `records` 中。

- `Item` 的回收标签：实验开始时在 `SteamTags`（AB 列）显式填写了 106 条。实验完成后的自动化收尾已清空这 106 格并更新 AB3，转换器改按物品类型、投放类型与品质自动生成。生成范围不变：优秀 27、稀有 31、史诗 26、传说 22；当前没有符合投入条件的普通品质物品。
- `SteamItemDef` 新增 S 列 `Exchange` 和 T 列 `Tags`；第 107–115 行新增 9 条实验定义。
- 转换器读取 `EquipmentSlotConfig` 判定装备类型，自动生成符合规则的 `recycle:<品质>` 并校验标签与配方引用。`Item.SteamTags` 只保留其它自定义标签，空值不再表示禁止回收；手填 `rarity:` 或 `recycle:` 会被拒绝。独立实验定义继续使用 `SteamItemDef.Tags` 显式设置标签。
- 本地单元测试及审阅数据投影校验不证明 Steam 实际兑换成功。只读投影也不是 Luban 正式导出。

2026-12-02 正式导出校验通过：Playtest 234 条、Release 187 条，0 个错误；12 条警告均为保留但停用的历史定义。56 项转换器测试通过。相对上传前基线，新增 9 条实验定义、修改 106 条普通物品的标签，当时预计 `Modified 115/234 item definitions`；缓存刷新结果由 Steam 决定。旧文件快照保留在转换器 `generated/history/`。主人于 2026-12-02 22:58 确认上传后，本地 Playtest 上传基线已更新，与当时生成文件的 SHA-256 一致；此记录不代替真实兑换验证。

本次交给主人上传的文件为 `lucky-steamworks/steam-item-def/generated/steam-itemdefs.playtest.json`（AppID `4972240`）。Release 文件同时生成，但不包含这 9 条测试定义，也未上传。

## 定义与隔离

编号依据当前 `tbsteamitemdefidrange.json` 的 1011 行。`400000–409999` 冻结；既有 `410xxx` 定义保留。本实验使用以下 9 个未占用 ID，全部位于 Playtest 专用区，Release 输出会剔除。

- `411001`：蓝色材料 A，不堆叠；`rarity:rare;recycle_test:rare`。
- `411002`：蓝色材料 B，堆叠；同上标签，用于跨品种及堆叠数量验证。
- `411003`：普通品质材料；`rarity:common;recycle_test:common`，用于错误品质验证。
- `411004`：蓝色但无回收资格的材料；只有 `rarity:rare`，模拟饮品排除。
- `411005`：旧实例对照材料；第一阶段只有 `rarity:rare`，先获得再改定义。第二阶段追加 `recycle_test:rare`，已上传并验证原始旧实例兑换成功。
- `411011`、`411012`：两种紫色测试结果，各只有 `rarity:epic`。
- `411101`：标签配方 `recycle_test:rare*10`，结果池 `411011x1;411012x1`。
- `411102`：ID 配方对照 `411001x10`，与上一条使用相同结果池。

普通装扮由转换器生成 `recycle:<品质>`，实验材料显式配置 `recycle_test:<品质>`，避免实验配方匹配真实装扮。不向测试 Generator 填标签，避免生成结果继承投入资格。全部实验定义禁止交易、禁止市场出售、仅游戏内且商店隐藏，无 Promo、无游玩投放。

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

命令行复用同一场景，Godot 参数 `--` 后添加 `--recycling-action=inventory|prepare|test|reconcile|phase2`，一次只选一个操作，并指定 `--recycling-steamid=<当前测试账号>`。账号不匹配时在写入前停止。`--disable-steam --recycling-self-test` 执行离线选材、库存差分、恢复状态与句柄复用检查。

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

2026-12-03 已在保留第一阶段实例的前提下，给 `411005.Tags` 追加 `recycle_test:rare`，保留同一 ID、身份和其它规则。通过 Excel MCP 修改副本的 `SteamItemDef!T111`，同步更新 `D111` 策划备注；仅这两格值改变，工作簿样式未改。合表前备份位于 `luban-excels/bak/auto/20261203-recycling-phase2/Items-before-phase2.xlsx`，该目录不入 Git。

正式 Luban 导出后，仅同步本次有业务变化的 `tbsteamitemdef.json`。转换器相对上一轮已确认上传的 Playtest 基线只修改 `411005.tags`：新增 0、修改 1、缺省 0、总数 234。主人确认网页实际显示 `Modified 1/234 item definitions. Flushed Econ caches: yes.`，与预计修改数一致。Release 187 条内容未变。本地上传基线已更新为第二阶段，旧基线保存在 `generated/uploaded/history/6dc83656181b486b3e383e1acea72addf4d9fbbe3aa781b9cc6c62eba8e662cc/`。

已上传文件：`lucky-steamworks/steam-item-def/generated/steam-itemdefs.playtest.json`，AppID `4972240`，SHA-256 为 `3BCE06AA36AD289B86A53F5AD2B8593B13FACE1F655E4CEC7416EAF33939F45A`。本轮生成快照保存于 `generated/history/78d4c2cc3aada4f33266986d6e048c58192d6df56d7b261d8fde5d4e2cae39f1/`。

执行前已只读确认 Seanan 原始 10 件 `411005` 的实例 ID 和数量未变，没有未决请求。上传前及上传后最初读取仍得到旧 `rarity:rare`，标签不一致时校验阻止了兑换。随后修正测试入口过早读取缓存并退出的问题：请求刷新后至多等待 15 秒更新回调，再逐项比较定义；未收到回调也必须所有必要属性匹配才能继续，不能只凭 ID 存在放行。最终收到定义更新回调并读到新标签后才开始写操作。该等待上限是诊断工具设置，不是 Steam 生效时限。首次通过日志：`.local-build/recycling-preflight/20261203-phase2-refreshed-properties.log`。第一阶段入口另检查旧标签状态，避免在第二阶段配置下误跑旧用例。

上传后使用同一独立场景的“第二阶段：验证旧实例补标签 + 新实例对照”，或 `--recycling-action=phase2 --recycling-steamid=76561199543680302`：

1. 先核对账号、后台新标签及不可堆叠配置；要求原始 `legacy-materials.json` 存在，锁定其中的同一批实例，不用其它 `411005` 替换。
2. 使用原始 10 件调用 `411101`。成功必须精确扣除这些实例并增加一件紫色测试结果；已知拒绝必须完整库存不变。超时、身份变化和未知结果均停止。
3. 再生成 10 件新的 `411005`，从完整库存增量中固定其新实例 ID，要求与旧实例和发放前库存均不重合；随后用相同配方兑换作对照。
4. 每步核实后先原子保存 `phase2-state.json`，再解除 `pending.json`。中断后只读复查并恢复已证实进度，不重发未决请求；完成后再次运行仅报告已保存结果，不再消耗或重发材料。旧实例清单始终不覆盖。

工具记录定义标签、实例 `tags` 属性、回调及完整库存变化；实例属性读取为空或不可用不单独判作失败。新实例对照成功后才能解释旧实例结果；旧失败、新成功也只记录观测差异，不把通用 `k_EResultFail` 当作平台规则证明。

本地准备验证：C# 编译 0 警告/0 错误，27 项离线检查、56 项转换器测试及既有 `SteamInventoryPromoSmoke` 通过；Wick 读取场景为 51 节点，新增按钮绑定正确。离线日志位于 `.local-build/recycling-preflight/20261203-phase2-selftest.log` 与 `20261203-phase2-promosmoke.log`。这些结果不替代上传后的真实兑换。

### 2026-12-03 第二阶段结果

香港时间 22:38 完成，账号仍为 Seanan（`76561199543680302`），AppID `4972240`。本轮只执行三笔库存写请求：旧实例兑换、生成新对照材料、新实例兑换，均返回 `k_EResultOK` 并经完整库存差分核实。

- 旧实例：原始 `510757853464553664` 至 `510757853464553673` 共 10 件 `411005` 精确消耗；产出 `411011` 一件，实例 `510757853464578989`。原始记录没有覆盖或替换。
- 新实例：在新标签生效后生成 `510757853464579208` 至 `510757853464579217` 共 10 件 `411005`，与旧实例完全不同；随后全部精确消耗，产出 `411012` 一件，实例 `510757853464579462`。
- 原有 101 个非实验库存实例的 ID、定义与数量全部不变。没有重复发放或重复消费请求，未遗留 `pending.json`；测试进程已退出。
- 两批实例的 `GetResultItemProperty("tags")` 都未返回可读值，但实际配方均匹配成功；因此不能以实例属性不可读否定定义标签效果。
- 完整库存多次暂时返回旧内容，工具只等待并重读，最终确认了每一步变化；成功回调没有被直接当作库存入账证明。

报告：`.local-build/recycling-experiment/76561199543680302/20261203-143707-238-phase2.jsonl`；完成状态：同目录 `phase2-state.json`；运行日志：`.local-build/recycling-preflight/20261203-phase2-exchange.log`。原始 `legacy-materials.json` 继续保留作证据，其中的旧物品已经在本次成功兑换中消耗，不能再用于首次后补标签实验。

结论限于本实验的定义级标签与标签配方：后补 `recycle_test:rare` 能使此前已经发放、当时没有该标签的物品参与兑换，无需先销毁重发旧物品。正式物品使用 `recycle` 标签的生产配方、玩家保留至少一件的规则、功能解锁、UI 和普通玩家端到端流程仍待实现及验收；本实验不自动开放这些功能，也不证明实例级动态标签的迁移行为。

## 标签自动化收尾

2026-12-03 已将普通物品回收标签从手填改为转换器生成。资格沿用实验配表规则：存在装备位、不是饮品、投放类型为装扮盲盒或活动奖励、品质为普通至传说。初始、已下架、仅调试、神话与特殊品质排除；爪部装扮按相同规则处理。此次没有修改回收奖池、配方或开放玩家入口。

2026-12-04 新增的 `Disabled=7`（已废弃）同样不生成回收标签；`Retired=5`（已下架）继续保留穿戴，但不因此获得回收资格。该规则只说明当前标签生成范围，不表示正式回收功能已经开放；两种状态的客户端行为见 [物品默认穿戴规则](../game-design/物品默认穿戴规则.md#已下架与已废弃)。

使用 Excel MCP 在无框副本清理 Item 的 106 个 `recycle:` 值并更新 AB3，核对其它单元格值、格式、行列尺寸与合并区域均未变化，再备份合入正式 `luban-excels/xlsx/Items.xlsx`。工作目录为 `G:\Workspace\LuckyDogRise_DigitalDrops\luban-workspace\20261203-recycle-tags-auto`，正式表备份位于 `luban-excels/bak/auto/20261203-recycle-tags-auto/Items-before.xlsx`。Luban 正式导出后同步两份 `tbitem.json` 与仅字段备注变化的 `Item.cs`，没有手改生成类型。

57 项转换器测试通过，覆盖自动生成各品质标签、装备位与爪部装扮识别、排除条件、手填保留标签拦截，以及自定义标签保留。Playtest 234 条、Release 187 条输出与清理前逐字节一致；Playtest 与已上传基线一致，预测修改数为 0/234，因此本次无需上传。两阶段真实实验结论保持不变。

## 依据

- [Steam Inventory 配方语法](https://partner.steamgames.com/doc/features/inventory/schema#exchange-formulas)
- [ExchangeItems 原子兑换](https://partner.steamgames.com/doc/api/ISteamInventory#ExchangeItems)
- [Item Tags：定义标签与实例标签](https://partner.steamgames.com/doc/features/inventory/itemtags)
- [GenerateItems 开发者限制](https://partner.steamgames.com/doc/api/ISteamInventory#GenerateItems)
