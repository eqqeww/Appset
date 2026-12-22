using System.Text;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.BackupManager;

public static class BackupRollbackHelper
{
    private static readonly string[] KnownAdapterKeywordSuffixes =
    [
        "*InterruptModeration",
        "*DeviceSleepOnDisconnect",
        "EEELinkAdvertisement",
        "PowerSavingMode",
        "*SpeedDuplex",
        "*FlowControl",
        "*EEE",
        "*RSS"
    ];

    private static readonly HashSet<string> RebootRequiredTweakIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "win_hags",
        "bg_apps_global_disable",
        "win_power_throttling_off"
    };

    public static bool RequiresAdminForRollback(ChangeTransaction tx)
    {
        if (tx.Module.Equals("QoS", StringComparison.OrdinalIgnoreCase) ||
            tx.Module.Equals("NetworkTCP", StringComparison.OrdinalIgnoreCase) ||
            tx.Module.Equals("NetworkAdapter", StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrWhiteSpace(tx.OriginalPowerPlanGuid) ||
            tx.TweakId.Equals("power_plan_high_perf", StringComparison.OrdinalIgnoreCase))
            return true;

        if (tx.TweakId.StartsWith("startup_HKLM_", StringComparison.OrdinalIgnoreCase))
            return true;

        return tx.RegistryOriginals.Any(r =>
            r.FullKeyPath.StartsWith(@"HKLM\", StringComparison.OrdinalIgnoreCase) ||
            r.FullKeyPath.StartsWith(@"HKEY_LOCAL_MACHINE\", StringComparison.OrdinalIgnoreCase));
    }

    public static bool RequiresRebootAfterRollback(ChangeTransaction tx)
        => RebootRequiredTweakIds.Contains(tx.TweakId);

    public static bool IsActiveTransaction(ChangeTransaction tx)
        => tx.RolledBackAtUtc is null &&
           tx.Status.Equals("Applied", StringComparison.OrdinalIgnoreCase);

    public static (bool CanRollback, string Note) EvaluateRollbackEligibility(
        ChangeTransaction tx,
        bool isAdministrator)
    {
        if (!IsActiveTransaction(tx))
        {
            return tx.RolledBackAtUtc is not null
                ? (false, $"ถูกคืนค่าแล้วเมื่อ {tx.RolledBackAtUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm}")
                : (false, $"สถานะ '{tx.Status}' ไม่ต้องย้อนกลับ");
        }

        if (tx.TweakId.Equals("qos_restore_snapshot", StringComparison.OrdinalIgnoreCase))
            return (false, "รายการนี้เป็นบันทึกการ Restore QoS — กรุณาเลือก Transaction ก่อนหน้าเพื่อย้อนไปยัง Snapshot เดิม");

        bool hasPayload = tx.RegistryOriginals.Count > 0
                          || !string.IsNullOrWhiteSpace(tx.OriginalPowerPlanGuid)
                          || tx.Module.Equals("QoS", StringComparison.OrdinalIgnoreCase)
                          || tx.Module.Equals("NetworkTCP", StringComparison.OrdinalIgnoreCase)
                          || tx.Module.Equals("NetworkAdapter", StringComparison.OrdinalIgnoreCase);

        if (!hasPayload)
            return (false, "ไม่พบข้อมูลค่าเดิม (Registry / Power Plan / QoS Snapshot) สำหรับคืนค่า");

        if (tx.Module.Equals("QoS", StringComparison.OrdinalIgnoreCase))
        {
            bool hasJson = tx.BackupArtifactPaths.Any(p =>
                p.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && File.Exists(p));
            if (!hasJson)
                return (false, "ไม่พบไฟล์ QoS Snapshot (.json) ที่ผูกกับรายการนี้");
        }

        if (RequiresAdminForRollback(tx) && !isAdministrator)
            return (false, "ต้องรัน SOUL OPTIMIZER ด้วยสิทธิ์ Administrator เพื่อคืนค่ารายการนี้");

        return (true, "พร้อมคืนค่าเดิม (Backup Verified)");
    }

    public static IReadOnlyList<BackupTransactionItem> FilterTransactions(
        IEnumerable<BackupTransactionItem> source,
        BackupTransactionFilter filter)
    {
        var query = source;

        if (!string.IsNullOrWhiteSpace(filter.ModuleFilter) &&
            !filter.ModuleFilter.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(item =>
                item.Module.Equals(filter.ModuleFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filter.StatusFilter) &&
            !filter.StatusFilter.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            query = filter.StatusFilter.Equals("Active", StringComparison.OrdinalIgnoreCase)
                ? query.Where(item => item.IsActive)
                : query.Where(item => item.Status.Equals(filter.StatusFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchQuery))
        {
            string term = filter.SearchQuery.Trim();
            query = query.Where(item =>
                item.TweakId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.TargetSummary.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.TransactionId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Module.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.BeforeDisplayValue.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.AfterDisplayValue.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return query.OrderByDescending(i => i.Transaction.TimestampUtc).ToList();
    }

    public static IReadOnlyList<ChangeTransaction> OrderActiveForLifoRollback(
        IEnumerable<ChangeTransaction> transactions)
        => transactions
            .Where(IsActiveTransaction)
            .OrderByDescending(t => t.TimestampUtc)
            .ThenByDescending(t => t.TransactionId, StringComparer.Ordinal)
            .ToList();

    public static (bool IsPowerManagement, string AdapterName, string? RegistryKeyword)? ParseAdapterTweakId(string tweakId)
    {
        const string pmPrefix = "net_nic_pm_";
        const string propPrefix = "net_nic_";

        if (tweakId.StartsWith(pmPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string adapter = tweakId[pmPrefix.Length..];
            return string.IsNullOrWhiteSpace(adapter) ? null : (true, adapter, null);
        }

        if (!tweakId.StartsWith(propPrefix, StringComparison.OrdinalIgnoreCase))
            return null;

        string rest = tweakId[propPrefix.Length..];
        foreach (var suffix in KnownAdapterKeywordSuffixes)
        {
            string token = "_" + suffix;
            if (rest.EndsWith(token, StringComparison.OrdinalIgnoreCase) && rest.Length > token.Length)
            {
                string adapter = rest[..^token.Length];
                return (false, adapter, suffix);
            }
        }

        int lastUnderscore = rest.LastIndexOf('_');
        if (lastUnderscore <= 0 || lastUnderscore >= rest.Length - 1)
            return null;

        return (false, rest[..lastUnderscore], rest[(lastUnderscore + 1)..]);
    }

    public static string BuildHistoryCsv(IEnumerable<ChangeTransaction> transactions)
    {
        var sb = new StringBuilder();
        sb.AppendLine("TransactionId,TimestampUtc,Module,TweakId,TargetSummary,BeforeValue,TargetValue,AfterValue,VerificationStatus,Status,RolledBackAtUtc,Artifacts");

        foreach (var tx in transactions.OrderByDescending(t => t.TimestampUtc))
        {
            sb.AppendLine(string.Join(',',
                EscapeCsv(tx.TransactionId),
                EscapeCsv(tx.TimestampUtc.ToString("O")),
                EscapeCsv(tx.Module),
                EscapeCsv(tx.TweakId),
                EscapeCsv(tx.TargetSummary),
                EscapeCsv(tx.BeforeDisplayValue),
                EscapeCsv(tx.TargetDisplayValue),
                EscapeCsv(tx.AfterDisplayValue),
                EscapeCsv(tx.VerificationStatus),
                EscapeCsv(tx.Status),
                EscapeCsv(tx.RolledBackAtUtc?.ToString("O") ?? string.Empty),
                EscapeCsv(string.Join(" | ", tx.BackupArtifactPaths))));
        }

        return sb.ToString();
    }

    private static string EscapeCsv(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }
}
