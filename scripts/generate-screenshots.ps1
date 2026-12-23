$ErrorActionPreference = 'Stop'

$repo = Split-Path $PSScriptRoot -Parent
$proj = Join-Path $repo 'tools\DocScreenshots\EQLTracker.DocScreenshots.csproj'
$outDir = Join-Path $repo 'docs\images'

New-Item -ItemType Directory -Path $outDir -Force | Out-Null

Write-Host "Generating documentation screenshots from live WPF windows..." -ForegroundColor Cyan
dotnet run --project $proj -c Release -- $outDir
if ($LASTEXITCODE -ne 0) { throw "DocScreenshots failed (exit $LASTEXITCODE)" }

$expected = @(
    'hero-en.png',
    'hero-zh.png',
    'ui-annotated-en.png',
    'ui-annotated-zh.png',
    'track-and-filter-en.png',
    'track-and-filter-zh.png',
    'minimap-annotated-en.png',
    'minimap-annotated-zh.png',
    'themes-and-minibar-en.png',
    'themes-and-minibar-zh.png',
    'guide-annotated-en.png',
    'guide-annotated-zh.png',
    'settings-annotated-en.png',
    'settings-annotated-zh.png'
)

foreach ($file in $expected) {
    $path = Join-Path $outDir $file
    if (-not (Test-Path $path)) { throw "Missing generated screenshot: $path" }
    $bytes = (Get-Item $path).Length
    if ($bytes -lt 15000) { throw "Screenshot looks too small/empty ($bytes bytes): $path" }
    $kb = [Math]::Round($bytes / 1KB, 1)
    Write-Host "  OK  $file ($kb KB)" -ForegroundColor Green
}
