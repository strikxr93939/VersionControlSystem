using System.Diagnostics;
using VersionControl.Agent.Models;
using VersionControl.Agent.Services;

namespace VersionControl.Agent;

public class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;
    private readonly ApiService      _api;
    private readonly ProcessScanner  _scanner;
    private readonly VersionDetector _versionDetector;
    private readonly PolicyEvaluator _evaluator;
    private readonly VersionPolicyChecker _versionPolicyChecker;
    private readonly TpoTaskRunner   _taskRunner;
 
    private const int ScanIntervalMs = 10_000;

    private readonly Dictionary<string, DateTime> _recentViolations = new();
    private static readonly TimeSpan ViolationCooldown = TimeSpan.FromMinutes(0);
    private const bool KILL_ENABLED = true; // ← Установите false для теста

    public Worker(
        ILogger<Worker> logger,
        ApiService       api,
        ProcessScanner   scanner,
        VersionDetector  versionDetector,
        PolicyEvaluator  evaluator,
        VersionPolicyChecker versionPolicyChecker,
        TpoTaskRunner    taskRunner)
    {
        _logger          = logger;
        _api             = api;
        _scanner         = scanner;
        _versionDetector = versionDetector;
        _evaluator       = evaluator;
        _versionPolicyChecker = versionPolicyChecker;
        _taskRunner      = taskRunner;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Agent started on {machine} as {user}",
            Environment.MachineName,
            Environment.UserName);
        
        _logger.LogWarning(
            "⚠️ KILL_ENABLED = {enabled} (процессы {action} убиваться!)", 
            KILL_ENABLED,
            KILL_ENABLED ? "БУДУТ" : "НЕ БУДУТ");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunScanCycleAsync(stoppingToken);
                await _taskRunner.CheckForTasksAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled error in scan cycle");
            }

            await Task.Delay(ScanIntervalMs, stoppingToken);
        }

        _logger.LogInformation("Agent stopping.");
    }

    private async Task RunScanCycleAsync(CancellationToken ct)
    {
        _logger.LogInformation("=== Scan cycle started at {time} ===", DateTime.Now);

        var policies = await _api.GetPoliciesAsync(ct);
        if (policies.Count == 0)
        {
            _logger.LogDebug("No active policies loaded — skipping scan.");
            return;
        }

        _logger.LogInformation("{count} active policies loaded:", policies.Count);
        foreach (var p in policies)
        {
            _logger.LogInformation(
                "  Policy [{id}] pattern='{pattern}' min={min} max={max} blockType={bt} active={active} exceptions='{exc}'",
                p.Id, p.ProgramPattern,
                p.MinVersion ?? "(none)", p.MaxVersion ?? "(none)",
                p.BlockType, p.IsActive,
                p.Exceptions ?? "");
        }

        var processes = _scanner.GetUserProcesses();
        _logger.LogInformation("Scanning {count} user processes...", processes.Count);

        int checkedCount   = 0;
        int matchedCount   = 0;
        int violationCount = 0;
        int killAttempts   = 0;

        foreach (var process in processes)
        {
            if (ct.IsCancellationRequested) break;

            try
            {
                var result = await CheckProcessAsync(process, policies, ct);
                checkedCount++;
                if (result == CheckResult.Matched)   matchedCount++;
                if (result == CheckResult.Violation) { violationCount++; }
                if (result == CheckResult.KillAttempted) killAttempts++;
            }
            catch (Exception ex)
            {
                _logger.LogTrace(
                    "Error checking process {name}: {msg}",
                    process.ProcessName, ex.Message);
            }
        }

        CleanupCooldownCache();

        _logger.LogInformation(
            "=== Scan complete. Checked: {checked}, Matched: {matched}, Violations: {v}, KillAttempts: {kills} ===",
            checkedCount, matchedCount, violationCount, killAttempts);
    }

    private enum CheckResult { NoMatch, Matched, Violation, KillAttempted }

        private async Task<CheckResult> CheckProcessAsync(
        Process process,
        List<PolicyDto> policies,
        CancellationToken ct)
    {
        try
        {
            // Проверяем, не завершился ли процесс (с обработкой ошибок доступа)
            try
            {
                if (process.HasExited)
                    return CheckResult.NoMatch;
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 5) // Access Denied
            {
                _logger.LogDebug("  Access denied to process {name} (PID={pid}) - skipping", 
                    process.ProcessName, process.Id);
                return CheckResult.NoMatch;
            }
            catch (Exception ex)
            {
                _logger.LogDebug("  Cannot access process {name} (PID={pid}): {msg}", 
                    process.ProcessName, process.Id, ex.Message);
                return CheckResult.NoMatch;
            }

            var rawName = TpoNameNormalizer.GetFullProgramName(process);
            var normalizedName = TpoNameNormalizer.NormalizeProgramName(rawName);

            if (string.IsNullOrEmpty(normalizedName))
                return CheckResult.NoMatch;

            // Find matching policy with whitelist/exceptions support
            var policy = _evaluator.MatchPolicy(
                process.ProcessName,
                policies,
                Environment.MachineName);

            if (policy == null)
                return CheckResult.NoMatch;

            // Detect version (using instance)
            var version = _versionDetector.GetVersion(process);

            // Evaluate violation (using instance)
            (bool isViolation, string action) = _evaluator.Evaluate(version, policy);

            if (!isViolation)
                return CheckResult.Matched;

            // Cooldown
            var cooldownKey = $"{normalizedName}:{policy.Id}";
            if (_recentViolations.TryGetValue(cooldownKey, out var lastReport) &&
                (DateTime.UtcNow - lastReport).TotalMinutes < 5)
            {
                return CheckResult.Matched;
            }

            // Prepare violation request
            var violationRequest = new ViolationRequest
            {
                ComputerName = Environment.MachineName,
                ProgramName = process.ProcessName,
                Version = version ?? "Unknown",
                RequiredVersion = $"Min: {policy.MinVersion}, Max: {policy.MaxVersion}",
                PolicyPattern = policy.ProgramPattern,
                PolicyId = policy.Id.ToString(),
                BlockType = policy.BlockType,
                UserAction = action.ToString(),
                Message = policy.Message ?? "Policy violation"
            };

            // ─── HARD BLOCK (Kill) ──────────────────────────────────────────
            bool killAttempted = false;
            if (policy.BlockType >= 2)
            {
                if (ShouldKillProcess(process, policy))
                {
                    // 🛑 УВЕДОМЛЕНИЕ ПОЛЬЗОВАТЕЛЯ
                    ShowBlockNotification(
                        "Ваша версия ТПО устарела и больше не поддерживается. " +
                        "Для обновления обратитесь к сменному мастеру или в ОАСУП.");

                    if (KILL_ENABLED)
                    {
                        _logger.LogWarning("  🔪 HardBlock: Killing {name} (PID={pid})", normalizedName, process.Id);
                        KillProcess(process);
                        killAttempted = true;
                    }
                }
            }

            // ─── SEND VIOLATION ─────────────────────────────────────────────
            if (!_recentViolations.ContainsKey(cooldownKey))
            {
                _recentViolations[cooldownKey] = DateTime.UtcNow;
            }

            await _api.SendViolationAsync(violationRequest, ct);

            return killAttempted ? CheckResult.KillAttempted : CheckResult.Violation;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in CheckProcessAsync");
            return CheckResult.NoMatch;
        }
    }

    /// <summary>
    /// Находит политику, соответствующую нормализованному имени программы
    /// </summary>
    private PolicyDto? FindMatchingPolicy(string normalizedName, List<PolicyDto> policies)
{
    foreach (var policy in policies)
    {
        var normalizedPolicy = TpoNameNormalizer.NormalizeProgramName(policy.ProgramPattern);
        if (string.Equals(normalizedName, normalizedPolicy, StringComparison.OrdinalIgnoreCase))
            return policy;
    }

    return null;
}


    /// <summary>
    /// Проверяет, должен ли быть убит процесс
    /// Анализирует: имя процесса И версию И путь
    /// Логика: если ХОТЯ БЫ ОДНА проверка говорит "все верно" - НЕ УБИВАЕМ
    /// </summary>
    private bool ShouldKillProcess(Process process, PolicyDto policy)
    {
        try
        {
            // Проверяем, не завершился ли процесс
            if (process.HasExited)
            {
                _logger.LogDebug("  Process {name} (PID={pid}) has exited, skipping", 
                    process.ProcessName, process.Id);
                return false;
            }

            string? exePath = null;
            try
            {
                // Пытаемся получить MainModule
                // Это может вызвать исключение для процессов других пользователей
                exePath = process.MainModule?.FileName;
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 5) // Access Denied
            {
                _logger.LogDebug("  Access denied to process {name} (PID={pid}) - skipping", 
                    process.ProcessName, process.Id);
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogDebug("  Cannot access process {name} (PID={pid}): {msg}", 
                    process.ProcessName, process.Id, ex.Message);
                return false;
            }

            if (string.IsNullOrWhiteSpace(exePath))
            {
                _logger.LogDebug("  Cannot get exe path for {name} (PID={pid}), skipping kill", 
                    process.ProcessName, process.Id);
                return false;
            }

            var exeFolder = Path.GetDirectoryName(exePath);
            if (string.IsNullOrWhiteSpace(exeFolder))
            {
                _logger.LogDebug("  Cannot get exe folder for {name} (PID={pid}), skipping kill", 
                    process.ProcessName, process.Id);
                return false;
            } 

            var folderName = Path.GetFileName(exeFolder);
            var fileNameNoExt = Path.GetFileNameWithoutExtension(exePath);

            // Получаем версии из разных источников
            var procVer = _versionDetector.ExtractFromProcessName(process.ProcessName);
            var folderVer = _versionDetector.ExtractFromVersionForFolderName(folderName);
            var fileVer = _versionDetector.ExtractFromVersionForFileName(fileNameNoExt);

            // Проверяем соответствие политике для каждого источника
            var procOk = _versionPolicyChecker.VersionMeetsPolicy(procVer, policy);
            var folderOk = _versionPolicyChecker.VersionMeetsPolicy(folderVer, policy);
            var fileOk = _versionPolicyChecker.VersionMeetsPolicy(fileVer, policy);

            // Проверяем имя программы (должно совпадать с политикой)
            // Важно: используем ту же логику, что и в CheckProcessAsync,
            // т.к. ProcessName может отличаться от “полного” имени exe/папки.
            var fullProgramName = TpoNameNormalizer.GetFullProgramName(process);
            var normalizedName  = TpoNameNormalizer.NormalizeProgramName(fullProgramName);
            var normalizedPolicy = TpoNameNormalizer.NormalizeProgramName(policy.ProgramPattern);

            bool nameMatches = string.Equals(
                normalizedName,
                normalizedPolicy,
                StringComparison.OrdinalIgnoreCase);


            // Логируем все проверки
            _logger.LogInformation(
                "  Kill check: nameMatches={nameMatches} | " +
                "procVer='{procVer}' procOk={procOk} | " +
                "folderVer='{folderVer}' folderOk={folderOk} | " +
                "fileVer='{fileVer}' fileOk={fileOk} | " +
                "policy='{pattern}'",
                nameMatches,
                procVer ?? "(none)",
                procOk,
                folderVer ?? "(none)",
                folderOk,
                fileVer ?? "(none)",
                fileOk,
                policy.ProgramPattern);

            // Важно: если политика уже сопоставлена, то повторная проверка имени в kill-логике
            // может давать ложные пропуски. Поэтому не блокируем kill только из-за nameMatches.
            // (nameMatches используем только для диагностики)
            if (!nameMatches)
            {
                _logger.LogInformation(
                    "  ⚠️ Kill name differs, but policy was matched earlier. nameMatches={nameMatches}",
                    nameMatches);
            }

            // procOk/folderOk/fileOk — это «версия НЕ нарушает policy».
            // По требованию:
            //   - если ВЕРСИЯ ПРОХОДИТ ОГРАНИЧЕНИЯ ХОТЯ БЫ В ОДНОМ МЕСТЕ
            //     (в имени процесса ИЛИ в имени папки ИЛИ в имени exe)
            //     => НЕ убивать.
            //   - если НИГДЕ не проходит (или версия отсутствует везде)
            //     => убивать.
            
            var allSourcesFail = !procOk && !folderOk && !fileOk;

            if (allSourcesFail)
            {
                _logger.LogWarning(
                    "  🔪 Kill DECISION: all sources failed (procOk={procOk}, folderOk={folderOk}, fileOk={fileOk}) - KILLING",
                    procOk, folderOk, fileOk);
                return true;
            }

            _logger.LogInformation(
                "  ✅ Kill SKIPPED: at least one source passed policy (procOk={procOk}, folderOk={folderOk}, fileOk={fileOk})",
                procOk, folderOk, fileOk);
            return false;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 5)
        {
            _logger.LogDebug("  Access denied to process {name} (PID={pid}) - skipping kill", 
                process.ProcessName, process.Id);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "  ❌ Error in ShouldKillProcess - defaulting to NOT kill");
            return false; // В случае ошибки - НЕ УБИВАЕМ
        }
    }

    /// <summary>
    /// Убивает процесс
    /// </summary>
    private void KillProcess(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            _logger.LogWarning("  🔪 Process killed: {name} (PID={pid})", 
                process.ProcessName, process.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "  ❌ Failed to kill process: {name} (PID={pid})", 
                process.ProcessName, process.Id);
        }
    }

    /// <summary>
    /// Показывает пользователю причину блокировки.
    /// Агент обычно работает как Windows-служба / задача SYSTEM (Session 0),
    /// поэтому MessageBox недоступен на рабочем столе пользователя.
    /// Сначала пробуем msg.exe (доставка во все интерактивные сессии),
    /// иначе — MessageBox (работает при запуске из консоли).
    /// </summary>
    private void ShowBlockNotification(string message)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName    = "msg.exe",
                Arguments   = $"* \"{message}\"",
                UseShellExecute = false,
                CreateNoWindow   = true
            };

            using var p = Process.Start(psi);
            if (p is not null)
            {
                p.WaitForExit(5000);
                return;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "msg.exe unavailable, falling back to MessageBox");
        }

        try
        {
            MessageBox.Show(message, "Доступ запрещён", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось показать уведомление пользователю");
        }
    }

    private void CleanupCooldownCache()
    {
        var cutoff  = DateTime.UtcNow - ViolationCooldown;
        var expired = _recentViolations
            .Where(kv => kv.Value < cutoff)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var key in expired)
            _recentViolations.Remove(key);

        if (expired.Count > 0)
            _logger.LogDebug("Removed {n} expired cooldown entries", expired.Count);
    }
}