---
last_editor: Codex
last_edit: 2026-12-07
status: draft
---

# SteamItemDef 表说明

主人日常操作以 [Steam ItemDef 转换器与上传流程](../../lucky-steamworks/steam-item-def/README.md)为入口；本文保留字段和业务规则说明。ItemDef ID 分段的唯一权威来源是 [SteamItemDefIdRange 导出数据](../../lucky-dog-rise/Data/Json/tbsteamitemdefidrange.json)。

本文记录已经导出到项目目录的直接奖励 ItemDef 数据和转换器规则。常规标准券、新手券和盲盒招待券已退出客户端运行时；旧定义因 Steam ItemDef 不可复用而继续保留，旧 PlaytimeGenerator 通过 `use_drop_limit=true`、`drop_limit=0` 停止发放。新版 schema 已上传到 Playtest AppID，直接奖励客户端、进度回执、Mock 回归和开发者帐号真实 Steam 核心回归已经完成。目标行为以 [盲盒系统设计](盲盒系统设计.md) 为准。

所有 Schedule 时间字段均填写真实秒，不再经过全局等待倍率。Steam 资格由每条平台 Schedule 的 `SteamDropIntervalSeconds` 明确配置，转换器只负责按分钟向上取整；`StartSeconds` 和 `IntervalSeconds` 只控制客户端展示节奏，不再参与 Steam 资格推导。旧的资格提前量和整队列激活预算不再参与转换。请求失败、超时或结果未知时遵守 65 秒公共节流继续复查或重试；展示点没有可信奖励则按当前 Schedule 的 `FallbackBlindBoxId` 进入本地 Fallback。

完整库存同步不再把所有服务器新增数量标记为 New。客户端在请求前保存实例级库存基线，优先读取本次回调实例，并在结果未知时通过可信完整库存差量定位合法候选；只有能够归因到当前盲盒准备事务的实例才进入待揭晓状态。首次同步和无法归因的普通对账只静默修正拥有数量，不批量添加 New、不自动装备，也不触发获得型反馈。

`BlindBox` 保留默认支付规则，`BlindBoxSchedule.CostChipsOverride` 只覆盖特殊展示机会：正数覆盖成本，`0` 继承，负数表示免费并以绝对值作为删除线参考价格。Schedule 1001 配置为 `-1000`，其正常装扮和本地 Refreshment Fallback 均免费显示删除线 1000；迟到装扮使用 BlindBox 默认价格。

## 功能定位

回收实验：转换器已支持 `Exchange`（兑换材料配方）和 `Tags`（定义标签），两列及 9 条 Playtest 实验定义已合入正式 Excel，完成 Luban 导出及两轮 schema 上传；2026-12-03 第一阶段 9 项真实兑换检查通过，第二阶段为 `411005` 追加标签后，原始旧实例与新增实例对照也均兑换成功。普通物品的回收标签现由转换器依据装备类型、投放类型与品质自动生成，`Item.SteamTags` 只填写其它自定义标签，不在此表复制正式物品。独立实验定义仍使用本表 `Tags`。上述结果不代表正式回收功能已经开放；实测范围和库存证据见 [Steam 回收配方实验](../guide/steam-recycling-experiment.md)。

`SteamItemDef` 表是 Lucky Dog Rise 的 Steam Inventory 平台规则源。它主要描述没有对应本地 `Item` 行的回执、Bundle、Generator、PlaytimeGenerator，以及必须保留的历史定义。

本表不是玩家实际库存，也不直接描述游戏本地背包。Steam 为每一位玩家实际生成的物品称为库存实例；本表中的每一行只是生成该类实例时使用的定义。

实际装扮、饮品和卡背等游戏物品仍由 `Item` 表统一管理。转换器合并 `SteamItemDef` 与 `Item` 的 Steam 映射后，生成最终可上传的 Steam schema。

## 与本地 Item 表的关系

`Item` 表描述游戏里的实际内容道具，并通过 `SteamItemDefId` 等字段生成对应的 Steam `item` 定义。实际道具不应在 `SteamItemDef` 表里再复制一行。

`SteamItemDef` 表管理 LinkTree 回执、新手进度回执、Bundle、Generator 和 PlaytimeGenerator 等平台规则定义。`BlindBoxSchedule.SteamPlaytimeGeneratorItemDefId` 指向直接奖励 PlaytimeGenerator；该定义以数量 1 引用一个盲盒奖励池 Generator，转换器再沿 Schedule 的 `BlindBoxId` 生成或校验奖池。客户端调用 `TriggerItemDrop` 后，Steam 在同一次操作中递归展开并把最终具体装扮写入库存。

当 LinkTree 奖励已有道具时，`LinkTree.RewardItemId` 直接填写原有 `Item.Id`，不复制一行新的本地道具数据。每条可领奖入口同时引用一个永久回执和一个领取 Bundle：`SteamReceiptItemDefId` 用于判断是否已经领取，`SteamClaimBundleItemDefId` 是客户端调用 `AddPromoItem` 的目标。

```mermaid
flowchart LR
    LinkTree[LinkTree 行] -->|RewardItemId| Item[Item: 实际奖励道具]
    LinkTree -->|SteamReceiptItemDefId| Receipt[SteamItemDef: 永久领奖回执]
    LinkTree -->|SteamClaimBundleItemDefId| ClaimBundle[SteamItemDef: 领取 Bundle]
    ClaimBundle -->|Bundle 内容| Receipt
    ClaimBundle -->|FixedItem 时包含| SteamItem[Item.SteamItemDefId]
    ClaimBundle -->|调用 AddPromoItem| SteamInventory[Steam Inventory]
    SteamInventory -->|完整库存包含回执| Complete[确认首次领取]
    SteamInventory -->|不包含回执| RefuseReward[不完成领奖]
```

## 停止产出与保留历史定义

`Item.AcquisitionType=Retired(5)` 表示已下架、老玩家仍可使用；`Disabled(7)` 表示已废弃、客户端不再显示或使用。两者均停止新增产出，保留 Item 行、Steam ItemDef ID 和历史库存映射，不复用编号，也不通过删除定义来代替停产。客户端规则见 [物品默认穿戴规则](物品默认穿戴规则.md#已下架与已废弃)；本轮新增枚举与物品状态已审阅、合入正式 Excel 并完成 Luban 导出。

2026-12-04 主人已上传 Playtest schema，后台返回 `Modified 32/246 item definitions. Flushed Econ caches: yes.`，与上传前预测一致。真实 Steam 只读核对确认：218 条客户端必需定义齐全、新增 12 款帽子定义可读取、6 个旧礼包仅含回执、2 个 LinkTree 礼包已改为新帽子，当前账号库存读取成功。此次只读检查未执行发奖、掉落或消耗；客户端接口未返回的 PlaytimeGenerator 定义及随机 Generator 权重配方不属于该检查的已验证范围。

同日，主人分别通过编辑器和 Steam 客户端启动游戏进行实际检查，均未发现问题，本轮 Playtest 物品废弃与配置调整验收通过。Release 尚未上传本轮配置，后续另行处理。

先移除盲盒、LinkTree 及所有仍导出的 Bundle/Generator 中的奖励引用，再生成并上传覆盖服务器配方。旧 LinkTree 可以禁用并清空奖励、回执和礼包引用，保留墓碑备注；对应历史领奖 Bundle 先保持启用且只包含永久回执，确认已上传停奖配置后再考虑停止导出。停止导出本身不会覆盖服务器旧配方。

转换器检查所有导出的配方，包括已经没有 LinkTree 入口引用的旧礼包；发现继续产出已下架或已废弃物品时阻止生成。启用的 LinkTree 固定奖励同样不得引用这两类物品。

`SteamGameOnly` 控制 Steam 背包展示，`SteamHidden` 是定义的隐藏设置，二者与客户端物品生命周期分开管理，本轮不自动改动。显式设为 `SteamHidden=TRUE` 的 Item 不要求出现在客户端获取的公开定义列表中，但继续保留库存 ID 映射；不能对所有已废弃物品一概跳过缺定义检查。

### 下架或废弃的配表操作

1. 在 Item 的 `AcquisitionType` 下拉菜单中选择「已下架」或「已废弃」，保留 Item 行及已发布的 Steam ItemDef ID。已下架且继续供玩家使用的物品保持 `IsHiddenInBag=FALSE`，保留美术资源。两种状态都不要求通过改名表达，也不自动修改 `SteamHidden`。
2. 清理该物品的盲盒权重及活动奖励引用。仍开放的 LinkTree 入口改为有效奖励；已经停用的入口禁用并清空奖励、回执和礼包引用，保留墓碑备注。
3. 检查 SteamItemDef 中所有旧 Bundle／Generator，包括已经没有入口引用的定义。旧领奖 Bundle 先保留启用，仅留下原来的永久回执；同时清理停产物品自身的 Promo、兑换或购买产出配置。不能只把 `IsEnabled` 改为 FALSE，因为停止导出不会覆盖 Steam 已有配方。
4. 完成 Luban 导出，在转换器重新读取并校验。检查对应渠道的生成结果、预计修改数量及回滚快照；任何仍产出已下架或已废弃物品的配方均应先修正，再由主人上传。Playtest 与 Release 独立处理，不能因一边通过而确认另一边已上传。
5. 上传后核对 Steam 提示，再在转换器确认该渠道文件已上传。验证库存同步、已下架物品继续穿戴、已废弃物品隐藏及旧装备／预设清理；涉及奖励替换时另行核对实际领奖。保留历史定义和 ID 台账，只有确认服务器旧奖励已移除后，才考虑让旧回执礼包停止导出。

通过转换器校验只说明本地输入和生成配方符合规则，不能代替服务器上传与玩家实际验证；只读库存检查也不能证明未调用的发奖、掉落或兑换流程已经通过。

## LinkTree 领取定义

每条启用真实领奖的 LinkTree 入口由两条 SteamItemDef 组成。具体 ItemDef ID 属于环境配置，测试版和正式版可以更换，业务规则不依赖某个固定数字段。

永久回执统一使用以下规则：

1. `Type=Item`。
2. `PromoRule=manual`。
3. `GrantedManually=TRUE`。
4. `Tradable=FALSE`、`Marketable=FALSE`。
5. `GameOnly=TRUE`、`StoreHidden=TRUE`。
6. `AutoStack=FALSE`。
7. `Bundle` 留空。

领取 Bundle 统一使用以下规则：

1. `Type=Bundle`。
2. `PromoRule=manual`。
3. `GrantedManually=TRUE`。
4. `Tradable=FALSE`、`Marketable=FALSE`。
5. `GameOnly=TRUE`、`StoreHidden=TRUE`。
6. `AutoStack=FALSE`。
7. `Bundle` 必须包含该入口的永久回执，且配方由奖励类型决定。

领取 Bundle 配方规则：

1. `RewardType=None` 或 `FixedChips`
   - 只包含永久回执。
2. `RewardType=FixedItem`
   - 包含一张永久回执和配置的全部物品。单件取 `RewardItemId`，固定物品组取 `RewardItemIds`，逐项映射到 `Item.SteamItemDefId`，每件一份。
3. `RewardType=BlindBox`
   - 尚未迁移到直接奖励架构；转换器拒绝启用的真实领奖入口，不能用旧券配方继续导出。
4. `RewardType=SequentialPack`
   - 当前未实现，不允许配置为启用的真实领奖入口。

客户端在玩家完成 LinkTree 的打开流程后，对领取 Bundle 调用 `AddPromoItem`。Steam 展开 Bundle 后返回其中的最终物品，Bundle 本身不会保留在库存中。永久回执不销毁，用于启动同步、领奖回调和中断恢复时判断该奖励是否已经领取。

固定物品由 Steam 直接写入玩家库存，再由完整库存同步映射到本地 `Item` 和背包。客户端不得根据 `RewardItemId` 直接添加本地物品，因此篡改本地表不能改变 Steam 实际发放内容。固定筹码不进入 Steam Inventory；永久回执确认后，客户端按 `RewardChips` 增加本地筹码。

## 回执生命周期与测试限制

`AddPromoItem` 发放的是一次性 Promo。接口接受请求或返回 `k_EResultOK`，不代表领取 Bundle 一定展开了新物品；玩家不符合资格或该 Promo 已经发放过时，结果仍可能成功，但其中不包含任何新增物品。客户端只有在返回结果或后续完整库存中实际确认永久回执后，才能完成领奖状态并发放本地筹码。

`ConsumeItem` 只会永久删除指定库存实例，不会重置 Steam 服务器对该账号保存的一次性 Promo 发放记录。回执被消耗后，再次对同一个领取 Bundle 调用 `AddPromoItem` 可能仍返回成功，但不会重新生成回执。因此，LinkTree 永久回执在正式业务中不得被消耗，也不能将 `ConsumeItem` 作为重置领奖资格的调试手段。

`GenerateItems` 可以为发行商组内的开发者账号生成测试实例，但它不会重置一次性 Promo 的发放记录。该接口只适合恢复测试账号中被误删的实例或验证库存读取，不适合验证完整的首次 `AddPromoItem` 领奖流程。

完整重测首次领奖流程时，应使用该 Steam 账号从未领取过的新领取 Bundle 与永久回执组合，或使用另一个测试账号。独立 Steam Inventory 测试场景中的消耗和生成功能均会真实修改当前开发者账号的库存。

## 新手进度回执

`BlindBoxSchedule.SteamCompletionReceiptItemDefId` 用于配置粗粒度的新手流程完成凭证。字段为 `0` 时该 Schedule 不写进度回执；正数必须指向一条启用、安全且永久的 `SteamItemDef`。当前配置为：

1. Schedule 1005 → ItemDef `500005`，表示前 5 个新手展示机会已经完成。
2. Schedule 1012 → ItemDef `500012`，表示全部 12 个新手展示机会已经完成。

进度回执必须满足以下规则：

1. `Type=Item`、`PromoRule=manual`、`GrantedManually=TRUE`。
2. `Tradable=FALSE`、`Marketable=FALSE`、`AutoStack=FALSE`。
3. `GameOnly=TRUE`、`StoreHidden=TRUE`，不向玩家展示为可使用物品。
4. `Bundle` 留空；回执通过对自身 ItemDef 调用 `AddPromoItem` 发放，不嵌入 PlaytimeGenerator 或装扮 Generator。
5. 一条回执只能映射一个非循环 Schedule；循环 Schedule 不得配置。
6. Release 业务配置不得引用 Playtest 专用 ID 段。

回执在对应前台奖励真正领取后发放，与 Steam 是否为本次展示提供装扮无关，因此本地 Schedule 奖励和 Fallback 同样能够推进检查点。客户端只保存一个最高待补交回执；可信库存中已经存在较高检查点时，只向前恢复本地新手进度，不回退现有进度，也不替换已锁定气球或进行中的表演。

这套回执不是逐条云存档。它只降低换机后的最大重跑长度，不直接恢复本地筹码、消耗品、装备、New、统计或精确倒计时。Refreshment 消耗品数量和装扮预设由独立的 Steam Cloud 文件恢复；筹码由 Steam Stats 累计账本恢复，具体边界见 [Steam 云存档与装扮预设设计](Steam云存档与装扮预设设计.md)。

相关 Steam 官方说明：[ISteamInventory::AddPromoItem、ConsumeItem 与 GenerateItems](https://partner.steamgames.com/doc/api/isteaminventory)。

## 字段说明

### 基础识别

`Id`

Steam Inventory 的 ItemDef ID。每个 AppID 内唯一；发布并投入使用后不得改作其它用途。非创意工坊物品 ID 必须小于 `1000000`。

Steamworks 网页后台不能重命名或迁移已发布的 ItemDef ID。主人于 2026-08-13 将已存在定义 `404011` 的 ID 编辑为 `404021` 并保存后，Steam 新增了 `404021`，原有 `404011` 仍然保留，形成两个定义并存。此操作应理解为“以新 ID 创建定义”，不能用于删除、替换或回收旧 ID；旧定义需要退役时仍应保留原 ID，并通过对应的隐藏或停发参数处理。

`Key`

稳定机器名，用于转换脚本、日志和策划识别。发布后不要改名。

`Type`

Steam 物品定义类型，使用 `ESteamItemDefType` 枚举。转换到 Steam schema 时会映射为 Steam 要求的小写字符串。

`Name`

Steam 后台的英文名称。`GameOnly=TRUE` 的内部回执不会向玩家显示，但仍应填写稳定、容易检索的英文名称。

`Description`

Steam 后台的英文说明。内部回执可使用简短技术说明。

`IsEnabled`

是否参与 Steam ItemDef 配置导出。已发布且不再使用的定义不应复用 ID；需要停止发放时应关闭促销资格或停用对应业务入口。

当前转换器不输出 `IsEnabled=FALSE` 的行；省略一行不等于向 Steam 提交删除，也不能用来撤销已经产生的库存实例。已经发布的定义必须保留原表行和 ID 台账，不得复用 ID。需要退役的 PlaytimeGenerator 应先保持启用，以 `SteamUseDropLimit=TRUE`、`SteamDropLimit=0` 上传停发配置；确认 Steam 已收到后，后续才可关闭本地导出。其它定义停用时应同步检查其业务入口、促销资格和现有库存的定义需求。

`SteamUseDropLimit`

是否为没有被启用 Schedule 引用的 PlaytimeGenerator 显式输出 Steam `use_drop_limit`。活动中的投放上限仍由 `BlindBoxSchedule.MaxGrantCount` 自动生成，不在本字段重复维护。

`SteamDropLimit`

与 `SteamUseDropLimit` 配套的 Steam 永久投放上限。已发布但需要停止发放的 PlaytimeGenerator 保留原定义，并填写 `SteamUseDropLimit=TRUE`、`SteamDropLimit=0`。非 PlaytimeGenerator、活动中的 Schedule Generator 以及不需要显式限制的定义统一填写 `FALSE/0`。

### 促销与发放

`PromoRule`

Steam 的 `promo` 属性原文。支持复杂规则，因此使用字符串而不是项目枚举。

常用填写：

1. `manual`
   - 仅在客户端显式调用 `AddPromoItem` 或 `AddPromoItems` 时检查和发放。
   - LinkTree 永久回执与领取 Bundle 都使用此值。

2. `owns:2583700`
   - 正式 AppID 的拥有者满足促销资格。
   - 适合低价值的全员补偿；客户端调用 `GrantPromoItems` 后领取。

`GrantedManually`

是否只允许通过指定 ItemDef 的 `AddPromoItem` 或 `AddPromoItems` 发放。LinkTree 永久回执与领取 Bundle 填写 `TRUE`，避免被通用 `GrantPromoItems` 意外领取。

### Steam 社区可见性

2026-12-07 Steam 客服已确认：原 ItemDef 后续开启 `marketable=true` 并设置 `game_only=false`，既有库存实例也会采用新设置，不需要重发；`tradable` 可保持 `false`。更新后需确认外观缓存刷新。Playtest/Demo 不能执行市场上架，真实上架与成交须使用主游戏 AppID，并满足经济可见性和账号资格要求。主人决定市场功能上线后再做；客服结论、未实测边界及隔离测试方案见 [Steam 物品市场流通与描述策略](../future-features/steam-item-market-and-description-strategy.md#steam-客服确认)。

`Tradable`

是否允许在 Steam 玩家之间交易。永久回执、补偿回执、内部令牌通常填写 `FALSE`。

`Marketable`

是否允许在 Steam 社区市场出售。内部令牌通常填写 `FALSE`。

`GameOnly`

是否只在游戏内使用。填写 `TRUE` 时，物品不会显示在 Steam 背包和新物品通知中。永久领奖回执和内部资格令牌填写 `TRUE`。

`StoreHidden`

是否在 Steam Item Store 隐藏。非售卖物品填写 `TRUE`。

`AutoStack`

同一 ItemDef 的多次发放是否自动堆叠为一个库存实例。一次性永久回执不需要堆叠，填写 `FALSE`；可累积的消耗品可视业务需要填写 `TRUE`。

### 复杂物品

`Bundle`

仅 `Bundle`、`Generator` 和 `PlaytimeGenerator` 使用的内容配方。

1. `Bundle`
   - 填固定内容，例如 `<ReceiptItemDefId>x1;<RewardItemDefId>x1`。
   - Steam 发放礼包时自动展开为这些实际物品。
   - LinkTree 领取 Bundle 使用显式固定配方，不使用 `@AUTO`。

2. `Generator`
   - 填随机权重，例如 `100101x80;100102x20`。
   - Steam 发放生成器时按权重产生结果；生成器本身不会保留在玩家库存中。
   - 填 `@AUTO` 时，转换器会根据引用它的 `BlindBox`、`BlindBoxRarityRate`、`BlindBoxItemWeight` 和 `Item` 生成完整奖池。

3. `PlaytimeGenerator`
   - 当前项目用于直接准备盲盒装扮，必须以数量 1 引用一个 Generator 奖励池，例如 `301001x1`。
   - 客户端在合适时机调用 `TriggerItemDrop`，Steam 根据游玩时间、冷却和投放上限决定是否发放，并递归展开 Generator 返回最终具体物品。

普通 `Item` 和本来就没有内容配方的定义留空。不要使用“留空表示自动生成”的隐含约定。

## Generator 自动奖池

`@AUTO` 只允许用于 `Type=Generator`。转换器沿 `BlindBoxSchedule → PlaytimeGenerator.Bundle → Generator` 找到对应盲盒，再按与游戏本地盲盒相同的两阶段逻辑生成 Steam 的单层权重：

```text
物品最终概率 = 该品质概率 * 物品在该品质内的权重 / 该品质候选物品总权重
```

品质概率来自 `BlindBoxRarityRate`。品质内候选物品及权重来自对应盲盒启用的 `BlindBoxItemWeight` 行；品质和获取类型仍读取 `Item`，不再读取旧的 `Item.StandardBoxWeight`、`Item.NewbieBoxWeight` 等权重列。转换器会把最终概率缩放为总量 `1000000` 的整数权重，并在生成前检查以下问题：

1. 启用品质缺少正概率。
2. 正概率品质没有可用候选物品。
3. 候选物品没有填写 `SteamItemDefId`。
4. 多个盲盒共用同一个 `@AUTO` Generator，但生成结果不同；生成结果完全一致时允许复用。

因此，Steam 不需要先随机品质再随机物品。品质仍是本地策划结构，转换器负责把它无损展平为 Steam Generator 可以读取的单层奖池。

`Item.ItemRarity` 会自动生成 Steam 的小写 `rarity:` 标签；符合装备类型、投放类型和品质规则的物品还会自动生成 `recycle:` 标签。`Item.SteamTags` 只填写其它自定义标签；手工填写 `rarity:` 或 `recycle:` 会被转换器拒绝，避免与自动生成规则冲突。

## PlaytimeGenerator 直接奖励投放

`BlindBoxSchedule.SteamPlaytimeGeneratorItemDefId` 指向负责该行投放资格的 PlaytimeGenerator。每个 PlaytimeGenerator 只能对应一条 Schedule，其 `Bundle` 必须以数量 1 引用一个 Generator 奖励池，关系如下：

```text
BlindBoxSchedule.BlindBoxId = <BlindBoxId>
PlaytimeGenerator.Bundle = <RewardGeneratorItemDefId>x1
RewardGenerator.Bundle = @AUTO 或显式最终物品权重
```

转换器直接依据 Schedule 中的真实秒字段生成分钟级参数。一次性和循环 Schedule 使用相同公式：

```text
drop_interval = max(1, ceil(SteamDropIntervalSeconds / 60))
drop_window = max(1, ceil(SteamDropWindowSeconds / 60))
drop_max_per_window = SteamDropMaxPerWindow
```

配置了 PlaytimeGenerator 的 Schedule 必须显式填写正数 `SteamDropIntervalSeconds`。`SteamDropWindowSeconds=0` 时不输出窗口属性，并要求 `SteamDropMaxPerWindow=0`；启用窗口时最大次数必须为 `1..10`。启用 Schedule 的 `MaxGrantCount >= 0` 时生成 `use_drop_limit=true` 和相应 `drop_limit`；无限循环生成 `use_drop_limit=false`。

## PlaytimeGenerator 独立资格激活规则

Steam 官方文档明确说明：

1. `TriggerItemDrop` 的目标必须是 `playtimegenerator`。
2. 普通客户端调用时，接口接受请求并返回 `true`，不等于已经发放物品。
3. 玩家符合资格时，结果中包含 Steam 新生成的物品；不符合资格时，结果是空集合。
4. `drop_interval` 以分钟为单位。为某个 PlaytimeGenerator 配置任何独立掉落参数后，该 Generator 的授予资格会在 Generator 级别单独跟踪，不与其它 Generator 共享。

官方文档没有明确说明“新建且从未请求过的 PlaytimeGenerator 从哪一刻开始累计自己的游戏时间”。因此，本项目使用全新 ItemDef 进行了受控对照实验。以下结果是 Playtest AppID `4972240` 在 2026-08-13 的真实 Steam 实测结论，不是从文档措辞推导出的假设。

### 对照实验

实验 Generator `410001` 与 `410002` 使用相同配置：`drop_interval=5`、`use_drop_limit=true`、`drop_limit=1`，并指向同一合法装扮奖池。两个 ID 在实验前均未被调用过。

`410001` 的过程：

1. 上传生效后等待约 7 分钟，但不运行游戏。
2. 第一次调用 `TriggerItemDrop(410001)`，Steam 接受请求但返回空结果。
3. 第一次调用后运行游戏约 7 分钟。
4. 第二次调用成功，Steam 返回并写入一件具体装扮。

`410002` 的反向对照：

1. 上传生效后不调用该 Generator。
2. 先运行游戏约 9 分钟，超过其 5 分钟 `drop_interval`。
3. 第一次调用 `TriggerItemDrop(410002)`，Steam 接受请求但仍返回空结果。
4. 第一次调用后，不运行游戏，空等约 8 分钟。
5. 第二次调用，还是返回空。
6. 第二次调用后，运行游戏约 7 分钟。
7. 第三次调用成功，Steam 返回并写入一件具体装扮。

两组结果共同排除了以下解释：

1. 资格不是从 ItemDef 上传或生效后的自然时间开始累计，否则 `410001` 第一次调用应当成功。
2. 新 Generator 不会直接追溯账号此前累计的应用总游玩时长，否则两个新 ID 的第一次调用都应当成功。
3. 新 Generator 在第一次调用前发生的有效游玩没有满足其独立资格，否则 `410002` 第一次调用应当成功。
4. 第一次调用后的自然等待本身不会推进资格；`410002` 激活后空等约 8 分钟仍为空，随后运行游戏约 7 分钟才成功发放。

因此，Lucky Dog Rise 对当前 Steam Playtest 行为采用以下工程规则：

> 对于配置了独立掉落参数、且该账号从未调用过的新 PlaytimeGenerator，第一次成功提交的 `TriggerItemDrop` 视为该 Generator 独立游玩资格的激活点。首次调用前的账号历史总时长、ItemDef 发布后的自然时间，以及首次调用前新发生的游玩时间，都不能当作该 Generator 已经积累的可用资格。首次调用通常返回空结果；此后只有有效游玩时间会推进该 Generator 的独立资格，单纯经过自然时间不会推进。

这是当前 AppID 与 Steam 后端的重复实测行为，应作为客户端和转换器设计的约束。由于 Steam 官方文档没有承诺具体起算点，文档中不得把它扩写成适用于所有 Steam 应用的官方通用保证；若后续 Steam 行为变化，应以新的全新 ItemDef 对照实验为准更新本节。

### 业务含义

1. `drop_interval` 描述的是该 Generator 激活后的独立资格时长，不是账号总游戏时长门槛，也不是从 schema 发布时间开始计算的绝对时间点。
2. 新手 Generator 的 `drop_interval` 即使配置得很短，也不会因为账号已经游玩很久而自动完成；每个 Generator 必须先形成自己的有效激活记录。
3. `TriggerItemDrop` 返回 `true` 只说明请求被客户端接受。必须等待结果回调，并以实际返回物品或可信库存变化判断是否发奖。
4. 空结果首先表示“该 Generator 本次没有授予物品”，可能涉及资格时长、掉落上限、窗口或冷却。对于从未请求过的新 Generator，首次空结果符合本节实测到的激活行为，不能直接判断为网络故障。
5. 独立测试场景直接请求某个 Generator，会真实建立或改变当前 Steam 账号对该 Generator 的状态；此后该 ID 不再适合作为“从未激活”的对照样本。

### 客户端按需预热

客户端在可信 Steam 库存同步完成后，只激活当前流程需要的一条 PlaytimeGenerator：

1. 当前新手 Schedule 是 Steam 装扮行时，预热当前行。
2. 当前新手 Schedule 是本地消耗品行时，预热后面最近的一条 Steam 装扮行。
3. 当前为最后一条本地新手 Schedule 1012 时，预热长期循环 Generator。
4. Steam Schedule 的 Fallback 奖励入账后，该新手步骤正常完成。已提交但结果未知的旧请求只允许完成一次最终库存复查，不再重试已略过的 Generator；旧事务结算后按当前新手进度激活后续 Generator，但不整队列预热其余新手奖励。
5. 预热、正式准备、LinkTree Promo 和库存复查共用写操作单飞保护及至少 65 秒的全局请求间隔；任何时刻只允许一个请求在途。
6. 首次预热请求的空回执经可信库存复查确认后，只登记该 Generator 的本地激活时刻，不生成 Fallback，也不改变前台 Schedule。
7. 如果预热请求意外直接返回了装扮，客户端按实例归因并暂扣该物品。对应 Schedule 尚未完成时，等该 Schedule 成为当前展示机会；对应 Schedule 已通过 Fallback 完成时，转为 `LateSteam` 并占用后续展示点，领取时不推进当前调度。该物品不得提前同步进背包，也不得丢弃或重复发放。
8. 激活记录、在途请求、实例级库存基线和意外返回的待揭晓奖励写入 V15 存档。重启后先做可信库存复查，不盲目重发同一预热请求。

Steam Mock 需要复用正式的“首次调用激活”状态机：正常掉落规则下，首次预热请求返回空结果并登记 Generator 资格起点；后续正式准备根据模拟游玩时间、资格间隔和掉落窗口决定返回奖励或空结果。网络异常场景仍可在首次请求阶段模拟超时、断联、复查成功或复查无奖励。Mock 用于可重复验收客户端状态机，真实 Steam 仍是平台实际计时和 ItemDef 生效结果的最终证据。

### 明确配置的资格时长

转换器不再根据 `StartSeconds`、全局倍率、提前量或 Generator 数量猜测 Steam 资格。每条 Steam Schedule 自己声明 `SteamDropIntervalSeconds`，客户端从该 Generator 首次成功预热的有效游玩时刻开始等待同一份分钟取整结果。当前 8 条一次性新手装扮 Schedule 均配置 120 秒，对应 Steam `drop_interval=2`；循环 Schedule 配置 900 秒，对应 `drop_interval=15`，并以 1800 秒窗口生成 `drop_window=30`、每窗口最多 2 次。

客户端不会等待 Steam 自动发放。预热完成并累计了明确资格时长后，通过共享平台服务调用 `TriggerItemDrop` 正式准备装扮。第 12 个新手奖励入账后，首个玩家可见循环展示点仍等待循环 Schedule 的完整 `IntervalSeconds`；循环 Generator 已在 1012 期间预热，1012 的 450 秒加首个循环展示点的 450 秒共同提供 900 秒有效游玩时间。回执为空表示本次没有发放；断线、超时或结果未知时只保存一笔待验证请求，恢复后先同步完整库存再重试。客户端最多保留一笔未决准备请求或一件已确认待揭晓装扮，不积累券或多件待揭晓奖励。

Steam 以分钟为粒度评估游玩投放，并会限制更频繁的 `TriggerItemDrop` 调用。客户端在所有 Schedule 之间共享至少 65 秒的请求间隔；不能在一批资格同时到期时连续触发多个 Generator。独立测试场景采用相同间隔，并在过早操作时直接显示剩余等待时间。

未决投放保存在 `PendingBlindBoxPreparation`，包括 Schedule、BlindBox、Generator、提交时间、阶段、重试时间和实例级库存基线；确认后的唯一物品保存在 `PreparedBlindBoxReward`。循环 Generator 不保存本地发放次数，只保存下一心跳和单槽位状态。Steam 连接中断或请求超过 10 秒时，平台恢复层先读取完整库存，再决定是否重试。

新版新手直接奖励 PlaytimeGenerator 使用 `700101..700111` 中与装扮 Schedule 对应的 ID，循环直接奖励使用 `701101`。已经发布并被旧版本调用过的 `700001..700011` 与 `701001` 仍保留在完整 schema 中，通过 `SteamUseDropLimit=TRUE`、`SteamDropLimit=0` 显式停止后续发放；已发布的 ItemDef ID 不能删除、复用或改作其他定义。当前生成结果为 8 条一次性 Generator 各 `drop_interval=2` 分钟；循环 `701101` 为 15 分钟，并保留 30 分钟窗口最多 2 次的限制。

独立测试场景 `TestSteamInventory.tscn` 可以选择任意已配置 Schedule 并真实调用对应 PlaytimeGenerator，直接显示回调返回的最终装扮实例及本地映射。该操作会修改当前 Steam 账号的投放记录；重置本地存档不会重置 Steam 的 `drop_limit` 和冷却状态。

Steamworks 后台已发布的 `playtimegenerator` 可能不会出现在客户端 `GetItemDefinitionIDs` 返回的定义列表中。客户端定义完整性检查只校验可枚举的普通物品、Bundle 和 Generator，不得因为 PlaytimeGenerator 未被枚举而把整套 Steam 库存判为不可用。PlaytimeGenerator 是否可用以实际 `TriggerItemDrop` 请求及其 Steam 回执为准；独立测试场景也采用同一规则。

独立测试场景的完整内容位于纵向滚动容器内，库存实例增加后仍可访问下方的发放、投放、维护和日志区域；旧盲盒 Exchange 测试区已经移除。

## 当前 Playtest 验证结果

Steam 客户端能够枚举普通物品、Bundle 和 Generator；PlaytimeGenerator 可能不在定义枚举结果中，但仍可提交真实 `TriggerItemDrop` 请求。定义总数会随内容配置继续变化，测试场景应比较当前本地可枚举定义与服务器返回结果，不把某次测试数量写成长期规则。

主人此前已验证旧券架构能够投放、Exchange、表演和重启恢复；该结论仅作为历史记录。新版直接奖励客户端已经完成七种 Mock 网络场景、新手 12 条 Schedule 和普通循环交接回归。真实 Steam 已验证 PlaytimeGenerator 可以直接返回最终装扮实例，同时通过全新测试定义 `410001` 与 `410002` 确认了本文件“PlaytimeGenerator 独立资格激活规则”记录的起算行为。生成的新 schema 已上传；开发者帐号进一步验证了按需预热、一次性 Generator 揭晓、Schedule 1012 完成回执、循环 Generator、窗口空结果 Fallback 和迟到奖励。正式候选包与普通玩家帐号外部回归仍属于发布阶段任务。

主人已在独立测试场景验证 LinkTree 领取 Bundle：Steam 回调会同时返回永久回执和固定物品，固定筹码入口只新增永久回执；主客户端能够以回执恢复已领取状态，并由库存同步获得固定物品。测试还保留了一条未领取入口作为负向对照。上述验证使用测试 ItemDef，正式数据更换 ID 后需要重新执行同样的开发者账号与普通玩家账号验收。

## ESteamItemDefType

`ESteamItemDefType` 是项目的 Luban 枚举，不是 Steam 指定的数字枚举。Steam schema 使用的类型字符串由导出转换逻辑负责映射。

1. `Item=1`
   - Steam schema：`item`。
   - 普通物品，可实际存在于玩家 Steam 库存中。

2. `Bundle=2`
   - Steam schema：`bundle`。
   - 固定内容礼包，发放后自动展开。

3. `Generator=3`
   - Steam schema：`generator`。
   - 随机内容生成器。

4. `PlaytimeGenerator=4`
   - Steam schema：`playtimegenerator`。
   - 游玩投放生成器。

5. `TagGenerator=5`
   - Steam schema：`tag_generator`。
   - 为物品实例生成随机标签或词条；当前项目暂不使用。

## 导出与发布流程

Luban 导出和 Steamworks 发布是两步独立流程。前者只生成项目可读取的数据与代码，后者才会改变 Steam 服务器的 ItemDef 配置。

1. 主人在 Excel 的 `Item`、`SteamItemDef`、`SteamItemDefIdRange`、`BlindBox`、`BlindBoxSchedule`、`BlindBoxRarityRate`、`BlindBoxItemWeight`、`GameDevelopConfig` 和 `LinkTree` Sheet 维护业务数据。
2. Luban 导出本地数据和 C# 类型。
3. 转换脚本合并各张表的导出数据，生成 LinkTree 领取 Bundle 校验、自动奖池和直接奖励游玩投放参数，校验引用后输出 Steam schema JSON。
4. 主人在 Steamworks 后台分别为 Playtest AppID `4972240` 和正式 AppID `2583700` 上传并发布 ItemDef。
5. 客户端调用 `LoadItemDefinitions` 与对应的 Inventory API，同步 Steam 服务器已发布的定义和玩家库存。

Playtest 与正式版是独立 AppID。两边可以使用相同的 ItemDef ID，但必须分别上传和发布，玩家领取记录也不会自动继承。

## 当前范围与后续工作

当前转换器已支持：LinkTree 永久回执与领取 Bundle 的一一对应和精确配方校验、新手进度回执安全性与唯一映射校验、`@AUTO` Generator 奖池、Item 品质标签、直接奖励 PlaytimeGenerator 映射、ID 分段校验、资格时间与掉落窗口派生，以及旧 PlaytimeGenerator 的显式停发。Playtest schema 保留启用的测试段与正式段；Release schema 剔除 Playtest 专用段，并校验剩余引用，不能将两份文件视为仅 AppID 不同。

转换器接受录屏渠道 `PlaytestRecording=16` 的本地盲盒和调度，但要求盲盒不依赖平台库存，Schedule 的 Steam Generator 和完成回执 ID 均为 `0`。Demo 与录屏不单独生成 Steam schema；录屏渠道也不启用 LinkTree。

LinkTree `RewardType=BlindBox` 尚未迁移到直接奖励架构；转换器会拒绝启用该类型，避免重新引入券或第二套 Exchange 开奖流程。后续若启用活动盲盒，应单独定义其服务器所有权、待揭晓实例归因和玩家可见展示点。

当前数据中仍保留部分 `4` 开头的测试 ItemDef。正式数据可继续使用新的 ID 段，但已经发布或产生过库存实例的测试定义仍需保留，不得删除或复用其 ID。
