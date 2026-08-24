using System.Net;
using System.Net.Http.Json;

namespace VersionControl.Agent.Services;

/// <summary>
/// Sends a heartbeat to POST /api/computers/heartbeat every 30 seconds.
/// This keeps the computer record IsOnline=true and LastSeen fresh.
/// If the API is unreachable the error is logged but the agent continues normally.
/// </summary>
public class HeartbeatService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly ApiService _api;
    private readonly ILogger<HeartbeatService> _logger;
    private readonly IConfiguration _config;

    public HeartbeatService(ApiService api, ILogger<HeartbeatService> logger, IConfiguration config)
    {
        _api    = api;
        _logger = logger;
        _config = config;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "HeartbeatService started (interval={i})", Interval);

        // Send one heartbeat right away on startup so the server sees us immediately
        await SendHeartbeatAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(Interval, stoppingToken);

            try
            {
                await SendHeartbeatAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Heartbeat error (will retry in {i})", Interval);
            }
        }

        _logger.LogInformation("HeartbeatService stopped.");
    }

    private async Task SendHeartbeatAsync(CancellationToken ct)
    {
        var payload = new
        {
            computerName = Environment.MachineName,
            userName     = Environment.UserName,
            ipAddress    = GetLocalIp(),
            osVersion    = Environment.OSVersion.VersionString,
            workshop     = ScriptWorkshop.GetWorkshop(_config)
        };

        var sent = await _api.SendHeartbeatAsync(payload, ct);

        if (sent)
            _logger.LogDebug(
                "Heartbeat OK ({machine})", Environment.MachineName);
        else
            _logger.LogWarning(
                "Heartbeat failed — server may be unreachable");
    }

    /// <summary>Returns the first non-loopback IPv4 address, or empty string.</summary>
    private static string GetLocalIp()
    {
        try
        {
            return Dns.GetHostAddresses(Dns.GetHostName())
                .FirstOrDefault(a =>
                    a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                    && !IPAddress.IsLoopback(a))
                ?.ToString() ?? "";
        }
        catch
        {
            return "";
        }
    }
}
