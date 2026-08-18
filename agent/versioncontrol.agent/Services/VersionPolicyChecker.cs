using VersionControl.Agent.Models;

namespace VersionControl.Agent.Services;

public class VersionPolicyChecker
{
    private readonly PolicyEvaluator _evaluator;

    public VersionPolicyChecker(PolicyEvaluator evaluator)
    {
        _evaluator = evaluator;
    }

    public bool VersionMeetsPolicy(string? detectedVer, PolicyDto policy)
    {
        // null/empty => not OK (HardBlock)
        if (string.IsNullOrWhiteSpace(detectedVer))
            return false;

        var (isViolation, _) = _evaluator.Evaluate(detectedVer, policy);
        return !isViolation;
    }

    public static string? NormalizeVersionToken(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return null;

        // keep only first token-like part (VersionDetector already extracts)
        return version.Trim();
    }

    public bool VersionsEqual(string? a, string? b)
    {
        var na = NormalizeVersionToken(a);
        var nb = NormalizeVersionToken(b);
        if (na is null || nb is null) return false;

        // Strict equality by normalized token (covers user example 1.2.0 vs 1.2.3)
        return string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
    }
}

