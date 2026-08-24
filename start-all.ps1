# Start all components of VersionControl System
# Run from the repo root as Administrator (for process kill permissions)

param(
    [switch]$ApiOnly,
    [switch]$NoFrontend
)

$root = $PSScriptRoot

# OpenSSL fix for Node 17+ (react-scripts 5.x)
$env:NODE_OPTIONS = "--openssl-legacy-provider"

function Start-InNewWindow([string]$Title, [string]$WorkDir, [string]$Command) {
    Start-Process powershell -ArgumentList `
        "-NoExit", "-Command", `
        "cd '$WorkDir'; Write-Host '=== $Title ===' -ForegroundColor Cyan; $Command" `
        -WindowStyle Normal
}

# 1. Start API
Start-InNewWindow "VersionControl API :5186" `
    "$root\backend\VersionControl.Api" `
    "dotnet run --launch-profile http"

Start-Sleep -Seconds 3

if (-not $ApiOnly) {
    # 2. Start Agent
    Start-InNewWindow "VersionControl Agent" `
        "$root\agent\versioncontrol.agent" `
        "dotnet run"

    if (-not $NoFrontend) {
        # 3. Start Admin Panel
        # npm install runs separately so errors are visible
        Write-Host "Installing Admin Panel dependencies..." -ForegroundColor Cyan
        Push-Location "$root\admin-client"
        npm install
        if ($LASTEXITCODE -ne 0) {
            Write-Host "npm install failed. Trying with --legacy-peer-deps..." -ForegroundColor Yellow
            npm install --legacy-peer-deps
        }
        Pop-Location

        Start-InNewWindow "Admin Panel :3000" `
            "$root\admin-client" `
            "npm start"
    }
}

Write-Host ""
Write-Host "Started! Endpoints:" -ForegroundColor Green 
Write-Host "  API:     http://localhost:5186"      -ForegroundColor White
Write-Host "  Swagger: http://localhost:5186/swagger" -ForegroundColor White
Write-Host "  Admin:   http://localhost:3000"      -ForegroundColor White
Write-Host ""
Write-Host "To switch to a network server:" -ForegroundColor Yellow
Write-Host "  1. agent\versioncontrol.agent\appsettings.json -> Api:BaseUrl"
Write-Host "  2. admin-client\.env -> REACT_APP_API_URL"  