using System.Text;
using System.Text.RegularExpressions;

namespace VersionControl.Agent.Services;

/// <summary>
/// Normalises TPO folder/program names so that duplicates written in different
/// alphabets (Latin vs Cyrillic), with different version suffixes, spacing or
/// date stamps are detected as the same program.
/// </summary>
public static class TpoNameNormalizer
{
    private static readonly Dictionary<char, string> LatinToCyrillic = new()
    {
        ['a'] = "а", ['b'] = "б", ['c'] = "ц", ['d'] = "д", ['e'] = "е",
        ['f'] = "ф", ['g'] = "г", ['h'] = "х", ['i'] = "и", ['j'] = "й",
        ['k'] = "к", ['l'] = "л", ['m'] = "м", ['n'] = "н", ['o'] = "о",
        ['p'] = "п", ['q'] = "к", ['r'] = "р", ['s'] = "с", ['t'] = "т",
        ['u'] = "у", ['v'] = "в", ['w'] = "в", ['x'] = "кс", ['y'] = "ы",
        ['z'] = "з",
        ['A'] = "А", ['B'] = "Б", ['C'] = "Ц", ['D'] = "Д", ['E'] = "Е",
        ['F'] = "Ф", ['G'] = "Г", ['H'] = "Х", ['I'] = "И", ['J'] = "Й",
        ['K'] = "К", ['L'] = "Л", ['M'] = "М", ['N'] = "Н", ['O'] = "О",
        ['P'] = "П", ['Q'] = "К", ['R'] = "Р", ['S'] = "С", ['T'] = "Т",
        ['U'] = "У", ['V'] = "В", ['W'] = "В", ['X'] = "КС", ['Y'] = "Ы",
        ['Z'] = "З"
    };

    private static readonly Dictionary<char, string> CyrillicToLatin = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d",
        ['е'] = "e", ['ё'] = "e", ['ж'] = "zh", ['з'] = "z", ['и'] = "i",
        ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n",
        ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t",
        ['у'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "c", ['ч'] = "ch",
        ['ш'] = "sh", ['щ'] = "sch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "",
        ['э'] = "e", ['ю'] = "yu", ['я'] = "ya",
        ['А'] = "A", ['Б'] = "B", ['В'] = "V", ['Г'] = "G", ['Д'] = "D",
        ['Е'] = "E", ['Ё'] = "E", ['Ж'] = "Zh", ['З'] = "Z", ['И'] = "I",
        ['Й'] = "Y", ['К'] = "K", ['Л'] = "L", ['М'] = "M", ['Н'] = "N",
        ['О'] = "O", ['П'] = "P", ['Р'] = "R", ['С'] = "S", ['Т'] = "T",
        ['У'] = "U", ['Ф'] = "F", ['Х'] = "H", ['Ц'] = "C", ['Ч'] = "Ch",
        ['Ш'] = "Sh", ['Щ'] = "Sch", ['Ъ'] = "", ['Ы'] = "Y", ['Ь'] = "",
        ['Э'] = "E", ['Ю'] = "Yu", ['Я'] = "Ya"
    };

    public static bool AreSameProgram(string nameA, string nameB)
    {
        if (string.IsNullOrWhiteSpace(nameA) || string.IsNullOrWhiteSpace(nameB))
            return false;

        var normA = NormalizeToCyrillic(nameA);
        var normB = NormalizeToCyrillic(nameB);
        var latinA = NormalizeToLatin(nameA);
        var latinB = NormalizeToLatin(nameB);

        return normA == normB
            || latinA == latinB
            || normA == latinB
            || latinA == normB;
    }

    public static string? ExtractVersion(string name)
    {
        var m = Regex.Match(name, @"[vV]\.\.?\s*(\d+\.\d+(?:\.\d+)*)");
        if (m.Success) return m.Groups[1].Value;

        m = Regex.Match(name, @"[vV]\.?(\s*\d+\.\d+(?:\.\d+)*)");
        if (m.Success) return m.Groups[1].Value;

        m = Regex.Match(name, @"(\d+\.\d+(?:\.\d+)*)");
        if (m.Success) return m.Groups[1].Value;

        m = Regex.Match(name, @"(\d{2}\.\d{2}\.\d{2,4})$");
        if (m.Success) return m.Groups[1].Value;

        return null;
    }

    public static string CleanDisplayName(string folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName))
            return folderName;

        var workshopMatch = Regex.Match(folderName, @"[Цц][Ее][Хх]\s*(\d+)", RegexOptions.IgnoreCase);
        var workshopSuffix = workshopMatch.Success ? $" ЦЕХ {workshopMatch.Groups[1].Value}" : "";

        var baseName = Regex.Replace(folderName, @"[Цц][Ее][Хх]\s*\d+", "", RegexOptions.IgnoreCase);

        // Keep exact whitespace around the workshop token.
        // Important test: "UpdateTool 2.0 ЦЕХ 25" must become "UpdateTool  ЦЕХ 25" (double space).
        // Strategy: remove only the version token itself, preserving whitespace captured before it.
        baseName = Regex.Replace(
            baseName,
            @"([\t ]*)[vV]\.?[ ]*\d+(?:\.\d+)*(?:(?:\s+|$))?",
            m => m.Groups[1].Value,
            RegexOptions.IgnoreCase);

        baseName = Regex.Replace(
            baseName,
            @"([\t ]*)\d+\.\d+(?:\.\d+)*(?:(?:\s+|$))?",
            m => m.Groups[1].Value,
            RegexOptions.IgnoreCase);

        baseName = Regex.Replace(
            baseName,
            @"([\t ]*)\d{2}\.\d{2}\.\d{2,4}$",
            m => m.Groups[1].Value,
            RegexOptions.IgnoreCase);

        baseName = Regex.Replace(
            baseName,
            @"([\t ]*)от\s*\d{2}\.\d{2}\.\d{2,4}",
            m => m.Groups[1].Value,
            RegexOptions.IgnoreCase);

        if (string.IsNullOrWhiteSpace(baseName))
            return folderName;

        if (string.IsNullOrWhiteSpace(workshopSuffix))
            return baseName;

        return baseName + workshopSuffix;
    }

    public static string? ExtractWorkshopFromPath(string parentFolderName)
    {
        if (string.Equals(parentFolderName, "Ceh", StringComparison.OrdinalIgnoreCase))
            return "Общая";

        if (string.Equals(parentFolderName, "LPI", StringComparison.OrdinalIgnoreCase))
            return "LPI";

        var m = Regex.Match(parentFolderName, @"Ceh_(\w+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static string? ExtractWorkshopFromName(string folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName))
            return null;

        var norm = folderName.ToLower();
        var m = Regex.Match(norm, @"(?:цех|cex)\s*(\d+)");
        if (m.Success) return m.Groups[1].Value;
        return null;
    }

    public static string NormalizeToCyrillic(string name)
    {
        var s = name.ToLower();
        s = TransliterateLatinToCyrillic(s);
        s = StripVersionsAndDates(s);
        s = Regex.Replace(s, @"\s*\(\d+\)\s*", " ");
        s = Regex.Replace(s, @"\s+(от|с|до|из|по|на|за|под|над|перед|для|без)\s+", " ");
        s = Regex.Replace(s, @"цех\s*\d+", "");
        s = Regex.Replace(s, @"[^а-яёa-z0-9\s]", "");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return string.IsNullOrWhiteSpace(s) ? name.ToLower() : s;
    }

    public static string NormalizeToLatin(string name)
    {
        var s = name.ToLower();
        s = TransliterateCyrillicToLatin(s);
        s = StripVersionsAndDates(s);
        s = Regex.Replace(s, @"\s*\(\d+\)\s*", " ");
        s = Regex.Replace(s, @"ceh\s*\d+", "");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return string.IsNullOrWhiteSpace(s) ? TransliterateCyrillicToLatin(name.ToLower()) : s;
    }

    private static string StripVersionsAndDates(string s)
    {
        s = Regex.Replace(s, @"[vV]\.?\s*[\d\.]+", "");
        s = Regex.Replace(s, @"\d+\.\d+[\.\d]*", "");
        s = Regex.Replace(s, @"от\s*\d+", "");
        s = Regex.Replace(s, @"\d{8}", "");
        s = Regex.Replace(s, @"\d{2}\.\d{2}\.\d{2,4}", "");
        s = Regex.Replace(s, @"\s+\.", ".");
        s = Regex.Replace(s, @"\.$", "");
        return s;
    }

    private static string TransliterateLatinToCyrillic(string s)
    {
        var sb = new StringBuilder(s.Length * 2);
        foreach (var ch in s)
        {
            if (LatinToCyrillic.TryGetValue(ch, out var cyr))
                sb.Append(cyr);
            else
                sb.Append(ch);
        }
        return sb.ToString();
    }

    private static string TransliterateCyrillicToLatin(string s)
    {
        var sb = new StringBuilder(s.Length * 2);
        foreach (var ch in s)
        {
            if (CyrillicToLatin.TryGetValue(ch, out var lat))
                sb.Append(lat);
            else
                sb.Append(ch);
        }
        return sb.ToString();
    }
}

