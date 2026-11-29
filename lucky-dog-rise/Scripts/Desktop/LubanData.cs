using Godot;
using Luban.SimpleJSON;

namespace LuckyDogRise;

public static class LubanData
{
    private static DataTables.Tables _tables = null!;

    // 品质枚举值保持稳定；显示顺序由 RarityUI 配置，缺少配置时排到末尾。
    public static int GetRaritySortOrder(DataTables.ERarity rarity)
    {
        foreach (var row in Tables.TbRarityUI.DataList)
        {
            if (row.ItemRarity == rarity)
                return row.SortOrder;
        }

        return int.MaxValue;
    }

    public static DataTables.Tables Tables
    {
        get
        {
            _tables ??= new DataTables.Tables(name =>
            {
                var path = $"res://Data/Json/{name}.json";
                using var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
                if (file == null)
                    throw new System.IO.FileNotFoundException($"Luban data file not found: {path}");
                return JSONNode.Parse(file.GetAsText());
            });
            return _tables;
        }
    }
}
