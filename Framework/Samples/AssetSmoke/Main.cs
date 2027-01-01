#nullable enable
using System;
using System.Collections.Generic;
using DDove.Assets;
using Godot;

public partial class Main : Node
{
    private LocalAssets? _assets;

    public override void _Process(double delta) => _assets?.Tick();
    public override void _ExitTree() => _assets?.Dispose();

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
                ["missing"] = "res://Missing.tscn"
            };
            using (var early = new LocalAssets("EarlyExit", catalog))
            {
                var pending = early.LoadAsync<Resource>("marker");
                early.Dispose();
                try { await pending; throw new Exception("Pending request survived shutdown"); }
                catch (OperationCanceledException) { }
            }
            _assets = new LocalAssets("Smoke", catalog);
            var first = _assets.LoadAsync<PackedScene>("marker");
            var second = _assets.LoadAsync<PackedScene>("marker");
            var a = await first;
            var b = await second;
            Check(_assets.ActiveHandleCount == 2, "Expected two independent handles");
            Check(ReferenceEquals(a.Value, b.Value), "Concurrent loads did not share a resource");
            a.Dispose();
            a.Dispose();
            try { _ = a.Value; throw new Exception("Released handle still valid"); }
            catch (ObjectDisposedException) { }
            Check(_assets.ActiveHandleCount == 1, "Unexpected handle count after repeated release");
            var instance = b.Value.Instantiate<Node2D>();
            Check(instance.Position == new Vector2(13, 21), "Scene contents differ");
            instance.Free();
            b.Dispose();
            try { await _assets.LoadAsync<Texture2D>("marker"); throw new Exception("Wrong type accepted"); }
            catch (InvalidCastException) { }
            try { await _assets.LoadAsync<Resource>("unknown"); throw new Exception("Unknown address accepted"); }
            catch (KeyNotFoundException) { }
            try { await _assets.LoadAsync<Resource>("missing"); throw new Exception("Missing file accepted"); }
            catch (InvalidOperationException failure) when (failure.Message.Contains("Missing.tscn")) { }
            Check(_assets.ActiveHandleCount == 0, "A failed load retained a handle");
            using var reloaded = await _assets.LoadAsync<PackedScene>("marker");
            Check(reloaded.Value.CanInstantiate(), "Reload failed");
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
