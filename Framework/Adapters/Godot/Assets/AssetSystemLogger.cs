using System;
using System.Diagnostics;
using Godot;

namespace GameFrameX.AssetSystem;

// Upstream formats DateTime.Now even for an injected logger. The LeanCLR
// minimal profile cannot initialize the Windows locale/time zone for it.
public interface ILogger
{
    void Log(string message);
    void Warning(string message);
    void Error(string message);
    void Exception(Exception exception);
}

public static class AssetSystemLogger
{
    public static ILogger Logger;

    [Conditional("DEBUG")]
    public static void Log(string info)
    {
        if (Logger != null) Logger.Log(info);
        else GD.Print($"[AssetSystem] {info}");
    }

    public static void Warning(string info)
    {
        if (Logger != null) Logger.Warning(info);
        else GD.PushWarning($"[AssetSystem] {info}");
    }

    public static void Error(string info)
    {
        if (Logger != null) Logger.Error(info);
        else GD.PushError($"[AssetSystem] {info}");
    }

    public static void Exception(Exception exception)
    {
        if (Logger != null) Logger.Exception(exception);
        else GD.PushError(exception.ToString());
    }
}
