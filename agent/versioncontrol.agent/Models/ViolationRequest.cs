namespace VersionControl.Agent.Models;

public class ViolationRequest
{
    public string ComputerName    { get; set; } = string.Empty;
    public string ProgramName     { get; set; } = string.Empty;
    public string Version         { get; set; } = string.Empty;
    public string RequiredVersion { get; set; } = string.Empty;
    public string UserAction      { get; set; } = string.Empty;
    public string UserName        { get; set; } = string.Empty;
    public string PolicyId        { get; set; } = string.Empty;

    /// <summary>
    /// The ProgramPattern of the matched policy, e.g. "Ввод дефектов".
    /// Sent so the server can store and display it without a join.
    /// </summary>
    public string PolicyPattern   { get; set; } = string.Empty;

    public string Message   { get; set; } = string.Empty;
    public int    BlockType { get; set; }
}
