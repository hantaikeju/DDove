#nullable enable
using System;
using System.Collections.Generic;
using DDove.Assets;
using Godot;

public partial class Main : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            string path = "res://Marker.tscn";
            if (args.Length > 0)
            {
                path = "res://PackedMarker.tscn";
                Check(!ResourceLoader.Exists(path), "Fixture already exists outside the pack");
                Check(ProjectSettings.LoadResourcePack(args[0]), "Cannot mount pack");
            }
            var catalog = new Dictionary<string, string>
            {
                ["marker"] = path,
                ["icon"] = "res://Icon.tres",
                ["badge"] = "res://Badge.tres",
                ["missing"] = "res://Missing.tscn"
            };
            using (var early = new LocalAssets("EarlyExit", catalog))
            {
                var pending = early.LoadAsync<Resource>("marker");
                early.Dispose();
                try { await pending; throw new Exception("Pending request survived shutdown"); }
                catch (OperationCanceledException) { }
            }
            Check(UI.Left_Button.Text == "left" && UI.Right_Button.Text == "right" &&
                  UI.Button2.GetParent() == UI.Right && UI.标题.Text == "text",
                  "Generated control bindings differ from the scene");
            GD.Print("DDOVE_UI_BINDINGS_OK");
            UITweenChecks.Run(this);
            var host = new Node();
            AddChild(host);
            var assets = LocalAssets.Attach(host, "Smoke", catalog);
            var view = new TextureRect();
            var sprite = new Sprite2D();
            AddChild(view);
            AddChild(sprite);
            var cancelled = assets.SetTextureAsync(view, "icon");
            var abandoned = assets.InstantiateAsync(view, "marker");
            RemoveChild(view);
            AddChild(view);
            Check(!await cancelled && await abandoned == null, "Request survived node exit and re-entry");
            Check(view.Texture == null && view.GetChildCount() == 0, "Stale result applied");
            var stale = assets.SetTextureAsync(view, "icon");
            var latest = assets.SetTextureAsync(view, "badge");
            Check(await latest && !await stale && view.Texture?.GetWidth() == 47, "Latest request lost");
            Check(assets.ActiveHandleCount == 1, "Superseded texture leaked");
            Check(await assets.SetTextureAsync(sprite, "badge"), "Sprite load failed");
            Check(sprite.Texture == view.Texture && assets.ActiveHandleCount == 2, "Shared binding lost");
            try { await assets.SetTextureAsync(view, "marker"); throw new Exception("Wrong texture accepted"); }
            catch (InvalidCastException) { }
            Check(view.Texture == sprite.Texture && assets.ActiveHandleCount == 2, "Failed replacement lost old texture");
            Check(await assets.SetTextureAsync(view, "icon") && view.Texture?.GetWidth() == 23, "Swap failed");
            Check(assets.ActiveHandleCount == 2, "Old texture leaked");
            await assets.SetTextureAsync(sprite, null);
            Check(sprite.Texture == null && assets.ActiveHandleCount == 1, "Clear failed");
            RemoveChild(view);
            Check(view.Texture == null && assets.ActiveHandleCount == 0, "Exit leaked texture");
            view.Free();
            void ExitOnChange()
            {
                if (sprite.Texture != null) RemoveChild(sprite);
            }
            sprite.TextureChanged += ExitOnChange;
            Check(!await assets.SetTextureAsync(sprite, "icon"), "Synchronous exit accepted");
            sprite.TextureChanged -= ExitOnChange;
            Check(sprite.Texture == null && assets.ActiveHandleCount == 0, "TextureChanged exit leaked");
            AddChild(sprite);
            var child = await assets.InstantiateAsync(sprite, "marker");
            Check(child is Node2D node && node.GetParent() == sprite && node.Position == new Vector2(13, 21),
                  "Scene was not attached");
            Check(assets.ActiveHandleCount == 0, "Instantiation retained packed scene");
            var first = assets.LoadAsync<PackedScene>("marker");
            var second = assets.LoadAsync<PackedScene>("marker");
            var a = await first;
            var b = await second;
            Check(assets.ActiveHandleCount == 2, "Expected two independent handles");
            Check(ReferenceEquals(a.Value, b.Value), "Concurrent loads did not share a resource");
            a.Dispose();
            a.Dispose();
            try { _ = a.Value; throw new Exception("Released handle still valid"); }
            catch (ObjectDisposedException) { }
            Check(assets.ActiveHandleCount == 1, "Unexpected handle count after repeated release");
            var instance = b.Value.Instantiate<Node2D>();
            Check(instance.Position == new Vector2(13, 21), "Scene contents differ");
            instance.Free();
            b.Dispose();
            try { await assets.LoadAsync<Texture2D>("marker"); throw new Exception("Wrong type accepted"); }
            catch (InvalidCastException) { }
            try { await assets.LoadAsync<Resource>("unknown"); throw new Exception("Unknown address accepted"); }
            catch (KeyNotFoundException) { }
            try { await assets.LoadAsync<Resource>("missing"); throw new Exception("Missing file accepted"); }
            catch (InvalidOperationException failure) when (failure.Message.Contains("Missing.tscn")) { }
            Check(assets.ActiveHandleCount == 0, "A failed load retained a handle");
            using (var reloaded = await assets.LoadAsync<PackedScene>("marker"))
                Check(reloaded.Value.CanInstantiate(), "Reload failed");
            Check(await assets.SetTextureAsync(sprite, "badge"), "Final texture load failed");
            RemoveChild(host);
            Check(sprite.Texture == null && assets.ActiveHandleCount == 0, "Host did not release bindings");
            host.Free();
            GD.Print($"DDOVE_ASSET_OK {path}");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
