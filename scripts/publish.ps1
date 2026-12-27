param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\TaskbarBeat\TaskbarBeat.csproj"
$publishRoot = Join-Path $repoRoot "publish"
$mode = if ($SelfContained) { "self-contained" } else { "framework-dependent" }
$outputDir = Join-Path $publishRoot "TaskbarBeat-$Runtime-$mode"
$zipPath = "$outputDir.zip"

if (Test-Path $outputDir) {
    Remove-Item -Path $outputDir -Recurse -Force
}
if (Test-Path $zipPath) {
    Remove-Item -Path $zipPath -Force
}

$scArg = if ($SelfContained) { "true" } else { "false" }

Write-Host "Publishing TaskbarBeat ($Runtime, $mode)..." -ForegroundColor Cyan

dotnet publish $projectPath `
    -c Release `
    -r $Runtime `
    --self-contained $scArg `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -o $outputDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

Compress-Archive -Path (Join-Path $outputDir "*") -DestinationPath $zipPath -Force
Write-Host "Created package: $zipPath" -ForegroundColor Green
