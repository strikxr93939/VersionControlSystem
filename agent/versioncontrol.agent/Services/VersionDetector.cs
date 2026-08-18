using System.Diagnostics;
using System.Text.RegularExpressions;

namespace VersionControl.Agent.Services;

/// <summary>
/// Extracts version strings from running processes.
///
/// Strategy order (first non-null wins):
///   1. FileVersionInfo — embedded PE version resource (most reliable)
///   2. Folder name    — authoritative for ТПО programs (installation folder)
///   3. File name      — fallback for ТПО programs
///   4. ProcessName    — least reliable (can be renamed by user/shortcut)
///
/// Strategies 1 covers standard Windows applications with PE resources.
/// Strategies 2-3 cover ТПО programs whose binaries carry no PE version
/// resource. Strategy 4 is a last-resort fallback.
/// </summary>
public class VersionDetector
{
    // Matches: v20.7.5 | v1.3.4 | 20.7.5 | 1.3 | v2.1.0.3
    private static readonly Regex VersionRegex = new(
        @"[vV]?(\d+\.\d+(?:\.\d+)*(?:\.\d+)?)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);


    private readonly ILogger<VersionDetector> _logger;

    public VersionDetector(ILogger<VersionDetector> logger)
    {
        _logger = logger;
    }

    // ── Main entry point used by Worker ──────────────────────────────────

    /// <summary>
    /// Attempts to determine the version of a running process using all
    /// available strategies.  Returns null only if nothing worked.
    /// 
    /// Priority order:
    ///   1. FileVersionInfo (PE resource) — most reliable for standard apps
    ///   2. Folder name                  — authoritative for ТПО programs
    ///   3. File name                    — fallback for ТПО
    ///   4. Process name                 — least reliable (can be renamed)
    /// </summary>
    public string? GetVersion(Process process)
    {
        string? version;

        // 1. FileVersionInfo (standard Windows PE resource) — HIGHEST PRIORITY
        //    Most reliable: embedded in the actual .exe binary.
        version = GetFileVersion(process);
        if (version is not null)
        {
            _logger.LogDebug(
                "Version {v} from FileVersionInfo for {name}",
                version, process.ProcessName);
            return version;
        }

        // 2. Folder name — AUTHORITATIVE for ТПО programs
        //    ТПО programs carry version in folder name (e.g. "Ввод дефектов 7 цех v20.7.2").
        //    This is more reliable than ProcessName because a user can rename
        //    a shortcut or the process title, but the installation folder rarely changes.
        version = ExtractFromFolderName(process);
        if (version is not null)
        {
            _logger.LogDebug(
                "Version {v} from folder name for {name}",
                version, process.ProcessName);
            return version;
        }

        // 3. Executable file name
        //    Some ТПО programs embed version in the .exe filename.
        version = ExtractFromFileName(process);
        if (version is not null)
        {
            _logger.LogDebug(
                "Version {v} from file name for {name}",
                version, process.ProcessName);
            return version;
        }

        // 4. Process name — LOWEST PRIORITY (fallback only)
        //    Least reliable: process name can be anything.
        //    Only use if nothing else worked.
        version = ExtractFromProcessName(process.ProcessName);
        if (version is not null)
        {
            _logger.LogWarning(
                "Version {v} from ProcessName for {name} (fallback — less reliable!)",
                version, process.ProcessName);
            return version;
        }

        _logger.LogTrace(
            "No version found for process {name}", process.ProcessName);
        return null;
    }

    // ── Strategy implementations ─────────────────────────────────────────

    /// <summary>Strategy 4 (lowest priority): extract version from the process name string.</summary>
    public string? ExtractFromProcessName(string processName)
        => ExtractVersion(processName);

    /// <summary>
    /// Strategy 2 (folder): extract version from a folder name string.
    /// Used by HardBlock folder-level checks.
    /// </summary>
    public string? ExtractFromVersionForFolderName(string folderName)
        => ExtractVersion(folderName);

    /// <summary>Strategy 2: extract version from the parent folder of the .exe.</summary>
    public string? ExtractFromFolderName(Process process)
    {

        try
        {
            var path = process.MainModule?.FileName;
            if (string.IsNullOrEmpty(path))
                return null;

            // e.g. "C:\techsoft\Действующие ТПО\Ввод дефектов 7 цех v20.7.5\app.exe"
            //       → parent = "Ввод дефектов 7 цех v20.7.5"
            var folder = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(folder))
                return null;

            var folderName = Path.GetFileName(folder);
            return ExtractVersion(folderName);
        }
        catch (Exception ex)
        {
            _logger.LogTrace(
                "Cannot read folder for {name}: {msg}",
                process.ProcessName, ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Strategy 3 (file): extract version from a file name string (without extension).
    /// Used by HardBlock folder-level checks.
    /// </summary>
    public string? ExtractFromVersionForFileName(string fileNameNoExt)
        => ExtractVersion(fileNameNoExt);

    /// <summary>Strategy 3: extract version from the .exe file name itself.</summary>
    public string? ExtractFromFileName(Process process)
    {

        try
        {
            var path = process.MainModule?.FileName;
            if (string.IsNullOrEmpty(path))
                return null;

            var fileName = Path.GetFileNameWithoutExtension(path);
            return ExtractVersion(fileName);
        }
        catch (Exception ex)
        {
            _logger.LogTrace(
                "Cannot read file name for {name}: {msg}",
                process.ProcessName, ex.Message);
            return null;
        }
    }

    /// <summary>Strategy 1 (highest priority): read the FileVersion / ProductVersion PE resource.</summary>
    public string? GetFileVersion(Process process)
    {
        try
        {
            var path = process.MainModule?.FileName;
            if (string.IsNullOrEmpty(path))
                return null;

            var info = FileVersionInfo.GetVersionInfo(path);

            var version = info.FileVersion ?? info.ProductVersion;
            if (string.IsNullOrWhiteSpace(version))
                return null;

            // Normalize "1, 2, 3, 4" → "1.2.3.4"
            version = version.Replace(", ", ".").Replace(",", ".");
            return version.Trim();
        }
        catch (Exception ex)
        {
            _logger.LogTrace(
                "Cannot read FileVersionInfo for {name}: {msg}",
                process.ProcessName, ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Gets the FileVersion from a file path directly (used by TpoSyncService).
    /// </summary>
    public string? GetVersionFromPath(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
                return null;

            var info = FileVersionInfo.GetVersionInfo(filePath);
            return info.FileVersion ?? info.ProductVersion;
        }
        catch
        {
            return null;
        }
    }

    // ── Shared helper ─────────────────────────────────────────────────────

    /// <summary>
    /// Extracts the first version-like token from a string.
    /// Matches: v20.7.5 | v1.3.4 | 2.1.0 | 1.3
    /// </summary>
    private static string? ExtractVersion(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        var m = VersionRegex.Match(input);
        return m.Success ? m.Groups[1].Value : null;
    }
}