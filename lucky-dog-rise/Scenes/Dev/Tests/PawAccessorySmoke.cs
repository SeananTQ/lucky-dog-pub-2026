#if DEBUG
using Godot;
using DataTables;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace LuckyDogRise;

// Run with -- --loot-validation-headless. GameData stays outside the tree:
// no real account, save subscriptions, Steam session or reward grants.
public partial class PawAccessorySmoke : Node
{
    private readonly string _runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
    private GameData _data;
    private SubViewport _viewport;
    private GameManager _poker;
    private DogVisual _desktopDog;
    private DesktopRiseIntroController _rise;

    public override async void _Ready()
    {
        try
        {
            AudioServer.SetBusMute(0, true);
            _data = new GameData();
            var owned = LubanData.Tables.TbItem.DataList
                .Where(item => item.AcquisitionType == EAcquisitionType.Initial).ToDictionary(item => item.Id, _ => 1);
            foreach (int id in new[] { 1001, 2035, 2036, 2037, 13001 }) owned[id] = 1;
            _data.Inventory.LoadState(
                owned, new Dictionary<string, int> { [nameof(EItemType.Dog)] = 1001 },
                Array.Empty<int>(), emitChanged: false);
            _data.Inventory.EquipmentChanged += RefreshEquipment;
            _viewport = new SubViewport { Size = new Vector2I(1200, 1200),
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
            AddChild(_viewport);
            _poker = GD.Load<PackedScene>("res://Scenes/Poker/Main.tscn").Instantiate<GameManager>();
            _viewport.AddChild(_poker);
            AudioManager.Instance.StopBgm(); // This visual test does not need an MP3 playback during shutdown.
            _poker.GameData = _data;
            var dog = _poker.GetNode<DogVisual>("DogArea");
            var bottle = dog.GetNode<Sprite2D>("PawAccessory");
            Require(!bottle.Visible, "No equipment must hide the scene reference bottle.");

            _data.Inventory.Equip(2035);
            await VerifyDropAnimation(dog, "poker");
            Require(bottle.Visible && bottle.Texture.ResourcePath.EndsWith("PawAccessory/Champagne_Autumn2026.png"),
                "Poker equipment event must display the bottle texture.");
            Require(bottle.Position.IsEqualApprox(new Vector2(-283.5f, -181.5f)), "Reference bottle position.");
            Require(bottle.GetParent() == dog && bottle.ZIndex < dog.PokerPaw(false).ZIndex,
                "Bottle must be independent of and behind the resting paw.");
            await Capture("poker-equipped");

            foreach (int hat in new[] { 2036, 2037, 2035 })
            {
                _data.Inventory.Equip(hat);
                Require(bottle.Visible && _data.Inventory.IsEquipped(13001), "Changing hats must preserve the bottle.");
            }
            var home = bottle.Transform;
            foreach (var reaction in new[] { EDogReactionTrigger.Wink, EDogReactionTrigger.Hello, EDogReactionTrigger.Reject })
            {
                dog.ApplyReaction(reaction);
                await Wait(.15);
                Require(bottle.Transform.IsEqualApprox(home) && bottle.Visible, $"Bottle moved during {reaction}.");
            }
            dog.ApplyReaction(EDogReactionTrigger.Default);
            await Wait(.5);
            var cards = _poker.GetNode<CardTableController>("CardArea");
            cards.DealCards(new[] { 0, 14, 28, 42, 5 });
            await Wait(.8);
            var pawEffects = GD.Load<PackedScene>("res://Scenes/Poker/PokerPaws.tscn").Instantiate<PokerPawEffects>();
            _viewport.AddChild(pawEffects);
            pawEffects.Bind(_viewport);
            var card = cards.GetCard(0);
            pawEffects.Play(dog.PokerPaw(false), card.PushAnimation, 0,
                direction => card.AnimatePushedFlip(false, direction, 0, 0));
            Require(dog.PokerPaw(false).Modulate.A == 0 && bottle.Modulate.A == 1 && bottle.Visible,
                "Flying paw must reveal the stationary bottle.");
            await Capture("poker-paw-away");
            Require(bottle.Transform.IsEqualApprox(home), "Flying paw moved the bottle.");
            await Wait(.7);
            Require(dog.PokerPaw(false).Modulate.A == 1, "Paw must return after touching the card.");
            pawEffects.QueueFree();

            VerifyInventoryRoundTrip();
            await VerifyReferenceAdjustment();
            _data.Inventory.ToggleEquip(13001);
            Require(!bottle.Visible && bottle.Texture == null && _data.Inventory.IsEquipped(2035),
                "Unequipping the bottle must clear its sprite and preserve the hat.");
            await Capture("poker-unequipped");
            _data.Inventory.Equip(13001);
            _poker.GameData = null;
            _poker.QueueFree();
            _poker = null;
            await Wait(.05);
            await VerifyDesktop();
            GD.Print("[PawAccessorySmoke] PASS: equipment/drop animation, mid-drop refresh and unequip, hats, reactions, flying paw, presets/save data, reference offsets, desktop and Rise.");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private void RefreshEquipment()
    {
        // Same signal consumed by GameManager; no GameData persistence handlers are attached.
        _data.EmitSignal(GameData.SignalName.EquipmentChanged);
        _desktopDog?.RefreshEquippedDisguiseVisuals();
        _rise?.RefreshVisuals();
    }

    private void VerifyInventoryRoundTrip()
    {
        var inventory = _data.Inventory;
        var preset = JsonSerializer.Deserialize<Dictionary<string, int>>(
            JsonSerializer.Serialize(inventory.GetOutfitPresetEquippedIdsByTypeName()))!;
        Require(preset[nameof(EItemType.PawAccessory)] == 13001, "Preset must include the new slot.");
        inventory.ToggleEquip(13001);
        Require(inventory.TryApplyEquipmentPreset(preset, out _) && inventory.IsEquipped(13001), "Preset restore.");
        var restored = new PlayerInventory();
        restored.LoadState(inventory.GetOwnedItemCounts(),
            JsonSerializer.Deserialize<Dictionary<string, int>>(JsonSerializer.Serialize(inventory.GetEquippedIdsByTypeName()))!,
            Array.Empty<int>(), emitChanged: false);
        Require(restored.IsEquipped(13001) && restored.IsEquipped(2035), "Equipment save-data round trip.");
        Require(LubanData.Tables.TbTabGroup.Get(1002).TabItemTypeList.Contains(EItemType.PawAccessory),
            "Bottle must share the Hat inventory tab.");
    }

    private async Task VerifyReferenceAdjustment()
    {
        var dog = GD.Load<PackedScene>("res://Scenes/Shared/DogArea.tscn").Instantiate<DogVisual>();
        var reference = dog.GetNode<Sprite2D>("PawAccessory");
        // A different reference size/center catches accidental use of top-left or absolute PSD positions.
        reference.Texture = GD.Load<Texture2D>("res://Assets/v2/Headwear/FedoraHat_Gray.png");
        reference.Position = new Vector2(10, 20);
        reference.ZIndex = 0;
        dog.GameData = _data;
        _viewport.AddChild(dog);
        Require(reference.Position.IsEqualApprox(new Vector2(-273.5f, 276.5f)),
            "Placement must preserve the authored position plus PSD center difference.");
        Require(reference.ZIndex == 0, "Scene-authored base Z must be preserved.");
        dog.QueueFree();
        await Wait(.05);
    }

    private async Task VerifyDesktop()
    {
        _viewport.Size = new Vector2I(800, 800);
        var desktop = GD.Load<PackedScene>("res://Scenes/Desktop/BossKeyContent.tscn").Instantiate<Node2D>();
        _viewport.AddChild(desktop);
        _desktopDog = desktop.GetNode<DogVisual>("ContentA/DogArea");
        _desktopDog.GameData = _data;
        var bottle = _desktopDog.GetNode<Sprite2D>("PawAccessory");
        Require(bottle.Visible && bottle.Position.IsEqualApprox(new Vector2(-283.5f, -181.5f)), "Desktop bottle position.");
        await Capture("desktop-equipped");
        var localPosition = bottle.Position;
        var dogPosition = _desktopDog.Position;
        var dogScale = _desktopDog.Scale;
        _desktopDog.Position += new Vector2(16, -10);
        _desktopDog.Scale *= 1.5f;
        Require(bottle.GlobalPosition.IsEqualApprox(_desktopDog.ToGlobal(localPosition)), "Whole-dog movement and scaling.");
        _desktopDog.Position = dogPosition;
        _desktopDog.Scale = dogScale;
        _data.Inventory.ToggleEquip(13001);
        Require(!bottle.Visible, "Desktop unequip.");
        await VerifyDropAnimation(_desktopDog, "desktop");

        _rise = GD.Load<PackedScene>("res://Scenes/Desktop/DesktopRiseIntro.tscn").Instantiate<DesktopRiseIntroController>();
        _viewport.AddChild(_rise);
        _rise.BindGameData(_data);
        _rise.Configure(_desktopDog.GetParent<Node2D>().Position, dogPosition, dogScale, 184);
        var riseClaw = _rise.GetNode<DogVisual>("RevealLayer/RevealClip/ClawDog");
        _desktopDog.Hide();
        bool finished = false;
        _rise.Finished += () => finished = true;
        _rise.Play();
        _rise.RefreshVisuals();
        Require(_rise.GetNode<Sprite2D>("RevealLayer/RevealClip/HeadDog/PawAccessory").Visible,
            "Rise head copy must carry the bottle.");
        Require(!_rise.GetNode<Sprite2D>("RevealLayer/RevealClip/ClawDog/PawAccessory").Visible
            && !_rise.GetNode<Sprite2D>("RevealLayer/FrontRoot/FrontTongueDog/PawAccessory").Visible,
            "Rise refresh must not create duplicate bottles.");
        Require(!riseClaw.GetNode<Sprite2D>("HeadRoot/Headwear").Visible
            && !riseClaw.GetNode<Sprite2D>("HeadRoot/Nose").Visible
            && !_rise.GetNode<DogVisual>("RevealLayer/RevealClip/HeadDog").PokerPaw(false).Visible,
            "Rise equipment refresh must retain the head/paw visibility split.");
        await Wait(.25);
        await Capture("desktop-rise");
        await Wait(.45);
        await Capture("desktop-rise-later");
        var timeout = Time.GetTicksMsec() + 5000;
        while (!finished && Time.GetTicksMsec() < timeout) await Wait(.05);
        Require(finished, "Rise must finish.");
        _desktopDog.Show();
        _rise.BeginReverse(_desktopDog);
        Require(!riseClaw.GetNode<Sprite2D>("PawAccessory").Visible
            && !_rise.GetNode<Sprite2D>("FrontRoot/FrontTongueDog/PawAccessory").Visible,
            "Reverse pose copies must not duplicate the bottle.");
        _rise.HideImmediate();
    }

    private async Task VerifyDropAnimation(DogVisual dog, string mode)
    {
        var bottle = dog.GetNode<Sprite2D>("PawAccessory");
        var target = new Vector2(-283.5f, -181.5f);
        var start = target + Vector2.Up * 140f;
        _data.Inventory.Equip(13001);
        Require(bottle.Visible && bottle.Position.IsEqualApprox(start), $"{mode}: equip must start above the authored position.");
        await Capture($"{mode}-drop-start");
        await Wait(.09);
        Require(bottle.Position.Y > start.Y && bottle.Position.Y < target.Y, $"{mode}: bottle must move downward over time.");
        var inFlight = bottle.Position;
        dog.ApplyReaction(EDogReactionTrigger.Wink);
        dog.RefreshEquippedVisuals();
        Require(bottle.Position.IsEqualApprox(inFlight), $"{mode}: reaction/equipment refresh must not restart or snap the drop.");
        await Capture($"{mode}-drop-middle");
        await Wait(.45);
        Require(bottle.Position.IsEqualApprox(target), $"{mode}: drop must finish at the PSD reference position.");
        dog.ApplyReaction(EDogReactionTrigger.Default);
        Require(bottle.Position.IsEqualApprox(target), $"{mode}: completed drop must not replay on reaction changes.");
        await Capture($"{mode}-drop-landed");

        _data.Inventory.ToggleEquip(13001);
        _data.Inventory.Equip(13001);
        await Wait(.06);
        _data.Inventory.ToggleEquip(13001);
        var canceledPosition = bottle.Position;
        Require(!bottle.Visible && bottle.Texture == null, $"{mode}: mid-drop unequip must hide and clear the item.");
        await Wait(.45);
        Require(bottle.Position.IsEqualApprox(canceledPosition), $"{mode}: unequip must stop the old tween.");
        _data.Inventory.Equip(13001);
        Require(bottle.Position.IsEqualApprox(start), $"{mode}: re-equip must start a fresh drop.");
        await Wait(.45);
        Require(bottle.Visible && bottle.Position.IsEqualApprox(target), $"{mode}: rapid re-equip must settle without drift.");
    }

    private async Task Capture(string name)
    {
        if (DisplayServer.GetName() == "headless") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var folder = ProjectSettings.GlobalizePath($"res://../.local-build/paw-accessory/{_runId}");
        System.IO.Directory.CreateDirectory(folder);
        using var image = _viewport.GetTexture().GetImage();
        using var cropped = name.StartsWith("desktop-") ? image.GetRegion(new Rect2I(280, 420, 320, 280)) : null;
        Require((cropped ?? image).SavePng(System.IO.Path.Combine(folder, name + ".png")) == Error.Ok, "Screenshot save failed.");
        GD.Print($"[PawAccessorySmoke] Screenshot: {folder}/{name}.png");
    }

    private async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public override void _ExitTree()
    {
        if (_data == null) return;
        if (IsInstanceValid(_poker)) _poker.GameData = null;
        _data.Inventory.EquipmentChanged -= RefreshEquipment;
        _data.Free();
    }
}
#endif
