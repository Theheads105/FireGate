$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$InstallDir = Join-Path $env:USERPROFILE ".firegate\bin"
$StageDir = Join-Path $env:USERPROFILE ".firegate\stage"
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Remove-Item -Recurse -Force $StageDir -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $StageDir | Out-Null

Write-Host "Building FireGate native Windows executable..." -ForegroundColor Cyan
dotnet publish "$RepoRoot\src\FireGate\FireGate.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $StageDir

# Windows hot-swap: rename running MCP executable out of the way before copying new binary
Remove-Item "$InstallDir\FireGate.old.exe" -Force -ErrorAction SilentlyContinue
if (Test-Path "$InstallDir\FireGate.exe") {
    try {
        Copy-Item "$StageDir\FireGate.exe" "$InstallDir\FireGate.exe" -Force -ErrorAction Stop
    } catch {
        Move-Item "$InstallDir\FireGate.exe" "$InstallDir\FireGate.old.exe" -Force
        Copy-Item "$StageDir\FireGate.exe" "$InstallDir\FireGate.exe" -Force
    }
} else {
    Copy-Item "$StageDir\FireGate.exe" "$InstallDir\FireGate.exe" -Force
}

Remove-Item "$InstallDir\fbm.old.exe" -Force -ErrorAction SilentlyContinue
if (Test-Path "$InstallDir\fbm.exe") {
    try {
        Copy-Item "$StageDir\FireGate.exe" "$InstallDir\fbm.exe" -Force -ErrorAction Stop
    } catch {
        Move-Item "$InstallDir\fbm.exe" "$InstallDir\fbm.old.exe" -Force
        Copy-Item "$StageDir\FireGate.exe" "$InstallDir\fbm.exe" -Force
    }
} else {
    Copy-Item "$StageDir\FireGate.exe" "$InstallDir\fbm.exe" -Force
}
Remove-Item -Recurse -Force $StageDir -ErrorAction SilentlyContinue

$UserPath = [Environment]::GetEnvironmentVariable("Path", "User")
if ($UserPath -notlike "*$InstallDir*") {
    [Environment]::SetEnvironmentVariable("Path", "$UserPath;$InstallDir", "User")
    Write-Host "Added $InstallDir to User PATH." -ForegroundColor Green
}

Write-Host ""
Write-Host "FireGate installed!" -ForegroundColor Green
Write-Host "  GUI & Control Server : $InstallDir\FireGate.exe"
Write-Host "  CLI alias            : $InstallDir\fbm.exe"
Write-Host "  MCP stdio server     : $InstallDir\FireGate.exe mcp"
