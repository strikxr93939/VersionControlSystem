using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VersionControl.Agent.Services;

/// <summary>
/// Synchronises local TPO folders from the server, mirroring the logic of
/// sync.ps1 (Евдокимов В.А., ОАСУП).
///
/// What it does:
///  1. Copies new / updated programs from server → local PROD dir (shared + current workshop).
///  2. Copies test TPO programs tagged for the current workshop (or untagged).
///  3. Moves programs belonging to OTHER workshops into the "ТПО" dump folder.
///  4. Removes local programs that no longer exist on the server ("orphans").
///  5. Removes outdated local versions when a newer one is copied.
///  6. Reports the sync result to the API (POST /api/tpo-sync/report).
///
/// Duplicate detection uses <see cref="TpoNameNormalizer.AreSameProgram"/> so
/// a program named "Сборка" and "Sborka" are treated as the same entity.
/// </summary>
public class TpoSyncService
{
    private readonly ILogger<TpoSyncService> _logger;
    private readonly IConfiguration _config;
    private readonly ApiService _api;

    public TpoSyncService(
        ILogger<TpoSyncService> logger,
        IConfiguration config,
        ApiService api)
    {
        _logger = logger;
        _config  = config;
        _api     = api;
    }

    // ── Entry point ───────────────────────────────────────────────────────

    public async Task RunAsync(string taskType, CancellationToken ct)
    {
        var cfg = LoadConfig();

        _logger.LogInformation(
            "TPO sync started. Workshop={workshop}, Task={task}",
            cfg.CurrentWorkshop, taskType);

        var result = new SyncResult { Workshop = cfg.CurrentWorkshop, TaskType = taskType };

        try
        {
            EnsureDirectories(cfg);

            if (taskType == "CheckTPO")
            {
                RunCheck(cfg, result);
            }
            else // UpdateTPO
            {
                await SyncProductionAsync(cfg, result, ct);
                await SyncTestAsync(cfg, result, ct);
                CleanupOrphans(cfg, result);
            }

            result.Success = true;
            _logger.LogInformation(
                "TPO sync finished. Copied={c}, Moved={m}, Removed={r}, Errors={e}",
                result.Copied, result.Moved, result.Removed, result.Errors);
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Log.Add($"[FATAL] {ex.Message}");
            _logger.LogError(ex, "TPO sync crashed");
        }
        finally
        {
            await _api.ReportTpoSyncAsync(result, ct);
        }
    }

    // ── Config ────────────────────────────────────────────────────────────

    private TpoConfig LoadConfig()
    {
        var section = _config.GetSection("Tpo");

        var workshopFolders = section
            .GetSection("AllWorkshopFolders")
            .Get<string[]>()
            ?? Array.Empty<string>();

        return new TpoConfig
        {
            CurrentWorkshop  = section["CurrentWorkshop"] ?? "25",

            // Production sources: shared + current-workshop folder resolved at runtime
            ServerProdRoot   = section["ServerProdRoot"]
                               ?? @"\\10.6.0.55\Technology_Soft\Scan_Soft\Действующие ТПО\auto",
            ServerTestRoot   = section["ServerTestRoot"]
                               ?? @"\\10.6.0.55\Technology_Soft\Scan_Soft\Тестовые ТПО\Тестовые_ТПО",
            AllWorkshopFolders = workshopFolders,

            LocalProdDir     = section["LocalProdDir"]  ?? @"C:\testsofft\Действующие ТПО",
            LocalTestDir     = section["LocalTestDir"]  ?? @"C:\testsofft\Тестовые ТПО",
            LocalDumpDir     = section["LocalDumpDir"]  ?? @"C:\testsofft\ТПО",
        };
    }

    // ── Directories ───────────────────────────────────────────────────────

    private void EnsureDirectories(TpoConfig cfg)
    {
        foreach (var dir in new[] { cfg.LocalProdDir, cfg.LocalTestDir, cfg.LocalDumpDir })
        {
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
                _logger.LogInformation("Created directory: {dir}", dir);
            }
        }
    }

    // ── Production sync ───────────────────────────────────────────────────

    private async Task SyncProductionAsync(TpoConfig cfg, SyncResult result, CancellationToken ct)
    {
        // Sources: "Ceh" (shared) and "Ceh_<workshop>" (current workshop)
        var sourceFolders = new[]
        {
            Path.Combine(cfg.ServerProdRoot, "Ceh"),
            Path.Combine(cfg.ServerProdRoot, $"Ceh_{cfg.CurrentWorkshop}")
        };

        foreach (var sourceFolder in sourceFolders)
        {
            if (!Directory.Exists(sourceFolder))
            {
                _logger.LogWarning("Server folder not found: {folder}", sourceFolder);
                result.Log.Add($"[WARN] Server folder not found: {sourceFolder}");
                continue;
            }

            var parentName = Path.GetFileName(sourceFolder);
            var workshop   = TpoNameNormalizer.ExtractWorkshopFromPath(parentName);

            _logger.LogInformation(
                "Scanning server folder: {folder} (workshop={w})", sourceFolder, workshop);

            var serverDirs = Directory.GetDirectories(sourceFolder);
            foreach (var serverDir in serverDirs)
            {
                if (ct.IsCancellationRequested) return;

                var folderName = Path.GetFileName(serverDir)!;
                await ProcessServerFolderAsync(
                    serverDir, folderName, workshop,
                    cfg, result, isProd: true, ct);
            }
        }

        // Move locally-present programs that belong to OTHER workshops → dump
        MoveForeignWorkshopPrograms(cfg, result);
    }

    // ── Test TPO sync ─────────────────────────────────────────────────────

    private async Task SyncTestAsync(TpoConfig cfg, SyncResult result, CancellationToken ct)
    {
        if (!Directory.Exists(cfg.ServerTestRoot))
        {
            _logger.LogWarning("Test TPO server root not found: {root}", cfg.ServerTestRoot);
            return;
        }

        var serverDirs = Directory.GetDirectories(cfg.ServerTestRoot);
        foreach (var serverDir in serverDirs)
        {
            if (ct.IsCancellationRequested) return;

            var folderName = Path.GetFileName(serverDir)!;

            // Workshop is embedded in folder name: "Программа ЦЕХ 25"
            var workshop = TpoNameNormalizer.ExtractWorkshopFromName(folderName) ?? "Общая";

            if (workshop != "Общая" && workshop != cfg.CurrentWorkshop)
            {
                _logger.LogDebug(
                    "Skipping test TPO for workshop {w}: {name}", workshop, folderName);
                continue;
            }

            await ProcessServerFolderAsync(
                serverDir, folderName, workshop,
                cfg, result, isProd: false, ct);
        }
    }

    // ── Core per-folder logic ─────────────────────────────────────────────

    private async Task ProcessServerFolderAsync(
        string serverDir,
        string folderName,
        string? workshop,
        TpoConfig cfg,
        SyncResult result,
        bool isProd,
        CancellationToken ct)
    {
        if (workshop is null)
        {
            _logger.LogDebug("Skipping foreign workshop folder: {name}", folderName);
            return;
        }

        var destRoot  = isProd ? cfg.LocalProdDir : cfg.LocalTestDir;
        var serverVer = TpoNameNormalizer.ExtractVersion(folderName);
        var cleanName = TpoNameNormalizer.CleanDisplayName(folderName);

        // Find an existing local folder for the same logical program
        var existing = FindLocalMatch(destRoot, folderName);

        if (existing is not null)
        {
            var localVer = TpoNameNormalizer.ExtractVersion(existing.Name);

            if (VersionsEqual(localVer, serverVer))
            {
                _logger.LogDebug(
                    "Up to date: {name} v{ver}", cleanName, serverVer);
                result.Log.Add($"[OK] {cleanName} v{serverVer} — актуально");
                result.TrackCopied(cleanName); // so orphan detection ignores it
                return;
            }

            // Newer version on server → remove old, copy new
            _logger.LogInformation(
                "Updating {name}: v{old} → v{new}", cleanName, localVer, serverVer);
            result.Log.Add($"[UPDATE] {cleanName}: v{localVer} → v{serverVer}");

            try { Directory.Delete(existing.FullName, recursive: true); }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Cannot remove old version: {path}", existing.FullName);
                result.Errors++;
                result.Log.Add($"[ERR] Не удалось удалить старую версию: {existing.Name}");
                return;
            }
        }

        // Copy server folder → local
        var destPath = Path.Combine(destRoot, folderName);
        try
        {
            await CopyDirectoryAsync(serverDir, destPath, ct);
            result.Copied++;
            result.TrackCopied(cleanName);
            result.Log.Add($"[COPY] {cleanName} v{serverVer}");
            _logger.LogInformation("Copied: {name} v{ver}", cleanName, serverVer);
        }
        catch (Exception ex)
        {
            result.Errors++;
            result.Log.Add($"[ERR] Ошибка копирования {cleanName}: {ex.Message}");
            _logger.LogError(ex, "Copy failed: {name}", cleanName);
        }
    }

    // ── Orphan cleanup ────────────────────────────────────────────────────

    private void CleanupOrphans(TpoConfig cfg, SyncResult result)
    {
        // Build the full list of what the server has (all workshop folders)
        var allServerFolders = GetAllServerFolderNames(cfg);

        foreach (var localDir in Directory.GetDirectories(cfg.LocalProdDir)
            .Concat(Directory.GetDirectories(cfg.LocalTestDir)))
        {
            var name = Path.GetFileName(localDir)!;

            if (result.WasCopied(TpoNameNormalizer.CleanDisplayName(name)))
                continue; // was just synced

            // Check if the program still exists anywhere on the server
            var stillExists = allServerFolders.Any(
                s => TpoNameNormalizer.AreSameProgram(s, name));

            if (!stillExists)
            {
                _logger.LogInformation("Orphan → dump: {name}", name);
                result.Log.Add($"[ORPHAN] {name} → ТПО");
                MoveToDir(localDir, cfg.LocalDumpDir, name, result);
                result.Moved++;
            }
        }
    }

    // ── Foreign workshop mover ────────────────────────────────────────────

    private void MoveForeignWorkshopPrograms(TpoConfig cfg, SyncResult result)
    {
        foreach (var localDir in Directory.GetDirectories(cfg.LocalProdDir))
        {
            var name = Path.GetFileName(localDir)!;

            // If the name contains a workshop tag for a different workshop → move
            var ws = TpoNameNormalizer.ExtractWorkshopFromName(name);
            if (ws is not null && ws != cfg.CurrentWorkshop)
            {
                _logger.LogInformation(
                    "Foreign workshop {w} program → dump: {name}", ws, name);
                result.Log.Add($"[FOREIGN] {name} (цех {ws}) → ТПО");
                MoveToDir(localDir, cfg.LocalDumpDir, name, result);
                result.Moved++;
            }
        }
    }

    // ── Check-only mode ───────────────────────────────────────────────────

    private void RunCheck(TpoConfig cfg, SyncResult result)
    {
        result.Log.Add("=== Проверка ТПО (без изменений) ===");
        result.Log.Add($"Цех: {cfg.CurrentWorkshop}");
        result.Log.Add($"Локальная папка: {cfg.LocalProdDir}");

        var localDirs = Directory
            .GetDirectories(cfg.LocalProdDir)
            .Concat(Directory.GetDirectories(cfg.LocalTestDir))
            .ToList();

        result.Log.Add($"Программ локально: {localDirs.Count}");

        var allServerFolders = GetAllServerFolderNames(cfg);

        foreach (var localDir in localDirs)
        {
            var name = Path.GetFileName(localDir)!;
            var ver  = TpoNameNormalizer.ExtractVersion(name) ?? "—";

            var onServer = allServerFolders.Any(
                s => TpoNameNormalizer.AreSameProgram(s, name));

            var status = onServer ? "✓" : "⚠ нет на сервере";
            result.Log.Add($"  {status}  {name} (v{ver})");
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    /// <summary>
    /// Finds a local directory whose logical program name matches <paramref name="serverFolderName"/>.
    /// Returns null if none found.
    /// </summary>
    private static DirectoryInfo? FindLocalMatch(string destRoot, string serverFolderName)
    {
        if (!Directory.Exists(destRoot))
            return null;

        foreach (var di in new DirectoryInfo(destRoot).GetDirectories())
        {
            if (TpoNameNormalizer.AreSameProgram(di.Name, serverFolderName))
                return di;
        }
        return null;
    }

    private List<string> GetAllServerFolderNames(TpoConfig cfg)
    {
        var names = new List<string>();
        var workshopPaths = cfg.AllWorkshopFolders.Length > 0
            ? cfg.AllWorkshopFolders
            : new[]
            {
                Path.Combine(cfg.ServerProdRoot, "Ceh"),
                Path.Combine(cfg.ServerProdRoot, $"Ceh_{cfg.CurrentWorkshop}")
            };

        foreach (var folder in workshopPaths)
        {
            if (Directory.Exists(folder))
                names.AddRange(Directory.GetDirectories(folder).Select(Path.GetFileName)!);
        }

        if (Directory.Exists(cfg.ServerTestRoot))
            names.AddRange(Directory.GetDirectories(cfg.ServerTestRoot).Select(Path.GetFileName)!);

        return names;
    }

    private void MoveToDir(string sourcePath, string destDir, string name, SyncResult result)
    {
        Directory.CreateDirectory(destDir);

        var dest    = Path.Combine(destDir, name);
        var counter = 1;
        var final   = dest;

        while (Directory.Exists(final) || File.Exists(final))
        {
            final = Path.Combine(destDir, $"{name} ({counter++})");
        }

        try
        {
            Directory.Move(sourcePath, final);
        }
        catch (Exception ex)
        {
            result.Errors++;
            result.Log.Add($"[ERR] Перемещение не удалось: {name}: {ex.Message}");
            _logger.LogError(ex, "Move failed: {path}", sourcePath);
        }
    }

    private static async Task CopyDirectoryAsync(
        string source, string dest, CancellationToken ct)
    {
        Directory.CreateDirectory(dest);

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();

            var relative = Path.GetRelativePath(source, file);
            var destFile = Path.Combine(dest, relative);

            Directory.CreateDirectory(Path.GetDirectoryName(destFile)!);

            await using var src  = File.OpenRead(file);
            await using var dst  = File.Create(destFile);
            await src.CopyToAsync(dst, ct);
        }
    }

    private static bool VersionsEqual(string? a, string? b)
    {
        if (a is null && b is null) return true;
        if (a is null || b is null) return false;
        return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}

// ── Config & result models ────────────────────────────────────────────────

internal sealed class TpoConfig
{
    public string   CurrentWorkshop    { get; init; } = "25";
    public string   ServerProdRoot     { get; init; } = "";
    public string   ServerTestRoot     { get; init; } = "";
    public string[] AllWorkshopFolders { get; init; } = Array.Empty<string>();
    public string   LocalProdDir       { get; init; } = "";
    public string   LocalTestDir       { get; init; } = "";
    public string   LocalDumpDir       { get; init; } = "";
}

public sealed class SyncResult
{
    public string       Workshop  { get; set; } = "";
    public string       TaskType  { get; set; } = "";
    public bool         Success   { get; set; }
    public int          Copied    { get; set; }
    public int          Moved     { get; set; }
    public int          Removed   { get; set; }
    public int          Errors    { get; set; }
    public List<string> Log       { get; }      = new();
    public DateTime     Timestamp { get; }      = DateTime.UtcNow;

    private readonly HashSet<string> _copiedNames = new(StringComparer.OrdinalIgnoreCase);

    public void TrackCopied(string cleanName) => _copiedNames.Add(cleanName);
    public bool WasCopied(string cleanName)   => _copiedNames.Contains(cleanName);

    public string LogText => string.Join(Environment.NewLine, Log);
}
