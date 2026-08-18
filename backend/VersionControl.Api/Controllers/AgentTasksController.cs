using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using VersionControl.Api.DTOs;
using VersionControl.Api.Hubs;
using VersionControl.Domain.Entities;
using VersionControl.Infrastructure.Persistence;

namespace VersionControl.Api.Controllers;

[ApiController]
[Route("api/agent-tasks")]
[Produces("application/json")]
public class AgentTasksController : ControllerBase
{
    private static readonly string[] AllowedTypes = { "UpdateTPO", "CheckTPO" };

    private const string PendingStatus  = "Pending";
    private const string RunningStatus  = "Running";

    private readonly AppDbContext _db;
    private readonly IHubContext<MonitoringHub> _hub;
    private readonly ILogger<AgentTasksController> _logger;

    public AgentTasksController(
        AppDbContext db,
        IHubContext<MonitoringHub> hub,
        ILogger<AgentTasksController> logger)
    {
        _db = db;
        _hub = hub;
        _logger = logger;
    }

    /// <summary>Recent task history (for the Admin panel). Optionally filtered by computer.</summary>
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? computerName = null,
        [FromQuery] int limit = 100,
        CancellationToken ct = default)
    {
        var query = _db.AgentTasks.AsQueryable();

        if (!string.IsNullOrWhiteSpace(computerName))
            query = query.Where(t => t.ComputerName == computerName);

        var list = await query
            .OrderByDescending(t => t.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .Select(t => Map(t))
            .ToListAsync(ct);

        return Ok(list);
    }

    /// <summary>Single task.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct = default)
    {
        var t = await _db.AgentTasks.FindAsync(new object[] { id }, ct);
        return t is null ? NotFound() : Ok(Map(t));
    }

    /// <summary>
    /// Агент опрашивает этот endpoint каждые 10 с чтобы получить свои задачи.
    /// БАГ ИСПРАВЛЕН: параметр был string (не nullable) — ASP.NET возвращал 400
    /// ещё до входа в метод если параметр не передан или пустой.
    /// Теперь string? с явной проверкой внутри.
    /// </summary>
    [HttpGet("pending")]
    public async Task<IActionResult> GetPending(
        [FromQuery] string? computerName = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(computerName))
            return BadRequest("computerName is required");

        var list = await _db.AgentTasks
            .Where(t => t.ComputerName == computerName && t.Status == "Pending")
            .OrderBy(t => t.CreatedAt)
            .Select(t => Map(t))
            .ToListAsync(ct);

        return Ok(list);
    }

    /// <summary>Admin panel queues a task for an agent.</summary>
    [HttpPost]
    public async Task<IActionResult> Create(
        [FromBody] CreateAgentTaskRequest request,
        CancellationToken ct = default)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        if (!AllowedTypes.Contains(request.TaskType, StringComparer.OrdinalIgnoreCase))
            return BadRequest($"TaskType must be one of: {string.Join(", ", AllowedTypes)}");

        var task = new AgentTask
        {
            Id           = Guid.NewGuid(),
            ComputerName = request.ComputerName.Trim(),
            TaskType     = request.TaskType,
            Arguments    = request.Arguments ?? string.Empty,
            Status       = "Pending",
            CreatedAt    = DateTime.UtcNow,
            CreatedBy    = string.IsNullOrWhiteSpace(request.CreatedBy) ? "admin" : request.CreatedBy
        };

        _db.AgentTasks.Add(task);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Agent task queued: {type} for {computer}",
            task.TaskType, task.ComputerName);

        await _hub.Clients.All.SendAsync("AgentTaskUpdated", Map(task), ct);
        return CreatedAtAction(nameof(GetById), new { id = task.Id }, Map(task));
    }

    /// <summary>Агент отчитывается о прогрессе / завершении задачи.</summary>
    [HttpPost("{id:guid}/result")]
    public async Task<IActionResult> ReportResult(
        Guid id,
        [FromBody] AgentTaskResultRequest request,
        CancellationToken ct = default)
    {
        var task = await _db.AgentTasks.FindAsync(new object[] { id }, ct);
        if (task is null) return NotFound();

        task.Status   = request.Status;
        task.ExitCode = request.ExitCode;

        if (!string.IsNullOrEmpty(request.Output))
            task.Output = request.Output;

        if (request.Status == "Running" && task.StartedAt is null)
            task.StartedAt = DateTime.UtcNow;

        if (request.Status is "Completed" or "Failed")
            task.CompletedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Agent task {id} → {status} (exit {code})",
            task.Id, task.Status, task.ExitCode);

        await _hub.Clients.All.SendAsync("AgentTaskUpdated", Map(task), ct);
        return Ok(Map(task));
    }

    /// <summary>Bulk queue UpdateTPO tasks for many computers.</summary>
    /// <remarks>
    /// Endpoint: POST /api/agent-tasks/bulk-update-tpo
    /// Queues UpdateTPO for all computers in DB.
    /// Optional: if checkExisting=true then skips computers that already have Pending/Running UpdateTPO.
    /// </remarks>
    [HttpPost("bulk-update-tpo")]
    public async Task<IActionResult> BulkUpdateTpo(
        [FromBody] BulkUpdateTpoRequest request,
        CancellationToken ct = default)
    {
        request ??= new BulkUpdateTpoRequest();

        if (request.TaskType is not null && !string.Equals(request.TaskType, "UpdateTPO", StringComparison.OrdinalIgnoreCase))
            return BadRequest("Only UpdateTPO is supported by this endpoint.");

        var checkExisting = request.CheckExistingPendingRunning;

        var computersQuery = _db.Computers.AsQueryable();
        if (!string.IsNullOrWhiteSpace(request.Workshop))
        {
            var workshop = request.Workshop.Trim();
            computersQuery = computersQuery.Where(c =>
                c.Workshop != null &&
                c.Workshop.Equals(workshop, StringComparison.OrdinalIgnoreCase));
        }

        var computerNames = await computersQuery
            .Select(c => c.Name)
            .ToListAsync(ct);


        var skippedAlreadyBusy = 0;
        var queued = 0;
        var missing = new List<string>();
        var createdIds = new List<Guid>();

        // Guard: if empty DB
        if (computerNames.Count == 0)
        {
            return Ok(new
            {
                queued = 0,
                skippedAlreadyBusy = 0,
                missing = missing,
                createdIds = createdIds
            });
        }

        HashSet<string> busySet = new(StringComparer.OrdinalIgnoreCase);
        if (checkExisting)
        {
            var busy = await _db.AgentTasks
                .Where(t => (t.Status == PendingStatus || t.Status == RunningStatus) &&
                            t.TaskType == "UpdateTPO")
                .Select(t => t.ComputerName)
                .Distinct()
                .ToListAsync(ct);

            busySet = new HashSet<string>(busy, StringComparer.OrdinalIgnoreCase);
        }

        foreach (var computerName in computerNames)
        {
            if (string.IsNullOrWhiteSpace(computerName))
                continue;

            if (checkExisting && busySet.Contains(computerName))
            {
                skippedAlreadyBusy++;
                continue;
            }

            var task = new AgentTask
            {
                Id           = Guid.NewGuid(),
                ComputerName = computerName.Trim(),
                TaskType     = "UpdateTPO",
                Arguments    = request.Arguments ?? string.Empty,
                Status       = PendingStatus,
                CreatedAt    = DateTime.UtcNow,
                CreatedBy    = string.IsNullOrWhiteSpace(request.CreatedBy) ? "admin" : request.CreatedBy
            };

            _db.AgentTasks.Add(task);
            queued++;
            createdIds.Add(task.Id);
        }

        await _db.SaveChangesAsync(ct);

        // One broadcast is enough; UI can pull history if needed.
        await _hub.Clients.All.SendAsync("AgentTaskUpdated", null, ct);

        _logger.LogInformation(
            "Bulk UpdateTPO queued. totalComputers={total} queued={queued} skippedBusy={skipped} checkExisting={checkExisting}",
            computerNames.Count, queued, skippedAlreadyBusy, checkExisting);

        return Ok(new
        {
            queued,
            skippedAlreadyBusy,
            missing,
            createdIds,
            workshop = request.Workshop
        });

    }

    public class BulkUpdateTpoRequest
    {
        /// <summary>Only UpdateTPO is allowed; kept for future extensibility.</summary>
        public string? TaskType { get; set; }

        /// <summary>
        /// Если задан — ставим UpdateTPO только на компьютеры с этим workshop (цехом).
        /// Ожидаем значения вида "5", "7", "19", "25".
        /// </summary>
        public string? Workshop { get; set; }

        public string? CreatedBy { get; set; }

        public string? Arguments { get; set; }

        /// <summary>
        /// If true — skips computers that already have Pending/Running UpdateTPO.
        /// </summary>
        public bool CheckExistingPendingRunning { get; set; } = true;
    }


    /// <summary>Delete a task from history.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct = default)
    {
        var task = await _db.AgentTasks.FindAsync(new object[] { id }, ct);
        if (task is null) return NotFound();

        _db.AgentTasks.Remove(task);
        await _db.SaveChangesAsync(ct);

        await _hub.Clients.All.SendAsync("AgentTaskUpdated", null, ct);
        return NoContent();
    }

    private static AgentTaskResponse Map(AgentTask t) => new()
    {
        Id           = t.Id,
        ComputerName = t.ComputerName,
        TaskType     = t.TaskType,
        Status       = t.Status,
        Arguments    = t.Arguments,
        ExitCode     = t.ExitCode,
        Output       = t.Output,
        CreatedAt    = t.CreatedAt,
        StartedAt    = t.StartedAt,
        CompletedAt  = t.CompletedAt,
        CreatedBy    = t.CreatedBy
    };
}
