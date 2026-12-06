using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Collections.Generic;
using Godot;

namespace LuckyDogRise.Tools;

/// <summary>Export isolated transparent stills using the dialogue tool's actual dog renderer.</summary>
public partial class StoreDialogueDogAssets : Node
{
    public sealed class AssetJob
    {
        public string OutputDirectory { get; set; } = "";
        public bool UniformCanvas { get; set; }
        public List<AssetEntry> Dogs { get; set; } = new();
    }
    public sealed class AssetEntry
    {
        public string FileStem { get; set; } = "";
        public int SkinId { get; set; }
        public int HeadwearItemId { get; set; }
        public int ReactionId { get; set; } = (int)DataTables.EDogReactionTrigger.Default;
    }

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (!args.Contains("--disable-steam") || !args.Contains("--loot-validation-headless")
                || DisplayServer.GetName() == "headless")
                throw new InvalidOperationException("Use a rendered tool process with --disable-steam and --loot-validation-headless (account isolation only, not headless rendering).");
            var path = args.First(a => a.StartsWith("--dog-assets-job="))["--dog-assets-job=".Length..];
            var job = JsonSerializer.Deserialize<AssetJob>(File.ReadAllText(path))!;
            if (!Path.IsPathFullyQualified(job.OutputDirectory) || job.Dogs.Count is < 1 or > 24)
                throw new InvalidDataException("Expected an absolute output directory and 1–24 dogs.");
            if (job.Dogs.Select(dog => dog.FileStem).Distinct(StringComparer.OrdinalIgnoreCase).Count() != job.Dogs.Count)
                throw new InvalidDataException("Output file stems must be unique.");
            foreach (var entry in job.Dogs)
                if (!System.Text.RegularExpressions.Regex.IsMatch(entry.FileStem, @"^[a-zA-Z0-9_-]{1,100}$")
                    || LubanData.Tables.TbDogSkin.GetOrDefault(entry.SkinId) == null
                    || LubanData.Tables.TbItem.GetOrDefault(entry.HeadwearItemId) == null
                    || LubanData.Tables.TbDogReaction.GetOrDefault(entry.ReactionId) == null)
                    throw new InvalidDataException($"Invalid asset entry: {entry.FileStem}");
            Directory.CreateDirectory(job.OutputDirectory);
            var viewport = new SubViewport
            {
                Size = new Vector2I(2400, 2400), TransparentBg = true, Disable3D = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            };
            AddChild(viewport);
            var scene = GD.Load<PackedScene>("res://Tools/StoreDialogue/StoreDialogueDogView.tscn");
            var report = new List<object>();
            foreach (var entry in job.Dogs)
            {
                var dog = scene.Instantiate<StoreDialogueDogView>();
                viewport.AddChild(dog);
                dog.Position = new Vector2(1200, 1500);
                dog.Configure(new StoreDialogueDog
                {
                    Id = entry.FileStem,
                    Appearance = DogSkinDraft.FromDogSkin(LubanData.Tables.TbDogSkin.GetOrDefault(entry.SkinId)),
                    HeadwearItemId = entry.HeadwearItemId,
                    Idle = new StoreDialoguePose { ReactionId = entry.ReactionId },
                }, "", 1, 18);
                dog.GetNode<CanvasItem>("NameBar").Hide();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = viewport.GetTexture().GetImage();
                image.Convert(Image.Format.Rgba8);
                var bytes = image.GetData();
                StoreDialogueExportCore.UnpremultiplyRgba(bytes);
                image.SetData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8, bytes);
                var bounds = image.GetUsedRect();
                if (bounds.Size.X == 0 || bounds.Position.X < 32 || bounds.Position.Y < 32
                    || bounds.End.X > 2368 || bounds.End.Y > 2368)
                    throw new InvalidDataException($"Empty or clipped render: {entry.FileStem}");
                // Fixed source rectangle preserves both scale and anchor across all hats.
                var exportRect = job.UniformCanvas
                    ? new Rect2I(600, 450, 1200, 1200)
                    : bounds.Grow(32);
                if (!exportRect.Encloses(bounds.Grow(32)))
                    throw new InvalidDataException($"Artwork exceeds the uniform canvas: {entry.FileStem}");
                using var cropped = image.GetRegion(exportRect);
                var output = Path.Combine(job.OutputDirectory, entry.FileStem + ".png");
                if (cropped.SavePng(output) != Error.Ok) throw new IOException(output);
                report.Add(new { entry.FileStem, entry.SkinId, entry.HeadwearItemId, entry.ReactionId,
                    Width = cropped.GetWidth(), Height = cropped.GetHeight(), MinimumPadding = 32,
                    job.UniformCanvas, AnchorX = 1200 - exportRect.Position.X,
                    AnchorY = 1500 - exportRect.Position.Y });
                viewport.RemoveChild(dog);
                dog.QueueFree();
                GD.Print($"Exported {output}");
            }
            File.WriteAllText(Path.Combine(job.OutputDirectory, "manifest.json"),
                JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            GD.Print("StoreDialogueDogAssets PASS");
            GetTree().Quit();
        }
        catch (Exception exception)
        {
            GD.PushError(exception.ToString());
            GetTree().Quit(1);
        }
    }
}
