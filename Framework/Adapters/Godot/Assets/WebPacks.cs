#nullable enable
using System;
using Godot;

namespace DDove.Assets;

// The mini-game owns transport and persistent files. Godot verifies the bytes in
// its own virtual filesystem against the selected pack manifest.
internal sealed class WebPacks
{
    private JavaScriptObject? _bridge;
    private bool _checked;

    public void Retain(string path)
    {
        if (!_checked)
        {
            if (OS.HasFeature("web") && FileAccess.FileExists("/tmp/ddove-packs.enabled"))
                _bridge = JavaScriptBridge.GetInterface("DDovePacks");
            _checked = true;
        }
        _bridge?.Call("retain", path);
    }

    // The loader releases its PackedScene handle immediately after instantiation.
    // Keep the underlying pack mounted while the instance can use its dependencies.
    public void RetainUntilExit(Node instance, string path)
    {
        if (_bridge == null || string.IsNullOrEmpty(path) || !instance.IsInsideTree()) return;
        void OnExit()
        {
            instance.TreeExiting -= OnExit;
            Release(path);
        }
        Retain(path);
        instance.TreeExiting += OnExit;
    }

    public void Release(string path) => _bridge?.Call("release", path);
    public void Trim() => _bridge?.Call("trim");

    public void Shutdown()
    {
        if (_bridge == null) return;
        string staged = _bridge.Call("shutdown").AsString();
        foreach (string hash in staged.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (hash.Length == 64 && hash.IsValidHexNumber())
                DirAccess.RemoveAbsolute("/tmp/ddove-" + hash + ".pck");
        _bridge.Dispose();
        _bridge = null;
    }

    public bool Prepare(string path)
    {
        if (_bridge == null) return true;
        string state = _bridge.Call("poll", path).AsString();
        if (state == "local") return true;
        // A newly urgent request must not block validation of both occupied slots.
        bool other = state == "pending";
        if (other)
        {
            path = _bridge.Call("next").AsString();
            if (string.IsNullOrEmpty(path)) return false;
            state = _bridge.Call("poll", path).AsString();
        }
        if (state.Length != 64 || !state.IsValidHexNumber())
            throw new InvalidOperationException($"Pack unavailable: {state}");

        string file = "/tmp/ddove-" + state + ".pck";
        if (FileAccess.GetSha256(file) != state)
        {
            DirAccess.RemoveAbsolute(file);
            _bridge.Call("reject", path);
            return false;
        }
        if (!ProjectSettings.LoadResourcePack(file, false))
        {
            DirAccess.RemoveAbsolute(file);
            _bridge.Call("mountFailed", path);
            if (other) return false;
            throw new InvalidOperationException($"Cannot mount {file}");
        }
        _bridge.Call("accept", path);
        GD.Print($"DDOVE_PACK_MOUNTED {state}");
        return !other;
    }
}
