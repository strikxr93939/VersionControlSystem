namespace VersionControl.Domain.Entities;

/// <summary>
/// A command queued for an agent to run on a specific computer
/// (e.g. launch the TPO update / check .bat file).
/// </summary>
public class AgentTask
{
    public Guid Id { get; set; }

    /// <summary>Target machine name (must equal Environment.MachineName on the agent).</summary>
    public string ComputerName { get; set; } = string.Empty;

    /// <summary>"UpdateTPO" | "CheckTPO"</summary>
    public string TaskType { get; set; } = string.Empty;

    /// <summary>"Pending" | "Running" | "Completed" | "Failed"</summary>
    public string Status { get; set; } = "Pending";

    /// <summary>Optional extra arguments passed to the .bat file.</summary>
    public string Arguments { get; set; } = string.Empty;

    /// <summary>Process exit code reported by the agent.</summary>
    public int ExitCode { get; set; }

    /// <summary>Captured stdout + stderr from the .bat file.</summary>
    public string Output { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? StartedAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    public string CreatedBy { get; set; } = string.Empty;
}
