using System.ComponentModel.DataAnnotations;

namespace VersionControl.Api.DTOs;

/// <summary>Sent by the Admin panel to queue a task for an agent.</summary>
public class CreateAgentTaskRequest
{
    [Required, MinLength(1)]
    public string ComputerName { get; set; } = string.Empty;

    /// <summary>"UpdateTPO" or "CheckTPO".</summary>
    [Required, MinLength(1)]
    public string TaskType { get; set; } = string.Empty;

    public string Arguments { get; set; } = string.Empty;

    public string CreatedBy { get; set; } = "admin";
}

/// <summary>Sent by the Agent to report progress / completion.</summary>
public class AgentTaskResultRequest
{
    /// <summary>"Running" | "Completed" | "Failed".</summary>
    [Required]
    public string Status { get; set; } = string.Empty;

    public int ExitCode { get; set; }

    public string Output { get; set; } = string.Empty;
}

/// <summary>Task as returned to Admin panel and Agent.</summary>
public class AgentTaskResponse
{
    public Guid Id { get; set; }
    public string ComputerName { get; set; } = string.Empty;
    public string TaskType { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public int ExitCode { get; set; }
    public string Output { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
}
