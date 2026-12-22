#Requires -Version 5.1
param(
    [string]$Version = "1.0.0",
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$SkipTests,
    [switch]$NoCompression,
    [switch]$FrameworkDependent,
    [switch]$CreateZip
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$appProj = Join-Path $repoRoot "src/SoulOptimizer.App/SoulOptimizer.App.csproj"
$testProj = Join-Path $repoRoot "Tests/SoulOptimizer.Tests/SoulOptimizer.Tests.csproj"
$iconPath = Join-Path $repoRoot "src/SoulOptimizer.App/Assets/SoulOptimizer.ico"
$iconScript = Join-Path $PSScriptRoot "generate-icon.ps1"

$modeTag = if ($FrameworkDependent) { "framework-dependent" } else { "self-contained" }
$artifactRoot = Join-Path $repoRoot "artifacts/release/v$Version-$Runtime-$modeTag"
$publishDir = Join-Path $artifactRoot "publish"

Write-Host "=== SOUL OPTIMIZER Release Pipeline v$Version ($Runtime / $modeTag) ===" -ForegroundColor Green

$dotnetVer = (& dotnet --version).Trim()
Write-Host "[1/7] .NET SDK: $dotnetVer"
if (-not (Test-Path $appProj)) { throw "App project not found: $appProj" }

if (-not (Test-Path $iconPath)) {
    Write-Host "[2/7] Generating Assets/SoulOptimizer.ico..." -ForegroundColor Yellow
    & $iconScript -OutputPath $iconPath
} else {
    Write-Host "[2/7] Icon verified: $iconPath"
}

if (Test-Path $artifactRoot) { Remove-Item -Path $artifactRoot -Recurse -Force }
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

Write-Host "[3/7] Restoring & Building ($Configuration | x64)..." -ForegroundColor Cyan
& dotnet restore $appProj -r $Runtime
if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed." }

& dotnet build $appProj -c $Configuration -p:Platform=x64 --no-restore `
    "-p:Version=$Version" "-p:AssemblyVersion=$Version.0" "-p:FileVersion=$Version.0" "-p:InformationalVersion=$Version"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed." }

if (-not $SkipTests -and (Test-Path $testProj)) {
    Write-Host "[4/7] Running Unit Tests..." -ForegroundColor Cyan
    & dotnet test $testProj -c $Configuration -p:Platform=x64 --verbosity normal
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed — aborting release publish." }
} else {
    Write-Host "[4/7] Skipping unit tests." -ForegroundColor Yellow
}

$selfContained = if ($FrameworkDependent) { "false" } else { "true" }
$compress = if ($NoCompression -or $FrameworkDependent) { "false" } else { "true" }

Write-Host "[5/7] Publishing Single-File ($Runtime, SelfContained=$selfContained, Compress=$compress)..." -ForegroundColor Cyan
$publishArgs = @(
    "publish", $appProj,
    "-c", $Configuration,
    "-r", $Runtime,
    "--self-contained", $selfContained,
    "-p:Platform=x64",
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=$compress",
    "-p:PublishReadyToRun=true",
    "-p:PublishTrimmed=false",
    "-p:DebugType=none",
    "-p:DebugSymbols=false",
    "-p:Version=$Version",
    "-p:AssemblyVersion=$Version.0",
    "-p:FileVersion=$Version.0",
    "-p:InformationalVersion=$Version",
    "-o", $publishDir
)
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

Write-Host "[6/7] Verifying output & generating SHA-256 checksums..." -ForegroundColor Cyan
$exePath = Join-Path $publishDir "SoulOptimizer.exe"
if (-not (Test-Path $exePath)) { throw "Expected output not found: $exePath" }

$hash = (Get-FileHash -Path $exePath -Algorithm SHA256).Hash.ToLowerInvariant()
$sizeMb = [Math]::Round((Get-Item -Path $exePath).Length / 1MB, 2)

$readmeText = @"
SOUL OPTIMIZER v$Version ($Runtime / $modeTag)
===============================================
Build Date (UTC): $(Get-Date -Format "yyyy-MM-ddTHH:mm:ssZ")
Executable      : SoulOptimizer.exe ($sizeMb MB)
SHA-256         : $hash
"@
Set-Content -Path (Join-Path $publishDir "README-RELEASE.txt") -Value $readmeText -Encoding UTF8
[System.IO.File]::WriteAllText((Join-Path $publishDir "SHA256SUMS.txt"), "$hash  SoulOptimizer.exe`n", [System.Text.UTF8Encoding]::new($false))

if ($CreateZip) {
    Write-Host "[7/7] Creating portable .zip archive..." -ForegroundColor Cyan
    $zipPath = Join-Path $artifactRoot "SoulOptimizer-v$Version-$Runtime-$modeTag.zip"
    Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -CompressionLevel Optimal -Force
    Write-Host "Archive Created : $zipPath" -ForegroundColor Green
}

$sw.Stop()
Write-Host ""
Write-Host "RELEASE READY in $([Math]::Round($sw.Elapsed.TotalSeconds, 1))s" -ForegroundColor Green
Write-Host "  EXE Path : $exePath"
Write-Host "  Size     : $sizeMb MB"
Write-Host "  SHA-256  : $hash"
