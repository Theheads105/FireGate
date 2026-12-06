$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$InstallDir = Join-Path $env:USERPROFILE ".firegate\bin"
$StageGui = Join-Path $env:USERPROFILE ".firegate\stage-gui"
$StageCli = Join-Path $env:USERPROFILE ".firegate\stage-cli"

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Remove-Item -Recurse -Force $StageGui, $StageCli -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $StageGui, $StageCli | Out-Null

function Install-HotSwapBinary([string]$SourceFile, [string]$DestFile) {
    $OldFile = "$DestFile.old"
    Remove-Item $OldFile -Force -ErrorAction SilentlyContinue
    if (Test-Path $DestFile) {
        try {
            Copy-Item $SourceFile $DestFile -Force -ErrorAction Stop
        } catch {
            Move-Item $DestFile $OldFile -Force
            Copy-Item $SourceFile $DestFile -Force
        }
    } else {
        Copy-Item $SourceFile $DestFile -Force
    }
}

Write-Host "1/2 Building FireGate.exe (Native Windows Desktop & System Tray App)..." -ForegroundColor Cyan
dotnet publish "$RepoRoot\src\FireGate\FireGate.csproj" -c Release -r win-x64 --self-contained false -p:IsWindowsGui=true -p:AssemblyName=FireGate -p:PublishSingleFile=true -o $StageGui
Install-HotSwapBinary "$StageGui\FireGate.exe" "$InstallDir\FireGate.exe"

Write-Host "2/2 Building fbm.exe (Console CLI & MCP Server)..." -ForegroundColor Cyan
dotnet publish "$RepoRoot\src\FireGate\FireGate.csproj" -c Release -r win-x64 --self-contained false -p:IsWindowsGui=false -p:AssemblyName=fbm -p:PublishSingleFile=true -o $StageCli
Install-HotSwapBinary "$StageCli\fbm.exe" "$InstallDir\fbm.exe"

Remove-Item -Recurse -Force $StageGui, $StageCli -ErrorAction SilentlyContinue

# Also place a Desktop shortcut or copy in repo root ignored dist? KeepUserPath clean
$UserPath = [Environment]::GetEnvironmentVariable("Path", "User")
if ($UserPath -notlike "*$InstallDir*") {
    [Environment]::SetEnvironmentVariable("Path", "$UserPath;$InstallDir", "User")
    Write-Host "Added $InstallDir to User PATH." -ForegroundColor Green
}

Write-Host ""
Write-Host "FireGate v2.0 installed!" -ForegroundColor Green
Write-Host "  Desktop & System Tray App : $InstallDir\FireGate.exe"
Write-Host "  CLI & MCP Server          : $InstallDir\fbm.exe"
