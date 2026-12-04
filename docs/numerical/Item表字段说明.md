---
last_editor: Codex
last_edit: 2026-12-04
status: draft
---

# Item 表字段说明

## 字段列表

| 字段 | 类型 | 说明 |
|------|------|------|
| Id | int | 物品唯一 ID |
| Name | string | 显示名称 |
| 图层名称 | string | 内部名称，方便记忆 |
| ItemType | EItemType | 物品类型 |
| ItemRarity | ERarity | 品质 |
| SortOrder | int | 同品质、同类型内的背包排序权重，数字越大越靠前 |
| IsHiddenInBag | bool | 是否在背包中隐藏 |
| AcquisitionType | EAcquisitionType | 物品的主要获取来源及停产状态；Initial 为永久基础物品，Retired 停产保留使用，Disabled 停产并停止使用 |
| VisualZOffset | int | 物品相对于所属装备位默认层级的本地 Z 偏移；0 保持默认，正数向前，负数向后 |
| StandardBoxWeight | int | 标准装扮盲盒中的品质内权重 |
| NewbieBoxWeight | int | 新手装扮盲盒中的品质内权重 |
| RefreshmentBoxWeight | int | 消耗品盲盒中的品质内权重 |
| EventBoxWeight | int | 活动盲盒中的品质内权重 |
| HiddenRegionFlag | EHiddenRegionFlag | 在哪些国家无法抽到（bit flag） |
| SafeResourceId | int | 安全替换资源 ID，直播/安全模式下替换和谐资源 |
| AssetPathList | list\<string\> | 资源路径列表，狗皮肤和卡面填文件夹路径，其余填文件路径 |
| IconPath | string | 背包内显示的图标路径 |
| SteamItemDefId | int | 对应的 Steam ItemDef ID；未接入 Steam 时填 0 |
| SteamGameOnly | bool | 是否仅在游戏中使用、不在 Steam 背包中展示；与游戏背包显示和停产状态分开配置 |
| SteamHidden | bool | 是否隐藏 Steam 定义；不代替客户端废弃状态，也不是销毁已有库存 |
| SteamTags | string | 额外 Steam Item Tags；品质标签由转换器根据 ItemRarity 自动生成 |

## 重要详解

### AcquisitionType

`AcquisitionType` 表达物品的主要获取来源及停产状态。新建或重置本地存档时，玩家默认拥有 `Initial` 物品。初始物品是必选装备槽的永久基础资产，不进入盲盒奖池，未来也不得被回收或熔炼。

`Retired=5`（已下架）用于停止产出、保留收藏和使用的物品。玩家已有数量和 Steam 库存实例继续保留，仍可穿戴、保存及应用预设，联机时其他玩家仍可看见；对应资源必须保留。盲盒、LinkTree、普通发奖和调试发奖不再投放，不再产生新的获得类成就或统计，历史统计不追溯扣除。需要在背包中继续使用时保持 `IsHiddenInBag=FALSE`。

`Disabled=7`（已废弃）用于内部测试或已被替代的旧道具。保留 Item 行、Item ID、Steam ItemDef ID 和历史库存数量，不再显示在游戏背包，也不允许穿戴、自动装备、随机穿戴及再次发奖；存档和本地／云端预设会清理其装备引用，其他有效装扮保留。不会因此消费或删除 Steam 库存实例，也不增加新的获得类统计。

Excel 的下拉选项使用「已下架」「已废弃」，Luban 导出为对应枚举值；不要将英文枚举名直接填进只接受中文选项的单元格。已发布物品通过状态字段停产，保留行和编号；`##` 墓碑不再导出 Item 行，不能当作这两种状态的等价替代。

`IsHiddenInBag` 只控制游戏背包显示，`SteamGameOnly` 和 `SteamHidden` 分别控制 Steam 背包展示和定义隐藏，均不能代替停产状态。标为已废弃不会自动修改这两个 Steam 字段。本轮保留原值；后续若需改变 Steam 侧展示，应单独评估。客户端处理详见 [物品默认穿戴规则](../game-design/物品默认穿戴规则.md#已下架与已废弃)。

两种状态都需要清理盲盒、LinkTree 及 Steam 配方中的新增产出引用，再生成并上传对应渠道 schema。只改 Item、隐藏入口或停止导出旧定义，都不会自动覆盖服务器旧配方；操作顺序见 [下架或废弃的配表操作](../game-design/SteamItemDef表说明.md#下架或废弃的配表操作)。

相同道具允许重复获得并累计数量。Steam Generator 不会根据玩家已有库存动态排除候选物品。

Dev 全物品背包和随机穿戴排除 `Disabled`，允许使用 `Retired` 验证老玩家外观；已拥有物品随机穿戴仍需满足拥有条件。轮换获得道具属于新增发奖，排除 `Retired` 和 `Disabled`，按 `EItemType` 枚举轮换，并允许获得 Dog；该入口只选择 `IsHiddenInBag=FALSE` 的普通可见物品。

### VisualZOffset

`VisualZOffset` 是数值型的本地视觉层级偏移，不是全场景绝对 Z 值。运行时由已接入该字段的装备位控制器把它加到该装备位的基础 Z 值上：

```csharp
sprite.ZIndex = slotBaseZIndex + item.VisualZOffset;
```

`0` 必须表示保持该装备位的既有默认层级，保证旧物品和未专门配置的物品在新增字段后不改变画面。正数使物品在所属显示区域内前移，负数使物品后移；不同装备位拥有各自的父节点和基础层级，相同偏移量不代表相同的全局绘制层级。

当前接入 `Headwear` 和 `PawAccessory`。帽子基础 Z 值为 `1`，固定眼镜和鼻子也位于 Z=1；同 Z 时继续按场景树顺序绘制，因此：

- `VisualZOffset=0`：帽子最终位于 Z=1，并因节点排在眼镜和鼻子之后而遮挡它们，保持历史表现。
- `VisualZOffset=-1`：帽子最终位于 Z=0，固定眼镜和鼻子遮挡帽子；帽子仍排在普通眼睛之后，不会沉到狗脸底层。

目前三顶 Painter Beret 使用 `-1`，其它帽子使用 `0`。手部装扮以 `DogArea/PawAccessory` 在场景中的 ZIndex 为基础（当前为 `1`），再叠加物品偏移；香槟瓶当前填 `0`，位于扑克桌和手背爪子之后。其它 ItemType 即使已有该字段，运行时仍保持原有层级，直到对应显示控制器明确接入并定义基础 Z 值。不得在通用物品加载入口把该值直接当作全局 ZIndex 使用。

该字段属于静态显示配置，不写入玩家存档。存档只保存装备物品 ID；表配置更新后，已装备物品会在刷新视觉时直接使用新偏移。

一个 Item 级偏移只能移动该物品的整体显示节点。如果同一件复合装扮需要同时出现在另一个部件的前后两侧，应使用多 Sprite 的复合场景或后续逐资源层级配置，不能依靠单个 `VisualZOffset` 拆分素材内部层级。

### 盲盒权重

每种盲盒使用独立的品质内权重字段：标准装扮盲盒使用 `StandardBoxWeight`，新手装扮盲盒使用 `NewbieBoxWeight`，消耗品盲盒使用 `RefreshmentBoxWeight`，活动盲盒使用 `EventBoxWeight`。权重大于 0 的物品才会进入对应奖池。

品质概率由 `BlindBoxRarityRate` 配置。系统先按品质概率确定品质，再在该品质的候选物品中按上述字段随机。

### SteamTags

转换器根据 `ItemRarity` 自动生成小写的 Steam 品质标签，例如 `rarity:epic`。`SteamTags` 只填写无法从现有字段派生的额外标签；多个标签使用分号分隔。

### HiddenRegionFlag

`HiddenRegionFlag`：如果玩家所安装的游戏国家版本与隐藏项相同，则在计算权重之前将这些隐藏物品剔除。即正常情况下，处于隐藏规则匹配的国家的玩家无法通过开盲盒获得这些道具。

### SafeResourceId

`SafeResourceId`：如果玩家开启了直播模式/安全模式，则它拥有的这些道具在显示时会被替换成SafeResourceId所指定的另一个道具。

### AssetPathList

`AssetPathList` 是列表型字段，可以填写多个资源路径，以支持一个物品由多个跨层资源组成。

`v1\Shiba\Red\`：该路径为文件夹，则意味着和开发人员约定了到另外一个表里找具体的内容。例如该道具具体要在`DogSkin`表里找对应的数据，`SkinId`指定了改物品在`DogSkin`里所对应的数据行。

`v1\Card\CardFace\Classic\`：因为卡面数据为52张扑克牌，因此直接填写文件夹


### ItemRarity

道具品质对应道具的边框和底板，读`RarityUI`表即可理清资源关系

品质的显示顺序由 `Main.xlsx` 的 `RarityUI.SortOrder` 配置，数字越小越靠前，不调整 `ERarity` 的枚举值。当前顺序为：粉色 `Special1=10`、红色 `Mythic=20`、橙色 `Legendary=30`、紫色 `Epic=40`、蓝色 `Rare=50`、绿色 `Uncommon=60`、白色 `Common=70`、`Special2=80`。这些数字是排序值，不是品质枚举值。

背包依次按品质显示顺序升序、物品类型升序、`Item.SortOrder` 降序、物品 ID 升序排列。活动收藏的大奖展示及 Debug 恢复物品预览也读取这份品质顺序，各自其余排序规则保持原样。未配置的品质排在已配置品质之后。

调整顺序时修改 `RarityUI.SortOrder`，导出并同步 JSON 与 C# 表类型即可；无需修改物品品质、Steam 定义或玩家存档。`RarityUI` 中 `Id=1002` 对应的品质为「优秀」（`Uncommon`）。




## 枚举

### EItemType

| 值 | 说明 |
|----|------|
| Dog | 小狗本体 |
| Headwear | 小狗头部装饰 |
| Eyewear | 小狗眼部装饰 |
| Arm | 手臂层的装饰 |
| Clothes | 玩家手臂衣服 |
| Table | 桌布 |
| Background | 背景 |
| Accessory | 玩家手部装饰 |
| Treat | 玩家嗜好品 |
| CardBack | 卡牌背面 |

### ERarity

| 值 | 中文 |
|----|------|
| Legendary | 传说 |
| Epic | 史诗 |
| Rare | 稀有 |
| Common | 普通 |
| Special1 | 特殊1 |
| Special2 | 特殊2 |

### EHiddenRegionFlag

bit flag 枚举，可组合使用（如 CN\|SA = 258）。

| 值 | 国家 | Flag |
|----|------|------|
| ALL | 全球 | 1 |
| SA | 沙特阿拉伯 | 2 |
| AE | 阿联酋 | 4 |
| IR | 伊朗 | 8 |
| PK | 巴基斯坦 | 16 |
| MY | 马来西亚 | 32 |
| ID | 印尼 | 64 |
| RU | 俄罗斯 | 128 |
| CN | 中国 | 256 |
| KP | 朝鲜 | 512 |
| SY | 叙利亚 | 1024 |
| CU | 古巴 | 2048 |

## 备注

- **AssetPathList**：狗皮肤因由多个文件组成，直接填文件夹路径（如 `v1\Shiba\Red\`）；其余物品填写具体文件路径（如 `v1\Headwear\Beret_Green.png`）
- **SafeResourceId**：指向另一 Item 的 Id，当直播/安全模式开启时用该资源替换原资源，替换规则高于国家规则
- **HiddenRegionFlag**：为空表示不限国家；有值时该物品在对应国家盲盒抽奖中不可出现，即不可被抽中
