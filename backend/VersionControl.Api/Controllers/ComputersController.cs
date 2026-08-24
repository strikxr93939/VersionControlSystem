using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;
using VersionControl.Api.Hubs;
using VersionControl.Domain.Entities;
using VersionControl.Infrastructure.Persistence;

namespace VersionControl.Api.Controllers;

[ApiController]
[Route("api/computers")]
public class ComputersController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IHubContext<MonitoringHub> _hub;

    public ComputersController(AppDbContext db, IHubContext<MonitoringHub> hub)
    {
        _db = db;
        _hub = hub;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var computers = await _db.Computers
            .OrderBy(x => x.Name)
            .ToListAsync();

        return Ok(computers);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var computer = await _db.Computers
            .FirstOrDefaultAsync(x => x.Id == id);

        if (computer == null)
            return NotFound();

        return Ok(computer);
    }

    [HttpPost]
    public async Task<IActionResult> Create(Computer computer)
    {
        if (string.IsNullOrWhiteSpace(computer.Name))
            return BadRequest("Computer name is required");

        var exists = await _db.Computers
            .AnyAsync(x => x.Name == computer.Name);
        if (exists)
            return Conflict($"A computer named '{computer.Name}' already exists");

        computer.Id = Guid.NewGuid();
        computer.LastSeen = DateTime.UtcNow;

        _db.Computers.Add(computer);
        await _db.SaveChangesAsync();

        await _hub.Clients.All.SendAsync("ComputerStatusChanged", computer);
        return Ok(computer);
    }

    /// <summary>
    /// Bulk-add computers. Accepts a list; skips names that already exist.
    /// Returns the created items plus the names that were skipped.
    /// </summary>
    [HttpPost("bulk")]
    public async Task<IActionResult> CreateBulk(List<Computer> computers)
    {
        var existing = await _db.Computers
            .Select(x => x.Name)
            .ToListAsync();
        var existingSet = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);

        var created = new List<Computer>();
        var skipped = new List<string>();

        foreach (var c in computers)
        {
            if (string.IsNullOrWhiteSpace(c.Name) || !existingSet.Add(c.Name))
            {
                skipped.Add(c.Name ?? "(empty)");
                continue;
            }

            c.Id = Guid.NewGuid();
            c.LastSeen = DateTime.UtcNow;
            _db.Computers.Add(c);
            created.Add(c);
        }

        if (created.Count > 0)
        {
            await _db.SaveChangesAsync();
            await _hub.Clients.All.SendAsync("ComputerStatusChanged", null);
        }

        return Ok(new { created, skipped });
    }

    /// <summary>
    /// Heartbeat from agent. Called every ~30 s.
    /// Creates the computer record if it doesn't exist yet (auto-registration).
    /// Updates IsOnline = true, LastSeen, LastUser, IpAddress, OSVersion.
    /// Broadcasts ComputerStatusChanged via SignalR so admin panels update instantly.
    /// </summary>
    [HttpPost("heartbeat")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> Heartbeat([FromBody] HeartbeatRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ComputerName))
            return BadRequest("ComputerName is required");

        var computer = await _db.Computers
            .FirstOrDefaultAsync(x =>
                x.Name.ToLower() == request.ComputerName.ToLower());

        bool isNew = computer is null;

        if (isNew)
        {
            computer = new Computer
            {
                Id       = Guid.NewGuid(),
                Name     = request.ComputerName,
                Workshop = request.Workshop ?? "",
            };
            _db.Computers.Add(computer);
        }

        computer!.IsOnline  = true;
        computer.LastSeen   = DateTime.UtcNow;
        computer.LastUser   = request.UserName   ?? computer.LastUser;
        computer.IpAddress  = request.IpAddress  ?? computer.IpAddress;
        computer.OSVersion  = request.OSVersion  ?? computer.OSVersion;

        // Авто-регистрация через агент: если цех ещё не задан, заполняем из конфига агента.
        if (string.IsNullOrWhiteSpace(computer.Workshop) && !string.IsNullOrWhiteSpace(request.Workshop))
            computer.Workshop = request.Workshop;

        await _db.SaveChangesAsync();

        var dto = new
        {
            computer.Id,
            computer.Name,
            computer.Workshop,
            computer.IpAddress,
            computer.IsOnline,
            computer.LastSeen,
            computer.LastUser,
            computer.OSVersion
        };
        await _hub.Clients.All.SendAsync("ComputerStatusChanged", dto);

        return Ok(new { registered = isNew, computer.Id });
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(Guid id, Computer request)
    {
        var computer = await _db.Computers
            .FirstOrDefaultAsync(x => x.Id == id);

        if (computer == null)
            return NotFound();

        if (!string.Equals(computer.Name, request.Name, StringComparison.OrdinalIgnoreCase))
        {
            var clash = await _db.Computers
                .AnyAsync(x => x.Id != id && x.Name == request.Name);
            if (clash)
                return Conflict($"A computer named '{request.Name}' already exists");
        }

        computer.Name      = request.Name;
        computer.Workshop  = request.Workshop;
        computer.IpAddress = request.IpAddress;
        computer.IsOnline  = request.IsOnline;
        computer.LastUser  = request.LastUser;
        computer.OSVersion = request.OSVersion;

        await _db.SaveChangesAsync();
        await _hub.Clients.All.SendAsync("ComputerStatusChanged", computer);
        return Ok(computer);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var computer = await _db.Computers
            .FirstOrDefaultAsync(x => x.Id == id);

        if (computer == null)
            return NotFound();

        _db.Computers.Remove(computer);
        await _db.SaveChangesAsync();

        await _hub.Clients.All.SendAsync("ComputerStatusChanged", null);
        return Ok();
    }
}

/// <summary>
/// Request body for POST /api/computers/heartbeat.
/// БАГ #8 ИСПРАВЛЕН: явные JsonPropertyName атрибуты гарантируют правильную
/// десериализацию camelCase JSON от агента независимо от глобальных настроек.
/// </summary>
public class HeartbeatRequest
{
    /// <summary>Environment.MachineName from the agent</summary>
    [JsonPropertyName("computerName")]
    public string ComputerName { get; set; } = string.Empty;

    [JsonPropertyName("userName")]
    public string? UserName  { get; set; }

    [JsonPropertyName("ipAddress")]
    public string? IpAddress { get; set; }

    [JsonPropertyName("osVersion")]
    public string? OSVersion { get; set; }

    [JsonPropertyName("workshop")]
    public string? Workshop  { get; set; }
}
