using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using VersionControl.Api.DTOs;
using VersionControl.Api.Hubs;
using VersionControl.Domain.Entities;
using VersionControl.Infrastructure.Persistence;

namespace VersionControl.Api.Controllers;

[ApiController]
[Route("api/policies")]
[Produces("application/json")]
public class PoliciesController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IHubContext<MonitoringHub> _hub;
    private readonly ILogger<PoliciesController> _logger;

    public PoliciesController(
        AppDbContext db,
        IHubContext<MonitoringHub> hub,
        ILogger<PoliciesController> logger)
    {
        _db     = db;
        _hub    = hub;
        _logger = logger;
    }

    /// <summary>Get all policies. Agent calls this to load active policies.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(List<PolicyResponse>), 200)]
    public async Task<IActionResult> GetAll(
        [FromQuery] bool? activeOnly = null,
        CancellationToken ct = default)
    {
        var query = _db.Policies.AsQueryable();

        if (activeOnly == true)
            query = query.Where(p => p.IsActive);

        var list = await query
            .OrderByDescending(p => p.StartTime)
            .Select(p => new PolicyResponse
            {
                Id             = p.Id,
                ProgramPattern = p.ProgramPattern,
                MinVersion     = p.MinVersion,
                MaxVersion     = p.MaxVersion,
                BlockType      = (int)p.BlockType,
                Workshop       = p.Workshop,
                StartTime      = p.StartTime,
                EndTime        = p.EndTime,
                Exceptions     = p.Exceptions,
                Message        = p.Message,
                IsActive       = p.IsActive
            })
            .ToListAsync(ct);

        _logger.LogDebug("GET /api/policies → {count} items", list.Count);
        return Ok(list);
    }

    /// <summary>Archive of deleted policies, with deletion reasons.</summary>
    [HttpGet("deleted")]
    [ProducesResponseType(typeof(List<PolicyDeletionLogResponse>), 200)]
    public async Task<IActionResult> GetDeleted(CancellationToken ct = default)
    {
        var list = await _db.PolicyDeletionLogs
            .OrderByDescending(x => x.DeletedAt)
            .Select(x => new PolicyDeletionLogResponse
            {
                Id             = x.Id,
                PolicyId       = x.PolicyId,
                ProgramPattern = x.ProgramPattern,
                MinVersion     = x.MinVersion,
                MaxVersion     = x.MaxVersion,
                BlockType      = x.BlockType,
                Workshop       = x.Workshop,
                Message        = x.Message,
                WasActive      = x.WasActive,
                Reason         = x.Reason,
                DeletedBy      = x.DeletedBy,
                DeletedAt      = x.DeletedAt
            })
            .ToListAsync(ct);

        return Ok(list);
    }

    /// <summary>Get single policy.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(PolicyResponse), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct = default)
    {
        var p = await _db.Policies.FindAsync(new object[] { id }, ct);
        if (p is null) return NotFound();
        return Ok(MapToResponse(p));
    }

    /// <summary>Create a new policy.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(PolicyResponse), 201)]
    [ProducesResponseType(400)]
    public async Task<IActionResult> Create(
        [FromBody] CreatePolicyRequest request,
        CancellationToken ct = default)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var policy = new Policy
        {
            Id             = Guid.NewGuid(),
            ProgramPattern = request.ProgramPattern,
            MinVersion     = request.MinVersion,
            MaxVersion     = request.MaxVersion,
            BlockType      = (VersionControl.Domain.Enums.BlockType)request.BlockType,
            Workshop       = request.Workshop,
            StartTime      = request.StartTime,
            EndTime        = request.EndTime,
            Exceptions     = request.Exceptions,
            Message        = request.Message,
            IsActive       = request.IsActive
        };

        _db.Policies.Add(policy);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Policy created: {pattern} (BlockType={bt})",
            policy.ProgramPattern, policy.BlockType);

        var dto = MapToResponse(policy);
        await _hub.Clients.All.SendAsync("PoliciesUpdated", ct);
        return CreatedAtAction(nameof(GetById), new { id = policy.Id }, dto);
    }

    /// <summary>Update a policy.</summary>
    [HttpPut("{id}")]
    [ProducesResponseType(typeof(PolicyResponse), 200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Update(
        string id,
        [FromBody] CreatePolicyRequest request,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var guidId))
            return BadRequest("Invalid policy ID format.");

        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var policy = await _db.Policies.FindAsync(new object[] { guidId }, ct);
        if (policy is null) return NotFound();

        policy.ProgramPattern = request.ProgramPattern;
        policy.MinVersion     = request.MinVersion;
        policy.MaxVersion     = request.MaxVersion;
        policy.BlockType      = (VersionControl.Domain.Enums.BlockType)request.BlockType;
        policy.Workshop       = request.Workshop;
        policy.StartTime      = request.StartTime;
        policy.EndTime        = request.EndTime;
        policy.Exceptions     = request.Exceptions;
        policy.Message        = request.Message;
        policy.IsActive       = request.IsActive;

        await _db.SaveChangesAsync(ct);
        await _hub.Clients.All.SendAsync("PoliciesUpdated", ct);
        return Ok(MapToResponse(policy));
    }

    /// <summary>
    /// Обновление политики через POST (обход проблемы с PUT).
    /// Админка использует этот метод для обновления.
    /// </summary>
    [HttpPost("{id}/update")]
    [ProducesResponseType(typeof(PolicyResponse), 200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> UpdateViaPost(
        string id,
        [FromBody] CreatePolicyRequest request,
        CancellationToken ct = default)
    {
        return await Update(id, request, ct);
    }

    /// <summary>Toggle active status.</summary>
    [HttpPatch("{id}/toggle")]
    [ProducesResponseType(typeof(PolicyResponse), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Toggle(string id, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var guidId))
            return BadRequest("Invalid policy ID format.");

        var policy = await _db.Policies.FindAsync(new object[] { guidId }, ct);
        if (policy is null) return NotFound();

        policy.IsActive = !policy.IsActive;
        await _db.SaveChangesAsync(ct);
        await _hub.Clients.All.SendAsync("PoliciesUpdated", ct);
        return Ok(MapToResponse(policy));
    }

    /// <summary>
    /// БАГ #4 ИСПРАВЛЕН: POST /api/policies/{id}/delete вместо DELETE с телом.
    /// DELETE-запросы с телом обрезаются некоторыми прокси и балансировщиками.
    /// Reason обязателен — без него удалить нельзя.
    /// </summary>
    [HttpPost("{id}/delete")]
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Delete(
        string id,
        [FromBody] DeletePolicyRequest request,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var guidId))
            return BadRequest("Invalid policy ID format.");

        if (request is null || string.IsNullOrWhiteSpace(request.Reason))
            return BadRequest("A deletion reason is required.");

        var policy = await _db.Policies.FindAsync(new object[] { guidId }, ct);
        if (policy is null) return NotFound();

        // Archive a snapshot before deleting
        _db.PolicyDeletionLogs.Add(new PolicyDeletionLog
        {
            Id             = Guid.NewGuid(),
            PolicyId       = policy.Id,
            ProgramPattern = policy.ProgramPattern,
            MinVersion     = policy.MinVersion,
            MaxVersion     = policy.MaxVersion,
            BlockType      = (int)policy.BlockType,
            Workshop       = policy.Workshop,
            Message        = policy.Message,
            WasActive      = policy.IsActive,
            Reason         = request.Reason.Trim(),
            DeletedBy      = string.IsNullOrWhiteSpace(request.DeletedBy)
                                ? "admin" : request.DeletedBy.Trim(),
            DeletedAt      = DateTime.UtcNow
        });

        _db.Policies.Remove(policy);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Policy deleted: {pattern} — reason: {reason}",
            policy.ProgramPattern, request.Reason);

        await _hub.Clients.All.SendAsync("PoliciesUpdated", ct);
        return NoContent();
    }

    // Оставляем старый DELETE для совместимости (Swagger, прямые curl-запросы)
    [HttpDelete("{id}")]
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> DeleteLegacy(
        string id,
        [FromBody] DeletePolicyRequest? request,
        CancellationToken ct = default)
    {
        // Перенаправляем на основной метод
        return await Delete(id, request ?? new DeletePolicyRequest(), ct);
    }

    private static PolicyResponse MapToResponse(Policy p) => new()
    {
        Id             = p.Id,
        ProgramPattern = p.ProgramPattern,
        MinVersion     = p.MinVersion,
        MaxVersion     = p.MaxVersion,
        BlockType      = (int)p.BlockType,
        Workshop       = p.Workshop,
        StartTime      = p.StartTime,
        EndTime        = p.EndTime,
        Exceptions     = p.Exceptions,
        Message        = p.Message,
        IsActive       = p.IsActive
    };
}