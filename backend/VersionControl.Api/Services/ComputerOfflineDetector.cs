using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.SignalR;
using VersionControl.Api.Hubs;
using VersionControl.Infrastructure.Persistence;

namespace VersionControl.Api.Services;

/// <summary>
/// Runs every 30 seconds. Marks any computer as offline
/// when its LastSeen timestamp is older than <see cref="OfflineThreshold"/>.
/// Broadcasts ComputerStatusChanged via SignalR for each transition.
/// </summary>
public class ComputerOfflineDetector : BackgroundService
{
    private static readonly TimeSpan OfflineThreshold = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan CheckInterval    = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHubContext<MonitoringHub> _hub;
    private readonly ILogger<ComputerOfflineDetector> _logger;

    public ComputerOfflineDetector(
        IServiceScopeFactory scopeFactory,
        IHubContext<MonitoringHub> hub,
        ILogger<ComputerOfflineDetector> logger)
    {
        _scopeFactory = scopeFactory;
        _hub          = hub;
        _logger       = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "ComputerOfflineDetector started (threshold={t}, check every {i})",
            OfflineThreshold, CheckInterval);

        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(CheckInterval, stoppingToken);

            try
            {
                await CheckOfflineAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in ComputerOfflineDetector");
            }
        }
    }

    private async Task CheckOfflineAsync(CancellationToken ct)
    {
        // Use await using so the scope is disposed correctly after the async work
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cutoff = DateTime.UtcNow - OfflineThreshold;

        var stale = await db.Computers
            .Where(c => c.IsOnline && c.LastSeen < cutoff)
            .ToListAsync(ct);

        if (stale.Count == 0)
            return;

        foreach (var c in stale)
        {
            c.IsOnline = false;

            _logger.LogWarning(
                "Computer {name} → OFFLINE (last seen {ago:F1} min ago)",
                c.Name,
                (DateTime.UtcNow - c.LastSeen).TotalMinutes);

            await _hub.Clients.All.SendAsync("ComputerStatusChanged", new
            {
                c.Id,
                c.Name,
                c.Workshop,
                c.IpAddress,
                c.IsOnline,
                c.LastSeen,
                c.LastUser,
                c.OSVersion
            }, ct);
        }

        await db.SaveChangesAsync(ct);

        _logger.LogInformation("Marked {count} computer(s) offline", stale.Count);
    }
}
