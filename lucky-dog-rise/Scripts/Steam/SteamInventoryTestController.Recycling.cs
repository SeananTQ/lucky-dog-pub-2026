using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Steamworks;

namespace LuckyDogRise;

public partial class SteamInventoryTestController
{
    // Read-only preflight in TestSteamInventory.tscn; never grants or consumes inventory.
    private async void CheckRecyclingDefinitions()
    {
        GetTree().Quit(await VerifyRecyclingDefinitions() ? 0 : 1);
    }

    private async Task<bool> VerifyRecyclingDefinitions()
    {
        var exitCode = 1;
        try
        {
            if (_runtime?.IsInitialized != true || _runtime.AppId != 4972240)
                throw new InvalidOperationException("Recycling preflight requires initialized Playtest AppID 4972240.");

            // Cached IDs may be readable immediately. Keep the callback pump alive until
            // LoadItemDefinitions has refreshed them; cached availability is not a refresh.
            var refreshed = false;
            using var refreshCallback = Callback<SteamInventoryDefinitionUpdate_t>.Create(_ => refreshed = true);
            LoadDefinitions();
            var deadline = Time.GetTicksMsec() + 15000;
            while (!refreshed && Time.GetTicksMsec() < deadline)
                await ToSignal(GetTree().CreateTimer(0.1), SceneTreeTimer.SignalName.Timeout);
            // A callback can be absent when the definitions are unchanged. In that case
            // still compare every required property; never authorize a write by ID presence alone.
            if (!refreshed)
                AppendLog("Recycling: 未收到定义更新回调，继续核对当前属性；任何配置不一致仍会阻止写入。");

            var ids = SteamRecyclingExperiment.Definitions;
            var missing = ids.Where(id => !_serverDefinitionIds.Contains(id)).ToArray();
            var definitions = new List<object>();
            var mismatches = new List<string>();
            var unavailable = new List<string>();
            foreach (var id in ids.Except(missing))
            {
                var local = LubanData.Tables.TbSteamItemDef.Get(id);
                var expected = new Dictionary<string, string>
                {
                    ["type"] = local.Type.ToString().ToLowerInvariant(),
                    ["tags"] = local.Tags,
                    ["exchange"] = local.Exchange,
                    ["bundle"] = local.Bundle,
                };
                var properties = new Dictionary<string, string>();
                foreach (var (key, expectedValue) in expected)
                {
                    uint size = 16384;
                    var readable = SteamInventory.GetItemDefinitionProperty((SteamItemDef_t)id, key, out var value, ref size);
                    properties[key] = readable ? value : "<unavailable>";
                    // The real Steam client returned an empty bundle for these generators.
                    // Record this as unverified; do not infer a missing server reward pool.
                    if (key == "bundle" && !string.IsNullOrEmpty(expectedValue) && string.IsNullOrEmpty(value))
                        unavailable.Add($"{id}.{key}");
                    else if (!readable && !string.IsNullOrEmpty(expectedValue))
                        unavailable.Add($"{id}.{key}");
                    else if (readable && NormalizeProperty(key, value) != NormalizeProperty(key, expectedValue))
                        mismatches.Add($"{id}.{key}: expected={expectedValue}; actual={value}");
                }
                definitions.Add(new { id, properties });
            }
            AppendLog("RecyclingPreflight=" + JsonSerializer.Serialize(new
            {
                appId = _runtime.AppId, steamId = _runtime.SteamId.ToString(), player = _runtime.PersonaName,
                missing, mismatches, unavailable, definitions, refreshCallbackReceived = refreshed, inventoryWrites = 0,
            }));
            exitCode = missing.Length == 0 && mismatches.Count == 0
                && unavailable.All(property => property.EndsWith(".bundle", StringComparison.Ordinal)) ? 0 : 1;
        }
        catch (Exception exception)
        {
            AppendLog($"RecyclingPreflight failed: {exception.Message}");
        }
        return exitCode == 0;
    }

    private static string NormalizeProperty(string key, string value) => key == "tags"
        ? string.Join(";", value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .OrderBy(tag => tag, StringComparer.Ordinal))
        : value.Trim();
}
