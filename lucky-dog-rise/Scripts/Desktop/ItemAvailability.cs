#nullable enable
using DataTables;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace LuckyDogRise;

/// <summary>停产保留使用；废弃保留身份和库存记录，但不再参与玩家功能。</summary>
internal static class ItemAvailability
{
    public static bool CanUse([NotNullWhen(true)] Item? item) => item != null && item.AcquisitionType != EAcquisitionType.Disabled;

    public static bool CanAcquire(Item? item) => CanUse(item) && item!.AcquisitionType != EAcquisitionType.Retired;

    public static bool IsVisibleInBag(Item? item) => CanUse(item) && !item!.IsHiddenInBag;

    public static bool CanDisplayDogSkin(int skinId) => LubanData.Tables.TbItem.DataList.Any(item =>
        item.ItemType == EItemType.Dog && item.SkinId == skinId && CanUse(item));

    // Hidden definitions may not be enumerated by Steam. Keep their IDs for inventory
    // reconciliation; absence from the definition list is not an inventory sync failure.
    public static bool RequiresSteamDefinition(Item item) => item.SteamItemDefId > 0 && !item.SteamHidden;
}
