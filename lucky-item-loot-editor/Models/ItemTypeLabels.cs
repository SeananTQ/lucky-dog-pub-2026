using DataTables;

namespace LuckyItemLootEditor.Models;

public static class ItemTypeLabels
{
    public static string Get(EItemType type) => type switch
    {
        EItemType.Dog => "狗狗皮肤",
        EItemType.Headwear => "头部装扮",
        EItemType.Eyewear => "眼镜",
        EItemType.Arm => "玩家手臂",
        EItemType.Clothes => "玩家衣服",
        EItemType.Table => "桌布",
        EItemType.Background => "背景",
        EItemType.Accessory => "玩家手部饰品",
        EItemType.Refreshment => "饮品",
        EItemType.CardBack => "卡背",
        EItemType.CardFace => "卡面",
        EItemType.BodyDecoration => "玩家身体装饰",
        EItemType.PawAccessory => "爪部装扮",
        _ => $"{type}（{(int)type}）",
    };
}
