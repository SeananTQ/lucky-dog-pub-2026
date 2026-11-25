using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DataTables;
using Godot;
using Luban.SimpleJSON;
using Steamworks;

namespace LuckyDogRise;

// Runs the real diagnostic UI offline. It never initializes or writes to Steam.
public partial class SteamInventoryPromoSmoke : Node
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly List<SteamItemDef> _fixtures = new();

    private static object Field(object target, string name) =>
        target.GetType().GetField(name, PrivateInstance)!.GetValue(target)!;

    private static void Set(object target, string name, object value) =>
        target.GetType().GetField(name, PrivateInstance)!.SetValue(target, value);

    private static object Call(object target, string name, params object[] args) =>
        target.GetType().GetMethod(name, PrivateInstance)!.Invoke(target, args)!;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private void AddFixture(int id, int templateId, string bundle)
    {
        var table = LubanData.Tables.TbSteamItemDef;
        if (table.GetOrDefault(id) != null) return;
        var rows = JSON.Parse(FileAccess.GetFileAsString("res://Data/Json/tbsteamitemdef.json"));
        var node = JSON.Parse(rows.Children.First(row => row["Id"].AsInt == templateId).ToString());
        node["Id"] = id;
        node["Key"] = $"OfflinePromoFixture{id}";
        node["Name"] = $"Offline promo test {id}";
        node["Bundle"] = bundle;
        var definition = new SteamItemDef(node);
        ((List<SteamItemDef>)table.DataList).Add(definition);
        ((Dictionary<int, SteamItemDef>)table.DataMap).Add(id, definition);
        _fixtures.Add(definition);
    }

    public override async void _Ready()
    {
        SteamInventoryTestController panel = null;
        try
        {
            Require(OS.GetCmdlineUserArgs().Contains("--disable-steam"), "This smoke requires --disable-steam");
            // Until the reviewed workbook is exported, exercise the new rows in memory only.
            AddFixture(410005, 503001, "");
            AddFixture(410006, 503002, "");
            AddFixture(410105, 603001, "410005x1");
            AddFixture(410106, 603002, "410006x1");
            panel = GD.Load<PackedScene>("res://Scenes/Dev/Tests/TestSteamInventory.tscn")
                .Instantiate<SteamInventoryTestController>();
            AddChild(panel);
            await Frames();
            Require(Field(panel, "_runtime") == null, "Offline scene initialized Steam");
            var onlyTest = (CheckButton)Field(panel, "_testPromoOnlyCheck");
            var option = (OptionButton)Field(panel, "_promoItemOption");
            var status = (Label)Field(panel, "_promoItemStatusLabel");
            var log = (TextEdit)Field(panel, "_operationLog");
            var scroll = panel.GetNode<ScrollContainer>("Center");
            int[] Ids() => Enumerable.Range(0, option.ItemCount)
                .Select(index => (int)option.GetItemMetadata(index)).ToArray();
            void Select(int id)
            {
                var index = Array.IndexOf(Ids(), id);
                Require(index >= 0, $"Missing Promo {id}");
                option.Select(index);
                option.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index);
            }

            var range = LubanData.Tables.TbSteamItemDefIdRange.Get(1009);
            Require(onlyTest.ButtonPressed && Ids().All(id => id >= range.StartItemDefId && id <= range.EndItemDefId)
                && Ids().Contains(410105) && Ids().Contains(410106), "Test filter omitted played promos or included formal gifts");
            Select(410105);
            Require(status.Text.Contains("played:5220880/2") && status.Text.Contains("410005x1"), "Demo rule or bundle is missing");
            scroll.EnsureControlVisible(onlyTest);
            await Capture("test-promo-rule");
            Select(410106);
            Require(status.Text.Contains("played:4972240/2") && status.Text.Contains("410006x1"), "Playtest rule or bundle is missing");
            onlyTest.ButtonPressed = false;
            Require(Ids().Contains(603001) && Ids().Contains(603002), "All-definitions view omitted played gifts");
            Select(603001);
            Require(option.GetItemText(option.Selected).StartsWith("[正式]"), "Formal gift is not identified");
            onlyTest.ButtonPressed = true;
            Select(410105);

            var serverIds = (HashSet<int>)Field(panel, "_serverDefinitionIds");
            serverIds.Add(410106);
            Require(!(bool)Call(panel, "IsSelectedPromoDefinitionLoaded"), "Unrelated server definition enabled this Promo");
            serverIds.Add(410105);
            Require((bool)Call(panel, "IsSelectedPromoDefinitionLoaded") && !(bool)Field(panel, "_definitionsLoaded"),
                "Promo still depends on every local definition being uploaded");

            SteamItemDetails_t[] empty = [];
            SteamItemDetails_t[] one = [new()
            {
                m_itemId = (SteamItemInstanceID_t)123456UL,
                m_iDefinition = (SteamItemDef_t)410005,
                m_unQuantity = 1,
            }];
            void Begin(SteamItemDetails_t[] baseline)
            {
                Call(panel, "ClearLog");
                Set(panel, "_promoInventoryBaseline", baseline);
                Set(panel, "_promoVerificationItemDefId", 410105);
                Call(panel, "UpdateControls");
                Require(onlyTest.Disabled && option.Disabled, "Inventory verification did not lock the selected request");
            }
            void Complete(SteamItemDetails_t[] result, SteamItemDetails_t[] inventory)
            {
                Call(panel, "ShowPromoGrantResult", (object)result);
                Call(panel, "ShowInventory", (object)inventory);
                Call(panel, "UpdateControls");
                Require(Field(panel, "_promoInventoryBaseline") == null && !onlyTest.Disabled && !option.Disabled,
                    "Inventory verification failed to settle and unlock");
            }

            Begin(empty);
            Complete(empty, empty);
            Require(log.Text.Contains("不能区分资格不足与已领取") && log.Text.Contains("0 个实例数量变化"),
                "Empty result was reported as a definitive eligibility decision");
            Begin(empty);
            Complete(one, one);
            Require(log.Text.Contains("ItemDef=410005") && log.Text.Contains("Qty=0→1, Delta=+1"), "Granted marker delta is missing");
            Begin(one);
            Complete(empty, one);
            Require(log.Text.Contains("0 个实例数量变化") && !log.Text.Contains("Delta=+1"), "Repeated empty result invented another reward");
            scroll.EnsureControlVisible(log);
            await Capture("repeated-empty-result");
            var stacked = one.ToArray();
            stacked[0].m_unQuantity = 2;
            Begin(one);
            Complete(stacked, stacked);
            Require(log.Text.Contains("Qty=1→2, Delta=+1"), "Existing-instance quantity change was missed");
            Require(Field(panel, "_runtime") == null, "Smoke unexpectedly initialized Steam");
            GD.Print("[SteamInventoryPromoSmoke] PASS: played filters, selected-definition readiness, offline isolation, empty/granted/repeated/stacked inventory evidence.");
            GetTree().Quit();
        }
        catch (Exception exception)
        {
            GD.PushError($"[SteamInventoryPromoSmoke] FAIL: {exception}");
            GetTree().Quit(1);
        }
        finally
        {
            panel?.Free();
            var table = LubanData.Tables.TbSteamItemDef;
            foreach (var row in _fixtures)
            {
                ((List<SteamItemDef>)table.DataList).Remove(row);
                ((Dictionary<int, SteamItemDef>)table.DataMap).Remove(row.Id);
            }
        }
    }

    private async Task Frames()
    {
        for (var frame = 0; frame < 3; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Capture(string name)
    {
        if (!OS.GetCmdlineUserArgs().Contains("--steam-inventory-capture")) return;
        Require(DisplayServer.GetName() != "headless", "Capture requires rendering");
        await Frames();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var folder = ProjectSettings.GlobalizePath("res://../.local-build/steam-promo-capture");
        System.IO.Directory.CreateDirectory(folder);
        using var image = GetViewport().GetTexture().GetImage();
        Require(image.SavePng(System.IO.Path.Combine(folder, name + ".png")) == Error.Ok, "Capture failed");
    }
}
