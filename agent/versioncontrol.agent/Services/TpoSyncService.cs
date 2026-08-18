using System.Diagnostics;
using System.Text;

namespace VersionControl.Agent.Services;

/// <summary>
/// Запускает PowerShell скрипт для синхронизации ТПО
/// </summary>
public class TpoSyncService
{
    private readonly ILogger<TpoSyncService> _logger;
    private readonly IConfiguration _config;
    private readonly ApiService _api;

    public TpoSyncService(
        ILogger<TpoSyncService> logger,
        IConfiguration config,
        ApiService api)
    {
        _logger = logger;
        _config = config;
        _api = api;
    }

    public async Task RunAsync(string taskType, CancellationToken ct)
    {
        var workshop = _config["Tpo:Workshop"] ?? "25";
        var scriptPath = _config["Tpo:ScriptPath"] ?? "batnikcheck_folders.ps1";
        var timeoutMinutes = _config.GetValue("Tpo:TimeoutMinutes", 30);

        _logger.LogInformation("TPO sync started. Workshop={workshop}, Task={taskType}", workshop, taskType);

        var result = new SyncResult
        {
            Workshop = workshop,
            TaskType = taskType,
            StartTime = DateTime.Now
        };

        try
        {
            // Определяем путь к скрипту
            var exeDir = AppContext.BaseDirectory;
            var fullScriptPath = Path.Combine(exeDir, scriptPath);

            if (!File.Exists(fullScriptPath))
            {
                _logger.LogError("Script not found: {path}", fullScriptPath);
                result.Success = false;
                result.Log.Add($"[ERROR] Script not found: {fullScriptPath}");
                result.LogText = string.Join(Environment.NewLine, result.Log);
                await _api.ReportTpoSyncAsync(result, ct);
                return;
            }

            _logger.LogInformation("Running script: {path}", fullScriptPath);

            // Запускаем PowerShell
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-ExecutionPolicy Bypass -File \"{fullScriptPath}\" -TaskType \"{taskType}\" -Workshop \"{workshop}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using var process = new Process { StartInfo = psi };

            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data != null)
                {
                    _logger.LogInformation("[TPO] {line}", e.Data);
                    result.Log.Add(e.Data);
                }
            };

            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                {
                    _logger.LogWarning("[TPO ERR] {line}", e.Data);
                    result.Log.Add($"[ERR] {e.Data}");
                }
            };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            // Ожидаем завершения с таймаутом
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(timeoutMinutes));

            try
            {
                await process.WaitForExitAsync(cts.Token);
                result.Success = process.ExitCode == 0;
                result.Log.Add($"Exit code: {process.ExitCode}");
                _logger.LogInformation("Script completed with exit code: {exitCode}", process.ExitCode);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch { /* ignore */ }

                result.Success = false;
                result.Log.Add($"[ERROR] Script timeout after {timeoutMinutes} minutes");
                _logger.LogWarning("TPO script timed out after {timeout} minutes", timeoutMinutes);
            }
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Log.Add($"[FATAL] {ex.Message}");
            _logger.LogError(ex, "TPO sync crashed");
        }
        finally
        {
            result.EndTime = DateTime.Now;
            result.LogText = string.Join(Environment.NewLine, result.Log);
            
            try
            {
                await _api.ReportTpoSyncAsync(result, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to report TPO sync result to API");
            }
        }
    }
}

/// <summary>
/// Результат синхронизации ТПО
/// </summary>
public sealed class SyncResult
{
    public string Workshop { get; set; } = "";
    public string TaskType { get; set; } = "";
    public bool Success { get; set; }
    public int Copied { get; set; }
    public int Moved { get; set; }
    public int Removed { get; set; }
    public int Errors { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public List<string> Log { get; } = new();
    public string LogText { get; set; } = "";
    
    private readonly HashSet<string> _copiedNames = new(StringComparer.OrdinalIgnoreCase);

    public void TrackCopied(string cleanName) => _copiedNames.Add(cleanName);
    public bool WasCopied(string cleanName) => _copiedNames.Contains(cleanName);
}