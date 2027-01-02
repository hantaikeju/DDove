#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace DDove.Assets;

public sealed partial class LocalAssets
{
    private Node? _host;
    private SceneTree? _tree;
    private readonly Dictionary<Node, TextureBinding> _textures = new();

    /// <summary>Call once on the main thread from a persistent node already in the tree.</summary>
    public static LocalAssets Attach(Node host, string name, IReadOnlyDictionary<string, string> entries)
    {
        if (!Live(host)) throw new ArgumentException("Asset host must be in the tree", nameof(host));
        var assets = new LocalAssets(name, entries);
        try
        {
            assets._host = host;
            assets._tree = host.GetTree();
            assets._tree.ProcessFrame += assets.Tick;
            host.TreeExiting += assets.Dispose;
            return assets;
        }
        catch
        {
            assets.Dispose();
            throw;
        }
    }

    private static bool Live(Node node) =>
        GodotObject.IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    private void DetachNodes()
    {
        if (_tree != null && GodotObject.IsInstanceValid(_tree)) _tree.ProcessFrame -= Tick;
        if (_host != null && GodotObject.IsInstanceValid(_host)) _host.TreeExiting -= Dispose;
        _host = null;
        _tree = null;
        foreach (var binding in new List<TextureBinding>(_textures.Values)) binding.Clear();
    }

    /// <summary>Latest request wins. Pass null to clear. False means the request became obsolete.</summary>
    public Task<bool> SetTextureAsync(TextureRect view, string? address) =>
        SetTextureCore(view, address, AssetPriority.Normal);

    public Task<bool> SetTextureAsync(TextureRect view, string? address, AssetPriority priority) =>
        SetTextureCore(view, address, priority);

    public Task<bool> SetTextureAsync(Sprite2D view, string? address) =>
        SetTextureCore(view, address, AssetPriority.Normal);

    public Task<bool> SetTextureAsync(Sprite2D view, string? address, AssetPriority priority) =>
        SetTextureCore(view, address, priority);

    private Task<bool> SetTextureCore(Node view, string? address, AssetPriority priority)
    {
        if (_disposed || !Live(view)) return Task.FromResult(false);
        _textures.TryGetValue(view, out var binding);
        if (address == null)
        {
            binding?.Clear();
            return Task.FromResult(true);
        }
        if (binding == null)
        {
            binding = new TextureBinding(this, view);
            _textures.Add(view, binding);
            view.TreeExiting += binding.Clear;
        }
        return binding.Apply(address, priority);
    }

    private sealed class TextureBinding(LocalAssets assets, Node view)
    {
        private AssetLease<Texture2D>? _current;
        private long _request;

        private Texture2D? Texture
        {
            get => view is TextureRect rect ? rect.Texture : ((Sprite2D)view).Texture;
            set
            {
                if (view is TextureRect rect) rect.Texture = value;
                else ((Sprite2D)view).Texture = value;
            }
        }

        public async Task<bool> Apply(string address, AssetPriority priority)
        {
            long request = ++_request;
            AssetLease<Texture2D>? next = null;
            try
            {
                next = await assets.LoadAsync<Texture2D>(address, priority);
                if (request != _request || !Live(view)) return false;
                // Sprite2D can emit TextureChanged synchronously and exit the tree in a listener.
                var previous = _current;
                _current = next;
                next = null;
                try { Texture = _current.Value; }
                finally { previous?.Dispose(); }
                return request == _request && Live(view);
            }
            catch (Exception) when (request != _request || !Live(view))
            {
                return false;
            }
            finally
            {
                next?.Dispose();
                if (request == _request && _current == null) Clear();
            }
        }

        public void Clear()
        {
            ++_request;
            assets._textures.Remove(view);
            var current = _current;
            _current = null;
            try
            {
                if (!GodotObject.IsInstanceValid(view)) return;
                view.TreeExiting -= Clear;
                if (current != null && Texture == current.Value) Texture = null;
            }
            finally { current?.Dispose(); }
        }
    }

    /// <summary>Returns the attached instance, or null if the parent left during loading.</summary>
    public Task<Node?> InstantiateAsync(Node parent, string address) =>
        InstantiateAsync(parent, address, AssetPriority.Normal);

    public async Task<Node?> InstantiateAsync(Node parent, string address, AssetPriority priority)
    {
        if (_disposed || !Live(parent)) return null;
        bool exited = false;
        void OnExit() => exited = true;
        parent.TreeExiting += OnExit;
        try
        {
            using var scene = await LoadAsync<PackedScene>(address, priority);
            if (exited || !Live(parent)) return null;
            var instance = scene.Value.Instantiate();
            parent.AddChild(instance);
            if (!GodotObject.IsInstanceValid(instance) || !Live(instance)) return null;
            _scheduler.Packs.RetainUntilExit(instance, scene.Value.ResourcePath);
            return instance;
        }
        catch (Exception) when (exited || _disposed || !Live(parent))
        {
            return null;
        }
        finally
        {
            if (GodotObject.IsInstanceValid(parent)) parent.TreeExiting -= OnExit;
        }
    }
}
