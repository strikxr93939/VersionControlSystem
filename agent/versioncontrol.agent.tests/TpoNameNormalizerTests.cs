// TpoNameNormalizerTests.cs
// Run with:  dotnet test
// Framework: xUnit (add package xunit + xunit.runner.visualstudio)
//
// These tests verify the duplicate-detection logic that prevents the same
// program stored under a Latin or Cyrillic name from being copied twice.

using VersionControl.Agent.Services;
using Xunit;

namespace VersionControl.Agent.Tests;

public class TpoNameNormalizerTests
{
    // ── AreSameProgram ────────────────────────────────────────────────────

    [Theory]
    [InlineData("Сборка v1.2",       "Sborka v1.3",         true)]   // Cyr ↔ Lat, diff versions
    [InlineData("Наладка 1.0.0",     "Naladka",             true)]   // Cyr ↔ Lat, no version
    [InlineData("Тест v2.0",         "Test 2.1",            true)]   // Cyr ↔ Lat
    [InlineData("Программа ЦЕХ 25",  "Programma CEH 25",   true)]   // workshop stripped
    [InlineData("Сборка v1.2",       "Монтаж v1.2",        false)]  // different programs
    [InlineData("Scanner 3.0",       "ScannerPro 3.0",     false)]  // different names
    [InlineData("Пуск v1.0",         "Pusk v2.0",          true)]   // Cyr ↔ Lat, same base
    [InlineData("UpdateTool 1.5.2",  "UpdateTool 1.5.3",   true)]   // same name, diff version
    [InlineData("Контроль ОТК",      "Kontrol OTK",        true)]   // Cyr ↔ Lat multi-word
    public void AreSameProgram_ReturnsExpected(string a, string b, bool expected)
    {
        var result = TpoNameNormalizer.AreSameProgram(a, b);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void AreSameProgram_NullOrEmpty_ReturnsFalse()
    {
        Assert.False(TpoNameNormalizer.AreSameProgram("", "Тест"));
        Assert.False(TpoNameNormalizer.AreSameProgram("Тест", ""));
        Assert.False(TpoNameNormalizer.AreSameProgram(null!, "Тест"));
    }

    // ── ExtractVersion ────────────────────────────────────────────────────

    [Theory]
    [InlineData("Сборка v1.2.3",          "1.2.3")]
    [InlineData("UpdateTool 2.0",         "2.0")]
    [InlineData("Scanner v.3.1",          "3.1")]
    [InlineData("Наладка от 01.01.24",    "01.01.24")]
    [InlineData("Программа без версии",   null)]
    [InlineData("Tool 20240101",          null)]     // 8-digit date — no version
    public void ExtractVersion_ReturnsExpected(string name, string? expected)
    {
        var result = TpoNameNormalizer.ExtractVersion(name);
        Assert.Equal(expected, result);
    }

    // ── CleanDisplayName ──────────────────────────────────────────────────

    [Theory]
    [InlineData("Сборка v1.2.3",           "Сборка")]
    [InlineData("UpdateTool 2.0 ЦЕХ 25",  "UpdateTool  ЦЕХ 25")]
    [InlineData("Scanner",                 "Scanner")]
    public void CleanDisplayName_RemovesVersionKeepsWorkshop(string input, string expected)
    {
        var result = TpoNameNormalizer.CleanDisplayName(input);
        Assert.Equal(expected.Trim(), result.Trim());
    }

    // ── ExtractWorkshopFromPath ───────────────────────────────────────────

    [Theory]
    [InlineData("Ceh",    "Общая")]
    [InlineData("Ceh_25", "25")]
    [InlineData("Ceh_7",  "7")]
    [InlineData("LPI",    "LPI")]
    [InlineData("Other",  null)]
    public void ExtractWorkshopFromPath_ReturnsExpected(string folder, string? expected)
    {
        var result = TpoNameNormalizer.ExtractWorkshopFromPath(folder);
        Assert.Equal(expected, result);
    }

    // ── ExtractWorkshopFromName ───────────────────────────────────────────

    [Theory]
    [InlineData("Наладка ЦЕХ 25",       "25")]
    [InlineData("Сборка цех 7",          "7")]
    [InlineData("Программа без цеха",    null)]
    public void ExtractWorkshopFromName_ReturnsExpected(string name, string? expected)
    {
        var result = TpoNameNormalizer.ExtractWorkshopFromName(name);
        Assert.Equal(expected, result);
    }

    // ── Internal normalizers (smoke tests) ───────────────────────────────

    [Fact]
    public void NormalizeToCyrillic_ConvertsLatinLetters()
    {
        // "sborka" → "сборка" (phonetic mapping)
        var result = TpoNameNormalizer.NormalizeToCyrillic("sborka");
        Assert.Contains("с", result);   // 's' → 'с'
    }

    [Fact]
    public void NormalizeToLatin_ConvertsCyrillicLetters()
    {
        var result = TpoNameNormalizer.NormalizeToLatin("сборка");
        Assert.DoesNotContain("с", result);
        Assert.Contains("s", result);
    }
}
