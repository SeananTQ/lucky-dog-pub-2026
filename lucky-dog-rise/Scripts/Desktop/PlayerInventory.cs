#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using DataTables;
using Godot;

namespace LuckyDogRise;

public class PlayerInventory
{
    private const string ItemIconFallbackPath = "res://Assets/v1/Fallback/ItemIcon_Fallback.png";
    private readonly Dictionary<int, int> _ownedItemCounts = new();
    private readonly Dictionary<EItemType, int> _equipped = new();
    private readonly HashSet<int> _newItemIds = new();
#if DEBUG
    // 录制辅助用的临时视觉覆盖，不进入存档，也不改变实际拥有状态。
    private readonly Dictionary<EItemType, int> _debugPreviewEquipped = new();
    private readonly HashSet<EItemType> _debugPreviewActiveTypes = new();
#endif

    public event Action? EquipmentChanged;
    public event Action? InventoryChanged;

    public PlayerInventory()
    {
#if DEBUG
        ResetToDebugAllItems(emitChanged: false);
#endif
    }

    public bool Owns(int itemId) => _ownedItemCounts.TryGetValue(itemId, out var count) && count > 0;

    public int GetCount(int itemId) => _ownedItemCounts.TryGetValue(itemId, out var count) ? count : 0;

    public bool IsNew(int itemId) => _newItemIds.Contains(itemId);

    public bool IsEquipped(int itemId)
    {
        var item = FindItem(itemId);
        return ItemAvailability.CanUse(item)
            && IsEquipmentType(item.ItemType)
            && _equipped.TryGetValue(item.ItemType, out var equippedId)
            && equippedId == itemId;
    }

    public Item? GetEquipped(EItemType type)
    {
        if (!IsEquipmentType(type))
            return null;

#if DEBUG
        if (_debugPreviewActiveTypes.Contains(type))
            return _debugPreviewEquipped.TryGetValue(type, out var previewId) ? FindItem(previewId) : null;
#endif
        if (_equipped.TryGetValue(type, out var id))
        {
            var item = FindItem(id);
            return ItemAvailability.CanUse(item) ? item : null;
        }
        return null;
    }

    public void Equip(int itemId, bool acknowledgeNew = true)
    {
        var item = FindItem(itemId);
        if (!ItemAvailability.CanUse(item) || !Owns(itemId) || !IsEquipmentType(item!.ItemType)) return;
#if DEBUG
        ClearDebugPreviewForType(item.ItemType);
#endif

        if (_equipped.TryGetValue(item.ItemType, out var equippedId) && equippedId == itemId)
            return;

        _equipped[item.ItemType] = itemId;
        if (acknowledgeNew)
            ClearNew(itemId, emitChanged: false);
        EquipmentChanged?.Invoke();
        InventoryChanged?.Invoke();
    }

    public void ToggleEquip(int itemId)
    {
        var item = FindItem(itemId);
        if (!ItemAvailability.CanUse(item) || !Owns(itemId) || !IsEquipmentType(item!.ItemType)) return;
#if DEBUG
        ClearDebugPreviewForType(item.ItemType);
#endif

        if (_equipped.TryGetValue(item.ItemType, out var equippedId) && equippedId == itemId)
        {
            var clearedNew = ClearNew(itemId, emitChanged: false);
            if (clearedNew)
            {
                InventoryChanged?.Invoke();
                return;
            }

            if (CanUnequip(item.ItemType))
            {
                _equipped.Remove(item.ItemType);
                EquipmentChanged?.Invoke();
                InventoryChanged?.Invoke();
            }
            return;
        }

        ClearNew(itemId, emitChanged: false);
        Equip(itemId);
    }

    public IEnumerable<Item> GetOwnedOfType(EItemType type)
    {
        return LubanData.Tables.TbItem.DataList
            .Where(item => Owns(item.Id) && item.ItemType == type && ItemAvailability.CanUse(item))
            .OrderByDescending(item => IsNew(item.Id))
            .ThenByDescending(item => item.SortOrder)
            .ThenBy(item => item.Id);
    }

    public Item? GetDefaultOfType(EItemType type)
    {
        return GetOwnedOfType(type).FirstOrDefault();
    }

    public Dictionary<int, int> GetOwnedItemCounts()
    {
        return _ownedItemCounts
            .Where(pair => pair.Value > 0)
            .OrderBy(pair => pair.Key)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    public IReadOnlyCollection<int> GetOwnedIds()
    {
        return GetOwnedItemCounts().Keys.ToArray();
    }

    public IReadOnlyCollection<int> GetNewItemIds()
    {
        return _newItemIds.OrderBy(id => id).ToArray();
    }

    public void ReplaceItemCounts(
        IEnumerable<int> itemIds,
        IReadOnlyDictionary<int, int> replacementCounts,
        bool emitChanged = true)
    {
        var validIds = itemIds
            .Where(id => FindItem(id) != null)
            .Distinct()
            .ToHashSet();
        var changed = false;
        foreach (var itemId in validIds)
        {
            var replacement = Math.Max(0, replacementCounts.GetValueOrDefault(itemId));
            if (GetCount(itemId) == replacement)
                continue;

            changed = true;
            if (replacement > 0)
                _ownedItemCounts[itemId] = replacement;
            else
            {
                _ownedItemCounts.Remove(itemId);
                _newItemIds.Remove(itemId);
            }
        }

        if (changed && emitChanged)
            InventoryChanged?.Invoke();
    }

    public Dictionary<string, int> GetEquippedIdsByTypeName()
    {
        return _equipped
            .Where(pair => IsEquipmentType(pair.Key) && ItemAvailability.CanUse(FindItem(pair.Value)))
            .OrderBy(pair => pair.Key.ToString())
            .ToDictionary(pair => pair.Key.ToString(), pair => pair.Value);
    }

    public Dictionary<string, int> GetOutfitPresetEquippedIdsByTypeName()
    {
        return _equipped
            .Where(pair => IsOutfitPresetType(pair.Key) && ItemAvailability.CanUse(FindItem(pair.Value)))
            .OrderBy(pair => pair.Key.ToString())
            .ToDictionary(pair => pair.Key.ToString(), pair => pair.Value);
    }

    public bool TryApplyEquipmentPreset(
        IReadOnlyDictionary<string, int> equippedIdsByTypeName,
        out string message)
    {
        var selections = new Dictionary<EItemType, int>();
        foreach (var (typeName, itemId) in equippedIdsByTypeName)
        {
            if (!Enum.TryParse<EItemType>(typeName, out var type) || !IsOutfitPresetType(type))
                continue;

            var item = FindItem(itemId);
            // Old presets may contain a disabled item. Apply their other slots normally.
            if (item?.AcquisitionType == EAcquisitionType.Disabled)
                continue;
            if (item == null || item.ItemType != type)
            {
                message = $"预设中的道具 {itemId} 与槽位 {typeName} 不匹配。";
                return false;
            }
            if (!Owns(itemId))
            {
                message = $"尚未拥有预设中的道具：{itemId}。";
                return false;
            }
            selections[type] = itemId;
        }

        var changed = false;
        var newMarkerChanged = false;
#if DEBUG
        _debugPreviewEquipped.Clear();
        _debugPreviewActiveTypes.Clear();
#endif
        foreach (var type in GetEquipmentTypes().Where(IsOutfitPresetType))
        {
            if (selections.TryGetValue(type, out var selectedItemId))
            {
                if (!_equipped.TryGetValue(type, out var currentItemId) || currentItemId != selectedItemId)
                {
                    _equipped[type] = selectedItemId;
                    changed = true;
                }
                newMarkerChanged |= _newItemIds.Remove(selectedItemId);
                continue;
            }

            if (CanUnequip(type) && _equipped.Remove(type))
                changed = true;
        }

        changed |= ApplyDefaultEquipment();
        if (changed)
        {
            EquipmentChanged?.Invoke();
        }
        if (changed || newMarkerChanged)
        {
            InventoryChanged?.Invoke();
        }

        message = changed || newMarkerChanged
            ? "已应用装扮预设。"
            : "当前已经是这套装扮预设。";
        return true;
    }

#if DEBUG
    /// <summary>只用于 Debug 录制展示；null 表示该类型临时留空。</summary>
    public void SetDebugPreviewEquipment(IReadOnlyDictionary<EItemType, int?> selections)
    {
        _debugPreviewEquipped.Clear();
        _debugPreviewActiveTypes.Clear();

        foreach (var (type, itemId) in selections)
        {
            if (!IsEquipmentType(type))
                continue;

            _debugPreviewActiveTypes.Add(type);
            if (!itemId.HasValue)
                continue;

            var item = FindItem(itemId.Value);
            if (ItemAvailability.CanUse(item) && item!.ItemType == type)
                _debugPreviewEquipped[type] = item.Id;
        }

        EquipmentChanged?.Invoke();
    }

    private void ClearDebugPreviewForType(EItemType type)
    {
        bool removed = _debugPreviewActiveTypes.Remove(type);
        _debugPreviewEquipped.Remove(type);
        if (removed)
            EquipmentChanged?.Invoke();
    }

    public void ResetToDebugAllItems(bool emitChanged = true)
    {
        _ownedItemCounts.Clear();
        _equipped.Clear();
        _newItemIds.Clear();
        _debugPreviewEquipped.Clear();
        _debugPreviewActiveTypes.Clear();
        foreach (var item in LubanData.Tables.TbItem.DataList.Where(ItemAvailability.CanUse))
            _ownedItemCounts[item.Id] = 1; // 临时：拥有全部道具用于测试

        ApplyDefaultEquipment();
        if (emitChanged)
        {
            EquipmentChanged?.Invoke();
            InventoryChanged?.Invoke();
        }
    }
#endif

    public void LoadState(
        IReadOnlyDictionary<int, int> ownedItemCounts,
        IReadOnlyDictionary<string, int> equippedIdsByTypeName,
        IEnumerable<int>? newItemIds = null,
        bool emitChanged = true)
    {
        _ownedItemCounts.Clear();
        _equipped.Clear();
        _newItemIds.Clear();
#if DEBUG
        _debugPreviewEquipped.Clear();
        _debugPreviewActiveTypes.Clear();
#endif

        var validIds = LubanData.Tables.TbItem.DataList.Select(item => item.Id).ToHashSet();
        foreach (var (id, count) in ownedItemCounts)
        {
            if (validIds.Contains(id) && count > 0)
                _ownedItemCounts[id] = count;
        }

        foreach (var (typeName, itemId) in equippedIdsByTypeName)
        {
            if (!Enum.TryParse<EItemType>(typeName, out var type))
                continue;

            if (!IsEquipmentType(type))
                continue;

            var item = FindItem(itemId);
            if (!ItemAvailability.CanUse(item) || item!.ItemType != type || !Owns(itemId))
                continue;

            _equipped[type] = itemId;
        }

        if (newItemIds != null)
        {
            foreach (var id in newItemIds.Where(id => Owns(id) && ItemAvailability.IsVisibleInBag(FindItem(id))).Distinct())
                _newItemIds.Add(id);
        }

        ApplyDefaultEquipment();
        if (emitChanged)
        {
            EquipmentChanged?.Invoke();
            InventoryChanged?.Invoke();
        }
    }

    public void LoadState(IEnumerable<int> ownedItemIds, IReadOnlyDictionary<string, int> equippedIdsByTypeName, bool emitChanged = true)
    {
        LoadState(
            ownedItemIds.Distinct().ToDictionary(id => id, _ => 1),
            equippedIdsByTypeName,
            newItemIds: null,
            emitChanged);
    }

    /// <summary>
    /// 将新获得的道具加入背包。
    /// 只有首次拥有且要求提示的道具才新增 New；重复获得保留原有 New 状态。
    /// 开启自动装备时，首次获得的非初始装扮会替换同槽位装备，并保留 New 提示。
    /// </summary>
    public void AddItem(int itemId, int count = 1, bool markNew = true, bool autoEquipNewOutfit = true)
    {
        var item = FindItem(itemId);
        if (item == null || count <= 0)
            return;

        var wasOwned = Owns(itemId);
        var newlyAcquired = markNew && !wasOwned && ItemAvailability.IsVisibleInBag(item);
        _ownedItemCounts[itemId] = GetCount(itemId) + count;
        if (newlyAcquired)
            _newItemIds.Add(itemId);

        var equipmentChanged = autoEquipNewOutfit
            && newlyAcquired
            && item.AcquisitionType != EAcquisitionType.Initial
            && EquipNewlyAcquiredItem(item);
        if (equipmentChanged)
            EquipmentChanged?.Invoke();
        InventoryChanged?.Invoke();
    }

    public bool RemoveItem(int itemId, int count = 1)
    {
        var item = FindItem(itemId);
        if (item == null || count <= 0 || GetCount(itemId) < count)
            return false;

        var nextCount = GetCount(itemId) - count;
        if (nextCount > 0)
        {
            _ownedItemCounts[itemId] = nextCount;
            InventoryChanged?.Invoke();
            return true;
        }

        _ownedItemCounts.Remove(itemId);
        _newItemIds.Remove(itemId);

        var equipmentChanged = false;
        if (_equipped.TryGetValue(item.ItemType, out var equippedItemId) && equippedItemId == itemId)
        {
            _equipped.Remove(item.ItemType);
            equipmentChanged = true;
            ApplyDefaultEquipment();
        }

        if (equipmentChanged)
            EquipmentChanged?.Invoke();
        InventoryChanged?.Invoke();
        return true;
    }

    public bool ClearNew(int itemId, bool emitChanged = true)
    {
        if (!_newItemIds.Remove(itemId))
            return false;

        if (emitChanged)
            InventoryChanged?.Invoke();
        return true;
    }

    public bool CanUnequip(EItemType type)
    {
        var config = GetEquipmentSlot(type);
        return config != null && string.Equals(config.CanUnequip, "True", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// ItemType 是否属于装扮槽，Refreshment 属于桌面消耗品，不能再走装备流程。
    /// 普通库存物品无需装备槽，也无需在 PSD 坐标 JSON 中存在记录。
    /// </summary>
    public static bool IsEquipmentType(EItemType type) =>
        type != EItemType.Refreshment && GetEquipmentSlot(type) != null;

    /// <summary>
    /// 装扮预设只管理玩家能在背包中搭配的装备。
    /// Arm 由系统设置中的手臂外观选项独立管理，不随预设保存或切换。
    /// </summary>
    public static bool IsOutfitPresetType(EItemType type) =>
        type != EItemType.Arm && IsEquipmentType(type);

    public static IReadOnlyList<EItemType> GetEquipmentTypes()
    {
        return LubanData.Tables.TbEquipmentSlotConfig.DataList
            .Select(slot => slot.ItemType)
            .Where(IsEquipmentType)
            .Distinct()
            .ToArray();
    }

    private static EquipmentSlotConfig? GetEquipmentSlot(EItemType type)
    {
        return LubanData.Tables.TbEquipmentSlotConfig.GetOrDefault(type);
    }

    private static Item? FindItem(int id)
    {
        return LubanData.Tables.TbItem.DataList.FirstOrDefault(item => item.Id == id);
    }

    private bool ApplyDefaultEquipment()
    {
        var changed = false;
        foreach (var slot in LubanData.Tables.TbEquipmentSlotConfig.DataList)
        {
            var type = slot.ItemType;

            if (_equipped.ContainsKey(type))
                continue;

            if (string.Equals(slot.CanUnequip, "True", StringComparison.OrdinalIgnoreCase))
                continue;

            Item? selected = null;
            if (slot.DefaultItemId > 0)
            {
                var configuredDefault = FindItem(slot.DefaultItemId);
                if (!ItemAvailability.CanUse(configuredDefault))
                {
                    GD.PushWarning(
                        $"[Inventory] Configured default item does not exist: {type} -> {slot.DefaultItemId}; " +
                        "falling back to the first owned item of this type.");
                }
                else if (configuredDefault.ItemType != type)
                {
                    GD.PushWarning(
                        $"[Inventory] Configured default item has the wrong type: {type} -> " +
                        $"{slot.DefaultItemId} ({configuredDefault.ItemType}); falling back to the first owned item of this type.");
                }
                else if (!Owns(configuredDefault.Id))
                {
                    GD.PushWarning(
                        $"[Inventory] Configured default item is not owned: {type} -> {slot.DefaultItemId}; " +
                        "falling back to the first owned item of this type.");
                }
                else
                {
                    selected = configuredDefault;
                }
            }
            else
            {
                GD.PushWarning(
                    $"[Inventory] Required equipment slot has no configured default item: {type}; " +
                    "falling back to the first owned item of this type.");
            }

            selected ??= GetOwnedOfType(type).FirstOrDefault();
            if (selected != null)
            {
                _equipped[type] = selected.Id;
                changed = true;
            }
            else
            {
                GD.PushError($"[Inventory] Required equipment slot has no owned item: {type}");
            }
        }

        return changed;
    }

    private bool EquipNewlyAcquiredItem(Item item)
    {
        if (!ItemAvailability.CanUse(item) || !IsEquipmentType(item.ItemType))
            return false;

        if (_equipped.TryGetValue(item.ItemType, out var equippedItemId) && equippedItemId == item.Id)
            return false;

        _equipped[item.ItemType] = item.Id;
        return true;
    }

    public static string ToResPath(string lubanPath)
    {
        return "res://Assets/" + lubanPath.Replace('\\', '/');
    }

    /// <summary>
    /// 加载物品表配置的图标。配置为空、文件不存在或导入失败时，始终返回通用占位图标。
    /// </summary>
    public static Texture2D? LoadItemIconOrFallback(string iconPath)
    {
        var resourcePath = string.IsNullOrWhiteSpace(iconPath) ? string.Empty : ToResPath(iconPath);
        if (!string.IsNullOrEmpty(resourcePath) && ResourceLoader.Exists(resourcePath))
        {
            var icon = GD.Load<Texture2D>(resourcePath);
            if (icon != null)
                return icon;
        }

        return GD.Load<Texture2D>(ItemIconFallbackPath);
    }
}
