using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace VersionControl.Agent.Services;

/// <summary>
/// Источник истины для цеха ПК — скрипт batnik, который лежит на машине
/// и содержит строку вида: $CURRENT_WORKSHOP = "7".
/// Конфиг (appsettings.json / переменные окружения) используется только как запасной вариант.
/// </summary>
public static class ScriptWorkshop
{
    private static readonly Regex WorkshopRegex = new(
        @"\$CURRENT_WORKSHOP\s*=\s*[""']?([0-9]+)[""']?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly string[] FixedPaths =
    {
        @"C:\techsoft\ТПО\batnik\batnikcheckfolders.ps1",
        @"C:\techsoft\ТПО\batnik\batnikcheck_folders.ps1",
    };

    /// <summary>Кандидаты пути к скрипту: сначала явный конфиг, затем фиксированные пути.</summary>
    public static IEnumerable<string> Candidates(IConfiguration config)
    {
        var configured = config["Tpo:ScriptPath"];
        if (!string.IsNullOrWhiteSpace(configured))
            yield return configured;

        foreach (var path in FixedPaths)
            yield return path;
    }

    /// <summary>Первый существующий путь к скрипту или null.</summary>
    public static string? FindScript(IConfiguration config) =>
        Candidates(config).FirstOrDefault(File.Exists);

    /// <summary>Достаёт значение $CURRENT_WORKSHOP из содержимого скрипта.</summary>
    public static string? ParseWorkshop(string scriptPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(scriptPath) || !File.Exists(scriptPath))
                return null;

            var match = WorkshopRegex.Match(File.ReadAllText(scriptPath));
            return match.Success ? match.Groups[1].Value : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Цех ПК: берём из скрипта (если найден и строка $CURRENT_WORKSHOP в нём есть),
    /// иначе — из конфигурации.
    /// </summary>
    public static string? GetWorkshop(IConfiguration config)
    {
        var script = FindScript(config);
        var fromScript = script is null ? null : ParseWorkshop(script);
        if (!string.IsNullOrWhiteSpace(fromScript))
            return fromScript;

        return config["Tpo:Workshop"];
    }
}
