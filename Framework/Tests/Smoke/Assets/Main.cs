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
            if (ProjectSettings.HasSetting("ddove/build/channel"))
                GD.Print($"DDOVE_BUILD {ProjectSettings.GetSetting("ddove/build/platform").AsString()} {ProjectSettings.GetSetting("ddove/build/channel").AsString()}");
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
            if (OS.HasFeature("web") && FileAccess.FileExists("/tmp/ddove-stress"))
            {
                await CheckPackLifetime(int.Parse(FileAccess.GetFileAsString("/tmp/ddove-stress")));
                GetTree().Quit();
                return;
            }
            using (var early = new LocalAssets("EarlyExit", catalog))
            {
                var pending = early.LoadAsync<Resource>("marker");
                early.Dispose();
                try { await pending; throw new Exception("Pending request survived shutdown"); }
                catch (OperationCanceledException) { }
            }
            Check(UI.Button.Text == "left" && UI.Button2.Text == "second" &&
                  UI.标题.Text == "text",
                  "Generated control bindings differ from the scene");
            GD.Print("DDOVE_UI_BINDINGS_OK");
            UITweenChecks.Run(this);
            var host = new Node();
            AddChild(host);
            var assets = LocalAssets.Attach(host, "Smoke", catalog);
            Check(assets.FrameBudgetMs == 2, "Default asset budget");
            assets.Phase = AssetPhase.Startup;
            Check(assets.FrameBudgetMs == 10, "Startup budget");
            assets.Phase = AssetPhase.Transition;
            Check(assets.FrameBudgetMs == 8, "Transition budget");
            assets.Phase = AssetPhase.Combat;
            Check(assets.FrameBudgetMs == 1, "Combat budget");
            var low = assets.LoadAsync<Texture2D>("icon", AssetPriority.Background);
            var high = assets.LoadAsync<Texture2D>("badge", AssetPriority.Urgent);
            using (var urgent = await high)
            using (var deferred = await low)
                Check(urgent.Value.GetWidth() == 47 && deferred.Value.GetWidth() == 23, "Scheduled textures");
            Check(assets.ReadCount == 2 && assets.ActiveHandleCount == 0, "Unexpected scheduled reads");
            assets.Phase = AssetPhase.Gameplay;
            GD.Print("DDOVE_SCHEDULER_OK");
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
            var latest = assets.SetTextureAsync(view, "badge", AssetPriority.Urgent);
            Check(await latest && !await stale && view.Texture?.GetWidth() == 47, "Latest request lost");
            Check(assets.ActiveHandleCount == 1, "Superseded texture leaked");
            Check(await assets.SetTextureAsync(sprite, "badge", AssetPriority.Background), "Sprite load failed");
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
            var child = await assets.InstantiateAsync(sprite, "marker", AssetPriority.Urgent);
            Check(child is Node2D node && node.GetParent() == sprite && node.Position == new Vector2(13, 21),
                  "Scene was not attached");
            Check(assets.ActiveHandleCount == 0, "Instantiation retained packed scene");
            int before = assets.ReadCount;
            var first = assets.LoadAsync<PackedScene>("marker", AssetPriority.Background);
            var second = assets.LoadAsync<PackedScene>("marker", AssetPriority.Urgent);
            var a = await first;
            var b = await second;
            Check(assets.ReadCount == before + 1, "Duplicate physical read");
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

    private async System.Threading.Tasks.Task CheckPackLifetime(int count)
    {
        Check(count >= 4 && count <= 4096, "Invalid stress fixture count");
        var catalog = new Dictionary<string, string>();
        for (int i = 0; i < count; i++)
            catalog.Add($"img{i}", $"res://Images/{i}.png");
        catalog.Add("marker", "res://Marker.tscn");
        var host = new Node();
        AddChild(host);
        using var assets = LocalAssets.Attach(host, "PackStress", catalog);
        void Measure()
        {
            int cached = 0;
            for (int i = 0; i < count; i++)
                if (ResourceLoader.HasCached(catalog[$"img{i}"])) cached++;
            long textures = (long)Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed);
            GD.Print($"DDOVE_TEXTURES {cached} {textures}");
        }
        Measure();
        using var pinned = await assets.LoadAsync<Texture2D>("img0");
        using var shared = await assets.LoadAsync<Texture2D>("img0");
        shared.Dispose();
        var view = new TextureRect();
        AddChild(view);
        for (int round = 0; round < 2; round++)
        {
            for (int i = 1; i < count; i++)
            {
                Check(await assets.SetTextureAsync(view, $"img{i}"), "Texture binding failed");
                Check(view.Texture?.GetWidth() > 0 && assets.ActiveHandleCount == 2, "Texture or handle leak");
                Check(FileAccess.FileExists(catalog["img0"] + ".import"), "Pinned pack evicted");
            }
            await assets.SetTextureAsync(view, null);
            // Allow the rendering server to process queued texture frees.
            using (await assets.LoadAsync<PackedScene>("marker")) { }
            Check(assets.ActiveHandleCount == 1 && pinned.Value.GetWidth() > 0, "Lost held texture");
            GD.Print($"DDOVE_PACK_ROUND {round}");
            Measure();
        }
        using var file = FileAccess.Open(catalog["img0"] + ".import", FileAccess.ModeFlags.Read);
        Check(file != null, "Cannot open pack entry");
        view.Texture = pinned.Value;
        pinned.Dispose();
        assets.TrimUnusedPacks();
        Check(file!.GetLength() > 0 && FileAccess.FileExists(catalog["img0"] + ".import"), "Open stream evicted");
        Check(view.Texture.GetWidth() > 0, "Disposed a texture still used by a native node");
        view.Texture = null;
        using (await assets.LoadAsync<PackedScene>("marker")) { }
        Check(!ResourceLoader.HasCached(catalog["img0"]), "Native reference was never rechecked");
        file.Close();
        assets.TrimUnusedPacks();
        for (int i = 0; i < count; i++)
            Check(!FileAccess.FileExists(catalog[$"img{i}"] + ".import"), "Stale pack index");
        using (var again = await assets.LoadAsync<Texture2D>("img0"))
            Check(again.Value.GetWidth() > 0 && FileAccess.FileExists(catalog["img0"] + ".import"), "Remount failed");
        assets.TrimUnusedPacks();
        using (await assets.LoadAsync<PackedScene>("marker")) { }
        Check(assets.ActiveHandleCount == 0, "Stress handle leak");
        view.Free();
        host.Free();
        Measure();
        GD.Print($"DDOVE_PACK_STRESS_OK {count}");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
