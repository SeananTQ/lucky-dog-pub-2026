using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Steamworks;
using static LuckyDogRise.SteamRecyclingExperiment;
using IOFile = System.IO.File;

namespace LuckyDogRise;

public partial class SteamInventoryTestController
{
    [Export] private Button _recyclingInventoryButton = null!;
    [Export] private Button _recyclingPrepareButton = null!;
    [Export] private Button _recyclingRunButton = null!;
    [Export] private Button _recyclingReconcileButton = null!;
    [Export] private Button _recyclingPhaseTwoButton = null!;
    [Export] private CheckButton _enableRecyclingCheck = null!;
    [Export] private Label _recyclingStatusLabel = null!;

    private delegate bool RecyclingRequest(out SteamInventoryResult_t handle);
    private sealed record RecyclingResult(bool Accepted, EResult Status, bool OwnerVerified, uint Timestamp, Stack[] Items);
    private sealed record RetainedMaterials(uint AppId, ulong SteamId, string Tags, Stack[] Items);
    private readonly HashSet<int> _recyclingOwnedHandles = new();
    private readonly HashSet<int> _recyclingActiveHandles = new();
    private bool _recyclingBusy;
    private bool _recyclingExiting;
    private string _recyclingReport;
    private string _recyclingPendingPath;
    private ulong _recyclingSteamId;

    private void SetupRecycling()
    {
        _enableRecyclingCheck.Toggled += _ => UpdateControls();
        _recyclingInventoryButton.Pressed += () => RunRecycling("inventory", false, _runtime?.SteamId ?? 0);
        _recyclingPrepareButton.Pressed += () => StartRecyclingFromUi("prepare");
        _recyclingRunButton.Pressed += () => StartRecyclingFromUi("test");
        _recyclingPhaseTwoButton.Pressed += () => StartRecyclingFromUi("phase2");
        _recyclingReconcileButton.Pressed += () => RunRecycling("reconcile", false, _runtime?.SteamId ?? 0);
        var args = OS.GetCmdlineUserArgs();
        if (args.Contains("--recycling-self-test"))
        {
            try
            {
                Require(args.Contains("--disable-steam"), "Self-test requires --disable-steam");
                var assertions = SelfTest();
                _recyclingOwnedHandles.Add(123456);
                TrackRequest((SteamInventoryResult_t)123456, InventoryRequestKind.FullInventory);
                Require(!_recyclingOwnedHandles.Contains(123456), "Reused ordinary handle must leave experiment routing");
                _pendingRequests.Remove(123456);
                AppendLog($"RecyclingSelfTest PASS: {assertions + 1} assertions");
                GetTree().Quit();
            }
            catch (Exception exception) { AppendLog(exception.ToString()); GetTree().Quit(1); }
            return;
        }
        var action = args.FirstOrDefault(arg => arg.StartsWith("--recycling-action=", StringComparison.Ordinal));
        if (action == null) return;
        var identity = args.FirstOrDefault(arg => arg.StartsWith("--recycling-steamid=", StringComparison.Ordinal));
        _ = ulong.TryParse(identity?.Split('=', 2)[1], out var expectedSteamId);
        RunRecycling(action.Split('=', 2)[1], true, expectedSteamId);
    }

    private void StartRecyclingFromUi(string action)
    {
        if (!_enableRecyclingCheck.ButtonPressed) return;
        _enableRecyclingCheck.ButtonPressed = false;
        RunRecycling(action, false, _runtime?.SteamId ?? 0);
    }

    private void UpdateRecyclingControls(bool available, bool otherPending)
    {
        if (_recyclingRunButton == null) return;
        var ready = available && _runtime.AppId == 4972240 && !_recyclingBusy && !otherPending;
        _recyclingInventoryButton.Disabled = !ready;
        _recyclingReconcileButton.Disabled = !ready;
        _enableRecyclingCheck.Disabled = !ready;
        _recyclingPrepareButton.Disabled = !ready || !_enableRecyclingCheck.ButtonPressed;
        _recyclingRunButton.Disabled = !ready || !_enableRecyclingCheck.ButtonPressed;
        _recyclingPhaseTwoButton.Disabled = !ready || !_enableRecyclingCheck.ButtonPressed;
        _retryButton.Disabled = _recyclingBusy;
        _quitButton.Disabled = _recyclingBusy;
    }

    private void ShutdownRecycling()
    {
        _recyclingExiting = true;
        foreach (var id in _recyclingActiveHandles.ToArray())
            SteamInventory.DestroyResult((SteamInventoryResult_t)id);
        _recyclingActiveHandles.Clear();
    }

    private void CheckRecyclingIdentity()
    {
        Require(!_recyclingExiting && IsInsideTree(), "Recycling scene is closing");
        Require(_runtime?.IsInitialized == true && _runtime.AppId == 4972240, "Playtest AppID 4972240 required");
        Require(_runtime.TryGetCurrentSteamId(out var current) && current == _recyclingSteamId,
            "Steam identity changed; stopped without retry");
    }

    private void RecordRecycling(string kind, object data)
    {
        // Separate diagnostic files: never load or save GameData or account progression.
        IOFile.AppendAllText(_recyclingReport, JsonSerializer.Serialize(new
        {
            utc = DateTimeOffset.UtcNow, kind, appId = 4972240, steamId = _recyclingSteamId.ToString(), data,
        }) + System.Environment.NewLine);
    }

    private async void RunRecycling(string action, bool quit, ulong expectedSteamId)
    {
        if (_recyclingBusy || _pendingRequests.Count > 0 || _promoInventoryBaseline != null) return;
        _recyclingBusy = true;
        _recyclingReport = null;
        _recyclingSteamId = expectedSteamId;
        UpdateControls();
        var exitCode = 1;
        try
        {
#if !DEBUG
            throw new InvalidOperationException("Recycling experiment is Dev only");
#endif
            Require(action is "inventory" or "prepare" or "test" or "reconcile" or "phase2", "Unknown recycling action");
            Require(expectedSteamId != 0, "Specify --recycling-steamid to pin the intended account");
            CheckRecyclingIdentity();
            var directory = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"),
                "..", ".local-build", "recycling-experiment", expectedSteamId.ToString()));
            Directory.CreateDirectory(directory);
            _recyclingReport = Path.Combine(directory, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{action}.jsonl");
            _recyclingPendingPath = Path.Combine(directory, "pending.json");
            RecordRecycling("start", new { action, player = _runtime.PersonaName });
            _recyclingStatusLabel.Text = $"{action}：{_runtime.PersonaName} / {_recyclingSteamId}，日志 {_recyclingReport}";
            Require(await VerifyRecyclingDefinitions(), "Test definition preflight did not pass");
            var inventory = await ReadRecyclingInventory();
            if (action == "inventory")
            {
                AppendLog($"Recycling inventory: {inventory.Items.Length} instances; unresolved request={IOFile.Exists(_recyclingPendingPath)}");
            }
            else if (action == "reconcile")
            {
                ReconcileRecyclingPending(inventory);
            }
            else if (action == "phase2")
            {
                Require(!IOFile.Exists(_recyclingPendingPath), "Unresolved write: use read-only reconciliation first");
                await RunRecyclingPhaseTwo(inventory);
            }
            else
            {
                Require(!IOFile.Exists(_recyclingPendingPath),
                    $"Unresolved write: {_recyclingPendingPath}. Inspect inventory and journal before any further writes.");
                // Phase two changes this tag. Never accidentally run phase one against that later schema.
                uint size = 4096;
                Require(SteamInventory.GetItemDefinitionProperty((SteamItemDef_t)411005, "tags", out var tags, ref size)
                    && NormalizeProperty("tags", tags) == "rarity:rare", "411005 is no longer in phase-one state");
                var retainedPath = Path.Combine(directory, "legacy-materials.json");
                if (IOFile.Exists(retainedPath)) RetainRecyclingMaterials(inventory.Items, retainedPath, tags);
                if (action == "prepare")
                    inventory = await PrepareRecyclingMaterials(inventory);
                RetainRecyclingMaterials(inventory.Items, retainedPath, tags);
                if (action == "test")
                {
                    // Validate all material requirements before the first consumption.
                    _ = Select(inventory.Items, Preparation);
                    foreach (var test in Cases)
                        inventory = await ExecuteRecyclingCase(test, inventory);
                    RetainRecyclingMaterials(inventory.Items, retainedPath, tags);
                    RecordRecycling("suitePassed", new { cases = Cases.Length, retainedPath });
                    AppendLog($"Recycling PASS: {Cases.Length} cases; retained 411005 instances unchanged");
                }
            }
            exitCode = 0;
            _recyclingStatusLabel.Text = $"{action} 完成。报告：{_recyclingReport}";
        }
        catch (Exception exception)
        {
            if (!_recyclingExiting)
            {
                AppendLog($"Recycling stopped: {exception.Message}");
                _recyclingStatusLabel.Text = $"已停止：{exception.Message}";
                if (_recyclingReport != null)
                {
                    RecordRecycling("stopped", new { error = exception.ToString() });
                    if (IOFile.Exists(_recyclingPendingPath))
                    {
                        // One read-only reconciliation, never repeat an uncertain write.
                        try { await ReadRecyclingInventory(); }
                        catch (Exception readError) { RecordRecycling("recheckFailed", new { error = readError.Message }); }
                    }
                }
            }
        }
        finally
        {
            _recyclingBusy = false;
            if (!_recyclingExiting)
            {
                UpdateControls();
                if (quit) GetTree().Quit(exitCode);
            }
        }
    }

    private async Task<RecyclingResult> SubmitRecyclingRequest(string name, RecyclingRequest request)
    {
        CheckRecyclingIdentity();
        Require(_recyclingActiveHandles.Count == 0 && _pendingRequests.Count == 0, "Another request is pending");
        var accepted = request(out var handle);
        var id = HandleValue(handle);
        RecordRecycling("request", new { name, accepted, handle = id });
        Require(id >= 0, $"{name}: no valid result handle; result unverified");
        _recyclingOwnedHandles.Add(id);
        _recyclingActiveHandles.Add(id);
        try
        {
            var deadline = Time.GetTicksMsec() + 30000;
            EResult status;
            while ((status = SteamInventory.GetResultStatus(handle)) == EResult.k_EResultPending)
            {
                Require(Time.GetTicksMsec() < deadline, $"{name} timed out; result unknown, no automatic retry");
                await ToSignal(GetTree().CreateTimer(0.1), SceneTreeTimer.SignalName.Timeout);
                CheckRecyclingIdentity();
            }
            CheckRecyclingIdentity();
            var owner = SteamInventory.CheckResultSteamID(handle, new CSteamID(_recyclingSteamId));
            var timestamp = SteamInventory.GetResultTimestamp(handle);
            var raw = status == EResult.k_EResultOK ? ReadResultItems(handle) : null;
            var items = raw?.Where(s => s.m_unQuantity > 0 && (s.m_unFlags & 256) == 0)
                .Select(s => new Stack((ulong)s.m_itemId, (int)s.m_iDefinition, s.m_unQuantity)).ToArray() ?? [];
            RecordRecycling("result", new
            {
                name, handle = id, accepted, status = status.ToString(), owner, timestamp,
                items, raw = raw?.Select(s => new { instance = ((ulong)s.m_itemId).ToString(),
                    definition = (int)s.m_iDefinition, quantity = s.m_unQuantity, flags = s.m_unFlags }),
            });
            if (raw != null)
            {
                // Instance-level tags may omit definition tags; absence is evidence, not a failed recipe.
                for (uint index = 0; index < raw.Length; index++)
                {
                    if ((int)raw[index].m_iDefinition != 411005) continue;
                    uint size = 16384;
                    var readable = SteamInventory.GetResultItemProperty(handle, index, "tags", out var tags, ref size);
                    RecordRecycling("instanceTags", new { instance = ((ulong)raw[index].m_itemId).ToString(), readable, tags });
                }
            }
            Require(status != EResult.k_EResultOK || (owner && raw != null), "Successful result could not be verified");
            return new(accepted, status, owner, timestamp, items);
        }
        finally
        {
            if (_recyclingActiveHandles.Remove(id)) SteamInventory.DestroyResult(handle);
        }
    }

    private async Task<RecyclingResult> ReadRecyclingInventory()
    {
        var result = await SubmitRecyclingRequest("GetAllItems", SteamInventory.GetAllItems);
        Require(result.Accepted && result.Status == EResult.k_EResultOK && result.OwnerVerified,
            $"Inventory is not verified: {result.Status}");
        RecordRecycling("inventory", result);
        _inventoryStatusLabel.Text = $"库存共 {result.Items.Length} 个实例/堆叠；回收测试物品：\n" + string.Join("\n",
            result.Items.Where(s => Definitions.Contains(s.Definition)).GroupBy(s => s.Definition)
                .OrderBy(g => g.Key).Select(g => $"{g.Key}: {g.Sum(s => (long)s.Quantity)} 件 / {g.Count()} 个实例"));
        return result;
    }

    private void SaveRecyclingPending(string name, object request, RecyclingResult before)
    {
        CheckRecyclingIdentity();
        // CreateNew refuses to overwrite an unresolved earlier operation, including after restart.
        using var stream = new FileStream(_recyclingPendingPath, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.Read);
        JsonSerializer.Serialize(stream, new { name, appId = 4972240, steamId = _recyclingSteamId.ToString(),
            utc = DateTimeOffset.UtcNow, request, before, report = _recyclingReport });
        stream.Flush(true);
        RecordRecycling("writeIntent", new { name, request, before });
    }

    private void ResolveRecyclingPending(string outcome)
    {
        RecordRecycling("writeResolved", new { outcome });
        IOFile.Delete(_recyclingPendingPath);
    }

    private async Task<RecyclingResult> VerifyRecyclingAfter(RecyclingResult mutation, Func<Stack[], bool> matches)
    {
        double[] delays = [0, 1.5, 5, 10, 20, 30];
        foreach (var delay in delays)
        {
            if (delay > 0) await ToSignal(GetTree().CreateTimer(delay), SceneTreeTimer.SignalName.Timeout);
            var after = await ReadRecyclingInventory();
            if (after.Timestamp >= mutation.Timestamp && matches(after.Items)) return after;
            AppendLog("Recycling: 完整库存尚未匹配，等待后只读复查，不重复写请求。");
        }
        throw new InvalidOperationException("Inventory delta did not match; stopped with request journal retained");
    }

    private void ReconcileRecyclingPending(RecyclingResult inventory)
    {
        Require(IOFile.Exists(_recyclingPendingPath), "No unresolved request");
        using var journal = JsonDocument.Parse(IOFile.ReadAllText(_recyclingPendingPath));
        var root = journal.RootElement;
        Require(root.GetProperty("appId").GetUInt32() == 4972240
            && root.GetProperty("steamId").GetString() == _recyclingSteamId.ToString(), "Pending request identity mismatch");
        if (root.GetProperty("request").TryGetProperty("phaseTwoStep", out _))
        {
            ReconcileRecyclingPhaseTwo(root, inventory);
            return;
        }
        var before = root.GetProperty("before").Deserialize<RecyclingResult>();
        var name = root.GetProperty("name").GetString();
        bool matched;
        if (name == "GenerateItems")
        {
            var requested = root.GetProperty("request").Deserialize<Dictionary<int, uint>>();
            Require(requested.Keys.All(Preparation.ContainsKey), "Journal contains non-test materials");
            matched = MatchesGrant(before.Items, inventory.Items, requested);
        }
        else
        {
            var request = root.GetProperty("request");
            Require(request.GetProperty("Recipe").GetInt32() is 411101 or 411102, "Unexpected pending recipe");
            var selected = request.GetProperty("selected").Deserialize<Stack[]>();
            Require(selected.All(s => Preparation.ContainsKey(s.Definition)), "Unexpected pending material");
            var success = request.GetProperty("expectedSuccess").GetBoolean();
            if (!success)
            {
                var report = root.GetProperty("report").GetString();
                var rejected = IOFile.ReadLines(report).Select(line => JsonDocument.Parse(line)).Any(entry =>
                {
                    using (entry)
                    {
                        var record = entry.RootElement;
                        if (record.GetProperty("kind").GetString() != "result") return false;
                        var data = record.GetProperty("data");
                        return data.GetProperty("name").GetString() == name
                            && data.GetProperty("status").GetString() is "k_EResultInvalidParam" or "k_EResultNoMatch" or "k_EResultFail";
                    }
                });
                Require(rejected, "Unchanged inventory alone cannot resolve an unknown failed exchange");
            }
            matched = MatchesExchange(before.Items, inventory.Items, selected, success);
        }
        Require(matched, "Current inventory does not resolve the pending request; no writes will be retried");
        RecordRecycling("reconciled", new { name, before, after = inventory, delta = Difference(before.Items, inventory.Items) });
        ResolveRecyclingPending(name + " reconciled by full inventory");
        AppendLog("Recycling: 未决请求已由完整库存核实；没有重发请求。");
    }

    private async Task<RecyclingResult> PrepareRecyclingMaterials(RecyclingResult before)
    {
        var missing = Preparation.Select(pair => new
        {
            id = pair.Key, count = Math.Max(0, (long)pair.Value - before.Items.Where(s => s.Definition == pair.Key).Sum(s => (long)s.Quantity)),
        }).Where(x => x.count > 0).ToDictionary(x => x.id, x => (uint)x.count);
        if (missing.Count == 0) return before;
        var definitions = missing.Keys.Select(id => (SteamItemDef_t)id).ToArray();
        var quantities = missing.Values.ToArray();
        SaveRecyclingPending("GenerateItems", missing, before);
        var result = await SubmitRecyclingRequest("GenerateItems", (out SteamInventoryResult_t handle) =>
            SteamInventory.GenerateItems(out handle, definitions, quantities, (uint)definitions.Length));
        if (result.Accepted && result.Status == EResult.k_EResultOK)
        {
            var after = await VerifyRecyclingAfter(result, items => MatchesGrant(before.Items, items, missing));
            ResolveRecyclingPending("Test material grant verified");
            AppendLog("Recycling materials prepared; formal inventory unchanged");
            return after;
        }
        if (result.Status == EResult.k_EResultAccessDenied)
        {
            _ = await VerifyRecyclingAfter(result, items => Difference(before.Items, items).Length == 0);
            ResolveRecyclingPending("GenerateItems access denied; unchanged inventory verified");
            throw new InvalidOperationException("GenerateItems requires a publisher/developer account. No materials granted.");
        }
        throw new InvalidOperationException($"Material preparation failed: {result.Status}; inspect inventory before retry");
    }

    private void RetainRecyclingMaterials(Stack[] inventory, string path, string tags)
    {
        if (IOFile.Exists(path))
        {
            var retained = JsonSerializer.Deserialize<RetainedMaterials>(IOFile.ReadAllText(path));
            Require(retained != null && retained.AppId == 4972240 && retained.SteamId == _recyclingSteamId,
                "Retained material identity mismatch");
            Require(retained.Items.Sum(s => s.Quantity) == 10 && retained.Items.All(s => s.Definition == 411005
                && inventory.Any(current => current.Instance == s.Instance && current.Definition == s.Definition
                    && current.Quantity >= s.Quantity)), "Original 411005 instances are missing; do not silently replace them");
            return;
        }
        var selected = Select(inventory, new Dictionary<int, uint> { [411005] = 10 });
        IOFile.WriteAllText(path, JsonSerializer.Serialize(new RetainedMaterials(4972240, _recyclingSteamId, tags, selected),
            new JsonSerializerOptions { WriteIndented = true }));
        RecordRecycling("retainedLegacyInstances", selected);
    }

    private async Task<RecyclingResult> ExecuteRecyclingCase(Case test, RecyclingResult before)
    {
        Require(test.Recipe is 411101 or 411102, "Non-experiment recipe rejected");
        var selected = Select(before.Items, test.Materials);
        var instances = selected.Select(s => (SteamItemInstanceID_t)s.Instance).ToArray();
        var quantities = selected.Select(s => s.Quantity).ToArray();
        SaveRecyclingPending(test.Name, new { test.Recipe, selected, expectedSuccess = test.Success }, before);
        var result = await SubmitRecyclingRequest(test.Name, (out SteamInventoryResult_t handle) =>
            SteamInventory.ExchangeItems(out handle, [(SteamItemDef_t)test.Recipe], [1], 1,
                instances, quantities, (uint)instances.Length));
        // Steam returned generic Fail for an insufficient recipe in the real experiment.
        // The suite brackets negative cases with successful controls; timeouts/permission errors remain inconclusive.
        var expectedStatus = test.Success ? result.Status == EResult.k_EResultOK
            : result.Status is EResult.k_EResultInvalidParam or EResult.k_EResultNoMatch or EResult.k_EResultFail;
        var after = await VerifyRecyclingAfter(result, items => MatchesExchange(before.Items, items, selected, test.Success));
        RecordRecycling("caseResult", new { test.Name, status = result.Status.ToString(),
            passed = result.Accepted && expectedStatus, delta = Difference(before.Items, after.Items) });
        Require(result.Accepted && expectedStatus, $"{test.Name}: unexpected {result.Status}; not counted as a pass");
        ResolveRecyclingPending(test.Name + " verified");
        AppendLog($"Recycling {test.Name}: PASS ({result.Status})");
        return after;
    }
}
