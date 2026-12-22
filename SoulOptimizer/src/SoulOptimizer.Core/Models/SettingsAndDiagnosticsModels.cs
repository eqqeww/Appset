namespace SoulOptimizer.Core.Models;

public sealed record ThemePreset(
    string Id,
    string DisplayName,
    string CharacterInspo,
    string Description,
    string AccentHex,
    string AccentHoverHex,
    string BorderSubtleHex,
    string HeroStartHex,
    string HeroEndHex,
    string CardSurfaceHex,
    string WindowBgHex);

public sealed record AppSettings(
    string ThemeId = "Bofurin",
    bool ConfirmBeforeRollback = true,
    bool RedactUserPathsInBundle = true,
    int MaxLogFilesInBundle = 5,
    int LogRetentionDays = 14,
    bool ShowAdminWarningBanner = true,
    DateTime? LastUpdatedUtc = null)
{
    public static AppSettings Default => new(
        ThemeId: "Bofurin",
        ConfirmBeforeRollback: true,
        RedactUserPathsInBundle: true,
        MaxLogFilesInBundle: 5,
        LogRetentionDays: 14,
        ShowAdminWarningBanner: true,
        LastUpdatedUtc: DateTime.UtcNow);
}

public sealed record LogFileSummary(
    string FileName,
    string FullPath,
    long SizeBytes,
    DateTime LastWriteUtc)
{
    public DateTime LastWriteLocal => LastWriteUtc.ToLocalTime();
    public string SizeText => SizeBytes < 1024
        ? $"{SizeBytes} B"
        : SizeBytes < 1024 * 1024
            ? $"{SizeBytes / 1024.0:F1} KB"
            : $"{SizeBytes / (1024.0 * 1024.0):F2} MB";
    public string DisplayLabel => $"{FileName} ({SizeText})";
}

public sealed record LogEntry(
    int LineNumber,
    DateTime? Timestamp,
    string TimestampText,
    string Level,
    string Source,
    string Message,
    string RawLine);

public sealed record LogFilter(
    string? LevelFilter = null,
    string? SearchQuery = null);

public sealed record DiagnosticBundleResult(
    bool Success,
    string OutputZipPath,
    long SizeBytes,
    int IncludedFileCount,
    bool UserPathsRedacted,
    IReadOnlyList<string> IncludedEntries,
    string Message);

public sealed record AppAboutInfo(
    string ProductName,
    string Version,
    string RuntimeVersion,
    string Architecture,
    string PhaseSummary,
    string AppDataDirectory,
    string BackupsDirectory,
    string LogsDirectory);
