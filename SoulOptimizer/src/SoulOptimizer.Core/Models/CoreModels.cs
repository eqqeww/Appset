namespace SoulOptimizer.Core.Models;

public sealed record SystemEnvironmentInfo(
    string OsVersionString,
    int BuildNumber,
    bool IsSupportedWindows,
    bool IsAdministrator,
    bool Is64BitProcess);

public sealed record HardwareTelemetrySnapshot(
    DateTime CapturedAtUtc,
    string MachineName,
    string CpuName,
    int LogicalProcessors,
    double TotalRamGb,
    double AvailableRamGb,
    double UsedRamPercent,
    string SystemDriveFreeText,
    TimeSpan SystemUptime,
    string ActivePowerPlanName);

public sealed record BenchmarkRunResult(
    DateTime ExecutedAtUtc,
    string TargetHost,
    int SentPings,
    int ReceivedPings,
    double PacketLossPercent,
    double MinPingMs,
    double AvgPingMs,
    double MaxPingMs,
    double JitterMs,
    double SequentialWriteMBps,
    double SequentialReadMBps,
    string Notes);

public sealed record OriginalRegistryValueState(
    string FullKeyPath,
    string ValueName,
    bool ExistedBefore,
    string? ValueKind,
    string? SerializedValue);

public sealed record ChangeTransaction(
    string TransactionId,
    DateTime TimestampUtc,
    string Module,
    string TweakId,
    string TargetSummary,
    string BeforeDisplayValue,
    string TargetDisplayValue,
    string AfterDisplayValue,
    string VerificationStatus,
    string Status,
    IReadOnlyList<OriginalRegistryValueState> RegistryOriginals,
    string? OriginalPowerPlanGuid,
    IReadOnlyList<string> BackupArtifactPaths,
    DateTime? RolledBackAtUtc,
    string? Notes);

public sealed record PowerPlanInfo(
    string Guid,
    string Name,
    bool IsActive);

public sealed record OptimizationTweakItem(
    string TweakId,
    string Title,
    string Category,
    string Description,
    string CurrentValue,
    string RecommendedValue,
    bool IsOptimized,
    bool RequiresAdmin,
    bool RequiresReboot,
    string ScopeBadge);

public sealed record StartupEntryItem(
    string EntryId,
    string Hive,
    string RegistryKeyPath,
    string Name,
    string Command,
    bool IsEnabled,
    bool RequiresAdmin);

public sealed record OperationResult(
    bool Success,
    string Message,
    string? TransactionId = null,
    bool RequiresReboot = false);

public sealed record PowerShellResult(
    int ExitCode,
    string StdOut,
    string StdErr)
{
    public bool Success => ExitCode == 0;
}

public sealed record QosPolicyItem(
    string Name,
    string PolicyStore,
    string AppPathName,
    string NetworkProfile,
    string Protocol,
    int DscpValue,
    int Precedence,
    string Source,
    bool IsManagedBySoul);

public sealed record QosPolicyBackupSnapshot(
    DateTime CreatedAtUtc,
    string Reason,
    IReadOnlyList<QosPolicyItem> SoulPolicies);

public sealed record TcpGlobalSnapshot(
    string AutoTuningLevelLocal,
    string EcnCapability,
    string ReceiveSideScaling,
    string ReceiveSegmentCoalescing);

public sealed record NetworkAdapterSummary(
    string Name,
    string InterfaceDescription,
    string Status,
    string LinkSpeed,
    string MacAddress);
