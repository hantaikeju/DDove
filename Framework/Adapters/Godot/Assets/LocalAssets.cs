#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GameFrameX.AssetSystem;
using Godot;

namespace DDove.Assets;

/// <summary>One main-thread owner per game. Prefer Attach for automatic lifecycle management.</summary>
public sealed partial class LocalAssets : IDisposable
{
    private readonly HashSet<TaskCompletionSource<bool>> _pending = new();
    private readonly HashSet<AssetHandle> _handles = new();
    private readonly AssetScheduler _scheduler = new();
    private readonly ResourcePackage _package;
    private readonly Task _ready;
    private bool _ticking;
    private bool _disposed;

    public AssetPhase Phase { get => _scheduler.Phase; set => _scheduler.Phase = value; }
    public int FrameBudgetMs => _scheduler.BudgetMs;
    public int ReadCount => _scheduler.Starts;
    public int ActiveHandleCount => _handles.Count;

    /// <summary>Drop idle mini-game data packs. Active handles and open files remain valid.</summary>
    public void TrimUnusedPacks() => _scheduler.Packs.Trim();

    public LocalAssets(string name, IReadOnlyDictionary<string, string> entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (AssetSystem.Initialized) throw new InvalidOperationException("AssetSystem already has an owner.");
        var fs = ProjectFileSystem.Configure(name, entries, _scheduler);
        AssetSystem.SetAutoCreateDriver(false);
        try
        {
            AssetSystem.Initialize();
            _package = AssetSystem.CreatePackage(name);
            _ready = InitializeAsync(fs);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private async Task InitializeAsync(FileSystemParameters fs)
    {
        InitializeParameters parameters = OS.HasFeature("web")
            ? new WebPlayModeParameters { WebFileSystemParameters = fs }
            : new OfflinePlayModeParameters { BuildinFileSystemParameters = fs };
        var init = _package.InitializeAsync(parameters);
        await UntilDone(done => init.Completed += _ => done());
        if (init.Status != EOperationStatus.Succeed) throw new InvalidOperationException(init.Error);
        var manifest = _package.RequestLocalManifestAsync("local");
        await UntilDone(done => manifest.Completed += _ => done());
        if (manifest.Status != EOperationStatus.Succeed) throw new InvalidOperationException(manifest.Error);
    }

    // Use the upstream completion events. Task.WaitAsync(CancellationToken) crashes
    // the pinned LeanCLR player during shutdown even in an isolated task test.
    private Task UntilDone(Action<Action> subscribe)
    {
        var source = new TaskCompletionSource<bool>();
        _pending.Add(source);
        subscribe(() =>
        {
            _pending.Remove(source);
            source.TrySetResult(true);
        });
        return source.Task;
    }

    public void Tick()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_ticking) throw new InvalidOperationException("Recursive AssetSystem tick.");
        _ticking = true;
        try
        {
            _scheduler.Pump();
            if (!_disposed) AssetSystem.Tick();
        }
        finally
        {
            _ticking = false;
            if (_disposed) Shutdown();
        }
    }

    public Task<AssetLease<T>> LoadAsync<T>(string address) where T : Resource =>
        LoadAsync<T>(address, AssetPriority.Normal);

    public async Task<AssetLease<T>> LoadAsync<T>(string address, AssetPriority priority) where T : Resource
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _ready;
        if (_disposed) throw new OperationCanceledException();
        if (!_package.CheckLocationValid(address)) throw new KeyNotFoundException(address);

        // All consumers share one upstream provider regardless of requested CLR type.
        var handle = _package.LoadAssetAsync<Resource>(address);
        _handles.Add(handle);
        _scheduler.Request(address, priority);
        try
        {
            _scheduler.Packs.Retain(handle.GetAssetInfo().AssetPath);
            await UntilDone(done => handle.Completed += _ => done());
            if (_disposed) throw new OperationCanceledException();
            if (handle.Status != EOperationStatus.Succeed)
                throw new InvalidOperationException($"{address}: {handle.LastError}");
            if (handle.AssetObject is not T)
                throw new InvalidCastException($"{address}: expected {typeof(T).Name}, got {handle.AssetObject?.GetType().Name}");
            return new AssetLease<T>(this, handle);
        }
        catch
        {
            Release(handle);
            throw;
        }
        finally { _scheduler.Finish(address); }
    }

    internal void Release(AssetHandle handle)
    {
        if (!_handles.Remove(handle)) return;
        var info = handle.GetAssetInfo();
        string path = info.AssetPath;
        var provider = handle.Provider;
        handle.Release();
        if (!_disposed) _package.TryUnloadUnusedAsset(info);
        if (provider.IsDestroyed) _scheduler.ProviderReleased(path);
        _scheduler.Packs.Release(path);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DetachNodes();
        if (!_ticking) Shutdown();
    }

    private void Shutdown()
    {
        foreach (var source in _pending) source.TrySetCanceled();
        _pending.Clear();
        foreach (var handle in _handles) handle.Release();
        _handles.Clear();
        AssetSystem.OnApplicationQuit();
        _scheduler.Clear();
        _scheduler.Packs.Shutdown();
        AssetSystem.SetAutoCreateDriver(true);
    }
}

public sealed class AssetLease<T> : IDisposable where T : Resource
{
    private readonly LocalAssets _owner;
    private readonly AssetHandle _handle;

    internal AssetLease(LocalAssets owner, AssetHandle handle) => (_owner, _handle) = (owner, handle);

    public T Value => _handle.IsValid ? (T)_handle.AssetObject : throw new ObjectDisposedException(nameof(AssetLease<T>));

    public void Dispose() => _owner.Release(_handle);
}
