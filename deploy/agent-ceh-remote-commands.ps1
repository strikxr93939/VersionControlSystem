# Утилита для обновления и запуска агента на цеховых ПК через PsExec (psexec).
#
# Что делает:
# 1) Копирует папку agent-published на удалённый ПК в C:\techsoft\agent-published
# 2) Устанавливает/запускает Windows Service через start-agent.ps1 (запуск от SYSTEM)
#
# Требования:
# - psexec должен быть доступен по пути C:\techsoft\tools\psexec.exe
# - на удалённых ПК должен быть доступ к админ-шаре (C$) и права администратора
#
param(
  [Parameter(Mandatory=$false)][string[]]$Hosts = @('w04-0334'),

  # Где агент должен лежать на цеховом ПК
  [string]$RemoteAgentDir = 'C:\techsoft\agent-published',

  # Откуда брать файлы агента локально (из репозитория)
  [string]$LocalAgentDir  = 'c:\techsoft\repos\VersionControlSystem\agent\versioncontrol.agent\deploy\agent-published',

  # Если true — перед копированием удаляем RemoteAgentDir
  [bool]$RemoveOld = $false
)

$ErrorActionPreference = 'Stop'

function Invoke-Remote {
  param(
    [Parameter(Mandatory=$true)][string]$Host,
    [Parameter(Mandatory=$true)][string]$Command
  )

  $psexec = 'C:\techsoft\tools\psexec.exe'
  if (-not (Test-Path $psexec)) {
    throw "Не найден psexec по пути: $psexec"
  }

  & $psexec "\\$Host" -s cmd /c $Command
}

function Copy-ToRemote {
  param(
    [Parameter(Mandatory=$true)][string]$Host
  )

  # Админ-шара
  $remoteC = "\\$Host\C$"

  # RemoteAgentDir всегда ожидается вида C:\techsoft\agent-published
  if ($RemoteAgentDir.Length -lt 3 -or $RemoteAgentDir[1] -ne ':') {
    throw "RemoteAgentDir должен быть вида C:\\... : '$RemoteAgentDir'"
  }

  # Берём относительный путь начиная со 3-го символа: "techsoft\\agent-published"
  $relative = $RemoteAgentDir.Substring(3)
  $target   = Join-Path $remoteC $relative

  if ($RemoveOld) {
    Invoke-Remote -Host $Host -Command "if exist \"$RemoteAgentDir\" rmdir /s /q \"$RemoteAgentDir\""
  }

  New-Item -ItemType Directory -Force -Path $target | Out-Null

  Copy-Item -Path (Join-Path $LocalAgentDir '*') -Destination $target -Recurse -Force
}

foreach ($h in $Hosts) {
  Write-Host "===== $h =====" -ForegroundColor Cyan

  Copy-ToRemote -Host $h

  # Запуск установки/старта агента как Scheduled Task
  # Важно: запуск делаем от SYSTEM
  Invoke-Remote -Host $h -Command "\"powershell -NoProfile -ExecutionPolicy Bypass -Command . '$RemoteAgentDir\install-agent-task.ps1'\"" 


  Write-Host "===== $h : OK =====" -ForegroundColor Green
}

Write-Host "Готово." -ForegroundColor Yellow

