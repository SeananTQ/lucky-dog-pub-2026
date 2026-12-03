using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Steamworks;
using static LuckyDogRise.SteamRecyclingExperiment;
using IOFile = System.IO.File;

namespace LuckyDogRise;

public partial class SteamInventoryTestController
{
    private string RecyclingPhaseTwoPath => Path.Combine(Path.GetDirectoryName(_recyclingPendingPath)!, "phase2-state.json");

    private PhaseTwoState ReadRecyclingPhaseTwoState()
    {
        var path = Path.Combine(Path.GetDirectoryName(_recyclingPendingPath)!, "legacy-materials.json");
        Require(IOFile.Exists(path), "Original phase-one record required; do not generate replacement materials");
        var legacy = JsonSerializer.Deserialize<RetainedMaterials>(IOFile.ReadAllText(path));
        Require(legacy != null && legacy.AppId == 4972240 && legacy.SteamId == _recyclingSteamId
            && NormalizeProperty("tags", legacy.Tags) == "rarity:rare", "Original material provenance mismatch");
        ValidatePinnedMaterials(legacy.Items);
        var state = IOFile.Exists(RecyclingPhaseTwoPath)
            ? JsonSerializer.Deserialize<PhaseTwoState>(IOFile.ReadAllText(RecyclingPhaseTwoPath))
            : new PhaseTwoState(4972240, _recyclingSteamId, legacy.Items, null, [], null);
        Require(state != null && state.AppId == 4972240 && state.SteamId == _recyclingSteamId
            && SameMaterials(state.OldItems, legacy.Items), "Phase-two identity or original instance record mismatch");
        Require(state.NewItems != null && (!state.NewSucceeded.HasValue || state.NewItems.Length > 0), "Invalid control state");
        if (state.NewItems.Length > 0)
        {
            ValidatePinnedMaterials(state.NewItems);
            Require(state.OldSucceeded.HasValue && !state.NewItems.Any(n => state.OldItems.Any(o => o.Instance == n.Instance)),
                "Control record must follow the old-instance test and use different instances");
        }
        return state;
    }

    private void SaveRecyclingPhaseTwoState(PhaseTwoState state)
    {
        CheckRecyclingIdentity();
        var temporary = RecyclingPhaseTwoPath + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, System.IO.FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, state, new JsonSerializerOptions { WriteIndented = true });
            stream.Flush(true);
        }
        IOFile.Move(temporary, RecyclingPhaseTwoPath, true);
    }

    private async Task RunRecyclingPhaseTwo(RecyclingResult inventory)
    {
        uint size = 4096;
        Require(SteamInventory.GetItemDefinitionProperty((SteamItemDef_t)411005, "tags", out var tags, ref size)
            && NormalizeProperty("tags", tags) == "rarity:rare;recycle_test:rare",
            "Upload phase-two Playtest schema first; 411005 must have recycle_test:rare");
        Require(!LubanData.Tables.TbSteamItemDef.Get(411005).AutoStack, "Control requires non-stacked 411005 materials");
        var state = ReadRecyclingPhaseTwoState();
        RecordRecycling("phaseTwoBaseline", new { tags, state });
        if (!state.OldSucceeded.HasValue)
        {
            inventory = await ExecuteRecyclingPhaseTwoExchange("old", state, inventory);
            state = ReadRecyclingPhaseTwoState();
        }
        if (state.NewItems.Length == 0)
        {
            var before = inventory;
            SaveRecyclingPending("phase2-grant", new { phaseTwoStep = "grant" }, before);
            var result = await SubmitRecyclingRequest("phase2-grant", (out SteamInventoryResult_t handle) =>
                SteamInventory.GenerateItems(out handle, [(SteamItemDef_t)411005], [10], 1));
            Require(result.Accepted && result.Status == EResult.k_EResultOK,
                $"New control grant unverified: {result.Status}; keep journal and inspect inventory");
            inventory = await VerifyRecyclingAfter(result,
                items => MatchesGrant(before.Items, items, new System.Collections.Generic.Dictionary<int, uint> { [411005] = 10 }));
            CompleteRecyclingPhaseTwoStep("grant", [], before, inventory, null);
            state = ReadRecyclingPhaseTwoState();
        }
        if (!state.NewSucceeded.HasValue)
        {
            inventory = await ExecuteRecyclingPhaseTwoExchange("new", state, inventory);
            state = ReadRecyclingPhaseTwoState();
        }
        RecordRecycling("phaseTwoCompleted", new { state, inventory, conclusion = PhaseTwoConclusion(state) });
        AppendLog("Recycling phase two: " + PhaseTwoConclusion(state));
        // A completed run never generates or consumes another batch when invoked again.
    }

    private static string PhaseTwoConclusion(PhaseTwoState state) => state.NewSucceeded != true
        ? "新实例对照未成功，本次不能判断旧实例补标签是否兼容。"
        : state.OldSucceeded == true
            ? "旧实例和新增实例均兑换成功，当前实验支持定义补标签对旧实例生效。"
            : "旧实例兑换被拒且库存未变；新增实例对照成功。先保留差异证据，不将通用失败码单独判作平台规则。";

    private async Task<RecyclingResult> ExecuteRecyclingPhaseTwoExchange(string step, PhaseTwoState state, RecyclingResult before)
    {
        var selected = SelectPinnedMaterials(before.Items, step == "old" ? state.OldItems : state.NewItems);
        var name = "phase2-" + step;
        SaveRecyclingPending(name, new { phaseTwoStep = step, Recipe = 411101, selected }, before);
        var instances = selected.Select(s => (SteamItemInstanceID_t)s.Instance).ToArray();
        var result = await SubmitRecyclingRequest(name, (out SteamInventoryResult_t handle) =>
            SteamInventory.ExchangeItems(out handle, [(SteamItemDef_t)411101], [1], 1,
                instances, selected.Select(s => s.Quantity).ToArray(), (uint)instances.Length));
        var success = result.Status == EResult.k_EResultOK;
        Require(result.Accepted && (success || IsRecyclingRejection(result.Status.ToString())),
            $"{name}: inconclusive {result.Status}; no automatic retry");
        var after = await VerifyRecyclingAfter(result, items => MatchesExchange(before.Items, items, selected, success));
        CompleteRecyclingPhaseTwoStep(step, selected, before, after, success);
        return after;
    }

    private static bool IsRecyclingRejection(string status) => status is "k_EResultFail" or "k_EResultInvalidParam" or "k_EResultNoMatch";

    private void CompleteRecyclingPhaseTwoStep(string step, Stack[] selected,
        RecyclingResult before, RecyclingResult after, bool? success)
    {
        var state = ApplyPhaseTwoOutcome(ReadRecyclingPhaseTwoState(), step, selected, before.Items, after.Items, success);
        RecordRecycling("phaseTwoStepResult", new { step, success, state, delta = Difference(before.Items, after.Items) });
        // Persist before removing pending.json. Recovery can safely repeat this transition, never the Steam write.
        SaveRecyclingPhaseTwoState(state);
        ResolveRecyclingPending("phase2-" + step + " verified");
    }

    private void ReconcileRecyclingPhaseTwo(JsonElement journal, RecyclingResult inventory)
    {
        var request = journal.GetProperty("request");
        var step = request.GetProperty("phaseTwoStep").GetString();
        Require(step is "old" or "grant" or "new", "Unknown phase-two journal step");
        var name = journal.GetProperty("name").GetString();
        Require(name == "phase2-" + step, "Phase-two journal name mismatch");
        var before = journal.GetProperty("before").Deserialize<RecyclingResult>();
        Require(inventory.Timestamp >= before.Timestamp, "Inventory older than the pending request baseline");
        if (step == "grant")
        {
            CompleteRecyclingPhaseTwoStep(step, [], before, inventory, null);
        }
        else
        {
            Require(request.GetProperty("Recipe").GetInt32() == 411101, "Unexpected phase-two recipe");
            var selected = request.GetProperty("selected").Deserialize<Stack[]>();
            // A positive inventory delta proves completion even if the callback was lost.
            var success = MatchesExchange(before.Items, inventory.Items, selected, true);
            if (!success)
            {
                var rejected = false;
                foreach (var line in IOFile.ReadLines(journal.GetProperty("report").GetString()!))
                {
                    using var entry = JsonDocument.Parse(line);
                    if (entry.RootElement.GetProperty("kind").GetString() != "result") continue;
                    var data = entry.RootElement.GetProperty("data");
                    if (data.GetProperty("name").GetString() == name && data.GetProperty("accepted").GetBoolean()
                        && IsRecyclingRejection(data.GetProperty("status").GetString())
                        && inventory.Timestamp >= data.GetProperty("timestamp").GetUInt32()) rejected = true;
                }
                Require(rejected, "Unchanged inventory cannot resolve an exchange with an unknown result");
            }
            CompleteRecyclingPhaseTwoStep(step, selected, before, inventory, success);
        }
        AppendLog("Recycling phase two: 已核实未决结果并保存进度，没有重新发放或消耗材料。");
    }
}
