using System.Text;
using System.Text.Json;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.OptimizationEngine;

public sealed class ChangeBackupService : IChangeBackupService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _sync = new();
    private readonly string _historyPath;

    public string BackupsDirectory { get; }
    public string LogsDirectory { get; }

    public ChangeBackupService(string? appDataRoot = null)
    {
        string root = string.IsNullOrWhiteSpace(appDataRoot)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoulOptimizer")
            : Path.GetFullPath(appDataRoot);

        BackupsDirectory = Path.Combine(root, "Backups");
        LogsDirectory = Path.Combine(root, "Logs");
        _historyPath = Path.Combine(BackupsDirectory, "change_history.json");

        Directory.CreateDirectory(BackupsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }

    public IReadOnlyList<ChangeTransaction> GetTransactions()
    {
        lock (_sync)
        {
            return LoadInternal();
        }
    }

    public ChangeTransaction? GetLatestActiveTransaction(string tweakId)
    {
        lock (_sync)
        {
            return LoadInternal()
                .Where(t => t.TweakId.Equals(tweakId, StringComparison.OrdinalIgnoreCase) &&
                            t.RolledBackAtUtc is null &&
                            t.Status.Equals("Applied", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(t => t.TimestampUtc)
                .FirstOrDefault();
        }
    }

    public void RecordTransaction(ChangeTransaction transaction)
    {
        lock (_sync)
        {
            var list = LoadInternal();
            list.Add(transaction);
            SaveInternal(list);
        }
    }

    public void MarkTransactionRolledBack(string transactionId)
    {
        lock (_sync)
        {
            var list = LoadInternal();
            int idx = list.FindIndex(t => t.TransactionId.Equals(transactionId, StringComparison.Ordinal));
            if (idx >= 0)
            {
                list[idx] = list[idx] with
                {
                    Status = "RolledBack",
                    RolledBackAtUtc = DateTime.UtcNow
                };
                SaveInternal(list);
            }
        }
    }

    public void WriteAuditLog(string level, string source, string message)
    {
        lock (_sync)
        {
            try
            {
                Directory.CreateDirectory(LogsDirectory);
                string logFile = Path.Combine(LogsDirectory, $"soul_optimizer_{DateTime.Now:yyyyMMdd}.log");
                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level.ToUpperInvariant()}] [{source}] {message}{Environment.NewLine}";
                using var fs = new FileStream(logFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var sw = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                sw.Write(line);
            }
            catch
            {
                // Logging must never crash core operations
            }
        }
    }

    private List<ChangeTransaction> LoadInternal()
    {
        if (!File.Exists(_historyPath))
            return [];

        try
        {
            string json = File.ReadAllText(_historyPath, Encoding.UTF8);
            return JsonSerializer.Deserialize<List<ChangeTransaction>>(json, JsonOptions) ?? [];
        }
        catch
        {
            try
            {
                string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
                File.Move(_historyPath, Path.Combine(BackupsDirectory, $"change_history.corrupt_{stamp}.bak"), overwrite: true);
            }
            catch { /* ignore */ }
            return [];
        }
    }

    private void SaveInternal(List<ChangeTransaction> items)
    {
        Directory.CreateDirectory(BackupsDirectory);
        string tmp = _historyPath + ".tmp";
        string json = JsonSerializer.Serialize(items, JsonOptions);
        File.WriteAllText(tmp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmp, _historyPath, overwrite: true);
    }
}
