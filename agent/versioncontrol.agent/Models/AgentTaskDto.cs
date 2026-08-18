namespace VersionControl.Agent.Models;

/// <summary>Matches AgentTaskResponse from the API.</summary>
public class AgentTaskDto
{
    public Guid Id { get; set; }

    public string ComputerName { get; set; } = "";

    /// <summary>"UpdateTPO" | "CheckTPO"</summary>
    public string TaskType { get; set; } = "";

    /// <summary>"Pending" | "Running" | "Completed" | "Failed"</summary>
    public string Status { get; set; } = "";

    public string Arguments { get; set; } = "";

    public int ExitCode { get; set; }

    public string Output { get; set; } = "";

    public DateTime CreatedAt { get; set; }
}

/// <summary>Payload sent to POST /api/agent-tasks/{id}/result.</summary>
public class AgentTaskResult
{
    public string Status { get; set; } = "";

    public int ExitCode { get; set; }

    public string Output { get; set; } = "";
}
