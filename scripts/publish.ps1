param(
    [string]$Version = '',
    [string]$OutputDir = 'dist',
    [switch]$SkipTests,
    [switch]$SkipSmokeTest
)

$ErrorActionPreference = 'Stop'

$repo = Split-Path $PSScriptRoot -Parent
$sln = Join-Path $repo 'EQL_Tracker.sln'
$appProj = Join-Path $repo 'src\EQLTracker.App\EQLTracker.App.csproj'
$propsPath = Join-Path $repo 'Directory.Build.props'
$manualScript = Join-Path $PSScriptRoot 'build-manuals.ps1'

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$propsXml = Get-Content -LiteralPath $propsPath -Encoding UTF8
    $Version = $propsXml.Project.PropertyGroup.Version.Trim()
}
$Version = $Version.TrimStart('v', 'V')
if ([string]::IsNullOrWhiteSpace($Version)) {
    throw "Could not resolve version from Directory.Build.props or -Version parameter."
}

$distDir = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $repo $OutputDir }
$packageName = "EQL_Tracker-v$Version-win-x64"
$stageDir = Join-Path $distDir $packageName
$zipPath = Join-Path $distDir "$packageName.zip"

if (-not $SkipTests) {
    Write-Host "Running unit tests..." -ForegroundColor Cyan
    dotnet test $sln -c Release
    if ($LASTEXITCODE -ne 0) { throw "dotnet test failed (exit $LASTEXITCODE)" }
}

if (Test-Path -LiteralPath $distDir) {
    Remove-Item -LiteralPath $distDir -Recurse -Force
}
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

Write-Host "Publishing self-contained single-file EQL_Tracker.exe (v$Version)..." -ForegroundColor Cyan
dotnet publish $appProj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:Version=$Version `
    -o $stageDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)" }

$exePath = Join-Path $stageDir 'EQL_Tracker.exe'
if (-not (Test-Path -LiteralPath $exePath)) { throw "Expected $exePath was not produced." }

if (-not $SkipSmokeTest) {
    Write-Host "Running published --smoke-test..." -ForegroundColor Cyan
    & $exePath --smoke-test
    if ($LASTEXITCODE -ne 0) { throw "Published executable --smoke-test failed (exit $LASTEXITCODE)" }
}

Write-Host "Building offline HTML manuals..." -ForegroundColor Cyan
& $manualScript -RepoRoot $repo -OutputDir $stageDir -ImagePrefix 'docs/images/'

# Copy Markdown docs, images, LICENSE, and CHANGELOG.md into stageDir
$stageDocsDir = Join-Path $stageDir 'docs'
$stageImagesDir = Join-Path $stageDocsDir 'images'
New-Item -ItemType Directory -Path $stageImagesDir -Force | Out-Null

Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $stageDir 'LICENSE') -Force
if (Test-Path -LiteralPath (Join-Path $repo 'CHANGELOG.md')) {
    Copy-Item -LiteralPath (Join-Path $repo 'CHANGELOG.md') -Destination (Join-Path $stageDir 'CHANGELOG.md') -Force
}
Copy-Item -LiteralPath (Join-Path $repo 'docs\USER_GUIDE.zh-CN.md') -Destination (Join-Path $stageDocsDir 'USER_GUIDE.zh-CN.md') -Force
Copy-Item -LiteralPath (Join-Path $repo 'docs\USER_GUIDE.en.md') -Destination (Join-Path $stageDocsDir 'USER_GUIDE.en.md') -Force
Copy-Item -Path (Join-Path $repo 'docs\images\*') -Destination $stageImagesDir -Force

# Write concise bilingual README.txt
$readmeTxt = @"
EQL Tracker v$Version (win-x64)
============================================================
A lightweight, strictly read-only WPF overlay tracker and
real-time mini-map for EverQuest Legends.

[English Quick Start]
1. Double-click EQL_Tracker.exe to launch (no .NET install needed).
2. Launch EverQuest Legends (eqgame.exe).
3. Open User_Guide.html in your browser for the full illustrated manual.
4. Click [EPIC], [Races], or [BiS] to browse quests/BiS gear, hover entries
   for Live Telemetry + EQL Wiki cards, and customize themes in Settings.
5. Settings, per-zone presets & optional GZip Wiki cache are saved in:
   %LOCALAPPDATA%\EQL_Tracker\

[简体中文快速开始]
1. 直接双击 EQL_Tracker.exe 运行（无需安装 .NET 运行库）。
2. 启动 EverQuest Legends (eqgame.exe)，先后顺序均可。
3. 用浏览器打开「使用说明书.html」查看完整图文说明书。
4. 点击 [EPIC]、[种族]、[BiS] 打开联动指南与毕业装榜单，鼠标悬停可看
   实时遥测与 EQL Wiki 详情卡，并在设置面板自定义主题色与缓存同步。
5. 配置文件、各区域跟踪记忆与可选 Wiki 缓存自动保存于：
   %LOCALAPPDATA%\EQL_Tracker\

[Safety / 安全承诺]
Strictly read-only (PROCESS_VM_READ | PROCESS_QUERY_INFORMATION).
Never writes memory, never injects DLLs, never sends input.
严格只读进程内存，绝不修改内存、绝不注入、绝不发送模拟按键。
"@
Set-Content -LiteralPath (Join-Path $stageDir 'README.txt') -Value $readmeTxt -Encoding UTF8

Write-Host "Creating portable ZIP archive..." -ForegroundColor Cyan
Compress-Archive -Path $stageDir -DestinationPath $zipPath -CompressionLevel Optimal -Force

$zipHash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$exeHash = (Get-FileHash $exePath -Algorithm SHA256).Hash.ToLowerInvariant()

Set-Content -LiteralPath "$zipPath.sha256" -Value "$zipHash  $packageName.zip" -NoNewline -Encoding Ascii
$sumsContent = "$zipHash  $packageName.zip`n$exeHash  EQL_Tracker.exe`n"
Set-Content -LiteralPath (Join-Path $distDir 'SHA256SUMS.txt') -Value $sumsContent -NoNewline -Encoding Ascii

$zipSizeMb = [Math]::Round((Get-Item $zipPath).Length / 1MB, 2)
$exeSizeMb = [Math]::Round((Get-Item $exePath).Length / 1MB, 2)

Write-Host ""
Write-Host "Release package ready!" -ForegroundColor Green
Write-Host "  ZIP:     $zipPath ($zipSizeMb MB)" -ForegroundColor Green
Write-Host "  EXE:     $exePath ($exeSizeMb MB)" -ForegroundColor Green
Write-Host "  SHA-256: $zipHash ($packageName.zip)" -ForegroundColor Green
Write-Host "  SHA-256: $exeHash (EQL_Tracker.exe)" -ForegroundColor Green
