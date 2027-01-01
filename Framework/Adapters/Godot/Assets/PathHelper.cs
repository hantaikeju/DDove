using Godot;

namespace GameFrameX.Runtime;

// Only the two paths referenced by upstream GodotAssetPath. Keep PCK paths virtual.
internal static class PathHelper
{
    public static string GetPersistentDataPath() => ProjectSettings.GlobalizePath("user://");
    public static string GetStreamingAssetsPath() => "res://streaming_assets";
}
