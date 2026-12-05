$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$InstallDir = Join-Path $env:USERPROFILE ".firegate\bin"
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null

Write-Host "Building FireGate native Windows executable..." -ForegroundColor Cyan
dotnet publish "$RepoRoot\src\FireGate\FireGate.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $InstallDir

Copy-Item "$InstallDir\FireGate.exe" "$InstallDir\fbm.exe" -Force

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
