# 偏好设置

---

# Lucky Dog Pub - Godot 项目

## 项目概况

类《Bongo Cat》桌宠游戏，扑克部分采用电视扑克变体规则；当前任意点数的一对及以上牌型均可中奖，不使用 Jacks or Better 的高对门槛。
使用 Godot 4.6 + C#
美术资产来自 PSD 1200x1200 画布导出，坐标系 1:1 对应。

## 当前实现状态

- 桌宠模式：已支持打字/点击统计、输入加筹码、舌头反馈、根据 `DesktopActivityState` 切换小狗表情、启动 Rise 动画、桌宠气泡盲盒提示与开盒表演。
- 小狗视觉：已迁移到 v1 资源和 `DogReaction` 数据驱动，旧硬编码入口仅保留 TODO 待清理。
- 背包：已支持分页、空分页提示、数量堆叠、New 标记、装备/卸下、可空闲装备位，以及 9 槽装扮预设的保存、应用、删除和 Steam Cloud 同步。装扮预设不控制由系统设置管理的 Arm。
- 存档：本地 JSON 存档当前为 V15；V14 及更早存档归档为 `legacy` 后创建新档，并保留损坏备份、重置存档确认和开盒表演中断恢复。Refreshment 消耗品数量和装扮预设通过 Steam Cloud API 跨设备保存；筹码跨设备恢复使用 Steam Stats 累计账本。
- 调试：Dev 启动器支持综合调试环境与启动级 Steam 模拟环境；Debug 页和顶部 Steam Mock 面板支持盲盒/LinkTree 网络场景、展示点推进、新手 12 个盲盒或普通循环起点，以及独立内存沙箱。Mock 的“正常掉落规则”会让每个 Generator 首次预热返回空结果，再按 Schedule 的资格间隔与窗口上限返回奖励或空结果；“强制快速成功”允许首次预热直接生成装扮，用于验证暂扣和调度交接保护。
- 盲盒：已迁移为 PlaytimeGenerator 直接生成具体 Steam 装扮；支持按 `NextScheduleId` 串联首轮奖励、用 `ProgressCheckpoint` + Maximum Steam Stat 跨设备恢复进度、兼容第 5 / 第 12 步旧回执、按当前进度预热 Generator、实例级库存基线与复查、单槽位待揭晓奖励、普通循环、Refreshment Fallback、迟到奖励、价格覆盖、桌宠/扑克开盒表演及中断恢复。玩家点击开盒时不访问 Steam。
- LinkTree：已支持数据驱动入口、四阶段领取状态、外部操作等待、Steam Inventory 永久领取回执和奖励反馈动画。
- Steam 平台：已接入 Steamworks.NET，并支持运行期重连、库存同步超时、退避重试和待处理事务恢复。
- 待完成：生成正式 Playtest 候选包并执行普通玩家帐号/亲友外部回归，以及重复装扮补偿/分解等后续系统。新版 Steam schema 已上传，开发者帐号真实 Steam 核心回归已完成。

## 技术栈

- **引擎**: Godot 4.6.3 Mono (C#)
- **IDE**: VS Code + Wick MCP 插件
- **语言**: C# (.NET 8.0)
- **项目工作空间**: `g:/Workspace/godot-project/lucky-dog-pub-2026/`
- **游戏项目路径**: `g:/Workspace/godot-project/lucky-dog-pub-2026/lucky-dog-rise/`

## 架构概览

```
ModeManager.tscn（主入口, Control）
├── BossKeyContent.tscn（Node2D, 伪装模式 A 区）
│   ├── CanvasLayer（桌宠 Counter 状态栏：模式切换/数值显示/系统按钮）
│   ├── ContentA（DogArea/WindowSize/TaskBar 标记）
│   └── Bubble（CanvasLayer）
├── PlayContent.tscn（Node2D, 游玩模式内容）
│   └── SubViewportContainer（600×600, Scale=0.5）
│       └── SubViewport（1200×1200）
│           └── Main.tscn（扑克游戏, GameManager）
├── InfoPanel（CanvasLayer, 240×600, ModeManager 直接管理）
├── SettingsPanel（CanvasLayer, 420×600, 系统功能面板：设置/背包/Debug）
└── GlobalInputTracker（Node, 打字统计）
```

三种模式共享同一个宿主窗口，不切场景。切换时只改显隐 + 窗口 resize。
窗口为"胖窗口"设计：普通单机在 A 区周围预留面板缓冲区；联机根据显示偏好使用全屏自由或半屏紧凑宿主。面板展开不改变宿主窗口大小，具体范围见下文“胖窗口设计”。

## 游戏目录结构

```
lucky-dog-rise/
├── Assets/              # 字体/UI 等通用资源；旧版美术资源已基本清理，不应新增旧路径依赖
├── Assets/v1/           # 新版 PSD 导出素材（数据驱动）
│   ├── Background/      # 背景（大小不一，JSON 定位）
│   ├── Table/           # 桌布
│   ├── Shiba/           # 小狗素材（四种毛色）
│   │   ├── Red/         # 头/眼/耳/爪
│   │   ├── Black/
│   │   ├── Cream/
│   │   └── Sesame/
│   ├── Player/          # 玩家（手臂/衣服/饰品）
│   ├── Headwear/        # 头部装饰
│   ├── Eyewear/         # 眼部装饰
│   ├── Treat/           # 饮品
│   ├── CardBack/        # 卡背
│   ├── CardFace/        # 卡面
│   ├── ItemIcon/        # 背包道具图标
│   ├── ChipStack/       # 筹码
│   └── layer_index.json # PSD 层坐标数据（doc_x/doc_y/width/height）
├── Data/
│   └── Json/            # Luban 导出的 JSON 数据
│       ├── tbpaytable.json
│       ├── tbitem.json
│       ├── tbdogskin.json
│       ├── tbdogreaction.json
│       ├── tbequipmentslotconfig.json
│       ├── tbdesktopactivitystate.json
│       ├── tbblindbox.json
│       ├── tbblindboxschedule.json
│       ├── tbblindboxrarityrate.json
│       ├── tbblindboxrevealpath.json
│       ├── tbblindboxvisual.json
│       ├── tbtabgroup.json
│       └── tbgamedevelopconfig.json
├── Audio/
│   ├── BGM/             # 背景音乐（OGG 格式）
│   └── SFX/             # 音效文件（大驼峰命名，如 Knock.wav）
├── Scenes/
│   ├── App/                 # 主入口、账号门禁和系统面板
│   ├── Desktop/             # 桌宠模式内容、Rise 和桌宠盲盒外壳
│   ├── Poker/               # 扑克主场景、内容节点和扑克专用组件
│   ├── Shared/              # 桌宠与扑克共用场景（如 DogArea）
│   ├── Dev/                 # Debug、Tests 和 Labs；正式导出排除
│   └── Prefabs/
│       ├── ConfirmOverlay.tscn # 面板内确认遮罩（替代 Godot 原生弹窗）
│       ├── BalloonHint.tscn # 气球提示（盲盒倒计时/消耗提示）
│       ├── BlindBoxRevealStage.tscn # 盲盒表演共用舞台（盲盒、阴影、奖励图标）
│       ├── DogClaw.tscn     # 狗爪子（手心/手背切换）
│       └── ItemCell.tscn    # 背包单格道具（品质框+图标+New/装备中/数量）
├── Scripts/
│   ├── ModeManager.cs        # 主入口控制器（窗口管理+模式切换+面板避让）
│   ├── GameManager.cs        # 扑克游戏状态机（被 SubViewport 承载）
│   │                          + 装备视觉应用 + Luban 数据加载
│   ├── Desktop/              # 桌宠宿主窗口底层
│   │   ├── WindowNative.cs        # Windows API P/Invoke
│   │   ├── SystemPanelController.cs   # 系统功能面板（设置/装扮/Debug）
│   │   ├── InfoPanelController.cs     # 信息面板（赔率表+筹码+牌型）
│   │   ├── GameData.cs                # 共享游戏数据（筹码/段位/Inventory）
│   │   ├── PlayerInventory.cs         # 玩家背包（数量堆叠+New 标记+装备状态）
│   │   ├── SaveManager.cs             # 本地 JSON 存档（user://saves/profile_0.json）
│   │   ├── LubanData.cs               # Luban 数据表加载器（静态懒加载）
│   │   ├── SettingsManager.cs         # 设置持久化（ConfigFile）
│   │   ├── ConfirmOverlayController.cs # 通用确认遮罩控制器
│   │   ├── BalloonHintController.cs     # 气球提示控制器
│   │   ├── BlindBoxService.cs           # 盲盒调度/开奖/提示状态
│   │   ├── BlindBoxRevealOverlayController.cs # 盲盒表演控制器（扑克/桌宠共用）
│   │   └── GlobalInputTracker.cs      # 全局键鼠钩子（打字/点击统计）
│   ├── CardEvaluator.cs      # 牌型判定（纯静态）
│   ├── DeckManager.cs        # 牌组管理（作弊发牌）
│   ├── DogHintSystem.cs      # 小狗提示逻辑
│   ├── DogVisual.cs          # 小狗视觉表现（JSON 坐标定位）
│   ├── HandAreaController.cs # 手臂交互+敲桌动画（JSON 坐标定位）
│   ├── ItemAreaController.cs # 道具展示（Treat 等，JSON 坐标定位）
│   ├── ItemCellController.cs # 背包单格道具预制体控制器
│   ├── ChipStackController.cs    # 筹码堆交互
│   ├── ChipRewardController.cs   # 奖励筹码收集
│   ├── ProgressionManager.cs     # 成长系统（段位）
│   ├── AudioManager.cs       # 音效管理（autoload 单例）
│   ├── DogProverbs.cs        # Game Over 格言
│   ├── HUDController.cs      # HUD（消息/Overlay）
│   ├── TutorialManager.cs    # 快捷栏手动呼出的 SVG 操作说明覆盖层
│   ├── PokerQuickBarController.cs # 顶部快捷栏、20 秒闲置提醒和首次使用热区
│   ├── PokerWelcomeDialogController.cs # 按账号确认状态显示的扑克欢迎提示
│   └── CardTableController.cs # 卡牌显示/保留/动画
├── Scripts/DataTables/       # Luban 生成的 C# 表类型（namespace DataTables）
│   ├── Tables.cs             # 所有表的访问入口
│   ├── PayTable.cs / TbPayTable.cs
│   ├── Item.cs / TbItem.cs
│   ├── DogSkin.cs / TbDogSkin.cs
│   ├── TabGroup.cs / TbTabGroup.cs
│   ├── GameDevelopConfig.cs / TbGameDevelopConfig.cs
│   ├── BlindBox.cs / TbBlindBox.cs 等盲盒表
│   └── 枚举：EItemType.cs / ERarity.cs / EHiddenRegionFlag.cs / EDogReactionTrigger.cs / EHandRank.cs / EBlindBoxType.cs
├── Scripts/Luban/            # Luban 运行时库
│   ├── BeanBase.cs
│   ├── SimpleJSON/
│   └── StringUtil.cs
├── Themes/
│   └── DefaultTheme.tres     # Duolingo 风格主题
├── project.godot
└── LuckyDogRise.csproj
```

## 数据驱动说明

所有道具和可替换资源的数据来自 Luban 表（Excel → JSON → C#），不硬编码路径。

**加载器：** `LubanData.Tables`（`Scripts/Desktop/LubanData.cs`）懒加载 `Data/Json/*.json`

**PSD 坐标定位：** 使用 `layer_index.json` 的 `doc_x/doc_y/width/height`，
以**参考物手调位置 + PSD 中心点差值**公式计算 `Sprite2D.Position`。
详细算法见 `docs/guide/psd-json-sprite-offset-guide.md`

**小狗表现：** `DogVisual` 通过 `DogReaction` 表应用眼睛、耳朵、舌头、爪子、眼镜等表现。`Bespoke` 行需要在代码中按行 id 约定特殊逻辑，不要硬改 Luban 生成的 C# 文件。

**装扮视觉层级：** `Item.VisualZOffset`是物品相对于所属装备位基础层级的本地 Z 偏移，不是全场景绝对 Z，具体需要各显示功能按需接入；未接入的 ItemType 必须忽略该字段。具体配表含义与效果以 Item 表字段备注为准，不得在通用物品加载入口统一应用。

**桌宠输入状态：** `GlobalInputTracker` 监听全局键鼠事件，`ModeManager` 根据 `DesktopActivityState` 表统计输入频率并切换小狗表情。桌宠吐舌头支持平滑模式和即时模式，设置项由 `SettingsManager` 持久化。

**盲盒系统：** `BlindBoxService` 根据 `BlindBoxSchedule`、`BlindBox`、`BlindBoxRarityRate`、`BlindBoxRevealPath`、`BlindBoxVisual` 和 `Item` 权重列计算盲盒投放、消耗、品质、奖励与表演路径。`BlindBoxRevealStage.tscn` 是扑克模式和桌宠模式共用的开盒舞台；`BlindBoxRevealOverlay.tscn` 是扑克模式全屏外壳，`DesktopBlindBoxRevealOverlay.tscn` 是桌宠模式圆角气泡外壳。桌宠开盒外壳的位置由 `BossKeyContent.tscn` 中的 `ContentA/DesktopBlindBoxRevealAnchor` 作为 0 点参照。

盲盒奖励准备和本地展示节奏是两层逻辑。启用的非循环 `BlindBoxSchedule` 通过 `NextScheduleId` 组成唯一首轮奖励链；`ProgressCheckpoint` 沿链严格递增，奖励正式领取并推进 Schedule 后写入 Maximum 类型的 `InitialRewardSequenceProgress`，Steam、本地奖励和 Fallback 都记录，`LateSteam` 不记录。Steam Stats、本地旧 `SequenceIndex` 与旧第 5 / 第 12 步库存回执都只允许把进度向前合并，且不能覆盖已锁定气球、待领取奖励或进行中的表演。Steam 库存可信后，客户端只激活当前需要的 PlaytimeGenerator：当前行为 Steam 行时激活当前行，当前行为本地消耗品时激活后面最近的一条 Steam 行。链尾 Schedule 会提前激活循环 Generator。所有激活、正式准备和重试共用 65 秒写入节流；正式到期请求优先。预热空回执不产生 Fallback；预热意外返回的装扮按实例暂扣到对应 Schedule。链尾奖励入账后进入普通循环，并按循环 Schedule 的 `IntervalSeconds` 产生展示点和独立 Trigger 心跳。所有 Schedule 时间字段均为真实秒；Steam 资格间隔只由该行 `SteamDropIntervalSeconds` 明确配置，转换器按分钟向上取整，不再应用等待倍率、提前量或整队列激活预算。运行时最多保留一笔未决平台写请求，并可保存一件因预热意外返回而暂扣的装扮。展示点有可信待揭晓装扮时锁定装扮盲盒，否则按当前 Schedule 的 `FallbackBlindBoxId` 锁定本地 Refreshment Fallback；锁定后不被后续库存变化替换。

## 背包与存档

- 背包数据在 `PlayerInventory` 中维护，拥有状态使用 `Dictionary<int, int>` 表示 `itemId -> count`，支持重复道具堆叠显示。
- `ItemCell.tscn` 显示品质框、图标、`MarkNew`、装备中标记和数量角标。数量为 1 时不显示数量。
- `NewItemIds` 会写入存档。点击带 New 标记的已装备道具时，只清除 New，不立刻卸下装备。
- 装备位规则来自 `EquipmentSlotConfig`。`CanUnequip=False` 的槽位需要默认装备玩家已拥有道具；`CanUnequip=True` 的槽位允许空闲。
- `EquipmentSlotConfig` 中存在对应 `ItemType` 才表示该类型是装扮/可装备物品；`EItemType` 也可以包含活动令牌等普通库存类型。普通库存类型不得自动装备、写入装备存档或参与随机穿戴，也不要求在 PSD 导出的坐标 JSON 中存在记录。历史盲盒券 ItemDef 由当前客户端忽略。
- 新建/重置本地存档时，默认只拥有 `Item.AcquisitionType == Initial` 的道具。`调试全道具` 模式提供未废弃的道具，不写入真实存档。
- 物品停产状态必须区分：`Retired`（已下架）停止新增获取，保留老玩家穿戴、预设和联机展示；`Disabled`（已废弃）同时停止客户端显示和使用，清理装备及预设引用，保留 ID 和历史库存映射。共用 `ItemAvailability` 判断，不用隐藏字段代替业务状态；Steam 停产需另外清理并上传服务器配方。规则与步骤见 [物品默认穿戴规则](docs/game-design/物品默认穿戴规则.md#已下架与已废弃)和 [配表操作](docs/game-design/SteamItemDef表说明.md#下架或废弃的配表操作)。
- 获得道具时，如果该道具所属槽位当前为空，会自动装备本次获得的道具；不会顺手补齐其它可空闲槽位。
- 相同道具可以重复获得并累计数量。`AcquisitionType=Initial` 的道具是永久基础物品，不进入盲盒奖池；未来的回收系统也不得消耗这类物品。
- 本地存档由 `SaveManager` 写入 `user://accounts/<Provider>/<AccountId>/saves/profile_0.json`，同时维护 `profile_0.backup.json` 和损坏档 `profile_0.corrupt.json`。Steam 正式运行时 `<Provider>/<AccountId>` 为 `steam/<SteamID64>`。
- Playtest 包存档根目录：`C:\Users\carlo\AppData\Roaming\LuckyDogRise\Playtest\accounts\steam\<SteamID64>`；小号目录为 0275 结尾。
- Steam Cloud 使用 `ISteamRemoteStorage` 主动读写，不使用 Auto-Cloud 上传整个存档。云端文件为 `consumables_v1.json` 和 `outfit_presets_v1.json`；本地镜像位于同一账号根目录下的 `consumables_v1.local.json` 和 `outfit_presets_v1.local.json`，禁止跨 SteamID 合并。
- `consumables_v1.json` 只同步 `ItemType=Refreshment` 且 `AcquisitionType=RefreshmentBlindBox` 的数量。Buff 回合、桌面当前 Refreshment、New 标记和其他本地状态不进入云端。首次建立基线按每种物品较大数量合并，之后按文档更新时间采用较新版本。
- `outfit_presets_v1.json` 保存 9 个槽位，每个槽位独立按更新时间合并，删除使用墓碑避免旧设备复活预设。保存和应用均排除 Arm；应用前必须校验道具存在、类型匹配且当前 Steam 账号拥有全部道具。
- 新建或重建本地存档时，装扮预设完成云端合并且 Steam Inventory 可信后，按槽位顺序应用首个非空且当前账号可用的预设。完全没有可用预设时保留默认装扮并结束本次恢复；已有本地存档的正常启动不得自动覆盖当前装扮。
- V15 存档含 `Version`、`Chips`、`TotalPlaySeconds`、`OwnedItemCounts`、`EquippedItemIdsByType`、`NewItemIds`、`BlindBoxRuntimeState`、`PendingBlindBoxReward`、`PendingBlindBoxCompletionReceiptItemDefId`、`CreatedAt`、`UpdatedAt`；盲盒运行态包含未决准备、已确认待揭晓奖励和已锁定展示来源。
- 当前不保存单局牌局状态（手牌、弃牌/保留、牌堆等）。已开始的盲盒表演中断后，下次启动直接结算原奖励并通过找回展示，不续播升级动画、不重复扣费。尚未开盒的已确认装扮在启动后通过可信库存同步找回，原展示机会保留倒计时并改为饮品 Fallback；找回不直接推进调度。不得按 Item ID 去重或将已交付的同一份物品重新隐藏、演出；具体规则见[盲盒系统设计](docs/game-design/盲盒系统设计.md#启动时恢复尚未开盒的装扮)。
- 盲盒倒计时每秒刷新 UI，但不应因此每秒写存档。普通存档变化使用 0.75 秒防抖，持续游玩时间每 60 秒保存一次快照；开盒资格消耗、奖励入账和待揭晓状态变化等关键节点立即保存。

## 术语约定

| 术语 | 说明 |
|------|------|
| **宿主窗口** | 唯一的 OS 窗口，透明+无边框+置顶+鼠标穿透。胖窗口设计 |
| **A 区** | 主内容区域。三种模式各不同：BossKey(狗)/Play(600×600 扑克)/Immersive(1200×1200 扑克) |
| **缓冲区** | A 区周围的预留空间，面板在此展开/收起，不改变窗口大小 |
| **面板** | 缓冲区中可独立显示/隐藏的 UI 控件，遵循显示器边缘避让 |

关系：**宿主窗口 = A 区 + 缓冲区 + 面板**。面板不是独立 OS 窗口，而是宿主窗口场景树中的节点。

## 面板避让算法

9 宫格编号按键盘顺序：
```
789
456
123
```

桌宠模式继续使用九宫格槽位，优先级链：
```
8(上中) → 9(上右) → 7(上左) → 6(右) → 4(左) → 2(下中) → 3(下右) → 1(下左)
```
桌宠模式改优先级只改 `BossKeyPanelSlotPriority` 数组顺序，不改 `GetPanelSlotPosition()`。兜底策略：所有完整槽位都不可用时，若 5 区覆盖 A 区后仍能完整显示标题栏、关闭按钮和顶部操作按钮，则继续使用 5 区；否则按 `2 → 1 → 3` 尝试允许底部超屏的槽位，并保证上述关键操作区可见；仍无法满足时以 2 区为基础夹紧关键操作区坐标。

桌宠模式的 4 宫和 6 宫以 `ContentA/TaskBar` 锚点作为面板底边，不使用整个缩放后 A 区的底边；这样高倍率下系统功能面板不会被额外向下推。

位置计算集中在 `Scripts/Desktop/PanelAvoidanceStrategy.cs`。联机桌宠仍使用上述九宫格优先级，但 `UsableScreen` 必须取当前宿主矩形与显示器工作区的交集，并启用 `ConstrainToHost`，不沿用普通单机允许越界的像素容差。`DesktopGridOrigin` 随本机小狗位置平移；打开或关闭面板不得推动半屏区域或移动其他小狗。半屏宽度不足以容纳系统面板时，只临时降低面板渲染倍率，离开该布局后恢复，不覆盖玩家保存的 UI 倍率。

扑克模式不再遍历九宫格；以下尺寸为普通单机布局，联机宿主尺寸由“胖窗口设计”中的联机规则接管：
- 低倍率 `0.75x / 1x / 1.25x`：宿主窗口 `W = 信息面板 + A区 + 系统面板`，`H = A区 × 2`；右侧不足时优先把系统面板放到 A 区上方并右对齐，否则覆盖 A 区。
- 高倍率 `1.5x / 2x`：宿主窗口宽度同上，`H = A区`；右侧不足时系统面板覆盖 A 区并右对齐。
- 左侧出屏时先把信息面板移到 A 区右侧，再让系统面板覆盖 A 区并右对齐。拖拽时必须先更新信息面板换边，再计算系统面板位置。
- Debug Mock 可见时，宿主窗口顶部计入 Mock 面板实际高度，系统面板不得与 Mock 重叠，Mock 显隐后立即重排。
- 系统面板覆盖扑克 A 区时显示 50% 黑色遮罩；点击遮罩关闭系统面板。普通淡出路径中遮罩在 0.1 秒淡出结束后消失，立即关闭路径中二者同时隐藏。

## 卡牌编码

- 0-51 整数编码：`suit = card / 13` (0=Club,1=Diamond,2=Heart,3=Spade)，`rank = card % 13` (0=Ace,...,12=King)
- 文件名：`CardToString()` → `Club1` ~ `Spade13`（rank+1，美术资源从 1 开始）
- **保留/弃牌交互**：默认全保留（正面朝上），点击卡牌翻到背面（弃牌），再点击反悔翻回。补牌时背面的牌翻转变成新牌

## 扑克帮助与引导

操作说明仅从快捷栏手动呼出；20 秒无有效操作时的提醒改为展开快捷栏，系统面板交互不影响计时。欢迎确认、快捷栏使用记录与牌桌目标动画提示分别管理。

修改相关功能前，参阅：

- [扑克玩法帮助说明](docs/game-design/扑克玩法帮助说明.md)：入口、欢迎提示、快捷栏行为、存档迁移与 Debug 重播。
- [交互提示系统说明](docs/game-design/交互提示系统说明.md)：有效操作、提示节奏与覆盖层协调。

## 联机房间与牌局

普通房间与显示规则见[Steam 房间功能需求框架](docs/game-design/Steam房间功能需求框架.md)；资源现状见[联机美术替换清单](docs/guide/联机美术替换清单.md)，验收与未完成项见[收尾记录](docs/guide/联机发售收尾临时计划.md)及 `my-todo.md`。

发售阶段捣乱德州保留包内运行，只由 Dev 调试开关开放发起入口；普通玩家可受邀参加，测试房间仅限邀请并排除公开发现。不能把发起权限用于关闭参局或换主恢复，具体边界见[发售入口与邀请测试](docs/guide/mischief-poker-network.md#发售入口与邀请测试)。

捣乱德州的本机试玩与房间牌局是两个入口。房间牌局只由当前房主执行规则；本人暗牌显示投影与全员持有的完整恢复副本严格分开，客户端本地小狗编号不得作为传输身份，不读写单人筹码或存档。修改参局、托管、换主恢复、消息或局间同步及混淆配置前，阅读[房间参局与网络同步](docs/guide/mischief-poker-network.md)，保留 Demo／录屏隔离；重连不自动取消托管，换主必须核对副本和权威代次，不能只靠 UI 遮罩锁操作。

## 弹窗与交互占用

需要玩家处理的对话框、帮助覆盖层或表演界面统一通过 `UiInteractionOccupancy` 登记交互占用：可见界面在控制器的 `_EnterTree()` 中调用 `TrackVisibility(this)`，`ConfirmOverlay` 在共用组件内自动登记；尚未显示界面的加载或业务阶段使用 `Track` 登记状态。房间投票等自动提示统一查询占用状态，不得自行维护具体弹窗名单，并保留各自的业务期限与失效检查。普通便签、悬停 Tips 和聊天气泡不登记占用。

生命周期释放、欢迎转帮助、模式切换与回归要求见[交互提示系统说明：跨界面的交互占用](docs/game-design/交互提示系统说明.md#跨界面的交互占用)。

## 透明窗口（桌宠）技术说明

**启用透明背景**：
- 项目设置 → Rendering → Viewport → Transparent Background → ON
- 编辑器 F5 运行时不支持透明窗口（显示棋盘格），需切到独立窗口模式运行
- 命令行独立运行：`godot --path lucky-dog-rise/ res://Scenes/App/ModeManager.tscn`

**Windows API**（lucky-dog-rise/Scripts/Desktop/WindowNative.cs）：
- `WS_EX_LAYERED` — per-pixel alpha 层叠窗口
- `WS_EX_TRANSPARENT` — 点击穿透（ModeManager._Process 动态开关）
- 不需要 `DwmExtendFrameIntoClientArea`（D3D12 下导致黑色背景）
- 置顶用 `SetWindowPos(hWnd, HWND_TOPMOST, ...)`

**点击穿透机制**（ModeManager._Process）：
- BossKey 模式：每帧检测鼠标是否在狗/按钮/面板/盲盒气球/盲盒表演气泡区域，动态开关 WS_EX_TRANSPARENT。视觉透明区域必须继续穿透，不可因临时模态 UI 让整个胖窗口拦截点击。
- 需要判断"是否点在游戏内容外"时，不要使用整个宿主窗口矩形。宿主窗口包含胖窗口缓冲区，透明空白区域应按非游戏内容处理。优先复用 `ModeManager.IsScreenPointOverInteractiveContent()`，该方法维护真实可交互内容命中区，并与点击穿透规则保持一致。
- 桌宠 Counter 状态栏会根据任务栏高度和舌头位置动态调整位置/高度，点击穿透命中区必须使用运行时实际 `Panel` 矩形，不要依赖场景里的固定按钮矩形。
- Play 模式：牌桌、信息面板、系统面板和可交互的房间小狗使用实际命中区；透明空白允许穿透，不能将全屏联机宿主整体当成游戏交互区域。
- 联机边界红线只负责绘制，不参与命中检测；聊天与盲盒提示的命中区必须对应其限制到宿主范围后的实际位置。
- 拖拽时强制关闭穿透，松开后恢复

**全屏应用兼容**：
- 设置项 `全屏时显示` 默认开启。
- 关闭时，若检测到其它程序全屏，会隐藏 BossKey/Play 内容和 CanvasLayer UI，避免覆盖 3D 游戏。

**增强置顶**：
- 设置项 `增强置顶` 默认关闭。
- 开启后，仅在任务栏点击、Win 菜单收起后的短窗口期等特定场景高频 `SetWindowPos(HWND_TOPMOST, SWP_NOACTIVATE)`。
- Win 键处理规则：按下 Win 后等待；随后鼠标点击、再次 Win、Esc 会触发抢回置顶，并在短时间内监听下一次鼠标点击补抢。
- 平时不持续抢置顶，避免无意义打扰其它软件。

## Steam 平台与库存

- Steam ItemDef ID 分段规划的唯一权威来源是导出的 `lucky-dog-rise/Data/Json/tbsteamitemdefidrange.json`。修改 Steam schema 转换器、分配或校验 ItemDef ID、准备正式数据时，应直接读取该 JSON，不根据历史 ID、文字文档或编号习惯自行推断；编程阶段也不需要为此调用 Excel MCP。生成的 `SteamItemDefIdRange.cs` / `TbSteamItemDefIdRange.cs` 只是 Luban 运行时代码产物，不替代 JSON 作为转换器输入。
- 平台入口目前由 `GamePlatformServiceFactory` 创建，普通启动使用 `RecoveringSteamPlatformService`。后续 Steam 库存功能优先复用这套入口、连接恢复和回调泵，不在各业务模块内重复创建或持有 `SteamworksRuntime`。`SteamGamePlatformService` 负责单次已连接 Steam 会话内的 API、回调和 `SteamInventoryResult_t` Handle 生命周期。
- `IRecoverablePlatformService.ConnectionState` 是当前跨系统共享状态：`Offline / Connecting / InventorySyncing / Ready / Unavailable`。LinkTree、Steam 盲盒和其他平台功能订阅同一状态，避免各自形成含义不同的“是否在线”判断；库存归因还需同时检查 `PlatformInventoryTrustState`。
- 当前以 `Ready` 表示本次 Steam 库存已同步并可执行库存写操作。缓存库存适合用于展示；涉及消耗、兑换或发放时，应以服务器同步结果为准。
- Steam 初始化失败、客户端掉线或回调泵失效时，恢复层会在运行期间重建 `SteamworksRuntime`。库存请求和 Promo 发放请求使用 10 秒超时；失败后按 `5 → 15 → 30 → 60` 秒退避重试，60 秒封顶。
- 窗口重新获得焦点或玩家进入 LinkTree 时，可以通过 `RequestReconnect()` 提示恢复层加快检查；`Ready + Trusted` 时应静默忽略，已有同步请求进行中时复用当前请求，避免重复提交。
- Steam 库存请求目前按同一类型保留一个在途 Handle。处理 `SteamInventoryResult_t` 时需要校验 SteamID、读取结果并最终 `DestroyResult`；超时取消时也要回收对应 Handle。
- Steam 写操作采用“本地待处理事务 + Steam 结果复查”。回调丢失或断线后，先通过 `GetAllItems()` 确认服务器结果，再决定是否继续操作，避免直接重试造成重复发放或重复扣除。
- LinkTree 对 `SteamClaimBundleItemDefId` 调用 `AddPromoItem`，Bundle 中必须包含独立、永久且不销毁的 `SteamReceiptItemDefId` 作为一次性领取回执。启动同步时以回执恢复 `Claimed`；待处理事务同时保存 LinkTree、Bundle 和回执 ID，并在回调丢失或断线后通过完整库存复查。固定物品由 Bundle 直接写入 Steam 库存并同步到本地背包，客户端不得根据 `RewardItemId` 凭空发放；固定筹码只在回执确认后本地增加。单纯删除本地存档不得再次领取。
- Steam 盲盒与 LinkTree 共用平台服务、同步状态、重连机制和库存写入单飞保护。盲盒后台准备、LinkTree Promo 发放与完整库存复查不得交叉提交，避免库存差分串单。
- Steam 游玩投放由 `BlindBoxSchedule.SteamPlaytimeGeneratorItemDefId` 驱动，通过共享平台服务调用 `TriggerItemDrop`。PlaytimeGenerator 在 Steam 端递归展开装扮 Generator 并直接写入最终具体物品；客户端不生成、显示或消费盲盒券，也不在玩家点击时调用 Exchange。
- 对配置独立掉落参数的新 PlaytimeGenerator，真实 Steam 实测表明首次接受的 `TriggerItemDrop` 才建立该 Generator 的独立资格起点；上传时间、账号历史时长和首次调用前的游玩不能替代激活。客户端只预热当前需要的 Generator；当前 Schedule 为本地盲盒时，预热后面最近的一条 Steam Schedule，1012 则预热循环 Generator。激活状态、实例基线和意外返回奖励持久化。转换器直接把每行真实秒 `SteamDropIntervalSeconds` 向上取整为 Steam 分钟，不再从 `StartSeconds` 推导资格，也不扣除整队列预算或提前量。
- `BlindBoxSchedule.SteamCompletionReceiptItemDefId` 是粗粒度新手换机恢复检查点，不是盲盒奖励。当前 Schedule 1005 / 1012 分别映射永久隐藏回执 `500005` / `500012`；奖励真正领取后才通过 `AddPromoItem` 补交，待补交 ID 写入 V15 存档。回执事务与盲盒准备、LinkTree 领奖共用库存写入单飞保护。
- `BlindBoxSchedule.NextScheduleId` 是首轮奖励序列的唯一顺序来源；链必须有且只有一个头节点、无环且覆盖全部启用非循环 Schedule。`ProgressCheckpoint` 是发布后不可降低、复用或改义的稳定进度值。`PlayerStatistic.InitialRewardSequenceProgress` 使用 Maximum 合并并同步 Steam；旧本地存档按 `SequenceIndex` 一次性迁移，旧库存回执分别映射为 5000 / 12000。
- 提交 PlaytimeGenerator 前把 Generator、Schedule、BlindBox、提交时间和实例数量基线保存到 `PendingBlindBoxPreparation`。正常回调优先使用实际变化实例；回调丢失、超时或断联时通过可信完整库存差分复查。只有唯一且属于当前盲盒合法候选的增量才能进入 `PreparedBlindBoxReward`。
- `TriggerItemDrop` 成功但没有合法增量只表示本次没有确认奖励。系统遵守 65 秒公共节流重试；展示点没有可信准备奖励时立即锁定本地 Refreshment Fallback，玩家领取后完成当前新手 Schedule。已提交但结果未知的旧请求只做一次最终库存复查，不再重试已略过的 Generator；复查后确认的奖励标记为 `LateSteam`，只占用后续展示点，领取时不推进当前调度。旧事务结算后再按当前进度激活后续 Generator。
- `PlatformInventorySnapshot` 保存实例 ID、ItemDef 和数量，不能退化成仅记录 ItemDef 集合；重复装扮与堆叠物品的同步和事务复查都依赖实例级数据。Steam 返回的奖励必须映射到本地 `Item.SteamItemDefId`，并属于当前盲盒的表配置候选。
- Steam 获得的非 Initial 装扮物品以平台库存数量为准同步到本地背包。`AcquisitionType=RefreshmentBlindBox` 的消耗品属于本地奖励，即使表中暂时存在 `SteamItemDefId` 也不参与 Steam 数量对账。Steam 盲盒奖励在展示期间会从同步数量中暂扣一份，玩家完成领取表演后再加入本地背包，避免“库存同步一次 + 动画领取一次”造成重复计数。
- 展示点一旦锁定装扮、Schedule 本地盲盒或 Fallback，后续 Steam 状态变化不得替换当前气球。玩家点击只执行本地扣款、至少 500 毫秒反馈和既有表演，不发起 Steam 网络调用；Fallback 是正式必选分支，不提供关闭开关。
- Dev 启动器在平台服务与 `GameData` 初始化前选择“综合调试环境”或“Steam 模拟环境”。Steam 模拟环境不创建真实 Steam 会话，并从业务第一帧进入独立内存沙箱；顶部 Mock 面板可选择网络场景和“新手第 1 个盲盒/普通循环”测试起点。“推进到下一展示点”同时推进等量的本地调度时间、业务游玩时间和模拟 Steam 游玩时间；Steam Schedule 先走正式首次预热空回执，再按资格间隔与窗口限额准备奖励。本地 Schedule 不被预热阻塞，1012 会后台激活循环 Generator；需要验证预热直接发奖及暂扣交接时使用“强制快速成功”。
- Dev 的本地测试模式与启动级 Steam Mock 都必须隔离真实存档、Steam 库存、成就和玩家统计。沙箱复用正式开盒与奖励入账流程，退出或关闭游戏时恢复进入前的筹码、游玩时间、背包、装备、New、Buff 和统计。Debug 入口不持久化业务状态，Playtest/Release 不包含 Mock 场景、控制接口或模拟字符串。
- `Item.AcquisitionType=Initial` 的基础物品是永久本地权益，不参与 Steam 数量对账。存档加载时始终静默补齐 Initial 物品；即使这些行配置了 `SteamItemDefId`，Steam 缺少对应实例也不得删除基础物品、清空必选装备位或添加 New 标记。
- `--disable-steam` 是显式离线开发模式，不参与自动恢复。Dev 渠道可保留表现层模拟；Playtest/Release 在 Steam 库存不可用时采用失败关闭，避免回退为可重复领取的内存实现。

## 胖窗口设计

普通单机按当前模式、倍率和附属面板计算宿主窗口尺寸；不得将这些尺寸公式直接套用到已启用的联机布局：
- **伪装模式**：265×235 基础 A 区乘桌宠倍率 + 系统面板缓冲；顶部缓冲还需覆盖桌宠盲盒表演向上的实际范围
- **游玩模式低倍率 `0.75x / 1x / 1.25x`**：`W = 信息面板 + A区 + 系统面板`，`H = A区 × 2`
- **游玩模式高倍率 `1.5x / 2x`**：宽度同上，`H = A区`；Debug Mock 可见时额外计入其实际顶部高度
- **沉浸模式**：1200×1200 全屏

面板展开/收起不改变窗口大小。模式或倍率变化时允许 resize，按内容锚点与当前显示器恢复布局，不应无条件重置到主显示器；联机还需遵守本机保存的位置与显示范围规则。

桌宠倍率以 `SettingsManager.DesktopPetScaleFactors` 为准，当前六档：`0.5x / 0.75x / 1x / 2x / 3x / 4x`，默认 `1x`，对应小狗原素材最终倍率 `12.5% / 18.75% / 25% / 50% / 75% / 100%`。倍率影响小狗、Counter、普通盲盒提示、桌宠开盒表演和 Rise 动画；420×600 系统功能面板不随桌宠倍率缩放，由其他 UI 倍率和半屏适配单独管理。候选倍率只有在十秒确认中选择“保留”才写入设置。

普通单机从伪装模式切到扑克模式时，优先原地展开；若按当前其他 UI 倍率计算的信息面板与扑克 A 区会超出工作区，则移动宿主窗口，保证这两块实际内容留在屏幕内。此规则不要求整个胖窗口留在屏幕内；联机桌宠宿主则必须留在选定显示器内。

### 联机宿主窗口与拖拽

联机支持“全屏自由”和“半屏紧凑”，宿主尺寸、拖拽及位置恢复有独立规则，不得直接套用普通单机逻辑。桌宠与单人扑克共用其他小狗的自由摆放；半屏下主狗／牌桌触边推动宿主。房内模式切换保留宿主，不套用单机缩窗与透明帧交接。面板开合不改变宿主尺寸或推动小狗，透明空白保持穿透。

修改胖窗口、拖拽、面板／气泡避让、任务栏吸附或桌宠／扑克切换前，先阅读[Steam 房间功能需求框架：联机显示设置](docs/game-design/Steam房间功能需求框架.md#联机显示设置)，按其中的实现约束与回归要求核对。

**桌宠 Counter 布局**：
- `BossKeyContent.tscn` 的 `ContentA/TaskBar` 标记表示 Windows 任务栏上沿参考线。任务栏高度根据屏幕尺寸和可用工作区计算，不写死固定像素。
- 设置页 Display 组里的 `Center Counter on Taskbar` 只在“自动吸附任务栏”开启且桌宠当前确实吸附时生效；未吸附时使用场景中手调的原始位置/高度。
- Counter 尺寸严格跟随桌宠倍率，不因任务栏高度或舌头空间不足而缩小；发生冲突时只移动避让。
- 爪子和舌头视觉上应压在 Counter 前方；当前实现通过 Counter 自身避让舌头，而不是额外复制一层 DogArea 盖在状态栏上。
- 任务栏自动吸附适用于桌宠形态小狗，包括全屏自由与半屏紧凑单人扑克中的其他小狗；牌桌上的本机小狗不使用此吸附。桌宠未吸附时，任务栏高度变化后恢复玩家最后一次拖拽确定的位置；Windows/DWM 先重排宿主窗口造成的一帧瞬时闪动是已接受边界。

## 系统面板与确认遮罩

- `SystemPanel.tscn` 是系统功能面板，含 Settings / Wardrobe / Debug 三个页签。
- Settings 页放玩家可见设置；Debug 页放开发/内测功能，例如数据来源、随机获得道具、随机狗/场景、狗反应测试。
- Settings 页的 Display 组负责桌宠显示类设置，包括 Counter 显示方式和 Counter 是否按任务栏高度居中。
- `背包数据来源` 属于 Debug 页：`调试全道具` 不读写真实存档，`本地存档` 读写 `profile_0.json`。
- 危险操作使用 `ConfirmOverlay.tscn`，不要使用 Godot 原生 `ConfirmationDialog`。原生 Dialog 会脱离面板、可拖出窗口，并且容易和透明窗口点击穿透冲突。
- `ConfirmOverlay` 覆盖系统面板区域，黑色 70% 遮罩，按钮区自动布局。

## 信号连接

ModeManager 持有设置面板实例，负责连接信号：
- `SettingsPanel.SwitchToPlayRequested` → `ModeManager.SwitchToPlay()`
- `SettingsPanel.SwitchToBossKeyRequested` → `ModeManager.SwitchToBossKey()`
- `SettingsPanel.RandomizeRequested` → `ModeManager.OnRandomizeScene()`
- `SettingsPanel.RandomizeDogRequested` → `ModeManager.OnRandomizeDog()`
- `SettingsPanel.RandomAcquireItemRequested` → `ModeManager.OnRandomAcquireItem()`
- `SettingsPanel.DogReactionRequested` → 当前模式的小狗执行对应 `EDogReactionTrigger`
- `InfoPanel.SettingsRequested` → `ModeManager.ToggleSettingsPanel()`
- `InfoPanel.BlindBoxRequested` → `ModeManager.OnBlindBoxRequested()`
- `GameManager.BlindBoxRewardClaimRequested` → `ModeManager.OnBlindBoxRewardClaimRequested()`

`GameData` 持有全局筹码和 `PlayerInventory`，并发出：
- `ChipsChanged`
- `EquipmentChanged`
- `InventoryChanged`
- `HandResolved`
- `NewHandStarted`
- `BlindBoxStateChanged`

## 场景工作流

- 新建场景用 `scene_create`（根节点类型+路径），生成的 .tscn 可直接用
- 添加/修改节点用 `Write` 直接改 .tscn 文本（`scene_add_node` 和 `scene_save` 不可靠）
- UI 结构定义在 .tscn 里，脚本不 `new` 节点建 UI 树
- 独立预制体：需要被多处引用或逻辑独立时 → 提取为独立 .tscn
- 测试场景：新技术方案先用独立场景验证，不直接嵌入主场景

## 节点引用规范

**优先用 `[Export]` 而非 `GetNode` 来引用场景节点。**

原因：`GetNode` 依赖节点树路径，场景结构调整（如嵌套容器、重命名）会直接导致运行时崩溃。`[Export]` 在场景文件（.tscn）中绑定的是节点引用，节点树结构调整后引用仍然有效。

做法：
- 在脚本中声明 `[Export] private NodeType _nodeName = null!;`
- 声明后**先编译**，编辑器才能识别新的 Export 字段
- 在 .tscn 文件中用 `_nodeName = NodePath("Target/Path")` 赋值，或在编辑器中拖拽绑定
- **必须确保每个 `[Export]` 字段都在 .tscn 中有对应的 NodePath 赋值**，否则运行时为 null
- `GetNode` 仅在以下场景保留使用：动态创建的子节点（如 `new Button()` 后需要引用），或临时查找（如 `GetParent()`）

## MCP 工作流

- Wick/Godot MCP 通用流程见 `.agents/codex-godot-wick-mcp/SKILL.md`；本项目补充见同目录 `LUCKY_DOG_RISE.md`。
- 常规 `.cs/.tscn` 修改仍优先直接读写文件并 `dotnet build`；`scene_get_tree` 主要用于校验场景树、节点类型和路径。
- `scene_add_node`、`scene_save` 不可靠，改 `.tscn` 时直接写文本；`.godot` 损坏时删 `.godot/` 后重开编辑器并重新 build。

## Demo 版本与渠道约定

以下为 2026-11-30 确认的产品与维护决策；后续讨论和开发必须区分两代 Demo：

- **新品节 Demo（旧版）**：用于新品节活动，引导玩家添加愿望单。Git 的 `release/demo` 分支作为这一版的历史留档，后续不再维护；仅在核对历史行为和存档格式时只读参考。
- **发售后 Demo（新版）**：用于游戏发布后引导玩家购买正式版。后续基于当前主线开发，不切回 `release/demo`，也不以旧分支作为新版开发基线。
- **渠道掩码中的 Demo**：今后 `EBuildChannelMask.Demo` / `BuildChannelMask` 的 Demo 位统一指发售后新版 Demo，沿用现有数值 `4`；不会为两代 Demo 新增两个渠道位。后续配表、资源筛选与打包按新版用途理解。
- **术语默认含义**：后续任务中未特别说明的“Demo”均指发售后新版；讨论历史版本时明确写“新品节 Demo”或“旧版 Demo”。历史文档和代码中已有的愿望单引导属于旧版行为，不能直接作为新版的产品要求。
- **购买引导现状（2026-12-01）**：已按主人授权完成庆典页商店按钮、毕业后再次进页的购买提示及退出购买提示，并提供 20 种语言。气泡突出与其他玩家的小狗联机，按钮只打开正式版商店，不直接购买。庆典页常驻害羞小狗的气泡仍保留愿望单文案，这是明确保留的例外；截图按钮仍只负责截图。
- **访问与提醒规则**：购买访问记录与旧愿望单记录分开，以“打开请求成功＋在游戏实际交互内容外点击一次”确认；旧愿望单访问不屏蔽购买提示。退出入口不查询访问记录、不等待外部点击；提醒沿用“不再提醒”和现有冷却，选择退出时走既有安全退出流程。具体字段、两个多语言预览场景和验收范围见 [Demo 庆典收集活动说明](docs/game-design/Demo庆典收集活动说明.md#购买引导常驻气泡与退出提示)。
- **旧存档兼容要求**：新版需要兼容新品节 Demo 的玩家存档。具体兼容实现、支持范围及验收记录见 [Demo 庆典收集活动说明](docs/game-design/Demo庆典收集活动说明.md)。
- **Demo 联机入口**：系统面板已增加联机预览页签，创建、加入、回车提交房间码和刷新均复用购买提示；主动点击不受购买访问记录限制。共用大厅布局与文字可以进入 Demo，真实房间代码、服务与场景仍排除，`BuildCapabilities.SteamRooms` 保持关闭。详见 [Demo 联机页签](docs/game-design/Demo庆典收集活动说明.md#demo-联机页签)。

## 构建与发布

- 1.0 上线相关工作先阅读并维护 [1.0 正式上线准备工作](docs/guide/1.0正式上线准备工作.md)，统一查看已完成、已验收和遗留问题；详细验证仍保留在各专项文档。

- 构建渠道为 `Dev / Playtest / PlaytestRecording / Demo / Release`。Dev 用于编辑器日常开发；Demo 的产品含义遵循上文“Demo 版本与渠道约定”；Playtest/Release 使用渠道隔离、加密 PCK、存档 HMAC 和 C# 混淆。
- Codex 隔离终端构建时，先指定 Godot SDK 的 NuGet 缓存目录：
  ```powershell
  $env:NUGET_PACKAGES = "C:\Users\carlo\.nuget\packages"
  dotnet build .\lucky-dog-rise\LuckyDogRise.csproj --no-restore
  ```
- 可外发的 Playtest/Release 包必须使用 `lucky-dog-rise/Build/Build-WindowsPackage.ps1` 生成，不能把 Godot“项目 > 导出”的手工产物发给测试者或玩家。
- 当前本机 Godot 4.6.3 源码、自定义 Windows .NET Release 模板和密钥位于被忽略的 `.local-build/`；日常 Playtest 打包不重新编译模板。
- `.local-build/secrets.psd1` 不得提交、打印或发送。换电脑时恢复原密钥；不要随意重新生成，否则旧 HMAC 存档会失效。
- 新增 Godot 节点类时必须通过混淆保留列表检查；不能通过关闭混淆绕过。Godot 节点类的方法名需要保留，避免信号回调和 `CallDeferred` 失效。
- 通过字符串动态加载的新资源不会自动可靠进入导出包；必须同步维护导出 `include_filter` 或增加运行时构建检查。
- `data_LuckyDogRise_windows_x86_64` 是 Godot .NET 运行目录，必须与 EXE 一起分发并保持目录结构。
- Playtest 截止到香港时间 2027-01-07 结束，2027-01-08 00:00 起到期；保留过期检查，避免旧测试包长期开放或转发。Dev/Release 不得继承该到期限制。
- 详细实现、命令、验收结果和未完成项见 `docs/steamworks/playtest-build-protection.md`；主人操作指南见 `docs/guide/playtest-packaging-for-owner.md`。

## 协作规则

- **先聊再写** — 主人提需求 → AI 调研 → 讨论 → 确认方向 → 写计划
- **复杂功能走 Plan Mode** — 审核通过才开代码

- **测试场景优先** — 新技术用独立场景验证，再嵌入主场景
- **不硬编码项目设置** — 窗口模式等通过 Godot 设置控制，不在代码里写死

- **UI 结构定义在 .tscn 里** — 脚本不 `new` 节点建 UI 树，而是引用预制好的场景或节点。程序化 new 出来的节点在编辑器中不可见，会导致主人无法手动调整位置和样式
- **用 Theme.tres 统一管理样式** — 非必要不推荐直接在节点上调整 Theme Overrides，方便后续整体换肤
- **按钮形态与颜色分开选择** — “立体按钮”使用 `Button`（绿）、`SecondaryButton`（蓝）、`DestructiveButton`（红）、`ActionButton`（黄）；“扁平按钮”对应 `CapsuleButton`、`CapsuleSecondaryButton`、`CapsuleDestructiveButton`、`CapsuleActionButton`。同组操作保持形态、边距和文字位置一致，不能为换颜色而混用立体样式。四色扁平样例见 `Scenes/Dev/Labs/UIThemePreview.tscn`。

## 音效工作流

- AI 在 `lucky-dog-rise/Audio/SFX/` 或 `lucky-dog-rise/Audio/BGM/` 创建 `.txt` 占位文件
- 代码优先用 `AudioManager.Instance.PlaySfx("CueName")` 播放逻辑 cue，不在调用处写具体变体号
- SFX 资源按 `CueName_1.ogg`、`CueName_2.ogg` 命名；AudioManager 在可用变体中随机选择，并优先 OGG
- 加密导出包不能依赖 `DirAccess` 枚举音频源文件名；变体通过 `ResourceLoader.Exists` 探测，修改时必须兼容导出环境
- 文件不存在时自动打印 `[SFX Missing] CueName` 或占位文件提示到控制台
- 用户看到输出后找音效文件替换 .txt
- cue 和文件名使用大驼峰或项目现有的下划线分段约定（如 `Card_PokerHandDeal_1.ogg`）
