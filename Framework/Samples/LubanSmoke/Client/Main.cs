#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using DDove.Assets;
using DDove.Configuration;
using Godot;

public partial class Main : Node
{
    public override async void _Ready()
    {
        try
        {
            var assets = LocalAssets.Attach(this, "LubanSmoke", new Dictionary<string, string>
            {
                [LubanAssets.Address] = LubanAssets.Path
            });
            try
            {
                await assets.LoadTablesAsync(read => read("missing"));
                throw new Exception("Missing table accepted");
            }
            catch (InvalidDataException) { }
            if (assets.ActiveHandleCount != 0) throw new Exception("Failed read leaked a handle");
            var tables = await assets.LoadTablesAsync(read => new cfg.Tables(read));
            var marker = tables.TbMarker.Get(7);
            if (marker.Label != "山岚" || marker.Serial != 9007199254740991L || assets.ActiveHandleCount != 0)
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
