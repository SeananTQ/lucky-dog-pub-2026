using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DataTables;
using LuckyItemLootEditor.Models;

namespace LuckyItemLootEditor.Services;

public sealed class LootDataStore
{
    private static readonly JsonSerializerOptions ProjectJsonOptions = new()
    {
        WriteIndented = true,
    };

    public required string ProjectRoot { get; init; }
    public required string ItemPath { get; init; }
    public required string ItemWeightPath { get; init; }
    public required IReadOnlyList<ItemRow> Items { get; init; }
    public required IReadOnlyList<BlindBoxOption> BlindBoxes { get; init; }
    public required IReadOnlyList<RarityRate> RarityRates { get; init; }
    public required List<BlindBoxItemWeightRow> ItemWeights { get; init; }

    public static LootDataStore Load()
    {
        var projectRoot = ProjectPaths.RequireProjectRoot();
        var outputData = Path.Combine(projectRoot, "luban-excels", "output-data");
        var itemPath = Path.Combine(outputData, "tbitem.json");
        var blindBoxPath = Path.Combine(outputData, "tbblindbox.json");
        var rarityRatePath = Path.Combine(outputData, "tbblindboxrarityrate.json");
        var itemWeightPath = Path.Combine(outputData, "tbblindboxitemweight.json");

        var itemJson = ReadArray(itemPath);
        var blindBoxJson = ReadArray(blindBoxPath);
        var rarityRateJson = ReadArray(rarityRatePath);
        var itemWeightJson = ReadArray(itemWeightPath);

        var store = new LootDataStore
        {
            ProjectRoot = projectRoot,
            ItemPath = itemPath,
            ItemWeightPath = itemWeightPath,
            Items = itemJson.OfType<JsonObject>().Select(ItemRow.FromJson).ToList(),
            BlindBoxes = blindBoxJson.OfType<JsonObject>().Select(obj => new BlindBoxOption
            {
                Id = GetInt(obj, "Id"),
                Name = GetString(obj, "Name"),
                BoxType = (EBlindBoxType)GetInt(obj, "BoxType"),
                IsEnabled = GetBool(obj, "IsEnabled"),
            }).ToList(),
            RarityRates = rarityRateJson.OfType<JsonObject>().Select(obj => new RarityRate(
                GetInt(obj, "BlindBoxId"),
                (ERarity)GetInt(obj, "Rarity"),
                GetInt(obj, "Weight"),
                GetBool(obj, "IsEnabled"))).ToList(),
            ItemWeights = itemWeightJson.OfType<JsonObject>().Select(obj => new BlindBoxItemWeightRow
            {
                Id = GetInt(obj, "Id"),
                BlindBoxId = GetInt(obj, "BlindBoxId"),
                ItemId = GetInt(obj, "ItemId"),
                Weight = GetInt(obj, "Weight"),
                IsEnabled = GetBool(obj, "IsEnabled"),
            }).ToList(),
        };
        store.NormalizeWeightIds();
        return store;
    }

    public int GetWeight(int blindBoxId, int itemId) => ItemWeights
        .FirstOrDefault(row => row.BlindBoxId == blindBoxId && row.ItemId == itemId && row.IsEnabled)
        ?.Weight ?? 0;

    public void SetWeight(int blindBoxId, int itemId, int weight)
    {
        var row = ItemWeights.FirstOrDefault(candidate =>
            candidate.BlindBoxId == blindBoxId && candidate.ItemId == itemId);
        if (row == null)
        {
            if (weight <= 0)
                return;
            ItemWeights.Add(new BlindBoxItemWeightRow
            {
                Id = GetAvailableWeightId(blindBoxId, itemId),
                BlindBoxId = blindBoxId,
                ItemId = itemId,
                Weight = weight,
                IsEnabled = true,
            });
            return;
        }

        row.Weight = Math.Max(0, weight);
        row.IsEnabled = weight > 0;
    }

    public void SaveProject(string path, int? selectedBlindBoxId)
    {
        NormalizeWeightIds();
        var project = new LootEditorProject
        {
            SavedAt = DateTimeOffset.Now,
            SourceItemPath = ItemPath,
            SourceItemSha256 = CalculateSha256(ItemPath),
            SourceItemWeightPath = ItemWeightPath,
            SourceItemWeightSha256 = CalculateSha256(ItemWeightPath),
            SelectedBlindBoxId = selectedBlindBoxId,
            Items = Items.OrderBy(item => item.Id).Select(item => new LootEditorItemState
            {
                ItemId = item.Id,
                Rarity = (int)item.Rarity,
                AcquisitionType = (int)item.AcquisitionType,
            }).ToList(),
            ItemWeights = ItemWeights.OrderBy(row => row.Id).Select(row => new LootEditorWeightState
            {
                Id = row.Id,
                BlindBoxId = row.BlindBoxId,
                ItemId = row.ItemId,
                Weight = row.Weight,
                IsEnabled = row.IsEnabled,
            }).ToList(),
        };

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
        var json = JsonSerializer.Serialize(project, ProjectJsonOptions) + Environment.NewLine;
        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, json, new UTF8Encoding(false));
        File.Move(tempPath, path, true);
    }

    public LootEditorProjectLoadResult ApplyProject(string path)
    {
        var project = JsonSerializer.Deserialize<LootEditorProject>(File.ReadAllText(path, Encoding.UTF8), ProjectJsonOptions)
            ?? throw new InvalidDataException($"无法解析工程文件：{path}");
        if (project.Version != 1)
            throw new InvalidDataException($"不支持的工程文件版本：{project.Version}");

        var warnings = new List<string>();
        if (!string.Equals(project.SourceItemSha256, CalculateSha256(ItemPath), StringComparison.OrdinalIgnoreCase))
            warnings.Add("当前 tbitem.json 与工程保存时不同，已按 ItemId 尝试合并。");
        if (!string.Equals(project.SourceItemWeightSha256, CalculateSha256(ItemWeightPath), StringComparison.OrdinalIgnoreCase))
            warnings.Add("当前 tbblindboxitemweight.json 与工程保存时不同，已按 BlindBoxId + ItemId 尝试合并。");

        var itemsById = Items.ToDictionary(item => item.Id);
        foreach (var state in project.Items)
        {
            if (!itemsById.TryGetValue(state.ItemId, out var item))
            {
                warnings.Add($"工程中的 Item {state.ItemId} 在当前数据中不存在，已跳过。");
                continue;
            }
            item.Rarity = (ERarity)state.Rarity;
            item.AcquisitionType = (EAcquisitionType)state.AcquisitionType;
        }

        var blindBoxIds = BlindBoxes.Select(box => box.Id).ToHashSet();
        var itemIds = Items.Select(item => item.Id).ToHashSet();
        var weightsByKey = ItemWeights.ToDictionary(row => (row.BlindBoxId, row.ItemId));
        foreach (var state in project.ItemWeights)
        {
            if (weightsByKey.TryGetValue((state.BlindBoxId, state.ItemId), out var row))
            {
                row.Weight = Math.Max(0, state.Weight);
                row.IsEnabled = state.IsEnabled;
                continue;
            }

            if (!blindBoxIds.Contains(state.BlindBoxId) || !itemIds.Contains(state.ItemId))
            {
                warnings.Add($"工程中的奖池关系 {state.BlindBoxId}/{state.ItemId} 在当前数据中无法解析，已跳过。");
                continue;
            }

            var id = GetAvailableWeightId(state.BlindBoxId, state.ItemId);
            var newRow = new BlindBoxItemWeightRow
            {
                Id = id,
                BlindBoxId = state.BlindBoxId,
                ItemId = state.ItemId,
                Weight = Math.Max(0, state.Weight),
                IsEnabled = state.IsEnabled,
            };
            ItemWeights.Add(newRow);
            weightsByKey[(newRow.BlindBoxId, newRow.ItemId)] = newRow;
        }

        return new LootEditorProjectLoadResult(project.SelectedBlindBoxId, warnings.Distinct().ToList());
    }

    public IReadOnlyList<string> ExportCsv()
    {
        NormalizeWeightIds();
        var outputDirectory = Path.Combine(ProjectRoot, "lucky-item-loot-editor", "output");
        Directory.CreateDirectory(outputDirectory);
        var itemPatchPath = Path.Combine(outputDirectory, "ItemLootPatch.csv");
        var itemWeightPath = Path.Combine(outputDirectory, "BlindBoxItemWeight.csv");
        var snapshotPath = Path.Combine(outputDirectory, "LootValidationSnapshot.json");
        // An interrupted export must not leave an older snapshot looking current.
        File.Delete(snapshotPath);
        var encoding = new UTF8Encoding(true);

        var itemLines = new List<string> { "ItemId,ItemRarity,AcquisitionType" };
        itemLines.AddRange(Items.OrderBy(item => item.Id).Select(item => string.Join(",",
            item.Id,
            EscapeCsv(GetRarityLabel(item.Rarity)),
            EscapeCsv(GetAcquisitionLabel(item.AcquisitionType)))));
        File.WriteAllLines(itemPatchPath, itemLines, encoding);

        var weightLines = new List<string> { "Id,BlindBoxId,ItemId,Weight,IsEnabled" };
        weightLines.AddRange(ItemWeights.OrderBy(row => row.Id).Select(row => string.Join(",",
            row.Id, row.BlindBoxId, row.ItemId, row.Weight, row.IsEnabled ? "TRUE" : "FALSE")));
        File.WriteAllLines(itemWeightPath, weightLines, encoding);
        var snapshot = new
        {
            Version = 1,
            ExportedAtUtc = DateTimeOffset.UtcNow,
            CsvSha256 = new Dictionary<string, string>
            {
                [Path.GetFileName(itemPatchPath)] = CalculateSha256(itemPatchPath),
                [Path.GetFileName(itemWeightPath)] = CalculateSha256(itemWeightPath),
            },
            Items = Items.OrderBy(item => item.Id).Select(item => new
            {
                item.Id, ItemRarity = (int)item.Rarity, AcquisitionType = (int)item.AcquisitionType,
            }),
            ItemWeights = ItemWeights.OrderBy(row => row.Id).Select(row => new
            {
                row.Id, row.BlindBoxId, row.ItemId, row.Weight, row.IsEnabled,
            }),
            RarityRates = RarityRates.Select(row => new
            {
                row.BlindBoxId, Rarity = (int)row.Rarity, row.Weight, row.IsEnabled,
            }),
            BlindBoxes = BlindBoxes.Select(box => new
            {
                box.Id, BoxType = (int)box.BoxType, box.IsEnabled,
            }),
        };
        File.WriteAllText(snapshotPath, JsonSerializer.Serialize(snapshot, ProjectJsonOptions), new UTF8Encoding(false));
        return new[] { itemPatchPath, itemWeightPath };
    }

    private static JsonArray ReadArray(string path) =>
        JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8))?.AsArray()
        ?? throw new InvalidDataException($"无法解析 {path}");

    private static string CalculateSha256(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static int CalculateWeightId(int blindBoxId, int itemId)
    {
        var id = (long)blindBoxId * 100000 + itemId;
        if (blindBoxId <= 0 || itemId <= 0 || id > int.MaxValue)
            throw new InvalidDataException($"奖池关系 {blindBoxId}/{itemId} 无法按“盲盒 ID × 100000 + 物品 ID”生成有效编号。");
        return (int)id;
    }

    private int GetAvailableWeightId(int blindBoxId, int itemId)
    {
        var id = CalculateWeightId(blindBoxId, itemId);
        var conflict = ItemWeights.FirstOrDefault(row => row.Id == id);
        if (conflict != null)
            throw new InvalidDataException($"奖池编号 {id} 冲突：{blindBoxId}/{itemId} 与 {conflict.BlindBoxId}/{conflict.ItemId}，请调整编号配置。");
        return id;
    }

    private void NormalizeWeightIds()
    {
        var calculated = ItemWeights.Select(row => (Row: row, Id: CalculateWeightId(row.BlindBoxId, row.ItemId))).ToArray();
        var duplicate = calculated.GroupBy(entry => entry.Id).FirstOrDefault(group => group.Count() > 1);
        if (duplicate != null)
            throw new InvalidDataException($"按新规则计算后奖池编号 {duplicate.Key} 重复："
                + string.Join("、", duplicate.Select(entry => $"{entry.Row.BlindBoxId}/{entry.Row.ItemId}")));
        foreach (var entry in calculated)
            entry.Row.Id = entry.Id;
    }

    private static string EscapeCsv(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;

    private static string GetRarityLabel(ERarity rarity) => rarity switch
    {
        (ERarity)0 => "",
        ERarity.Common => "普通",
        ERarity.Uncommon => "优秀",
        ERarity.Rare => "稀有",
        ERarity.Epic => "史诗",
        ERarity.Legendary => "传说",
        ERarity.Mythic => "神话",
        ERarity.Special1 => "特殊1",
        ERarity.Special2 => "特殊2",
        _ => rarity.ToString(),
    };

    private static string GetAcquisitionLabel(EAcquisitionType type) => type switch
    {
        EAcquisitionType.Initial => "初始拥有",
        EAcquisitionType.DecorationBlindBox => "装扮盲盒产出",
        EAcquisitionType.RefreshmentBlindBox => "消耗品盲盒产出",
        EAcquisitionType.EventReward => "活动产出",
        EAcquisitionType.Retired => "已下架",
        EAcquisitionType.Disabled => "已废弃",
        EAcquisitionType.DebugOnly => "仅调试",
        _ => type.ToString(),
    };

    private static int GetInt(JsonObject obj, string key) => obj[key]?.GetValue<int>() ?? 0;
    private static string GetString(JsonObject obj, string key) => obj[key]?.GetValue<string>() ?? string.Empty;
    private static bool GetBool(JsonObject obj, string key) => obj[key]?.GetValue<bool>() ?? false;
}

public sealed record RarityRate(int BlindBoxId, ERarity Rarity, int Weight, bool IsEnabled);
