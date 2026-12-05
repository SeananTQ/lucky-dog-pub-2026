#if DEBUG
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;
using Steamworks;

namespace LuckyDogRise;

public partial class DemoLinkTreeSmoke
{
    // Replay the raw zero-value result observed on real Steam without initializing Steam,
    // invoking native APIs, or touching a player save. Keep the production handlers intact.
    private static void VerifySteamResultBoundaries()
    {
        var failures = new List<string>();
        void Check(bool condition, string message)
        {
            if (!condition) failures.Add(message);
        }

        var gift = LubanData.Tables.TbLinkTree.Get(3002);
        var serviceType = typeof(SteamGamePlatformService);
        var service = (SteamGamePlatformService)RuntimeHelpers.GetUninitializedObject(serviceType);
        Set(service, "_ownedInventoryItemDefIds", new HashSet<int>());
        Set(service, "_inventoryItems", Array.Empty<PlatformInventoryItem>());
        Set(service, "_inventoryResultCache", new PlatformInventoryResultCache());
        var requestType = serviceType.GetNestedType("InventoryRequest", System.Reflection.BindingFlags.NonPublic)!;
        var kindType = serviceType.GetNestedType("InventoryRequestKind", System.Reflection.BindingFlags.NonPublic)!;
        object Request(string kind, int promo = 0, int receipt = 0) =>
            requestType.GetConstructors(Members).Single(ctor => ctor.GetParameters().Length == 4)
                .Invoke([Enum.Parse(kindType, kind), promo, receipt, false]);
        var requestMapType = serviceType.GetField("_inventoryRequests", Members)!.FieldType;
        var requests = (IDictionary)Activator.CreateInstance(requestMapType)!;
        // A full read is already pending, so the production handler cannot issue GetAllItems.
        requests.Add(9001, Request("FullInventory"));
        Set(service, "_inventoryRequests", requests);
        service.InventorySnapshotChanged += _ => { };
        var results = new List<PlatformPromoItemGrantResult>();
        service.PromoItemGrantCompleted += results.Add;
        Call(service, "ApplyPromoGrantResult",
            Request("AddPromoItem", gift.SteamClaimBundleItemDefId, gift.SteamReceiptItemDefId),
            (object)new SteamItemDetails_t[] { new() }, 100u);
        Check(results.Count == 0 && service.IsPromoGrantPending,
            "Zero-value Promo result skipped the full inventory check");
        Call(service, "ApplyFullInventory", (object)Array.Empty<SteamItemDetails_t>(), 101u);
        Check(results.Count == 1 && results[0].Succeeded && !results[0].ReceiptOwned
            && results[0].ChangedItems.Count == 0 && !service.IsPromoGrantPending,
            "Zero-value Promo result became a transport failure instead of a successful no-grant response");
        GD.Print($"[LinkTreeSteamResults] zero-row response: succeeded={results.LastOrDefault().Succeeded}, " +
            $"receipt={results.LastOrDefault().ReceiptOwned}, callbacks={results.Count}");

        var itemId = gift.FixedRewardItemIds.Single();
        var itemDefId = LubanData.Tables.TbItem.Get(itemId).SteamItemDefId;
        foreach (var previousCount in new[] { 0, 2 })
        {
            var data = NewSandbox();
            var restored = NewSandbox();
            try
            {
                // The local-test flag only prevents persistence here. Unlike Steam Mock,
                // these direct calls exercise the production ownership/recovery reconciliation.
                Set(data, "_saveDataMode", SettingsManager.SaveDataMode.LocalSave);
                Set(restored, "_saveDataMode", SettingsManager.SaveDataMode.LocalSave);
                var initial = LubanData.Tables.TbItem.DataList
                    .Where(item => item.AcquisitionType == DataTables.EAcquisitionType.Initial)
                    .ToDictionary(item => item.Id, _ => 1);
                if (previousCount > 0) initial[itemId] = previousCount;
                data.Inventory.LoadState(initial, new Dictionary<string, int>(), [], emitChanged: false);
                data.RegisterKnownPlatformItemCount(itemId, previousCount + 1);
                PlatformInventoryItem[] Snapshot(int quantity) => quantity == 0 ? []
                    : [new(9002, itemDefId, (uint)quantity)];
                Call(data, "ReconcilePlatformInventory", (object)Snapshot(previousCount));
                Call(data, "ReconcilePlatformInventory", (object)Snapshot(previousCount));
                Check(data.Inventory.GetCount(itemId) == previousCount && !data.HasRecoveredItems,
                    $"Old inventory snapshot fabricated ownership or recovery (baseline={previousCount})");

                var profile = new SaveProfile
                {
                    OwnedItemCounts = data.Inventory.GetOwnedItemCounts(),
                    ExpectedPlatformItemIncreaseCounts = new Dictionary<int, int>(
                        (Dictionary<int, int>)Field(data, "_expectedPlatformItemIncreaseCounts")),
                };
                profile = JsonSerializer.Deserialize<SaveProfile>(JsonSerializer.Serialize(profile))!;
                restored.Inventory.LoadState(profile.OwnedItemCounts, new Dictionary<string, int>(), [], emitChanged: false);
                Call(restored, "LoadRecoveredItemsState", profile);
                Call(restored, "ReconcilePlatformInventory", (object)Snapshot(previousCount + 1));
                Check(restored.Inventory.GetCount(itemId) == previousCount + 1 && !restored.HasRecoveredItems,
                    $"Delayed confirmed gift was reported as a dog recovery after stale snapshots/reload (baseline={previousCount})");
                Call(restored, "ReconcilePlatformInventory", (object)Snapshot(previousCount + 1));
                Check(!restored.HasRecoveredItems,
                    $"Repeated inventory snapshot replayed recovery (baseline={previousCount})");

                // A later unrelated copy must still use the existing dog recovery flow.
                Call(restored, "ReconcilePlatformInventory", (object)Snapshot(previousCount + 2));
                Call(restored, "ReconcilePlatformInventory", (object)Snapshot(previousCount + 2));
                Check(restored.GetRecoveredItemCounts().GetValueOrDefault(itemId) == 1,
                    $"Known gift attribution swallowed or duplicated an unrelated recovery (baseline={previousCount})");
                restored.ConfirmRecoveredItems();
                Check(!restored.HasRecoveredItems && restored.Inventory.GetCount(itemId) == previousCount + 2,
                    "Acknowledging the dog recovery changed ownership");
                GD.Print($"[LinkTreeSteamResults] stale/reload/recovery sequence exercised, baseline={previousCount}");
            }
            finally
            {
                restored.Free();
                data.Free();
            }
        }
        Require(failures.Count == 0, string.Join("; ", failures));
        GD.Print("[LinkTreeSteamResults] PASS: raw zero rows, stale snapshots, persisted known rewards, repeated snapshots, unrelated dog recovery.");
    }
}
#endif
