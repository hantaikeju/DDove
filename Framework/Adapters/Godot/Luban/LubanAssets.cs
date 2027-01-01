#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using DDove.Assets;
using Godot;
using Luban;

namespace DDove.Configuration;

public static class LubanAssets
{
    public const string Address = "cfg.tables";
    public const string Path = "res://Assets/Config/Tables.tres";

    public static async Task<T> LoadTablesAsync<T>(this LocalAssets assets,
        Func<Func<string, ByteBuf>, T> create, string address = Address)
    {
        using var lease = await assets.LoadAsync<Resource>(address);
        return TableReader.Read(create, name =>
        {
            using var key = new StringName("luban_" + name);
            if (!lease.Value.HasMeta(key))
                throw new InvalidDataException($"Missing Luban table '{name}' in '{address}'");
            using var data = lease.Value.GetMeta(key);
            if (data.VariantType != Variant.Type.PackedByteArray)
                throw new InvalidDataException($"Invalid Luban table '{name}' in '{address}'");
            return data.AsByteArray();
        });
    }
}
