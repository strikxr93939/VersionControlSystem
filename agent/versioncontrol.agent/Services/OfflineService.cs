namespace VersionControl.Agent.Services;

/// <summary>
/// Detects Windows sleep/hibernate and proactively notifies the server
/// that this computer is OFFLINE.
///
/// NOTE: В текущей сборке System.Management может отсутствовать.
/// Поэтому здесь реализован безопасный механизм: при остановке сервиса агент
/// отправляет "service_stop" оффлайн. Остальное покрывается server-side
/// heartbeat timeout (ComputerOfflineDetector).
/// </summary>
public sealed class OfflineService : BackgroundService
{
    private readonly ApiService _api;
    private readonly ILogger<OfflineService> _logger;
    private readonly IConfiguration _config;

    public OfflineService(ApiService api, ILogger<OfflineService> logger, IConfiguration config)
    {
        _api = api;
        _logger = logger;
        _config = config;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("OfflineService started (fallback: service_stop + startup offline best-effort).");

        // Ensure offline is sent when the host is stopping (best effort)
        stoppingToken.Register(() =>
        {
            try
            {
                _logger.LogInformation("Host stopping — sending offline (best-effort)");
                _ = SendOfflineAsync("service_stop", CancellationToken.None);
            }
            catch
            {
                // ignore
            }
        });

        // Startup fallback: emit once immediately (and again after short delay).
        // This helps verify wiring and ensures we see the request in server logs.
        _ = Task.Run(async () =>
        {
            try
            {
                _logger.LogInformation(
                    "OfflineService startup fallback: sending offline immediate (machine={machine})",
                    Environment.MachineName);

                await SendOfflineAsync("startup_fallback_immediate", CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OfflineService failed for immediate fallback");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), CancellationToken.None);

                _logger.LogInformation(
                    "OfflineService startup fallback: sending offline delayed (machine={machine})",
                    Environment.MachineName);

                await SendOfflineAsync("startup_fallback_delayed", CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OfflineService failed for delayed fallback");
            }
        }, CancellationToken.None);

        // keep service alive
        await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
    }

    private async Task SendOfflineAsync(string reason, CancellationToken ct)
    {
        var payload = new
        {
            computerName = Environment.MachineName,
            userName = Environment.UserName,
            workshop = ScriptWorkshop.GetWorkshop(_config),
            reason,
            timestamp = DateTime.UtcNow
        };

        var sent = await _api.SendOfflineAsync(payload, ct);
        if (sent)
            _logger.LogInformation("Offline sent ({machine}) reason={reason}", Environment.MachineName, reason);
        else
            _logger.LogWarning("Offline send failed ({machine}) reason={reason}", Environment.MachineName, reason);
    }
}

