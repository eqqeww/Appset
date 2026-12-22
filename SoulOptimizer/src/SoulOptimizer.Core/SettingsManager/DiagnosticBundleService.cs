using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.SettingsManager;

public sealed class DiagnosticBundleService : IDiagnosticBundleService
{
    private const int MaxLogFileBytes = 5 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly ISystemEnvironmentService _envService;
    private readonly ISettingsService _settingsService;
    private readonly IChangeBackupService _backupService;
    private readonly ILogReaderService _logReader;
    private readonly IAppInfoProvider _appInfoProvider;

    public DiagnosticBundleService(
        ISystemEnvironmentService envService,
        ISettingsService settingsService,
        IChangeBackupService backupService,
        ILogReaderService logReader,
        IAppInfoProvider appInfoProvider)
    {
        _envService = envService;
        _settingsService = settingsService;
        _backupService = backupService;
        _logReader = logReader;
        _appInfoProvider = appInfoProvider;
    }

    public DiagnosticBundleResult CreateSupportBundle(
        string outputZipPath,
        bool redactUserPaths = true,
        int maxLogFiles = 5)
    {
        if (string.IsNullOrWhiteSpace(outputZipPath))
            return new DiagnosticBundleResult(false, string.Empty, 0, 0, redactUserPaths, [], "ไม่ได้ระบุปลายทางไฟล์ .zip");

        string finalZipPath = Path.GetFullPath(outputZipPath);
        string? parentDir = Path.GetDirectoryName(finalZipPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
            Directory.CreateDirectory(parentDir);

        string tempZipPath = finalZipPath + $".{Guid.NewGuid():N}.tmp";
        var included = new List<string>();
        int safeMaxLogs = Math.Clamp(maxLogFiles, 1, 20);

        try
        {
            using (var fs = new FileStream(tempZipPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                var env = _envService.GetEnvironmentInfo();
                var about = _appInfoProvider.GetAboutInfo();
                var settings = _settingsService.Load();

                var envPayload = new
                {
                    ExportedAtUtc = DateTime.UtcNow,
                    App = new { about.ProductName, about.Version, about.RuntimeVersion, about.Architecture },
                    System = env,
                    ActiveTheme = settings.ThemeId,
                    SettingsSummary = new { settings.ConfirmBeforeRollback, settings.LogRetentionDays, settings.MaxLogFilesInBundle },
                    Paths = new
                    {
                        AppData = MaybeRedact(about.AppDataDirectory, redactUserPaths),
                        Backups = MaybeRedact(about.BackupsDirectory, redactUserPaths),
                        Logs = MaybeRedact(about.LogsDirectory, redactUserPaths)
                    },
                    UserPathsRedacted = redactUserPaths
                };
                WriteTextEntry(zip, "system_environment.json", JsonSerializer.Serialize(envPayload, JsonOptions));
                included.Add("system_environment.json");

                if (File.Exists(_settingsService.SettingsFilePath))
                {
                    string rawSettings = LogReaderService.ReadFileShared(_settingsService.SettingsFilePath, MaxLogFileBytes, out _);
                    WriteTextEntry(zip, "settings.json", MaybeRedact(rawSettings, redactUserPaths));
                    included.Add("settings.json");
                }

                string historyPath = Path.Combine(_backupService.BackupsDirectory, "change_history.json");
                if (File.Exists(historyPath))
                {
                    string rawHistory = LogReaderService.ReadFileShared(historyPath, MaxLogFileBytes, out _);
                    WriteTextEntry(zip, "backups/change_history.json", MaybeRedact(rawHistory, redactUserPaths));
                    included.Add("backups/change_history.json");
                }

                var manifestItems = new List<object>();
                if (Directory.Exists(_backupService.BackupsDirectory))
                {
                    foreach (var file in Directory.EnumerateFiles(_backupService.BackupsDirectory, "*", SearchOption.TopDirectoryOnly)
                                 .Where(p => !p.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                                 .OrderByDescending(File.GetLastWriteTimeUtc))
                    {
                        var fi = new FileInfo(file);
                        manifestItems.Add(new
                        {
                            FileName = fi.Name,
                            SizeBytes = fi.Length,
                            LastWriteUtc = fi.LastWriteTimeUtc,
                            Sha256Short = ComputeSha256Short(file)
                        });
                    }
                }
                WriteTextEntry(zip, "backups/backup_manifest.json", JsonSerializer.Serialize(manifestItems, JsonOptions));
                included.Add("backups/backup_manifest.json");

                var logFiles = _logReader.ListLogFiles(_backupService.LogsDirectory).Take(safeMaxLogs).ToList();
                foreach (var log in logFiles)
                {
                    string logText = LogReaderService.ReadFileShared(log.FullPath, MaxLogFileBytes, out bool truncated);
                    if (truncated)
                        logText = "[SOUL OPTIMIZER: truncated to latest 5 MB]\n" + logText;

                    string entryName = $"logs/{log.FileName}";
                    WriteTextEntry(zip, entryName, MaybeRedact(logText, redactUserPaths));
                    included.Add(entryName);
                }
            }

            File.Move(tempZipPath, finalZipPath, overwrite: true);
            long zipSize = new FileInfo(finalZipPath).Length;

            _backupService.WriteAuditLog("INFO", "SupportBundle",
                $"Exported bundle '{Path.GetFileName(finalZipPath)}' ({included.Count} files, {zipSize:N0} bytes, redact={redactUserPaths})");

            return new DiagnosticBundleResult(
                Success: true,
                OutputZipPath: finalZipPath,
                SizeBytes: zipSize,
                IncludedFileCount: included.Count,
                UserPathsRedacted: redactUserPaths,
                IncludedEntries: included,
                Message: $"สร้าง Diagnostic Support Bundle สำเร็จ ({included.Count} ไฟล์, {zipSize / 1024.0:F1} KB)");
        }
        catch (Exception ex)
        {
            if (File.Exists(tempZipPath))
            {
                try { File.Delete(tempZipPath); } catch { /* ignore */ }
            }

            _backupService.WriteAuditLog("ERROR", "SupportBundle", $"Bundle export failed: {ex.Message}");
            return new DiagnosticBundleResult(false, finalZipPath, 0, 0, redactUserPaths, [], $"สร้างไฟล์ .zip ไม่สำเร็จ: {ex.Message}");
        }
    }

    public static string SanitizeUserPaths(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string result = input;

        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            string escapedProfile = userProfile.Replace(@"\", @"\\");
            result = result.Replace(escapedProfile, @"C:\\Users\\<USER>", StringComparison.OrdinalIgnoreCase);
            result = result.Replace(userProfile, @"C:\Users\<USER>", StringComparison.OrdinalIgnoreCase);
        }

        return result;
    }

    private static string MaybeRedact(string text, bool redact)
        => redact ? SanitizeUserPaths(text) : text;

    private static void WriteTextEntry(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static string ComputeSha256Short(string filePath)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] hash = SHA256.HashData(fs);
            return Convert.ToHexString(hash)[..12];
        }
        catch
        {
            return "UNREADABLE";
        }
    }
}
