namespace VersionControl.Domain.Entities;

/// <summary>
/// A record of a deleted policy. Keeps a snapshot of the policy plus the
/// mandatory reason it was removed, so the admin can review the history.
/// </summary>
public class PolicyDeletionLog
{
    public Guid Id { get; set; }

    /// <summary>Id of the policy that was deleted.</summary>
    public Guid PolicyId { get; set; }

    // ── Snapshot of the deleted policy ─────────────────────────────────
    public string ProgramPattern { get; set; } = string.Empty;
    public string? MinVersion { get; set; }
    public string? MaxVersion { get; set; }
    public int BlockType { get; set; }
    public string Workshop { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool WasActive { get; set; }

    // ── Deletion info ──────────────────────────────────────────────────
    /// <summary>Mandatory reason for the deletion.</summary>
    public string Reason { get; set; } = string.Empty;

    public string DeletedBy { get; set; } = string.Empty;

    public DateTime DeletedAt { get; set; } = DateTime.UtcNow;
}
