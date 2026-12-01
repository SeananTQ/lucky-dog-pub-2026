#if DEBUG && !DEMO_BUILD && !RECORDING_BUILD
using System;
using System.Linq;
using System.Threading.Tasks;
using DataTables;
using Godot;
using Luban.SimpleJSON;

namespace LuckyDogRise.Rooms;

// Run with -- --loot-validation-headless to bypass the real game's instance identity.
// No GameData, platform service, player inventory or save is created by this scene.
public partial class RoomBotAppearanceSmoke : Node
{
    private SubViewport _viewport;
    private readonly string _runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");

    public override async void _Ready()
    {
        try
        {
            if (OperatingSystem.IsWindows() && DisplayServer.GetName() != "headless"
                && OS.GetCmdlineUserArgs().Contains("--hide-test-window"))
                WindowNative.ShowWindow((IntPtr)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle), WindowNative.SW_HIDE);
            AudioServer.SetBusMute(0, true);
            GD.Print(RoomCompanionChecks.Run());
            SteamRoomChecks.Run();
            CheckCatalog();
            _viewport = new SubViewport { Size = new Vector2I(1500, 620),
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always, TransparentBg = false };
            AddChild(_viewport);
            _viewport.AddChild(new ColorRect { Size = new Vector2(1500, 620), Color = new Color("253845") });
            var scene = GD.Load<PackedScene>("res://Scenes/Rooms/RoomDogView.tscn");
            var views = new RoomDogView[3];
            RoomMember[] members = [new(-1, "Empty", 1001, 0, 1001, 1, IsCompanion: true),
                new(-2, "Graduation", 1001, 2035, 1001, 1, IsCompanion: true, PawAccessoryId: 13001),
                new(-3, "Pioneer", 1002, 2036, 1001, 1, IsCompanion: true, PawAccessoryId: 13002)];
            for (int i = 0; i < views.Length; i++)
            {
                var view = views[i] = scene.Instantiate<RoomDogView>();
                _viewport.AddChild(view);
                view.Position = new Vector2(250 + 500 * i, 450);
                view.Scale = Vector2.One * 2;
                view.SetProcess(false); // Explicitly sample the shared transition timeline below.
                view.Display(members[i], false, false, false, "");
            }
            await Wait(.5);
            for (int i = 0; i < views.Length; i++)
            {
                var paw = views[i].Dog.GetNode<Sprite2D>("PawAccessory");
                Require(paw.Visible == (i > 0), "Room paw visibility follows member data.");
                if (i > 0)
                {
                    var item = LubanData.Tables.TbItem.Get(members[i].PawAccessoryId);
                    Require(paw.Texture.ResourcePath == PlayerInventory.ToResPath(item.AssetPathList[0]), "Room paw uses the configured texture.");
                    Require(paw.ZIndex < views[i].Dog.PokerPaw(false).ZIndex, "Room paw accessory remains behind the resting claw.");
                }
            }
            await Capture("outfits");
            var second = views[1];
            second.Display(members[1] with { PawAccessoryId = 13002 }, false, false, false, "");
            await Wait(.5);
            Require(second.Dog.GetNode<Sprite2D>("PawAccessory").Texture.ResourcePath.EndsWith("Wrench_Playtest.png"), "Live room equip updates the paw.");
            second.Display(members[1] with { PawAccessoryId = 0 }, false, false, false, "");
            Require(!second.Dog.GetNode<Sprite2D>("PawAccessory").Visible, "Live room unequip clears the paw.");
            second.Display(members[1], false, false, false, "");
            await Wait(.5);

            foreach (var view in views) view.BeginEntry();
            foreach (float progress in new[] { 0f, .25f, .5f, .75f, 1f })
            {
                for (int i = 0; i < views.Length; i++)
                {
                    views[i].SetDepartureProgress(1 - progress);
                    CheckTransition(views[i], i > 0);
                }
                await Capture($"entry-{progress:0.00}");
            }
            foreach (var view in views) view.SetDepartureProgress(null);
            await Wait(.05); // Let the completed entry's queued visual copies leave the tree.
            foreach (var view in views) Require(view.BeginExit(), "Exit transition starts.");
            foreach (float progress in new[] { 0f, .25f, .5f, .75f, 1f })
            {
                for (int i = 0; i < views.Length; i++)
                {
                    views[i].SetDepartureProgress(progress);
                    CheckTransition(views[i], i > 0);
                }
                await Capture($"exit-{progress:0.00}");
            }
            GD.Print("[RoomBotAppearanceSmoke] PASS: exported allowlist, obsolete/missing assets, fixed outfits, v4 plans, Steam transport seam, live paw equip/unequip and entry/exit masking.");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError("[RoomBotAppearanceSmoke] FAIL: " + error);
            GetTree().Quit(1);
        }
    }

    private static void CheckCatalog()
    {
        var rows = LubanData.Tables.TbBotAppearance.DataList;
        var enabled = rows.Where(row => row.Enabled).ToArray();
        var pools = RoomBotAppearanceCatalog.BuildPools(rows);
        Require(enabled.Length > 0 && pools.Length == enabled.Length, "Every enabled exported scheme has valid candidates.");
        for (int i = 0; i < enabled.Length; i++)
            Require(pools[i].Skins.SequenceEqual(enabled[i].DogItemIds.Select(id => LubanData.Tables.TbItem.Get(id).SkinId).Distinct())
                && pools[i].Headwear.SequenceEqual(enabled[i].HeadwearItemIds.Distinct())
                && pools[i].PawAccessories.SequenceEqual(enabled[i].PawAccessoryItemIds.Distinct()),
                "All currently configured candidates resolve to actual resources.");
        Require(!RoomBotAppearanceCatalog.IsValidAdornment(2034, EItemType.Headwear), "Old combined graduation hat has no coordinates and must be excluded.");
        Require(!RoomBotAppearanceCatalog.IsValidAdornment(13001, EItemType.Headwear), "Slot types cannot be mixed.");
        Require(RoomBotAppearanceCatalog.BuildPools(rows.Where(row => !row.Enabled)).Length == 0, "Disabled fixed examples cannot enter the pool.");
        var broken = new BotAppearance(JSONNode.Parse("{\"Id\":9,\"Name\":\"invalid\",\"Enabled\":true,\"DogItemIds\":[1001],\"HeadwearItemIds\":[2034,999999,13001],\"PawAccessoryItemIds\":[0]}"));
        Require(RoomBotAppearanceCatalog.BuildPools(new[] { broken }).Length == 0, "An invalid fixed scheme never falls back to all items or an invented empty slot.");
        for (int seed = 1; seed <= 1000; seed++)
            foreach (var look in RoomCompanionPlan.CreateFromPools(pools, 100, seed).Appearances)
                Require(enabled.Any(row => row.DogItemIds.Any(id => LubanData.Tables.TbItem.Get(id).SkinId == look.SkinId)
                    && row.HeadwearItemIds.Contains(look.HeadwearId) && row.PawAccessoryItemIds.Contains(look.PawAccessoryId)),
                    "Every random choice belongs to one enabled scheme.");
    }

    private static void CheckTransition(RoomDogView view, bool equipped)
    {
        var transition = view.GetNode<DesktopRiseIntroController>("Departure");
        var paws = transition.FindChildren("PawAccessory", "Sprite2D", true, false).Cast<Sprite2D>().ToArray();
        Require(paws.Length == 3 && paws.Count(paw => paw.Visible) == (equipped ? 1 : 0), "Only the clipped head copy can display the paw accessory.");
        var shown = paws.FirstOrDefault(paw => paw.Visible);
        if (shown != null)
        {
            Require(shown.GetParent().Name == "HeadDog" && shown.GetParent().GetParent() is Control { ClipContents: true }, "Accessory stays inside the same reveal mask as the head.");
            Require(shown.Texture == view.Dog.GetNode<Sprite2D>("PawAccessory").Texture, "Transition copies the remote outfit, not local inventory.");
        }
    }

    private async Task Capture(string name)
    {
        if (DisplayServer.GetName() == "headless") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string folder = ProjectSettings.GlobalizePath($"res://../.local-build/room-bot-outfits/{_runId}");
        System.IO.Directory.CreateDirectory(folder);
        using var image = _viewport.GetTexture().GetImage();
        Require(image.SavePng(System.IO.Path.Combine(folder, name + ".png")) == Error.Ok, "Capture saved.");
        GD.Print($"[RoomBotAppearanceSmoke] Screenshot: {folder}/{name}.png");
    }

    private async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
#endif
