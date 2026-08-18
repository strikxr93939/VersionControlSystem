namespace VersionControl.Domain.Entities;

public class Violation
{
    public Guid Id { get; set; }

    public string ComputerName    { get; set; } = string.Empty;
    public string ProgramName     { get; set; } = string.Empty;
    public string Version         { get; set; } = string.Empty;
    public string RequiredVersion { get; set; } = string.Empty;

    /// <summary>What action was taken: Detected, Warned, Killed, etc.</summary>
    public string UserAction { get; set; } = "Detected";

    public DateTime Timestamp { get; set; }

    public string UserName { get; set; } = string.Empty;

    /// <summary>Human-readable policy message shown to the operator.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>0=Warning, 1=SoftBlock, 2=HardBlock, 3=Timed</summary>
    public int BlockType { get; set; }

    /// <summary>GUID of the policy that triggered this violation.</summary>
    public string PolicyId { get; set; } = string.Empty;

    /// <summary>
    /// ProgramPattern of the matched policy (e.g. "Ввод дефектов").
    /// Stored denormalised so the admin panel doesn't need to join Policies
    /// to show "which policy fired".
    /// </summary>
    public string PolicyPattern { get; set; } = string.Empty;
}
