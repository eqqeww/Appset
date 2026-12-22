using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.Interfaces;

public interface ISettingsService
{
    string AppDataDirectory { get; }
    string SettingsFilePath { get; }
    AppSettings Load();
    void Save(AppSettings settings);
    AppSettings ResetToDefaults();
}

public interface IThemeManagerService
{
    string CurrentThemeId { get; }
    IReadOnlyList<ThemePreset> AvailableThemes { get; }
    ThemePreset ApplyTheme(string themeId);
}

public interface ILogReaderService
{
    IReadOnlyList<LogFileSummary> ListLogFiles(string logsDirectory);
    IReadOnlyList<LogEntry> ReadEntries(string logFilePath, LogFilter? filter = null, bool newestFirst = true);
    string BuildFilteredLogText(IEnumerable<LogEntry> entries);
    int PruneExpiredLogs(string logsDirectory, int retentionDays);
}

public interface IDiagnosticBundleService
{
    DiagnosticBundleResult CreateSupportBundle(string outputZipPath, bool redactUserPaths = true, int maxLogFiles = 5);
}

public interface IAppInfoProvider
{
    AppAboutInfo GetAboutInfo();
}
