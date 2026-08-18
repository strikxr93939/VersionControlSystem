using VersionControl.Agent.Models;

namespace VersionControl.Agent.Services;

public class PolicyEvaluator
{
    private readonly ILogger<PolicyEvaluator> _logger;

    public PolicyEvaluator(ILogger<PolicyEvaluator> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Find the first policy that matches the given process name.
    /// Uses TpoNameNormalizer for transliteration and name normalization.
    /// </summary>
    public PolicyDto? MatchPolicy(
        string processName,
        List<PolicyDto> policies,
        string? computerName = null)
    {
        var now = DateTime.UtcNow;

        // Нормализуем имя процесса через TpoNameNormalizer
        var normalizedProcessName = TpoNameNormalizer.NormalizeProgramName(processName);

        return policies.FirstOrDefault(p =>
        {
            if (!p.IsActive)
                return false;

            // Time window check
            if (p.StartTime > now)
                return false;
            if (p.EndTime.HasValue && p.EndTime.Value < now)
                return false;

            // Нормализуем паттерн политики
            var normalizedPattern = TpoNameNormalizer.NormalizeProgramName(p.ProgramPattern);

            // Сравниваем нормализованные имена
            bool matched = string.Equals(normalizedProcessName, normalizedPattern, StringComparison.OrdinalIgnoreCase);

            // Если точного совпадения нет, пробуем через транслит (для обратной совместимости)
            if (!matched)
            {
                var processLatin = TpoNameNormalizer.NormalizeToLatin(processName);
                var processCyrillic = TpoNameNormalizer.NormalizeToCyrillic(processName);
                var patternLatin = TpoNameNormalizer.NormalizeToLatin(p.ProgramPattern);
                var patternCyrillic = TpoNameNormalizer.NormalizeToCyrillic(p.ProgramPattern);

                matched = processLatin.Contains(patternLatin, StringComparison.OrdinalIgnoreCase) ||
                          processCyrillic.Contains(patternCyrillic, StringComparison.OrdinalIgnoreCase) ||
                          processLatin.Contains(patternCyrillic, StringComparison.OrdinalIgnoreCase) ||
                          processCyrillic.Contains(patternLatin, StringComparison.OrdinalIgnoreCase);
            }

            if (!matched)
                return false;

            // Exceptions (whitelist): comma-separated computer names
            if (!string.IsNullOrWhiteSpace(p.Exceptions) && computerName is not null)
            {
                var exceptions = p.Exceptions
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                var isException = exceptions.Any(e =>
                    e.Equals(computerName, StringComparison.OrdinalIgnoreCase));

                if (isException)
                {
                    _logger.LogInformation(
                        "Policy matched by process, but excluded by exceptions whitelist: process='{process}', policyId={policyId}, computer='{computer}'",
                        processName,
                        p.Id,
                        computerName);
                    return false;
                }

                _logger.LogDebug(
                    "Policy matched by process, exceptions whitelist present but computer not in list: process='{process}', policyId={policyId}, computer='{computer}'",
                    processName,
                    p.Id,
                    computerName);
            }

            return true;
        });
    }

    /// <summary>
    /// Evaluates whether the detected version violates the policy.
    /// Returns (isViolation, action).
    /// </summary>
    public (bool IsViolation, string Action) Evaluate(
        string? version,
        PolicyDto policy)
    {
        // If no version info, can only flag as warning
        if (string.IsNullOrWhiteSpace(version))
        {
            return policy.BlockType >= 1
                ? (true, "NoVersionInfo")
                : (false, "");
        }

        var detected = ParseVersion(version);

        // Check minimum version requirement
        if (!string.IsNullOrWhiteSpace(policy.MinVersion))
        {
            var minVer = ParseVersion(policy.MinVersion);
            if (detected < minVer)
            {
                _logger.LogDebug(
                    "Version {v} < MinVersion {min}",
                    version, policy.MinVersion);

                return (true, GetAction(policy.BlockType));
            }
        }

        // Check maximum version (blocked range)
        if (!string.IsNullOrWhiteSpace(policy.MaxVersion))
        {
            var maxVer = ParseVersion(policy.MaxVersion);
            if (detected > maxVer)
            {
                _logger.LogDebug(
                    "Version {v} > MaxVersion {max}",
                    version, policy.MaxVersion);

                return (true, GetAction(policy.BlockType));
            }
        }

        return (false, "");
    }

    // ── Private helpers ────────────────────────────────────────────────

    private static Version ParseVersion(string raw)
    {
        // Normalize: allow both "," and "." as version separators
        // e.g. "20,7,2" / "20.7,2" → "20.7.2"
        var clean = raw.Trim().Replace(',', '.');

        // Strip extra segments like "1.2.3.4.5" → take first 4
        var parts = clean.Split('.');
        if (parts.Length > 4)
            clean = string.Join(".", parts.Take(4));

        return System.Version.TryParse(clean, out var v)
            ? v
            : new System.Version(0, 0);

    }

    private static string GetAction(int blockType) => blockType switch
    {
        0 => "Warned",
        1 => "SoftBlock",
        2 => "Killed",
        3 => "TimedBlock",
        _ => "Detected"
    };
}