param(
    [string]$Baseline = 'origin/main',
    [int[]]$Sizes = @(200, 1000, 5000),
    [int]$Rounds = 2,
    [string]$Dotnet = $(if (Get-Command dotnet -ErrorAction SilentlyContinue) { 'dotnet' } else { "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" }),
    [switch]$NoBuild,
    [switch]$BuildOnly
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path $root 'artifacts/history-bench'
$bench = Join-Path $root 'bench/Navi.Core.Bench/Navi.Core.Bench.csproj'
$env:DOTNET_ROOT = Split-Path (Get-Command $Dotnet).Source
$culture = [Globalization.CultureInfo]::InvariantCulture

function Build-Bench([string]$Name, [string]$Core) {
    & $Dotnet publish $bench -c Release -r win-x64 --self-contained false -v q "-p:NaviCoreProject=$Core" --artifacts-path (Join-Path $out "build-$Name") -o (Join-Path $out $Name)
    if ($LASTEXITCODE -ne 0) { throw "Could not build $Name" }
}

if (-not $NoBuild) {
    $old = Join-Path $out 'source'
    if (Test-Path $old) { Remove-Item $old -Recurse -Force }
    New-Item $old -ItemType Directory -Force | Out-Null
    $archive = Join-Path $out 'source.tar'
    git -C (Split-Path $root) archive --format=tar -o $archive "${Baseline}:windows" Navi.Core Directory.Build.props global.json
    if ($LASTEXITCODE -ne 0) { throw "Could not read $Baseline" }
    & "$env:SystemRoot\System32\tar.exe" -xf $archive -C $old
    if ($LASTEXITCODE -ne 0) { throw 'Could not unpack the baseline' }
    Build-Bench 'before' (Join-Path $old 'Navi.Core/Navi.Core.csproj')
    Build-Bench 'after' (Join-Path $root 'Navi.Core/Navi.Core.csproj')
}

if ($BuildOnly) { return }

$runs = @{ before = @(); after = @() }
foreach ($size in $Sizes) {
    foreach ($round in 1..$Rounds) {
        foreach ($name in 'before', 'after') {
            $json = Join-Path $out "$name-$size-$round.json"
            & (Join-Path $out "$name/Navi.Core.Bench.exe") --sizes $size --json $json | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "$name failed at $size items" }
            $rows = Get-Content $json -Raw -Encoding utf8 | ConvertFrom-Json
            $runs[$name] += $rows
        }
    }
}

function Get-Middle($Values) {
    $sorted = @($Values | Sort-Object)
    if ($sorted.Count % 2) { return $sorted[($sorted.Count - 1) / 2] }
    ($sorted[$sorted.Count / 2 - 1] + $sorted[$sorted.Count / 2]) / 2
}

'| Items | Scenario | Before | After | Less time | Fastest before | Fastest after | Less time |'
'|---:|---|---:|---:|---:|---:|---:|---:|'
foreach ($group in $runs.before | Group-Object Items, Scenario) {
    $first = $group.Group[0]
    $after = @($runs.after | Where-Object { $_.Items -eq $first.Items -and $_.Scenario -eq $first.Scenario })
    $b = Get-Middle $group.Group.Median
    $a = Get-Middle $after.Median
    $bMin = ($group.Group.Min | Measure-Object -Minimum).Minimum
    $aMin = ($after.Min | Measure-Object -Minimum).Minimum
    [string]::Format($culture, '| {0} | {1} | {2:0.000} ms | {3:0.000} ms | {4:0.0}% | {5:0.000} ms | {6:0.000} ms | {7:0.0}% |',
        $first.Items, $first.Scenario, $b, $a, (100 * (1 - $a / $b)), $bMin, $aMin, (100 * (1 - $aMin / $bMin)))
}
