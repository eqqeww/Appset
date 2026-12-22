namespace SoulOptimizer.Core.Models;

public enum BackupArtifactKind
{
    RegistryExport,
    QosSnapshotJson,
    CorruptHistoryBackup,
    Other
}

public enum BackupArtifactIntegrity
{
    Valid,
    Warning,
    Corrupt,
    Missing
}

public sealed record BackupTransactionItem(
    ChangeTransaction Transaction,
    bool IsActive,
    bool RequiresAdmin,
    bool CanRollback,
    string RollbackEligibilityNote,
    int ExistingArtifactCount,
    int TotalArtifactCount,
    bool WillDeleteCreatedRegistryValues)
{
    public string TransactionId => Transaction.TransactionId;
    public DateTime TimestampLocal => Transaction.TimestampUtc.ToLocalTime();
    public string Module => Transaction.Module;
    public string TweakId => Transaction.TweakId;
    public string TargetSummary => Transaction.TargetSummary;
    public string BeforeDisplayValue => Transaction.BeforeDisplayValue;
    public string TargetDisplayValue => Transaction.TargetDisplayValue;
    public string AfterDisplayValue => Transaction.AfterDisplayValue;
    public string VerificationStatus => Transaction.VerificationStatus;
    public string Status => Transaction.Status;
    public string ArtifactBadge => TotalArtifactCount == 0
        ? "JSON Only"
        : $"{ExistingArtifactCount}/{TotalArtifactCount} Files";
    public string AdminBadge => RequiresAdmin ? "ADMIN" : "USER";
}

public sealed record BackupArtifactInfo(
    string FileName,
    string FullPath,
    BackupArtifactKind Kind,
    BackupArtifactIntegrity Integrity,
    long SizeBytes,
    DateTime LastWriteUtc,
    string Sha256Short,
    string IntegritySummary,
    int ActiveReferenceCount,
    int TotalReferenceCount,
    IReadOnlyList<string> DetectedRegistryKeys,
    IReadOnlyList<QosPolicyItem> ParsedQosPolicies,
    string PreviewText)
{
    public DateTime LastWriteLocal => LastWriteUtc.ToLocalTime();
    public string SizeText => SizeBytes < 1024
        ? $"{SizeBytes} B"
        : SizeBytes < 1024 * 1024
            ? $"{SizeBytes / 1024.0:F1} KB"
            : $"{SizeBytes / (1024.0 * 1024.0):F2} MB";
    public bool IsProtectedByActiveTx => ActiveReferenceCount > 0;
    public string ReferenceBadge => ActiveReferenceCount > 0
        ? $"Active ({ActiveReferenceCount})"
        : TotalReferenceCount > 0
            ? $"Archive ({TotalReferenceCount})"
            : "Unreferenced";
}

public sealed record RollbackItemResult(
    bool Success,
    bool Skipped,
    string TransactionId,
    string Module,
    string TweakId,
    string Message,
    string BeforeRestoreValue,
    string ExpectedOriginalValue,
    string ActualAfterValue,
    bool RequiresReboot);

public sealed record BatchRollbackResult(
    int TotalAttempted,
    int SucceededCount,
    int SkippedCount,
    int FailedCount,
    bool AnyRequiresReboot,
    IReadOnlyList<RollbackItemResult> Results)
{
    public string SummaryText =>
        $"Rollback All (LIFO) เสร็จสิ้น: สำเร็จ {SucceededCount}, ข้าม {SkippedCount}, ล้มเหลว {FailedCount} จาก {TotalAttempted} รายการ" +
        (AnyRequiresReboot ? " — บางรายการต้องรีสตาร์ตเครื่องเพื่อให้มีผลสมบูรณ์" : string.Empty);
}

public sealed record BackupTransactionFilter(
    string? ModuleFilter = null,
    string? StatusFilter = null,
    string? SearchQuery = null);
