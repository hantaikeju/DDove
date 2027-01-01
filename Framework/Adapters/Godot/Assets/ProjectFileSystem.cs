#nullable enable
using System;
using System.Collections.Generic;
using GameFrameX.AssetSystem;
using Godot;

namespace DDove.Assets;

// OfflinePlayMode supplies the package and providers. Godot owns import remaps,
// nested dependencies and mounted packs. No copy of the source files is needed.
internal sealed class ProjectFileSystem : DefaultEditorFileSystem
{
    private PackageManifest _manifest = null!;

    internal static FileSystemParameters Configure(string name, IReadOnlyDictionary<string, string> entries)
    {
        var manifest = new PackageManifest
        {
            PackageName = name, PackageVersion = "local", BuildPipeline = "Godot",
            EnableAddressable = true, OutputNameStyle = 1,
            AssetDic = new(), AssetPathMapping1 = new(), AssetPathMapping2 = new(),
            BundleDic1 = new(), BundleDic2 = new(), BundleDic3 = new()
        };
        foreach (var (address, path) in entries)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(address);
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("res://", StringComparison.Ordinal)
                || path.Contains('\\') || Array.Exists(path[6..].Split('/'), part => part is "" or "." or ".."))
                throw new ArgumentException($"Invalid res:// path for {address}: {path}");

            // One logical bundle per path. FileHash is only the local bundle identity.
            int id = manifest.BundleList.Count;
            var bundle = new PackageBundle
            {
                BundleName = $"{id}.bundle", FileHash = path, Tags = [], DependIDs = []
            };
            bundle.ParseBundle(manifest);
            manifest.BundleList.Add(bundle);
            manifest.BundleDic1.Add(bundle.BundleName, bundle);
            manifest.BundleDic2.Add(bundle.FileName, bundle);
            manifest.BundleDic3.Add(bundle.BundleGUID, bundle);
            var asset = new PackageAsset { Address = address, AssetPath = path, AssetTags = [], BundleID = id };
            manifest.AssetList.Add(asset);
            manifest.AssetDic.Add(path, asset);
            manifest.AssetPathMapping1.Add(address, path);
        }
        var parameters = new FileSystemParameters(typeof(ProjectFileSystem).AssemblyQualifiedName, "res://");
        parameters.AddParameter(nameof(PackageManifest), manifest);
        return parameters;
    }

    public override void SetParameter(string name, object value)
    {
        if (name == nameof(PackageManifest)) _manifest = (PackageManifest)value;
        else base.SetParameter(name, value);
    }

    public override FSLoadPackageManifestOperation LoadLocalPackageManifestAsync(string packageVersion, int timeout)
    {
        var op = new LocalManifest(_manifest);
        OperationSystem.StartOperation(PackageName, op);
        return op;
    }

    public override FSLoadBundleOperation LoadBundleFile(PackageBundle bundle)
    {
        var op = new ThreadedBundle(bundle.BundleGUID);
        OperationSystem.StartOperation(PackageName, op);
        return op;
    }

    private sealed class LocalManifest(PackageManifest manifest) : FSLoadPackageManifestOperation
    {
        public override void InternalOnStart()
        {
            Manifest = manifest;
            Status = EOperationStatus.Succeed;
        }

        public override void InternalOnUpdate() { }
    }

    private sealed class ThreadedBundle(string path) : FSLoadBundleOperation
    {
        // Retain the resource so the upstream BundleFile resolves a cache hit.
        private Resource? _resource;
        private bool _pending;

        public override void InternalOnStart()
        {
            if (!ResourceLoader.Exists(path))
            {
                Fail("Resource not found");
                return;
            }
            var error = ResourceLoader.LoadThreadedRequest(path);
            if (error == Godot.Error.Ok) _pending = true;
            else Fail(error.ToString());
        }

        public override void InternalOnUpdate()
        {
            var state = ResourceLoader.LoadThreadedGetStatus(path);
            if (state == ResourceLoader.ThreadLoadStatus.InProgress) return;
            _pending = false;
            if (state != ResourceLoader.ThreadLoadStatus.InvalidResource)
                _resource = ResourceLoader.LoadThreadedGet(path);
            if (_resource == null)
            {
                Fail(state.ToString());
                return;
            }
            Result = new BundleFile(path);
            DownloadProgress = 1;
            Status = EOperationStatus.Succeed;
        }

        private void Fail(string reason)
        {
            Error = $"Load failed: {path} ({reason})";
            Status = EOperationStatus.Failed;
        }

        internal override void InternalOnAbort() => AbortDownloadOperation();

        public override void AbortDownloadOperation()
        {
            // Godot pairs each accepted request with Get. Shutdown can wait here.
            if (_pending) ResourceLoader.LoadThreadedGet(path);
            _pending = false;
        }
    }
}
