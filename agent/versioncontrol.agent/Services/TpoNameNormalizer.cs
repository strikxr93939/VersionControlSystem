using System.Text;
using System.Text.RegularExpressions;

namespace VersionControl.Agent.Services;

public static class TpoNameNormalizer
{
    // Простые таблицы транслитерации
    private static readonly Dictionary<char, string> LatinToCyrillicMap = new()
    {
        ['a'] = "а", ['b'] = "б", ['c'] = "ц", ['d'] = "д", ['e'] = "е",
        ['f'] = "ф", ['g'] = "г", ['h'] = "х", ['i'] = "и", ['j'] = "й",
        ['k'] = "к", ['l'] = "л", ['m'] = "м", ['n'] = "н", ['o'] = "о",
        ['p'] = "п", ['q'] = "к", ['r'] = "р", ['s'] = "с", ['t'] = "т",
        ['u'] = "у", ['v'] = "в", ['w'] = "в", ['x'] = "кс", ['y'] = "ы", ['z'] = "з"
    };

    private static readonly Dictionary<char, string> CyrillicToLatinMap = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d",
        ['е'] = "e", ['ё'] = "e", ['ж'] = "zh", ['з'] = "z", ['и'] = "i",
        ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n",
        ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t",
        ['у'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "c", ['ч'] = "ch",
        ['ш'] = "sh", ['щ'] = "sch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "",
        ['э'] = "e", ['ю'] = "yu", ['я'] = "ya"
    };

    public static string NormalizeProgramName(string programName)
    {
        if (string.IsNullOrWhiteSpace(programName))
            return string.Empty;

        var name = Regex.Replace(programName, @"\.exe$", "", RegexOptions.IgnoreCase);
        name = Regex.Replace(name, @"\s*[vV]?\s*\d+\.\d+(\.\d+)?", "");
        name = Regex.Replace(name, @"\s*\(\d+\)", "");
        name = Regex.Replace(name, @"\s+", " ").Trim();
        
        return name;
    }

    public static string GetFullProgramName(System.Diagnostics.Process process)
    {
        try
        {
            return process.MainModule?.FileName != null 
                ? System.IO.Path.GetFileNameWithoutExtension(process.MainModule.FileName)
                : process.ProcessName;
        }
        catch
        {
            return process.ProcessName;
        }
    }

    // ⬇️⬇️⬇️ ДОБАВЛЕННЫЕ МЕТОДЫ ⬇️⬇️⬇️

    /// <summary>
    /// Транслитерирует латиницу в кириллицу
    /// </summary>
    public static string NormalizeToLatin(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var result = name.ToLowerInvariant();
        var sb = new StringBuilder();

        foreach (char c in result)
        {
            if (CyrillicToLatinMap.TryGetValue(c, out string? latin))
                sb.Append(latin);
            else
                sb.Append(c);
        }

        // Удаляем версии и мусор
        var normalized = Regex.Replace(sb.ToString(), @"\s*[vV]?\s*\d+\.\d+(\.\d+)?", "");
        normalized = Regex.Replace(normalized, @"\s+", " ").Trim();
        
        return normalized;
    }

    /// <summary>
    /// Транслитерирует кириллицу в латиницу
    /// </summary>
    public static string NormalizeToCyrillic(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var result = name.ToLowerInvariant();
        var sb = new StringBuilder();

        foreach (char c in result)
        {
            if (LatinToCyrillicMap.TryGetValue(c, out string? cyrillic))
                sb.Append(cyrillic);
            else
                sb.Append(c);
        }

        // Удаляем версии и мусор
        var normalized = Regex.Replace(sb.ToString(), @"\s*[vV]?\s*\d+\.\d+(\.\d+)?", "");
        normalized = Regex.Replace(normalized, @"\s+", " ").Trim();
        
        return normalized;
    }

    /// <summary>
    /// Проверяет, соответствует ли имя программы политике
    /// </summary>
    public static bool MatchesPolicy(string programName, string policyPattern)
    {
        var normalizedProgram = NormalizeProgramName(programName);
        var normalizedPolicy = NormalizeProgramName(policyPattern);
        
        return string.Equals(normalizedProgram, normalizedPolicy, StringComparison.OrdinalIgnoreCase);
    }
}