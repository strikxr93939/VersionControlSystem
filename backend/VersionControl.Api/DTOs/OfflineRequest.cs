namespace VersionControl.Api.DTOs;

public class OfflineRequest
{
    public string ComputerName { get; set; } = string.Empty;
    public string? UserName { get; set; }
    public string? Workshop { get; set; }
    public string? Reason { get; set; }
    public DateTime Timestamp { get; set; }
}

