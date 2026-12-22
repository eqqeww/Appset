using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.Interfaces;

public interface IBackupRollbackEngine
{
    IReadOnlyList<BackupTransactionItem> LoadTransactions(BackupTransactionFilter? filter = null);
    IReadOnlyList<BackupArtifactInfo> ScanAndInspectArtifacts();

    RollbackItemResult RollbackTransaction(string transactionId);
    BatchRollbackResult RollbackAllActive();

    bool TryDeleteArtifact(string filePath, out string message);
    string ExportHistoryCsv(string outputFilePath, BackupTransactionFilter? filter = null);
}
