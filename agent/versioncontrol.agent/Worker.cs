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


    private const int ScanIntervalMs = 10_000;  // 10 seconds

    // Deduplicate violations: don't re-report same program within this window
    private readonly Dictionary<string, DateTime> _recentViolations = new();
    private static readonly TimeSpan ViolationCooldown = TimeSpan.FromMinutes(5);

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

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
            await RunScanCycleAsync(stoppingToken);

            // убираем лишние пробелы/разные форматы времени в логах при рассинхроне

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

        foreach (var process in processes)
        {
            if (ct.IsCancellationRequested) break;

            try
            {
                var result = await CheckProcessAsync(process, policies, ct);
                checkedCount++;
                if (result == CheckResult.Matched)   matchedCount++;
                if (result == CheckResult.Violation) { matchedCount++; violationCount++; }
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
            "=== Scan complete. Checked: {checked}, Matched: {matched}, Violations: {v} ===",
            checkedCount, matchedCount, violationCount);
    }

    private enum CheckResult { NoMatch, Matched, Violation }

    private async Task<CheckResult> CheckProcessAsync(
        Process process,
        List<PolicyDto> policies,
        CancellationToken ct)
    {
        var processName = process.ProcessName;

        // 1. Policy match
        var policy = _evaluator.MatchPolicy(
            processName, policies, Environment.MachineName);

        if (policy is null)
        {
            _logger.LogTrace(
                "  [{pid}] {name} — no policy match (env={machine})",
                process.Id, processName, Environment.MachineName);
            return CheckResult.NoMatch;
        }

        _logger.LogDebug(
            "  [{pid}] {name} — matched policy [{policyId}] pattern='{pattern}' blockType={bt}",
            process.Id, processName, policy.Id, policy.ProgramPattern, policy.BlockType);


        // 2. Version detection (process name → folder → file name → FileVersionInfo)
        var version = _versionDetector.GetVersion(process);

        _logger.LogInformation(
            "  [{pid}] {name} → version: {v}",
            process.Id, processName, version ?? "(none)");

        // 3. Evaluate
        var (isViolation, action) = _evaluator.Evaluate(version, policy);

        if (!isViolation)
        {
            _logger.LogInformation(
                "  [{pid}] {name} v{v} — OK (min={min} max={max})",
                process.Id, processName,
                version ?? "?",
                policy.MinVersion ?? "—",
                policy.MaxVersion ?? "—");
            return CheckResult.Matched;
        }

        // 4. Cooldown
        var key = $"{processName}:{policy.Id}";
        if (_recentViolations.TryGetValue(key, out var lastReported)
            && DateTime.UtcNow - lastReported < ViolationCooldown)
        {
            var remaining = ViolationCooldown - (DateTime.UtcNow - lastReported);
            _logger.LogWarning(
                "  Suppress violation due to cooldown: key={key} lastReported={last} remaining={remaining} (policy='{pattern}')",
                key,
                lastReported,
                remaining,
                policy.ProgramPattern);

            return CheckResult.Matched;
        }


        _logger.LogWarning(
            "  *** VIOLATION [{pid}] {name} v{v} | policy='{pattern}' min={min} max={max} blockType={bt} → {action}",
            process.Id, processName,
            version ?? "unknown",
            policy.ProgramPattern,
            policy.MinVersion ?? "—",
            policy.MaxVersion ?? "—",
            policy.BlockType,
            action);

        // 5. Kill if HardBlock
        if (policy.BlockType >= 2)
        {
            _logger.LogWarning(
                "  HardBlock kill branch: process='{name}' pid={pid} policyId={policyId} pattern='{pattern}'",
                processName,
                process.Id,
                policy.Id,
                policy.ProgramPattern);

            TryKillProcessesInExeFolder(process, policy, actionCandidate: ref action);
        }


        _logger.LogInformation(
            "  Preparing violation payload: computer='{computer}' program='{program}' policyId='{policyId}' policyPattern='{pattern}' blockType={bt} message='{msg}'",
            Environment.MachineName,
            processName,
            policy.Id,
            policy.ProgramPattern,
            policy.BlockType,
            policy.Message);


        // 6. Report — include PolicyPattern so server/admin panel can display it
        var violation = new ViolationRequest
        {
            ComputerName    = Environment.MachineName,
            ProgramName     = processName,
            Version         = version ?? "",
            RequiredVersion = policy.MinVersion ?? "",
            UserAction      = action,
            UserName        = Environment.UserName,
            PolicyId        = policy.Id.ToString(),
            PolicyPattern   = policy.ProgramPattern,   // ← NEW
            Message         = policy.Message,
            BlockType       = policy.BlockType
        };

        _logger.LogInformation(
            "  Sending violation: process={process} policyId={policyId} pattern='{pattern}' blockType={bt} action={action} version='{ver}' requiredMin='{min}'",
            processName,
            violation.PolicyId,
            violation.PolicyPattern,
            violation.BlockType,
            violation.UserAction,
            violation.Version,
            violation.RequiredVersion);

        var sent = await _api.SendViolationAsync(violation, ct);
        if (sent)
        {
            _recentViolations[key] = DateTime.Now;

            _logger.LogInformation(
                "  Violation sent for {name} (cooldown started)", processName);
        }
        else
        {
            _logger.LogWarning(
                "  Could not send violation for {name} — will retry next cycle", processName);
        }


        return CheckResult.Violation;
    }

    private void TryKillProcessesInExeFolder(
        Process process,
        PolicyDto policy,
        ref string actionCandidate)
    {
        try
        {
            var exePath = process.MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                // Legacy fallback: if we can't resolve exe path, kill by ProcessName
                TryKillProcessByName(process, policy);
                actionCandidate = "Killed";
                return;
            }

            var exeFolder = Path.GetDirectoryName(exePath);
            if (string.IsNullOrWhiteSpace(exeFolder))
            {
                TryKillProcessByName(process, policy);
                actionCandidate = "Killed";
                return;
            }

            var folderName = Path.GetFileName(exeFolder);
            var fileNameNoExt = Path.GetFileNameWithoutExtension(exePath);

            // 1) version from process name
            var procVer = _versionDetector.ExtractFromProcessName(process.ProcessName);
            // 2) version from folder name
            var folderVer = _versionDetector.ExtractFromVersionForFolderName(folderName);
            // 3) version from file name (without extension)
            var fileVer = _versionDetector.ExtractFromVersionForFileName(fileNameNoExt);

            var procOk   = _versionPolicyChecker.VersionMeetsPolicy(procVer, policy);
            var folderOk = _versionPolicyChecker.VersionMeetsPolicy(folderVer, policy);
            var fileOk   = _versionPolicyChecker.VersionMeetsPolicy(fileVer, policy);

            _logger.LogWarning(
                "  HardBlock strict checks: process='{procName}' procVer='{procVer}' procOk={procOk}; folder='{folder}' folderVer='{folderVer}' folderOk={folderOk}; file='{file}' fileVer='{fileVer}' fileOk={fileOk} policy='{pattern}'",
                process.ProcessName,
                procVer ?? "(none)",
                procOk,
                exeFolder,
                folderVer ?? "(none)",
                folderOk,
                fileNameNoExt,
                fileVer ?? "(none)",
                fileOk,
                policy.ProgramPattern);

            // Rule 4: if folder and file versions don't match -> ban
            var folderFileMatch = _versionPolicyChecker.VersionsEqual(folderVer, fileVer);
            if (!folderFileMatch)
            {
                _logger.LogWarning(
                    "  HardBlock: folderVer and fileVer mismatch -> ban. folderVer='{folderVer}' fileVer='{fileVer}' exeFolder='{folder}'",
                    folderVer ?? "(none)",
                    fileVer ?? "(none)",
                    exeFolder);

                KillAllInFolder(process, exeFolder, policy, ref actionCandidate);
                return;
            }

            // Strict decision according to user's rules:
            // 1) if folderVer doesn't meet policy => kill
            if (!folderOk)
            {
                _logger.LogWarning(
                    "  HardBlock: folderOk=false -> ban. folderVer='{folderVer}' policy='{pattern}'",
                    folderVer ?? "(none)");

                KillAllInFolder(process, exeFolder, policy, ref actionCandidate);
                return;
            }

            // 2) if folderVer and fileVer are not equal -> ban (already handled earlier)

            // 3) if process version doesn't meet policy and with folder/file both do NOT meet policy => ban
            //    (по текущей реализации у нас folderOk==true, но оставим правило в явном виде)
            if (!procOk)
            {
                if (!folderOk && !fileOk)
                {
                    _logger.LogWarning(
                        "  HardBlock: procOk=false AND folderOk=false AND fileOk=false -> ban (procVer='{procVer}', folderVer='{folderVer}', fileVer='{fileVer}')",
                        procVer ?? "(none)",
                        folderVer ?? "(none)",
                        fileVer ?? "(none)");

                    KillAllInFolder(process, exeFolder, policy, ref actionCandidate);
                    return;
                }

                // В остальных случаях (в т.ч. folderOk==true) — не убиваем по правилу пользователя
                _logger.LogWarning(
                    "  HardBlock: procOk=false but conditions for ban not met -> skip kill",
                    procVer ?? "(none)");
                return;
            }

            // procOk=true and folderOk=true and folder/file versions match => don't kill



            _logger.LogWarning(
                "  HardBlock: all strict checks passed (procOk={procOk}, folderOk={folderOk}, fileOk={fileOk}) -> skip kill",
                procOk,
                folderOk,
                fileOk);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "HardBlock strict checks failed; fallback to ProcessName kill");
            TryKillProcessByName(process, policy);
            actionCandidate = "Killed";
        }
    }

    private void KillAllInFolder(
        Process process,
        string exeFolder,
        PolicyDto policy,
        ref string actionCandidate)
    {
        var all = Process.GetProcesses();
        int killed = 0;

        foreach (var p in all)
        {
            try
            {
                if (p.HasExited) continue;

                var pPath = p.MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(pPath)) continue;

                var pFolder = Path.GetDirectoryName(pPath);
                if (!string.Equals(pFolder, exeFolder, StringComparison.OrdinalIgnoreCase))
                    continue;

                p.Kill(entireProcessTree: true);
                killed++;
            }
            catch { /* ignore per-process */ }
            finally { p.Dispose(); }
        }

        _logger.LogWarning(
            "  HardBlock kill by exe folder='{folder}': killed={killed} for policy '{pattern}'",
            exeFolder,
            killed,
            policy.ProgramPattern);

        actionCandidate = "Killed";
    }


    private void TryKillProcessByName(Process process, PolicyDto policy)
    {
        try
        {
            var processName = process.ProcessName;
            var toKill = Process.GetProcessesByName(processName);
            if (toKill is null || toKill.Length == 0) return;

            int killed = 0;
            foreach (var p in toKill)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.Kill(entireProcessTree: true);
                        killed++;
                    }
                }
                catch (Exception killEx)
                {
                    _logger.LogWarning(
                        "  Failed to kill one instance {name} (PID={pid}): {err}",
                        p.ProcessName, p.Id, killEx.Message);
                }
                finally
                {
                    p.Dispose();
                }
            }

            _logger.LogWarning(
                "  Killed {count} process(es) with name='{name}' per policy '{pattern}'",
                killed,
                processName,
                policy.ProgramPattern);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "  Failed to kill processes for {name} (PID={pid})",
                process.ProcessName, process.Id);
        }
    }

    private bool VersionMeetsPolicy(string? detectedVer, PolicyDto policy)
    {
        // PolicyEvaluator expects a null as "No version info"; here we treat null as NOT OK for HardBlock.
        if (string.IsNullOrWhiteSpace(detectedVer))
            return false;

        var (isViolation, _) = _evaluator.Evaluate(detectedVer, policy);
        return !isViolation;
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
