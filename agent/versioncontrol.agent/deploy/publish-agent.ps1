param(
    [ValidateSet('Debug','Release')]
    [string]$Configuration = 'Release',

    # Публикуем только для win-x64 (цеховые ПК обычно x64)
    [string]$RuntimeIdentifier = 'win-x64',

    # Выходная папка (single-folder деплой)
    [string]$OutputDir = 'c:\techsoft\repos\VersionControlSystem\agent\versioncontrol.agent\deploy\agent-published'
)

$ErrorActionPreference = 'Stop'

# Локальный корень репозитория относительно этого скрипта
# repo root: agent/versioncontrol.agent/deploy/publish-agent.ps1 -> go 2 levels up to agent/versioncontrol.agent
# then one more level up to repo root
$agentDir = Split-Path -Parent $MyInvocation.MyCommand.Path  # .../agent/versioncontrol.agent/deploy
$versionAgentDir = Split-Path -Parent $agentDir             # .../agent/versioncontrol.agent
$repoRoot = Split-Path -Parent $versionAgentDir          # .../VersionControlSystem

$projectPath = Join-Path $repoRoot 'agent\versioncontrol.agent\versioncontrol.agent.csproj'

# If our path resolution is wrong (common when scripts are moved), fall back to path relative to script.
if (-not (Test-Path $projectPath)) {
    $projectPath = Join-Path (Split-Path -Parent $versionAgentDir) 'versioncontrol.agent\versioncontrol.agent.csproj'
}






# Если OutputDir задан относительным путём — нормализуем.
if (-not [System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir = Join-Path $repoRoot $OutputDir
}

Write-Host "[INFO] Project:  $projectPath"
Write-Host "[INFO] Runtime:  $RuntimeIdentifier"
Write-Host "[INFO] Config:   $Configuration"
Write-Host "[INFO] OutDir:    $OutputDir"

# Чистим перед публикацией, чтобы не было мусора от прошлых билдов
if (Test-Path $OutputDir) {
    Write-Host "[INFO] Cleaning output dir..."
    Remove-Item -Recurse -Force -Path $OutputDir
}

$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
Write-Host "[INFO] dotnet: $dotnet"

# Самое важное: self-contained + публикация в одну папку.
# Single-file включаем, но оставляем возможность запуска через exe в папке.
# Даже с PublishSingleFile необходимые библиотеки/загрузчики в папке обычно есть.
& $dotnet publish $projectPath `
    -c $Configuration `
    -r $RuntimeIdentifier `
    --self-contained true `
    /p:PublishSingleFile=true `
    /p:IncludeNativeLibrariesForSelfExtract=true `
    /p:SelfContained=true `
    /p:PublishTrimmed=false `
    --no-restore `
    -o $OutputDir

Write-Host "[OK] Published to $OutputDir" -ForegroundColor Green

