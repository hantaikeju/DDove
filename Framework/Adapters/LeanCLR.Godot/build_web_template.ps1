# Rebuild an already prepared M3 Wasm32 staging tree. Never patch the engine submodule.
param([int]$Jobs = 8)
$ErrorActionPreference = "Stop"
$root = (Resolve-Path "$PSScriptRoot/../../..").Path
Push-Location -LiteralPath $root
try {
    $stage = "Output/MiniGameProbe/stage"
    $source = "$stage/extern/godot"
    $patch = "Framework/Adapters/LeanCLR.Godot/web-unmount.patch"
    if (!(Test-Path "$stage/build/m3/runtime/libleanclr-godot-calli.a") -or
        !(Test-Path "$source/modules/mono/leanclr_backend.cpp")) {
        throw "Prepare the LeanCLR Web M3 runtime and Godot Web staging tree first."
    }
    git apply --reverse --check "--directory=$source" $patch 2>$null
    if ($LASTEXITCODE) {
        git apply "--directory=$source" $patch
        if ($LASTEXITCODE) { throw "Review DDove pack patch against the staged engine." }
    }
    & ./Environment/Activate.ps1
    $env:EMSDK_QUIET = "1"
    & ./.local/tools/emsdk-6.0.12/emsdk_env.ps1
    $env:PYTHONPATH = (Resolve-Path .local/scons).Path
    $env:LEANCLR_GODOT_RUNTIME = (Resolve-Path "$stage/build/m3/runtime").Path
    $env:LEANCLR_GODOT_SOURCE = (Resolve-Path Engine/LeanCLR).Path
    py -3 -m SCons -C $source platform=web target=template_release arch=wasm32 module_mono_enabled=yes `
        modules_enabled_by_default=no module_gdscript_enabled=yes module_freetype_enabled=yes `
        module_svg_enabled=yes module_webp_enabled=yes module_text_server_fb_enabled=yes `
        module_godot_physics_2d_enabled=yes threads=no dlink_enabled=no initial_memory=128 `
        debug_symbols=no optimize=none lto=none extra_suffix=leanclr_m3 "-j$Jobs"
    if ($LASTEXITCODE) { throw "Web template build failed." }
} finally {
    Pop-Location
}
