// LeanAOT scans these call sites for the three unmanaged collector callbacks
// in Godot 4.8 ManagedCallbacks.ScriptManagerBridge_UpdateScriptTrampolines.
using System;
using Godot.NativeInterop;

public static unsafe class TrampolineSignatures
{
    public static void Method(IntPtr fn, IntPtr script, godot_string_name* key, int argc, void* ptr, godot_bool isStatic)
        => ((delegate* unmanaged<IntPtr, godot_string_name*, int, void*, godot_bool, void>)fn)(script, key, argc, ptr, isStatic);

    public static void Property(IntPtr fn, IntPtr script, godot_string_name* key, void* get, void* set)
        => ((delegate* unmanaged<IntPtr, godot_string_name*, void*, void*, void>)fn)(script, key, get, set);

    public static void Signal(IntPtr fn, IntPtr script, godot_string_name* key, int argc, void* ptr)
        => ((delegate* unmanaged<IntPtr, godot_string_name*, int, void*, void>)fn)(script, key, argc, ptr);
}
