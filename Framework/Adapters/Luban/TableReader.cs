#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Luban;

namespace DDove.Configuration;

public static class TableReader
{
    // Luban constructs all tables and resolves references before returning.
    public static T Read<T>(Func<Func<string, ByteBuf>, T> create, Func<string, byte[]> read)
    {
        var buffers = new Dictionary<string, ByteBuf>();
        var tables = create(name =>
        {
            var data = read(name);
            if (data == null || data.Length == 0)
                throw new InvalidDataException($"Empty Luban table: {name}");
            var buffer = new ByteBuf(data);
            buffers.Add(name, buffer);
            return buffer;
        });
        foreach (var (name, buffer) in buffers)
            if (buffer.Size != 0)
                throw new InvalidDataException($"Luban table '{name}' has {buffer.Size} unread bytes. Regenerate code and data together.");
        return tables;
    }
}
