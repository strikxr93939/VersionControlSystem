using System.Diagnostics;
using System.Text;
using VersionControl.Agent.Models;

namespace VersionControl.Agent.Services;

/// <summary>
/// Picks up agent tasks (TPO update / check) and executes them.
///
/// Execution order:
///  1. Run the built-in <see cref="TpoSyncService"/> (copies files, checks duplicates,
///     moves foreign-workshop and orphan programs).
///  2. Optionally, if a custom .bat path is configured in <c>Tpo:UpdateScript</c> /
///     <c>Tpo:CheckScript</c>, run it afterwards (legacy hook).
///
/// Only one task runs at a time on this machine; the scan loop is never blocked.
/// </summary>
public class TpoTaskRunner
{
    private readonly ApiService     _api;
    private readonly TpoSyncService _sync;
    private readonly ILogger<TpoTaskRunner> _logger;
    private readonly IConfiguration _config;

    // 0 = free, 1 = running
    private int _busy;

    public TpoTaskRunner(
        ApiService     api,
        TpoSyncService sync,
        ILogger<TpoTaskRunner> logger,
        IConfiguration config)
    {
        _api    = api;
        _sync   = sync;
        _logger = logger;
        _config = config;
    }

    /// <summary>
    /// Called once per scan cycle. Returns immediately; the task runs in background.
    /// </summary>
    public async Task CheckForTasksAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _busy) == 1) return;

        var tasks = await _api.GetPendingTasksAsync(Environment.MachineName, ct);
        if (tasks.Count == 0) return;

        var task = tasks[0];
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;

        _ = Task.Run(() => RunTaskAsync(task), ct);
    }

    // ── Private ───────────────────────────────────────────────────────────

    private async Task RunTaskAsync(AgentTaskDto task)
    {
        try
        {
            _logger.LogInformation(
                "Starting agent task {id}: {type}", task.Id, task.TaskType);

            await _api.ReportTaskResultAsync(task.Id, new AgentTaskResult
            {
                Status = "Running"
            });

            // ── 1. Built-in sync ──────────────────────────────────────────
            using var cts = new CancellationTokenSource(
                TimeSpan.FromMinutes(_config.GetValue("Tpo:TimeoutMinutes", 15)));

            await _sync.RunAsync(task.TaskType, cts.Token);

            // Retrieve the sync log to include in the task output
            // (TpoSyncService posts its own report; here we just want the text for the task record)
            var syncLog = "(sync log available in TPO sync history)";

            // ── 2. Optional legacy .bat ───────────────────────────────────
            var scriptPath = ResolveScript(task.TaskType);
            var batOutput  = "";
            var exitCode   = 0;

            if (!string.IsNullOrWhiteSpace(scriptPath) && File.Exists(scriptPath))
            {
                _logger.LogInformation(
                    "Running legacy .bat for task {id}: {path}", task.Id, scriptPath);

                (exitCode, batOutput) = await RunBatchAsync(scriptPath, task, cts.Token);
            }

            var combined = string.IsNullOrWhiteSpace(batOutput)
                ? syncLog
                : $"{syncLog}\n\n--- .bat output ---\n{batOutput}";

            await _api.ReportTaskResultAsync(task.Id, new AgentTaskResult
            {
                Status   = exitCode == 0 ? "Completed" : "Failed",
                ExitCode = exitCode,
                Output   = combined
            });

            _logger.LogInformation(
                "Agent task {id} finished (exit {code})", task.Id, exitCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Agent task {id} crashed", task.Id);
            await _api.ReportTaskResultAsync(task.Id, new AgentTaskResult
            {
                Status   = "Failed",
                ExitCode = -1,
                Output   = "Agent exception: " + ex.Message
            });
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private string ResolveScript(string taskType)
    {
        var update = _config["Tpo:UpdateScript"] ?? "";
        var check  = _config["Tpo:CheckScript"]  ?? "";

        return taskType.Equals("CheckTPO", StringComparison.OrdinalIgnoreCase)
            ? (string.IsNullOrWhiteSpace(check) ? update : check)
            : update;
    }

    private async Task<(int exitCode, string output)> RunBatchAsync(
        string scriptPath, AgentTaskDto task, CancellationToken ct)
    {
        var args = $"/c \"\"{scriptPath}\" {task.TaskType} {task.Arguments}\"";

        var psi = new ProcessStartInfo
        {
            FileName               = "cmd.exe",
            Arguments              = args,
            WorkingDirectory       = Path.GetDirectoryName(scriptPath) ?? Environment.CurrentDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            UseShellExecute        = false,
            CreateNoWindow         = true
        };

        var sb = new StringBuilder();
        using var process = new Process { StartInfo = psi };

        process.OutputDataReceived += (_, e) => { if (e.Data != null) sb.AppendLine(e.Data); };
        process.ErrorDataReceived  += (_, e) => { if (e.Data != null) sb.AppendLine("[ERR] " + e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(true); } catch { /* ignore */ }
            sb.AppendLine("[ERR] Script timed out and was killed.");
            return (-2, Trim(sb.ToString()));
        }

        return (process.ExitCode, Trim(sb.ToString()));
    }

    private static string Trim(string s)
    {
        const int max = 20_000;
        return s.Length <= max ? s : s[^max..];
    }
}
