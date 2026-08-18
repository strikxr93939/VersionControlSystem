using System.ComponentModel.DataAnnotations;

namespace VersionControl.Api.DTOs;

public class CreatePolicyRequest
{
    [Required, MinLength(1)]
    public string ProgramPattern { get; set; } = string.Empty;

    public string? MinVersion { get; set; }

    public string? MaxVersion { get; set; }

    public int BlockType { get; set; }

    public string Workshop { get; set; } = string.Empty;

    public DateTime StartTime { get; set; } = DateTime.UtcNow;

    public DateTime? EndTime { get; set; }

    /// <summary>Comma-separated list of computer names to exclude.</summary>
    public string Exceptions { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Body required to delete a policy. The reason is mandatory — a policy
/// cannot be deleted without it.
/// </summary>
public class DeletePolicyRequest
{
    [Required(ErrorMessage = "A deletion reason is required")]
    [MinLength(1, ErrorMessage = "A deletion reason is required")]
    public string Reason { get; set; } = string.Empty;

    public string DeletedBy { get; set; } = "admin";
}

/// <summary>One entry of the deleted-policies archive.</summary>
public class PolicyDeletionLogResponse
{
    public Guid Id { get; set; }
    public Guid PolicyId { get; set; }
    public string ProgramPattern { get; set; } = string.Empty;
    public string? MinVersion { get; set; }
    public string? MaxVersion { get; set; }
    public int BlockType { get; set; }
    public string Workshop { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool WasActive { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string DeletedBy { get; set; } = string.Empty;
    public DateTime DeletedAt { get; set; }
}

/// <summary>
/// Policy returned to Agent and Admin panel.
/// Fields match exactly what Agent's PolicyDto expects.
/// </summary>
public class PolicyResponse
{
    public Guid Id { get; set; }
    public string ProgramPattern { get; set; } = string.Empty;
    public string? MinVersion { get; set; }
    public string? MaxVersion { get; set; }
    public int BlockType { get; set; }
    public string Workshop { get; set; } = string.Empty;
    public DateTime StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public string Exceptions { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}
