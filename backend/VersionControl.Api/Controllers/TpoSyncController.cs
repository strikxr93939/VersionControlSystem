using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using VersionControl.Api.Hubs;
using VersionControl.Infrastructure.Persistence;

namespace VersionControl.Api.Controllers;

/// <summary>
/// Receives TPO sync reports posted by agents and exposes them to the admin panel.
/// </summary>
[ApiController]
[Route("api/tpo-sync")]
[Produces("application/json")]
public class TpoSyncController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IHubContext<MonitoringHub> _hub;
    private readonly ILogger<TpoSyncController> _logger;

    public TpoSyncController(
        AppDbContext db,
        IHubContext<MonitoringHub> hub,
        ILogger<TpoSyncController> logger)
    {
        _db     = db;
        _hub    = hub;
        _logger = logger;
    }

    // ── Receive report from agent ─────────────────────────────────────────

    /// <summary>
    /// POST /api/tpo-sync/report
    /// Called by the agent after each TPO sync or check operation.
    /// </summary>
    [HttpPost("report")]
    public async Task<IActionResult> Report(
        [FromBody] TpoSyncReportRequest req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.ComputerName))
            return BadRequest("computerName is required");

        // БАГ #5 ИСПРАВЛЕН: используем параметризованный запрос вместо интерполяции строк.
        // Ручная замена кавычек (Replace("'","''")) недостаточна против SQL-инъекций.
        _db.Database.ExecuteSqlRaw(@"
            INSERT INTO TpoSyncReports
                (Id, ComputerName, Workshop, TaskType, Success, Copied, Moved,
                 Removed, Errors, Log, Timestamp)
            VALUES
                ({0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10})",
            Guid.NewGuid().ToString(),
            req.ComputerName,
            req.Workshop ?? "",
            req.TaskType ?? "",
            req.Success ? 1 : 0,
            req.Copied,
            req.Moved,
            req.Removed,
            req.Errors,
            req.Log ?? "",
            req.Timestamp.ToString("O"));

        _logger.LogInformation(
            "TPO sync report from {computer}: {type} — copied={c} moved={m} errors={e}",
            req.ComputerName, req.TaskType, req.Copied, req.Moved, req.Errors);

        await _hub.Clients.All.SendAsync("TpoSyncReported", req, ct);
        return Ok(new { received = true });
    }

    // ── Query history ─────────────────────────────────────────────────────

    /// <summary>
    /// GET /api/tpo-sync/history?computerName=X&amp;limit=50
    /// Returns recent sync reports.
    /// БАГ #5 ИСПРАВЛЕН: параметризованный запрос вместо интерполяции строки с именем компьютера.
    /// </summary>
    [HttpGet("history")]
    public IActionResult GetHistory(
        [FromQuery] string? computerName = null,
        [FromQuery] int limit = 50)
    {
        limit = Math.Clamp(limit, 1, 500);

        try
        {
            var conn = _db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open)
                conn.Open();

            using var cmd = conn.CreateCommand();

            if (string.IsNullOrWhiteSpace(computerName))
            {
                cmd.CommandText = @"
                    SELECT Id, ComputerName, Workshop, TaskType, Success, Copied,
                           Moved, Removed, Errors, Log, Timestamp
                    FROM TpoSyncReports
                    ORDER BY Timestamp DESC
                    LIMIT @limit";

                var p = cmd.CreateParameter();
                p.ParameterName = "@limit";
                p.Value = limit;
                cmd.Parameters.Add(p);
            }
            else
            {
                cmd.CommandText = @"
                    SELECT Id, ComputerName, Workshop, TaskType, Success, Copied,
                           Moved, Removed, Errors, Log, Timestamp
                    FROM TpoSyncReports
                    WHERE ComputerName = @computerName
                    ORDER BY Timestamp DESC
                    LIMIT @limit";

                var p1 = cmd.CreateParameter();
                p1.ParameterName = "@computerName";
                p1.Value = computerName;
                cmd.Parameters.Add(p1);

                var p2 = cmd.CreateParameter();
                p2.ParameterName = "@limit";
                p2.Value = limit;
                cmd.Parameters.Add(p2);
            }

            var rows = new List<Dictionary<string, object?>>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var row = new Dictionary<string, object?>();
                for (var i = 0; i < reader.FieldCount; i++)
                    row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                rows.Add(row);
            }
            return Ok(rows);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to query TpoSyncReports");
            return StatusCode(500, "Could not read sync history");
        }
    }
}

// ── Request model ─────────────────────────────────────────────────────────

public class TpoSyncReportRequest
{
    public string   ComputerName { get; set; } = "";
    public string?  Workshop     { get; set; }
    public string?  TaskType     { get; set; }
    public bool     Success      { get; set; }
    public int      Copied       { get; set; }
    public int      Moved        { get; set; }
    public int      Removed      { get; set; }
    public int      Errors       { get; set; }
    public string?  Log          { get; set; }
    public DateTime Timestamp    { get; set; }
}
