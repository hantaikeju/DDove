namespace GameFrameX.AssetSystem;

// Scoped to the vendored GameFrameX sources compiled into DDove.Assets.
// The x86 CoreLib used on Wasm calls Win32 performance counters even on Web.
internal sealed class Stopwatch
{
    private readonly System.Diagnostics.Stopwatch _native;
    private readonly ulong _startUsec;

    private Stopwatch()
    {
        if (Godot.OS.HasFeature("web"))
            _startUsec = Godot.Time.GetTicksUsec();
        else
            _native = System.Diagnostics.Stopwatch.StartNew();
    }

    public static Stopwatch StartNew() => new();

    public System.TimeSpan Elapsed => _native != null
        ? _native.Elapsed
        : System.TimeSpan.FromTicks((long)(Godot.Time.GetTicksUsec() - _startUsec) * 10);

    public long ElapsedMilliseconds => _native != null
        ? _native.ElapsedMilliseconds
        : (long)((Godot.Time.GetTicksUsec() - _startUsec) / 1000);
}
