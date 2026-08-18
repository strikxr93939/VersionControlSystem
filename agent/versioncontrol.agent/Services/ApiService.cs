using System.Net.Http.Json;
using System.Text.Json;
using VersionControl.Agent.Models;

namespace VersionControl.Agent.Services;

public class ApiService
{
    public async Task<bool> SendOfflineAsync(object payload, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PostAsJsonAsync("api/computers/offline", payload, ct);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send offline notification");
            return false;
        }
    }


    private readonly HttpClient _http;
    private readonly ILogger<ApiService> _logger;

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public ApiService(HttpClient http, ILogger<ApiService> logger)
    {
        _http   = http;
        _logger = logger;
    }

    // ── Policies ──────────────────────────────────────────────────────────

    public async Task<List<PolicyDto>> GetPoliciesAsync(CancellationToken ct = default)
    {
        try
        {
            var response = await _http.GetAsync("api/policies?activeOnly=true", ct);




            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "API returned {status} for GET api/policies. base={base} (request uri unknown).",
                    (int)response.StatusCode,
                    _http.BaseAddress);

                try
                {
                    var body = await response.Content.ReadAsStringAsync(ct);
                    _logger.LogWarning("API body: {body}", body);
                }
                catch { /* ignore */ }

                return new();
            }

            var policies = await response.Content
                .ReadFromJsonAsync<List<PolicyDto>>(_jsonOpts, ct);

            _logger.LogInformation(
                "Loaded {count} active policies from API", policies?.Count ?? 0);

            return policies ?? new();
        }
        catch (OperationCanceledException)
        {
            // Host is stopping — не логируем как ошибку
            return new();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("Cannot reach API to fetch policies: {msg}", ex.Message);
            return new();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error fetching policies");
            return new();
        }
    }

    // ── Violations ────────────────────────────────────────────────────────

    public async Task<bool> SendViolationAsync(
        ViolationRequest violation, CancellationToken ct = default)
    {
        try
        {
            var uri = new Uri(_http.BaseAddress!, "api/violations");

            _logger.LogInformation(
                "POST violation → {uri} policyId={policyId} pattern='{pattern}' program='{program}' version='{ver}' blockType={bt}",
                uri,
                violation.PolicyId,
                violation.PolicyPattern,
                violation.ProgramName,
                violation.Version,
                violation.BlockType);

            var response = await _http.PostAsJsonAsync("api/violations", violation, ct);
            if (response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Violation reported: {program} v{version} on {computer} | policy='{pattern}'",
                    violation.ProgramName, violation.Version,
                    violation.ComputerName, violation.PolicyPattern);
                return true;
            }
            var body = await response.Content.ReadAsStringAsync(ct);
            _logger.LogError(
                "API rejected violation: {status} {body}", response.StatusCode, body);
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send violation to API");
            return false;
        }
    }


    // ── Heartbeat ─────────────────────────────────────────────────────────

    public async Task<bool> SendHeartbeatAsync(object payload, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PostAsJsonAsync(
                "api/computers/heartbeat", payload, ct);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (HttpRequestException)
        {
            // Сервер недоступен — HeartbeatService залогирует предупреждение
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unexpected error sending heartbeat");
            return false;
        }
    }

    // ── Agent tasks ───────────────────────────────────────────────────────

    public async Task<List<AgentTaskDto>> GetPendingTasksAsync(
        string computerName, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.GetAsync(
                $"api/agent-tasks/pending?computerName={Uri.EscapeDataString(computerName)}",
                ct);
            response.EnsureSuccessStatusCode();
            var tasks = await response.Content
                .ReadFromJsonAsync<List<AgentTaskDto>>(_jsonOpts, ct);
            return tasks ?? new();
        }
        catch (OperationCanceledException)
        {
            // Нормальное завершение при остановке хоста
            return new();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("Cannot reach API to fetch agent tasks: {msg}", ex.Message);
            return new();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error fetching agent tasks");
            return new();
        }
    }

    public async Task<bool> ReportTaskResultAsync(
        Guid taskId, AgentTaskResult result, CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PostAsJsonAsync(
                $"api/agent-tasks/{taskId}/result", result, ct);
            if (response.IsSuccessStatusCode) return true;

            var body = await response.Content.ReadAsStringAsync(ct);
            _logger.LogError(
                "API rejected task result: {status} {body}", response.StatusCode, body);
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to report task result");
            return false;
        }
    }

    // ── TPO sync report ───────────────────────────────────────────────────

        // ── TPO sync report ───────────────────────────────────────────────────

    public async Task ReportTpoSyncAsync(SyncResult result, CancellationToken ct = default)
    {
        var payload = new
        {
            computerName = Environment.MachineName,
            workshop     = result.Workshop,
            taskType     = result.TaskType,
            success      = result.Success,
            copied       = result.Copied,
            moved        = result.Moved,
            removed      = result.Removed,
            errors       = result.Errors,
            log          = result.LogText
            // Timestamp убран — сервер использует своё время
        };

        try
        {
            var response = await _http.PostAsJsonAsync(
                "api/tpo-sync/report", payload, ct);

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                _logger.LogWarning(
                    "TPO sync report returned {status}: {body}",
                    response.StatusCode, body);
            }
        }
        catch (OperationCanceledException)
        {
            // Хост останавливается — не критично
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not post TPO sync report to API");
        }
    }
}
