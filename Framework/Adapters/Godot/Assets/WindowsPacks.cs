#nullable enable
using System;
using System.Collections.Generic;
using Godot;

namespace DDove.Assets;

// Optional, offline Windows packs. The index is embedded in the startup PCK.
// Native Godot mounts stay in the process until exit. No Web unmount bridge here.
internal sealed class WindowsPacks
{
    private const string Index = "res://.leanclr/packs.list";
    private readonly Dictionary<string, string> _routes = new();
    private readonly HashSet<string> _mounted = new();

    public static WindowsPacks? Open()
    {
        if (!OS.HasFeature("windows") || !OS.HasFeature("leanclr") || !FileAccess.FileExists(Index))
            return null;
        var packs = new WindowsPacks();
        foreach (var row in FileAccess.GetFileAsString(Index).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (row.Length <= 71 || row[64] != ' ' || !row[..64].IsValidHexNumber() ||
                !row[65..].StartsWith("res://", StringComparison.Ordinal))
                throw new InvalidOperationException("Invalid local PCK index");
            packs._routes.Add(row[65..].TrimEnd('\r'), row[..64]);
        }
        return packs;
    }

    public void Prepare(string path)
    {
        if (!_routes.TryGetValue(path, out string? hash) || _mounted.Contains(hash)) return;
        string file = OS.GetExecutablePath().GetBaseDir().PathJoin("Packs/" + hash + ".pck");
        if (!FileAccess.FileExists(file) || FileAccess.GetSha256(file) != hash ||
            !ProjectSettings.LoadResourcePack(file, false))
            throw new InvalidOperationException($"Missing or invalid local PCK: {file}");
        _mounted.Add(hash);
        GD.Print($"DDOVE_LOCAL_PACK_MOUNTED {hash}");
    }
}
