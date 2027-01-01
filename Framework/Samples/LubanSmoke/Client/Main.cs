#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using DDove.Assets;
using DDove.Configuration;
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
            _assets = new LocalAssets("LubanSmoke", new Dictionary<string, string>
            {
                [LubanAssets.Address] = LubanAssets.Path
            });
            try
            {
                await _assets.LoadTablesAsync(read => read("missing"));
                throw new Exception("Missing table accepted");
            }
            catch (InvalidDataException) { }
            if (_assets.ActiveHandleCount != 0) throw new Exception("Failed read leaked a handle");
            var tables = await _assets.LoadTablesAsync(read => new cfg.Tables(read));
            var marker = tables.TbMarker.Get(7);
            if (marker.Label != "山岚" || marker.Serial != 9007199254740991L || _assets.ActiveHandleCount != 0)
                throw new Exception("Table value or handle count mismatch");
            GD.Print("DDOVE_LUBAN_OK");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}
