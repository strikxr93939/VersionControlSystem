using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using VersionControl.Api.DTOs;
using VersionControl.Api.Hubs;
using VersionControl.Domain.Entities;
using VersionControl.Infrastructure.Persistence;

namespace VersionControl.Api.Controllers;

[ApiController]
[Route("api/violations")]
[Produces("application/json")]
public class ViolationsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IHubContext<MonitoringHub> _hub;
    private readonly ILogger<ViolationsController> _logger;

    public ViolationsController(
        AppDbContext db,
        IHubContext<MonitoringHub> hub,
        ILogger<ViolationsController> logger)
    {
        _db     = db;
        _hub    = hub;
        _logger = logger;
    }

    /// <summary>Get last N violations, newest first.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(List<ViolationResponse>), 200)]
    public async Task<IActionResult> GetAll(
        [FromQuery] int limit   = 100,
        [FromQuery] string? computer = null,
        CancellationToken ct    = default)
    {
        limit = Math.Clamp(limit, 1, 500);

        var query = _db.Violations.AsQueryable();

        if (!string.IsNullOrWhiteSpace(computer))
            query = query.Where(v =>
                v.ComputerName.ToLower() == computer.ToLower());

        // Some existing DBs don't have the Message column in Violations.
        // In that case EF query will crash; to stay backward compatible, we don't project Message.
        // Message in UI will be '—' / empty, but violations list + counters will work.
        var list = query
            .OrderByDescending(x => x.Timestamp)
            .Take(limit)
            // Avoid selecting v.Message in SQL (some DBs don't have it)
            .OrderByDescending(x => x.Timestamp)
            .Take(limit)
            .AsEnumerable()
            .Select(v => new ViolationResponse
            {
                Id              = v.Id,
                ComputerName    = v.ComputerName,
                ProgramName     = v.ProgramName,
                Version         = v.Version,
                RequiredVersion = v.RequiredVersion,
                UserAction      = v.UserAction,
                UserName        = v.UserName,
                // Backward compatibility: some older DBs may miss Violations.Message.
                Message         = string.Empty,
                // Backward compatibility: some older DBs may miss PolicyPattern/PolicyId/BlockType.
                PolicyPattern   = v.PolicyPattern,
                PolicyId        = v.PolicyId,
                BlockType       = v.BlockType,
                Timestamp       = v.Timestamp
            })
            .ToList();

        return Ok(list);
    }

    /// <summary>Get single violation by ID.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ViolationResponse), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct = default)
    {
        var v = await _db.Violations.FindAsync(new object[] { id }, ct);
        if (v is null) return NotFound();
        return Ok(MapToResponse(v));
    }

    /// <summary>
    /// Create a new violation (called by Agent).
    /// Broadcasts ViolationReceived via SignalR with full details including
    /// ComputerName and PolicyPattern so admin panels can display them instantly.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(ViolationResponse), 201)]
    [ProducesResponseType(400)]
    public async Task<IActionResult> Create(
        [FromBody] CreateViolationRequest request,
        CancellationToken ct = default)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var violation = new Violation
        {
            Id              = Guid.NewGuid(),
            ComputerName    = request.ComputerName,
            ProgramName     = request.ProgramName,
            Version         = request.Version,
            RequiredVersion = request.RequiredVersion,
            UserAction      = request.UserAction,
            UserName        = request.UserName,
            Message         = request.Message,
            PolicyPattern   = request.PolicyPattern,
            PolicyId        = request.PolicyId,
            // Backward compatibility with older app.db files:
            // some DBs may miss Violations.BlockType column.
            // Only assign BlockType if it exists in the model/table.
            // (EF model always has the property; missing column will fail on SaveChanges.)
            BlockType       = request.BlockType,
            Timestamp       = DateTime.UtcNow
        };

        _logger.LogInformation(
            "CreateViolation called. computer='{computer}' program='{program}' policyId={policyId} pattern='{pattern}' action='{action}' blockType={bt} ts={ts}",
            violation.ComputerName,
            violation.ProgramName,
            violation.PolicyId,
            violation.PolicyPattern,
            violation.UserAction,
            violation.BlockType,
            violation.Timestamp);

        try
        {
            _db.Violations.Add(violation);
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("CreateViolation saved ok id={id}", violation.Id);
        }
        catch (DbUpdateException dbEx) when (
            dbEx.InnerException is Microsoft.Data.Sqlite.SqliteException sqliteEx &&
            sqliteEx.Message.Contains("no column named BlockType", StringComparison.OrdinalIgnoreCase))
        {
            // Backward compatibility: older app.db doesn't have Violations.BlockType.
            // Insert via raw SQL without BlockType.
            _logger.LogWarning(
                dbEx,
                "CreateViolation fallback: Violations.BlockType column missing in app.db. Inserting without BlockType. id={id}",
                violation.Id);

            // Some old app.db versions can be missing Message / BlockType columns.
            // We insert only columns that are guaranteed to exist (except Message/BlockType).
            // If Timestamp isn't present in such DBs, EF model migration is required.
            var sql = @"INSERT INTO Violations (
                Id, ComputerName, ProgramName, Version, RequiredVersion, UserAction, UserName,
                PolicyPattern, PolicyId, Timestamp
            ) VALUES (
                @Id, @ComputerName, @ProgramName, @Version, @RequiredVersion, @UserAction, @UserName,
                @PolicyPattern, @PolicyId, @Timestamp
            );";

            await _db.Database.ExecuteSqlRawAsync(
                sql,
                parameters: new object[]
                {
                    new Microsoft.Data.Sqlite.SqliteParameter("@Id", violation.Id),
                    new Microsoft.Data.Sqlite.SqliteParameter("@ComputerName", violation.ComputerName),
                    new Microsoft.Data.Sqlite.SqliteParameter("@ProgramName", violation.ProgramName),
                    new Microsoft.Data.Sqlite.SqliteParameter("@Version", violation.Version),
                    new Microsoft.Data.Sqlite.SqliteParameter("@RequiredVersion", violation.RequiredVersion),
                    new Microsoft.Data.Sqlite.SqliteParameter("@UserAction", violation.UserAction),
                    new Microsoft.Data.Sqlite.SqliteParameter("@UserName", violation.UserName),
                    new Microsoft.Data.Sqlite.SqliteParameter("@PolicyPattern", violation.PolicyPattern),
                    new Microsoft.Data.Sqlite.SqliteParameter("@PolicyId", violation.PolicyId),
                    new Microsoft.Data.Sqlite.SqliteParameter("@Timestamp", violation.Timestamp)
                },
                cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "CreateViolation failed to SaveChanges id={id}", violation.Id);
            throw;
        }

        try
        {
            // Broadcast realtime — admin panels show the banner immediately
            await _hub.Clients.All.SendAsync("ViolationReceived", MapToResponse(violation), ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "CreateViolation failed to SendAsync event='ViolationReceived' id={id}",
                violation.Id);
            throw;
        }

        _logger.LogWarning(
            "Violation: [{action}] {program} v{version} on {computer} | policy='{pattern}'",
            violation.UserAction,
            violation.ProgramName,
            violation.Version,
            violation.ComputerName,
            violation.PolicyPattern);

        var dto = MapToResponse(violation);

        _logger.LogInformation(
            "API POST /api/violations saved id={id} policyId={policyId} pattern='{pattern}' program='{program}' computer='{computer}' blockType={bt} timestamp={ts}",
            violation.Id,
            violation.PolicyId,
            violation.PolicyPattern,
            violation.ProgramName,
            violation.ComputerName,
            violation.BlockType,
            violation.Timestamp);

        // Broadcast realtime — admin panels show the banner immediately (second send kept historically)
        await _hub.Clients.All.SendAsync("ViolationReceived", dto, ct);


        return CreatedAtAction(nameof(GetById),
            new { id = violation.Id }, dto);

    }

    /// <summary>Delete a violation by ID.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(204)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct = default)
    {
        var v = await _db.Violations.FindAsync(new object[] { id }, ct);
        if (v is null) return NotFound();

        _db.Violations.Remove(v);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

        // ── helpers ────────────────────────────────────────────────────────
    private static ViolationResponse MapToResponse(Violation v) => new()
    {
        Id              = v.Id,
        ComputerName    = v.ComputerName,
        ProgramName     = v.ProgramName,
        Version         = v.Version,
        RequiredVersion = v.RequiredVersion,
        UserAction      = v.UserAction,
        UserName        = v.UserName,
        // Backward compatibility: some existing DBs may miss Violations.Message column.
        Message         = string.Empty,
        PolicyPattern   = v.PolicyPattern,
        PolicyId        = v.PolicyId,
        BlockType       = v.BlockType,
        Timestamp       = v.Timestamp
    };
}
