using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using VersionControl.Api.Hubs;
using VersionControl.Infrastructure.Persistence;

namespace VersionControl.Api.Controllers;

[ApiController]
[Route("api/computers")]
public class ComputersOfflineController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IHubContext<MonitoringHub> _hub;

    public ComputersOfflineController(AppDbContext db, IHubContext<MonitoringHub> hub)
    {
        _db = db;
        _hub = hub;
    }

    /// <summary>
    /// Mark computer as OFFLINE.
    /// Called by the agent when PC goes to sleep/hibernate.
    /// Keeps the computer row in DB (only updates IsOnline=false).
    /// </summary>
    [HttpPost("offline")]
    public async Task<IActionResult> Offline([FromBody] OfflineRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.ComputerName))
            return BadRequest("computerName is required");

        var computer = await _db.Computers
            .FirstOrDefaultAsync(x => x.Name.ToLower() == req.ComputerName.ToLower(), ct);

        if (computer is null)
        {
            // auto-register (same policy as heartbeat)
            computer = new VersionControl.Domain.Entities.Computer
            {
                Id = Guid.NewGuid(),
                Name = req.ComputerName,
                Workshop = req.Workshop ?? ""
            };
            _db.Computers.Add(computer);
        }

        computer.IsOnline = false;
        // Keep LastSeen fresh or not is a business decision.
        // We set LastSeen = now so UI sees when it last reported offline.
        computer.LastSeen = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(req.UserName))
            computer.LastUser = req.UserName;

        await _db.SaveChangesAsync(ct);

        await _hub.Clients.All.SendAsync("ComputerStatusChanged", new
        {
            computer.Id,
            computer.Name,
            computer.Workshop,
            computer.IpAddress,
            computer.IsOnline,
            computer.LastSeen,
            computer.LastUser,
            computer.OSVersion
        }, ct);

        return Ok();
    }
}

public class OfflineRequest
{
    public string ComputerName { get; set; } = string.Empty;
    public string? UserName { get; set; }
    public string? Workshop { get; set; }
    public string? Reason { get; set; }
    public DateTime Timestamp { get; set; }
}

