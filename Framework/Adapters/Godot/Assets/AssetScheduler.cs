#nullable enable
using System;
using System.Collections.Generic;
using Godot;

namespace DDove.Assets;

public enum AssetPriority { Background, Normal, Urgent }
public enum AssetPhase { Startup, Transition, Gameplay, Combat }

// GameFrameX owns shared providers and handles. Schedule the one physical read per provider.
internal sealed class AssetScheduler
{
    internal interface IRead
    {
        string Path { get; }
        bool IsDone { get; }
        bool StartRead();
    }

    private readonly Dictionary<string, string> _paths = new();
    private readonly Dictionary<string, Interest> _waiting = new();
    private readonly List<IRead> _queue = new();
    private readonly List<IRead> _running = new();
    private readonly Dictionary<string, Texture2D> _textures = new();
    private readonly HashSet<string> _idle = new();
    private readonly HashSet<string> _queued = new();
    private readonly Queue<string> _recheck = new();
    private sealed class Interest
    {
        internal int Count;
        internal AssetPriority Priority;
    }

    internal readonly WebPacks Packs = new();
    internal readonly WindowsPacks? LocalPacks = WindowsPacks.Open();
    internal AssetPhase Phase = AssetPhase.Gameplay;
    internal int Starts;
    internal int BudgetMs => Phase switch
    {
        AssetPhase.Startup => 10,
        AssetPhase.Transition => 8,
        AssetPhase.Combat => 1,
        _ => 2
    };

    internal void Register(string address, string path) => _paths.Add(address, path);

    internal void Request(string address, AssetPriority priority)
    {
        var path = _paths[address];
        _idle.Remove(path);
        if (!_waiting.TryGetValue(path, out var item))
            _waiting.Add(path, item = new Interest());
        item.Count++;
        if (priority > item.Priority) item.Priority = priority;
    }

    internal void Finish(string address)
    {
        var path = _paths[address];
        if (--_waiting[path].Count == 0) _waiting.Remove(path);
    }

    internal void Enqueue(IRead read) => _queue.Add(read);

    // LeanCLR may keep the managed wrapper (and therefore its native reference)
    // alive well beyond the last provider. Only own textures we loaded on a cache miss.
    internal void Own(string path, Texture2D texture) => _textures[path] = texture;

    internal void ProviderReleased(string path)
    {
        if (!_textures.ContainsKey(path) || !_idle.Add(path)) return;
        if (!TryRelease(path) && _queued.Add(path)) _recheck.Enqueue(path);
    }

    private bool TryRelease(string path)
    {
        if (!_idle.Contains(path)) return true;
        var texture = _textures[path];
        if (GodotObject.IsInstanceValid(texture))
        {
            // A native view, material or scene still owns another reference.
            if (texture.GetReferenceCount() != 1) return false;
            texture.Dispose();
        }
        _textures.Remove(path);
        _idle.Remove(path);
        return true;
    }

    private AssetPriority Priority(IRead read) =>
        _waiting.TryGetValue(read.Path, out var item) ? item.Priority : AssetPriority.Normal;

    internal void Pump()
    {
        for (int i = Math.Min(4, _recheck.Count); i > 0; i--)
        {
            var path = _recheck.Dequeue();
            if (!TryRelease(path)) _recheck.Enqueue(path);
            else _queued.Remove(path);
        }
        if (_queue.Count == 0 && _running.Count == 0) return;
        for (int i = _running.Count - 1; i >= 0; i--)
            if (_running[i].IsDone) _running.RemoveAt(i);

        ulong start = Time.GetTicksUsec();
        ulong budget = (ulong)BudgetMs * 1000;
        // Skip requests waiting for a pack until the next frame. Preserve FIFO within a priority.
        int remaining = _queue.Count;
        for (int n = 0; n < 4 && _running.Count < 4 && remaining > 0; n++)
        {
            if (n > 0 && Time.GetTicksUsec() - start >= budget) break;
            int best = 0;
            for (int i = best + 1; i < remaining; i++)
                if (Priority(_queue[i]) > Priority(_queue[best])) best = i;
            var job = _queue[best];
            bool background = Priority(job) == AssetPriority.Background;
            if (background && (_running.Count != 0 || n != 0)) break;
            _queue.RemoveAt(best);
            remaining--;
            if (job.IsDone) continue;
            if (!job.StartRead())
            {
                _queue.Add(job);
                if (background) break;
                continue;
            }
            Starts++;
            if (!job.IsDone) _running.Add(job);
            if (background) break;
        }
    }

    internal void Clear()
    {
        foreach (string path in new List<string>(_textures.Keys))
        {
            _idle.Add(path);
            TryRelease(path);
        }
        _textures.Clear();
        _idle.Clear();
        _queued.Clear();
        _recheck.Clear();
        _queue.Clear();
        _running.Clear();
    }
}
