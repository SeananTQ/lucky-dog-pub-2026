#if !DEMO_BUILD && !RECORDING_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using DataTables;
using Godot;

namespace LuckyDogRise.Rooms;

// The table is the allowlist. Invalid candidates are removed, never replaced
// with an unrestricted scan of the item table or the player's inventory.
internal static class RoomBotAppearanceCatalog
{
    private static HashSet<string> _positionedAssets;

    public static RoomCompanionPlan CreatePlan(long startedAt, IEnumerable<string> names = null, int? seed = null)
    {
        var pools = BuildPools(LubanData.Tables.TbBotAppearance.DataList);
        if (pools.Length > 0) return RoomCompanionPlan.CreateFromPools(pools, startedAt, seed, names);
        GD.PushWarning("[RoomBots] No enabled outfit scheme has valid candidates in every slot.");
        return null;
    }

    internal static RoomCompanionOutfitPool[] BuildPools(IEnumerable<BotAppearance> rows)
    {
        var tables = LubanData.Tables;
        var pools = new List<RoomCompanionOutfitPool>();
        foreach (var row in rows.Where(row => row.Enabled))
        {
            var skins = row.DogItemIds.Select(id => tables.TbItem.GetOrDefault(id))
                .Where(item => item?.ItemType == EItemType.Dog && ItemAvailability.CanUse(item)
                    && BuildInfo.IncludesCurrentChannel(item.BuildChannelMask))
                .Select(item => tables.TbDogSkin.GetOrDefault(item.SkinId))
                .Where(skin => skin != null && BuildInfo.IncludesCurrentChannel(skin.BuildChannelMask)
                    && ResourceLoader.Exists(PlayerInventory.ToResPath(skin.FolderPath + "/" + skin.Head)))
                .Select(skin => skin.Id).Distinct().ToArray();
            var hats = row.HeadwearItemIds.Where(id => id == 0 || IsValidAdornment(id, EItemType.Headwear)).Distinct().ToArray();
            var paws = row.PawAccessoryItemIds.Where(id => id == 0 || IsValidAdornment(id, EItemType.PawAccessory)).Distinct().ToArray();
            // A broken fixed outfit is skipped as a whole, rather than inventing an empty slot.
            if (skins.Length > 0 && hats.Length > 0 && paws.Length > 0)
                pools.Add(new RoomCompanionOutfitPool(skins, hats, paws));
        }
        return pools.ToArray();
    }

    internal static bool IsValidAdornment(int id, EItemType type)
    {
        var item = LubanData.Tables.TbItem.GetOrDefault(id);
        return item?.ItemType == type && ItemAvailability.CanUse(item) && BuildInfo.IncludesCurrentChannel(item.BuildChannelMask)
            && item.AssetPathList.Count > 0
            && ResourceLoader.Exists(PlayerInventory.ToResPath(item.AssetPathList[0]))
            && PositionedAssets.Contains(item.AssetPathList[0].Replace('\\', '/'));
    }

    private static HashSet<string> PositionedAssets
    {
        get
        {
            if (_positionedAssets != null) return _positionedAssets;
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var version in new[] { "v3", "v1", "v2" })
            {
                using var file = Godot.FileAccess.Open($"res://Assets/{version}/layer_index_{version}.json", Godot.FileAccess.ModeFlags.Read);
                if (file == null) continue;
                using var document = JsonDocument.Parse(file.GetAsText());
                foreach (var layer in document.RootElement.GetProperty("layers").EnumerateArray())
                    paths.Add(version + "/" + layer.GetProperty("file").GetString().Replace('\\', '/'));
            }
            return _positionedAssets = paths;
        }
    }
}
#endif
