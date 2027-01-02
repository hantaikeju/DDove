# Apply to this PowerShell process and its children only.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$config = Join-Path $PSScriptRoot 'Local\paths.json'
$tool = Join-Path $root 'Tools\tool_paths.py'
$python = $null
if (Test-Path -LiteralPath $config -PathType Leaf) {
    $python = (Get-Content -Raw -Encoding UTF8 -LiteralPath $config | ConvertFrom-Json).python
}
if ($python) {
    if (![System.IO.Path]::IsPathRooted($python)) {
        $python = Join-Path $root $python
    }
    if ([System.IO.Path]::GetFileName($python) -ne 'python.exe' -or !(Test-Path -LiteralPath $python -PathType Leaf)) {
        throw "Invalid python.exe in $config"
    }
    $result = & $python $tool json
} else {
    $result = & py.exe -3 $tool json
}
if ($LASTEXITCODE -ne 0) { throw "Check $config" }
$settings = $result | ConvertFrom-Json
$env:PATH = $settings.PATH
$env:DDOVE_PYTHON = $settings.DDOVE_PYTHON
Set-Alias -Name python3 -Value $env:DDOVE_PYTHON -Scope Global
Write-Host "DDove  |  $config"
