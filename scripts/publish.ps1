param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",
    [string]$Version = "3.1.0",
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\TaskbarBeat\TaskbarBeat.csproj"
$publishRoot = Join-Path $repoRoot "publish"
$scDir = Join-Path $publishRoot "TaskbarBeat-$Runtime-self-contained"
$releaseDir = Join-Path $publishRoot "release"
$portableZip = Join-Path $releaseDir "TaskbarBeat-$Version-$Runtime-portable.zip"

New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null

if (Test-Path $scDir) {
    Remove-Item -Path $scDir -Recurse -Force
}
if (Test-Path $portableZip) {
    Remove-Item -Path $portableZip -Force
}

Write-Host "Publishing self-contained TaskbarBeat v$Version ($Runtime)..." -ForegroundColor Cyan

dotnet publish $projectPath `
    -c Release `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:Version=$Version `
    -o $scDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

Compress-Archive -Path (Join-Path $scDir "*") -DestinationPath $portableZip -Force
Write-Host "Created portable ZIP: $portableZip" -ForegroundColor Green

if (-not $SkipInstaller) {
    $isccCandidates = @(
        (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe",
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
    ) | Where-Object { $_ -and (Test-Path $_) }

    $iscc = $isccCandidates | Select-Object -First 1
    if (-not $iscc) {
        throw "Inno Setup (ISCC.exe) not found. Install via: winget install JRSoftware.InnoSetup"
    }

    $issPath = Join-Path $repoRoot "installer\TaskbarBeat.iss"
    Write-Host "Building Windows Setup installer with Inno Setup..." -ForegroundColor Cyan
    & $iscc "/DAppVersion=$Version" "/DPublishDir=$scDir" "/DOutputDir=$releaseDir" $issPath
    if ($LASTEXITCODE -ne 0) {
        throw "ISCC failed with exit code $LASTEXITCODE"
    }

    $setupExe = Join-Path $releaseDir "TaskbarBeat-Setup-$Version.exe"
    Write-Host "Created Windows Setup: $setupExe" -ForegroundColor Green
}

$checksumsPath = Join-Path $releaseDir "SHA256SUMS.txt"
$hashLines = @()
foreach ($artifact in @($setupExe, $portableZip)) {
    if ($artifact -and (Test-Path $artifact)) {
        $hash = (Get-FileHash -Path $artifact -Algorithm SHA256).Hash.ToLowerInvariant()
        $name = [System.IO.Path]::GetFileName($artifact)
        $hashLines += "$hash  $name"
    }
}
if ($hashLines.Count -gt 0) {
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllLines($checksumsPath, $hashLines, $utf8NoBom)
    Write-Host "Created checksum manifest: $checksumsPath" -ForegroundColor Green
}
