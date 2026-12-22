using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.Interfaces;

public interface ISystemEnvironmentService
{
    SystemEnvironmentInfo GetEnvironmentInfo();
}

public interface IHardwareTelemetryService
{
    HardwareTelemetrySnapshot CollectSnapshot();
}

public interface IBenchmarkService
{
    Task<BenchmarkRunResult> RunQuickBenchmarkAsync(string targetHost = "1.1.1.1", int pingCount = 8, CancellationToken ct = default);
    string ExportBenchmarksCsv(string outputPath, IEnumerable<BenchmarkRunResult> results);
}

public interface IChangeBackupService
{
    string BackupsDirectory { get; }
    string LogsDirectory { get; }
    IReadOnlyList<ChangeTransaction> GetTransactions();
    ChangeTransaction? GetLatestActiveTransaction(string tweakId);
    void RecordTransaction(ChangeTransaction transaction);
    void MarkTransactionRolledBack(string transactionId);
    void WriteAuditLog(string level, string source, string message);
}

public interface IPowerShellRunner
{
    PowerShellResult RunScript(
        string script,
        IReadOnlyDictionary<string, string>? environmentVars = null,
        int timeoutMs = 15000);
}

public interface IOptimizationService
{
    IReadOnlyList<OptimizationTweakItem> GetOptimizationTweaks();
    OperationResult ApplyTweak(string tweakId);
    IReadOnlyList<StartupEntryItem> GetStartupEntries();
    OperationResult DisableStartupEntry(StartupEntryItem entry);
}

public interface INetworkOptimizationService
{
    TcpGlobalSnapshot? GetTcpGlobalSnapshot();
    OperationResult SetTcpGlobalParameter(string key, string targetValue);
    IReadOnlyList<NetworkAdapterSummary> GetNetworkAdapters();
    IReadOnlyList<QosPolicyItem> GetQosPolicies();
    OperationResult UpsertFiveMQosPolicy(string policySuffix, string appExePath, string protocol, int dscpValue);
    OperationResult RemoveSoulQosPolicies();
}
