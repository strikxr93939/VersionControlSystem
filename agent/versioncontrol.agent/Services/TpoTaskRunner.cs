using System.Diagnostics;
using System.Text;
using VersionControl.Agent.Models;

namespace VersionControl.Agent.Services;

/// <summary>
/// Выполняет задачи от сервера (TPO update/check)
/// </summary>
public class TpoTaskRunner
{
    private readonly ApiService _api;
    private readonly TpoSyncService _sync;
    private readonly ILogger<TpoTaskRunner> _logger;
    private readonly IConfiguration _config;
    
    // 0 = свободен, 1 = занят
    private int _busy;

    public TpoTaskRunner(
        ApiService api,
        TpoSyncService sync,
        ILogger<TpoTaskRunner> logger,
        IConfiguration config)
    {
        _api = api;
        _sync = sync;
        _logger = logger;
        _config = config;
    }

    /// <summary>
    /// Вызывается в каждом цикле сканирования. Проверяет наличие задач от сервера.
    /// </summary>
    public async Task CheckForTasksAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _busy) == 1) return;

        var tasks = await _api.GetPendingTasksAsync(Environment.MachineName, ct);
        if (tasks.Count == 0) return;

        var task = tasks[0];
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;

        _ = Task.Run(async () =>
        {
            try
            {
                await RunTaskAsync(task);
            }
            finally
            {
                Volatile.Write(ref _busy, 0);
            }
        }, ct);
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

            // Выполняем синхронизацию
            using var cts = new CancellationTokenSource(
                TimeSpan.FromMinutes(_config.GetValue("Tpo:TimeoutMinutes", 15)));

            var sync = await _sync.RunAsync(task.TaskType, cts.Token);

            if (sync.Success)
            {
                // Отчитываемся об успехе
                await _api.ReportTaskResultAsync(task.Id, new AgentTaskResult
                {
                    Status = "Completed",
                    ExitCode = 0,
                    Output = "TPO sync completed successfully"
                });
            }
            else
            {
                // Скрипт не найден / упал / таймаут — показываем причину в UI
                await _api.ReportTaskResultAsync(task.Id, new AgentTaskResult
                {
                    Status = "Failed",
                    ExitCode = -1,
                    Output = string.IsNullOrWhiteSpace(sync.LogText)
                        ? "TPO sync failed"
                        : sync.LogText
                });
            }

            _logger.LogInformation(
                "Agent task {id} finished (success={success})", task.Id, sync.Success);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Agent task {id} was cancelled", task.Id);
            await _api.ReportTaskResultAsync(task.Id, new AgentTaskResult
            {
                Status = "Cancelled",
                ExitCode = -2,
                Output = "Task was cancelled due to timeout"
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Agent task {id} crashed", task.Id);
            await _api.ReportTaskResultAsync(task.Id, new AgentTaskResult
            {
                Status = "Failed",
                ExitCode = -1,
                Output = $"Error: {ex.Message}\n{ex.StackTrace}"
            });
        }
    }
}