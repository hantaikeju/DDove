using System;
using System.IO;
using DDove.Configuration;

byte[] Read(string name) => File.ReadAllBytes(Path.Combine(args[0], name + ".bytes"));
var tables = TableReader.Read(load => new cfg.Tables(load), Read);
var marker = tables.TbMarker.Get(7);
if (marker.ServerNote != "SERVER_ONLY_MARKER" || marker.Serial != 9007199254740991L)
    throw new Exception("Server table did not round-trip");

try
{
    TableReader.Read(load => new cfg.Tables(load), name => [.. Read(name), 0]);
    throw new Exception("Trailing bytes accepted");
}
catch (InvalidDataException) { }
Console.WriteLine("DDOVE_LUBAN_SERVER_OK");
