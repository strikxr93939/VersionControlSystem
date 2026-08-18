# Run from repo root: powershell -ExecutionPolicy Bypass -File .\fix-db.ps1
# Checks DB state and inserts missing migrations into __EFMigrationsHistory
# so EF doesn't try to re-apply already existing columns/tables.

$dbPath = Join-Path $PSScriptRoot "backend\VersionControl.Api\app.db"

if (-not (Test-Path $dbPath)) {
    Write-Host "DB not found at: $dbPath" -ForegroundColor Red
    Write-Host "Run the API at least once to create the DB, then run this script."
    Read-Host "Press Enter to exit"
    exit
}

Write-Host "DB found: $dbPath" -ForegroundColor Green

# Check sqlite3
if (-not (Get-Command sqlite3 -ErrorAction SilentlyContinue)) {
    Write-Host ""
    Write-Host "sqlite3 not found. Install using:" -ForegroundColor Yellow
    Write-Host "  winget install SQLite.SQLite"
    Write-Host "  or download from https://sqlite.org/download.html (sqlite-tools-win)"
    Write-Host ""
    Read-Host "Press Enter to exit"
    exit
}

Write-Host "Checking migration state..." -ForegroundColor Cyan

# Check if __EFMigrationsHistory exists
$tableExists = sqlite3 $dbPath "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='__EFMigrationsHistory';"
if ($tableExists -eq "0") {
    Write-Host "__EFMigrationsHistory table not found. Creating..." -ForegroundColor Yellow
    sqlite3 $dbPath "CREATE TABLE IF NOT EXISTS __EFMigrationsHistory (MigrationId TEXT NOT NULL PRIMARY KEY, ProductVersion TEXT NOT NULL);"
}

$migrations = sqlite3 $dbPath "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId;"
Write-Host "Applied migrations:"
$migrations | ForEach-Object { Write-Host "  $_" }

$needed = @(
    "20260521115155_InitialCreate",
    "20260526000001_AddViolationFields",
    "20260529000001_AddPolicyPatternAndHeartbeat",
    "20260529000002_AddAgentTasksAndPolicyLogs"
)

$missing = $needed | Where-Object { $migrations -notcontains $_ }

# Check which tables actually exist
Write-Host ""
Write-Host "Existing tables in DB:" -ForegroundColor Cyan
$tables = sqlite3 $dbPath ".tables"
Write-Host $tables

if ($missing.Count -eq 0) {
    Write-Host ""
    Write-Host "All migrations already applied. DB should be OK." -ForegroundColor Green
    
    # Verify critical tables exist
    $criticalTables = @("Computers", "Policies", "Violations", "AgentTasks", "PolicyLogs")
    $missingTables = @()
    foreach ($table in $criticalTables) {
        $exists = sqlite3 $dbPath "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='$table';"
        if ($exists -eq "0") {
            $missingTables += $table
        }
    }
    
    if ($missingTables.Count -gt 0) {
        Write-Host ""
        Write-Host "WARNING: Missing tables despite migrations being marked as applied:" -ForegroundColor Red
        $missingTables | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
        Write-Host ""
        Write-Host "This usually means the DB is corrupted. Try:" -ForegroundColor Yellow
        Write-Host "  1. Delete $dbPath"
        Write-Host "  2. Restart the API (it will create a fresh DB)"
        Write-Host "  3. Run this script again"
    }
} else {
    Write-Host ""
    Write-Host "Missing migration records:" -ForegroundColor Yellow
    $missing | ForEach-Object { Write-Host "  $_" -ForegroundColor Yellow }
    Write-Host ""
    Write-Host "Inserting records (assuming tables/columns already exist)..."

    foreach ($m in $missing) {
        sqlite3 $dbPath "INSERT OR IGNORE INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('$m', '10.0.8');"
        Write-Host "  Added: $m" -ForegroundColor Green
    }

    Write-Host ""
    Write-Host "Done. Restart the API." -ForegroundColor Green
}

# ============================================================
# VIOLATIONS TABLE - CHECK AND ADD MISSING COLUMNS
# ============================================================
Write-Host ""
Write-Host "=== Checking Violations table columns ===" -ForegroundColor Cyan

# Check if Violations table exists
$violationsTableExists = sqlite3 $dbPath "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='Violations';"
if ($violationsTableExists -eq "0") {
    Write-Host "Violations table not found. Skipping column checks." -ForegroundColor Yellow
} else {
    # Define all expected columns for Violations table
    $violationsColumns = @{
        "Id" = "TEXT NOT NULL PRIMARY KEY"
        "ComputerName" = "TEXT NOT NULL"
        "ProgramName" = "TEXT NOT NULL"
        "Version" = "TEXT NOT NULL"
        "RequiredVersion" = "TEXT NOT NULL"
        "UserAction" = "TEXT NOT NULL"
        "Timestamp" = "TEXT NOT NULL"
        "UserName" = "TEXT NOT NULL"
        "PolicyPattern" = "TEXT NOT NULL DEFAULT ''"
        "Workshop" = "TEXT NOT NULL DEFAULT ''"
        "TaskType" = "TEXT NOT NULL DEFAULT ''"
        "BlockType" = "TEXT NOT NULL DEFAULT ''"
        "Message" = "TEXT NOT NULL DEFAULT ''"
        "Severity" = "TEXT NOT NULL DEFAULT 'Medium'"
        "Category" = "TEXT NOT NULL DEFAULT ''"
        "Details" = "TEXT NOT NULL DEFAULT ''"
        "Status" = "TEXT NOT NULL DEFAULT 'Active'"
        "ResolvedAt" = "TEXT NULL"
        "ResolvedBy" = "TEXT NOT NULL DEFAULT ''"
    }

    $missingColumns = @()
    $addedColumns = @()

    foreach ($colName in $violationsColumns.Keys) {
        $colType = $violationsColumns[$colName]
        $exists = sqlite3 $dbPath "SELECT COUNT(*) FROM pragma_table_info('Violations') WHERE name='$colName';"
        
        if ($exists -eq "0") {
            Write-Host "  Missing column: $colName" -ForegroundColor Yellow
            try {
                sqlite3 $dbPath "ALTER TABLE Violations ADD COLUMN $colName $colType;"
                Write-Host "    -> Added successfully" -ForegroundColor Green
                $addedColumns += $colName
            } catch {
                Write-Host "    -> Failed to add: $_" -ForegroundColor Red
                $missingColumns += $colName
            }
        } else {
            Write-Host "  Column exists: $colName" -ForegroundColor Gray
        }
    } 

    if ($addedColumns.Count -gt 0) {
        Write-Host "`nAdded columns to Violations: $($addedColumns -join ', ')" -ForegroundColor Green
    }
    
    if ($missingColumns.Count -gt 0) {
        Write-Host "`nWARNING: Failed to add columns: $($missingColumns -join ', ')" -ForegroundColor Red
    }
    
    if ($addedColumns.Count -eq 0) {
        Write-Host "`nAll Violations columns are present." -ForegroundColor Green
    }

    # Show final structure
    Write-Host "`nFinal Violations table structure:" -ForegroundColor Cyan
    sqlite3 $dbPath "PRAGMA table_info(Violations);"
}

# Additional check: Verify PolicyPattern column exists if it should
Write-Host ""
Write-Host "Checking PolicyPattern column in Policies table..." -ForegroundColor Cyan
$policiesTableExists = sqlite3 $dbPath "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='Policies';"
if ($policiesTableExists -eq "0") {
    Write-Host "Policies table not found. Skipping." -ForegroundColor Yellow
} else {
    $policyPatternExists = sqlite3 $dbPath "SELECT COUNT(*) FROM pragma_table_info('Policies') WHERE name='PolicyPattern';"
    if ($policyPatternExists -eq "0") {
        Write-Host "PolicyPattern column missing. Adding..." -ForegroundColor Yellow
        sqlite3 $dbPath "ALTER TABLE Policies ADD COLUMN PolicyPattern TEXT NOT NULL DEFAULT '';"
        Write-Host "Added PolicyPattern column." -ForegroundColor Green
    } else {
        Write-Host "PolicyPattern column exists." -ForegroundColor Green
    }
}

# Check AgentTasks table
Write-Host ""
Write-Host "Checking AgentTasks table..." -ForegroundColor Cyan
$agentTasksExists = sqlite3 $dbPath "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='AgentTasks';"
if ($agentTasksExists -eq "0") {
    Write-Host "AgentTasks table missing. Creating..." -ForegroundColor Yellow
    sqlite3 $dbPath @"
CREATE TABLE IF NOT EXISTS AgentTasks (
    Id TEXT NOT NULL PRIMARY KEY,
    ComputerName TEXT NOT NULL,
    TaskType TEXT NOT NULL,
    Status TEXT NOT NULL,
    Arguments TEXT NOT NULL DEFAULT '',
    ExitCode INTEGER NULL,
    Output TEXT NULL,
    CreatedAt TEXT NOT NULL,
    StartedAt TEXT NULL,
    CompletedAt TEXT NULL,
    CreatedBy TEXT NOT NULL DEFAULT ''
);
"@
    Write-Host "Created AgentTasks table." -ForegroundColor Green
} else {
    Write-Host "AgentTasks table exists." -ForegroundColor Green
}

# Check PolicyLogs table
Write-Host ""
Write-Host "Checking PolicyLogs table..." -ForegroundColor Cyan
$policyLogsExists = sqlite3 $dbPath "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='PolicyLogs';"
if ($policyLogsExists -eq "0") {
    Write-Host "PolicyLogs table missing. Creating..." -ForegroundColor Yellow
    sqlite3 $dbPath @"
CREATE TABLE IF NOT EXISTS PolicyLogs (
    Id TEXT NOT NULL PRIMARY KEY,
    ComputerName TEXT NOT NULL,
    PolicyId TEXT NOT NULL,
    Action TEXT NOT NULL,
    Details TEXT NOT NULL DEFAULT '',
    Timestamp TEXT NOT NULL,
    UserName TEXT NOT NULL DEFAULT '',
    Success INTEGER NOT NULL DEFAULT 1
);
"@
    Write-Host "Created PolicyLogs table." -ForegroundColor Green
} else {
    Write-Host "PolicyLogs table exists." -ForegroundColor Green
}

Write-Host ""
Write-Host "Database check and fix complete." -ForegroundColor Green
Read-Host "Press Enter to exit"