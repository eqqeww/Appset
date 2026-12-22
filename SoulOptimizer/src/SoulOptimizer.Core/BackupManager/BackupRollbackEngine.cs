using System.Diagnostics;
using System.Text;
using System.Text.Json;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;
using SoulOptimizer.Core.NetworkEngine;
using SoulOptimizer.Core.OptimizationEngine;

namespace SoulOptimizer.Core.BackupManager;

public sealed class BackupRollbackEngine : IBackupRollbackEngine
{
    private const string MouseKey = @"HKCU\Control Panel\Mouse";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly HashSet<string> AllowedProtocols = new(StringComparer.OrdinalIgnoreCase)
    {
        "UDP", "TCP", "Both"
    };

    private readonly IChangeBackupService _backupService;
    private readonly IPowerShellRunner _ps;
    private readonly ISystemEnvironmentService _envService;

    public BackupRollbackEngine(
        IChangeBackupService backupService,
        IPowerShellRunner ps,
        ISystemEnvironmentService envService)
    {
        _backupService = backupService;
        _ps = ps;
        _envService = envService;
    }

    public IReadOnlyList<BackupTransactionItem> LoadTransactions(BackupTransactionFilter? filter = null)
    {
        bool isAdmin = _envService.GetEnvironmentInfo().IsAdministrator;
        var raw = _backupService.GetTransactions();

        var items = raw.Select(tx =>
        {
            bool isActive = BackupRollbackHelper.IsActiveTransaction(tx);
            bool reqAdmin = BackupRollbackHelper.RequiresAdminForRollback(tx);
            var (canRollback, note) = BackupRollbackHelper.EvaluateRollbackEligibility(tx, isAdmin);
            int existingArtifacts = tx.BackupArtifactPaths.Count(File.Exists);
            bool willDelete = tx.RegistryOriginals.Any(r => !r.ExistedBefore);

            return new BackupTransactionItem(
                Transaction: tx,
                IsActive: isActive,
                RequiresAdmin: reqAdmin,
                CanRollback: canRollback,
                RollbackEligibilityNote: note,
                ExistingArtifactCount: existingArtifacts,
                TotalArtifactCount: tx.BackupArtifactPaths.Count,
                WillDeleteCreatedRegistryValues: willDelete);
        }).ToList();

        return filter is null
            ? items
            : BackupRollbackHelper.FilterTransactions(items, filter);
    }

    public IReadOnlyList<BackupArtifactInfo> ScanAndInspectArtifacts()
    {
        string dir = _backupService.BackupsDirectory;
        if (!Directory.Exists(dir))
            return [];

        var allTx = _backupService.GetTransactions();
        var files = Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly)
            .Where(f => !Path.GetFileName(f).Equals("change_history.json", StringComparison.OrdinalIgnoreCase) &&
                        !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();

        return files.Select(f => BackupArtifactInspector.InspectFile(f, allTx)).ToList();
    }

    public RollbackItemResult RollbackTransaction(string transactionId)
    {
        var tx = _backupService.GetTransactions()
            .FirstOrDefault(t => t.TransactionId.Equals(transactionId, StringComparison.Ordinal));

        if (tx is null)
            return Failed(transactionId, "Unknown", "Unknown", "ไม่พบ Transaction ที่ระบุใน change_history.json");

        bool isAdmin = _envService.GetEnvironmentInfo().IsAdministrator;
        var (canRollback, note) = BackupRollbackHelper.EvaluateRollbackEligibility(tx, isAdmin);
        if (!canRollback)
        {
            return new RollbackItemResult(
                Success: false, Skipped: true,
                tx.TransactionId, tx.Module, tx.TweakId,
                note, tx.AfterDisplayValue, tx.BeforeDisplayValue, tx.AfterDisplayValue, false);
        }

        try
        {
            if (tx.RegistryOriginals.Count > 0)
                return RollbackRegistryTransaction(tx);

            if (!string.IsNullOrWhiteSpace(tx.OriginalPowerPlanGuid))
                return RollbackPowerPlanTransaction(tx);

            if (tx.Module.Equals("QoS", StringComparison.OrdinalIgnoreCase))
                return RollbackQosTransaction(tx);

            if (tx.Module.Equals("NetworkTCP", StringComparison.OrdinalIgnoreCase))
                return RollbackTcpTransaction(tx);

            if (tx.Module.Equals("NetworkAdapter", StringComparison.OrdinalIgnoreCase))
                return RollbackAdapterTransaction(tx);

            return Failed(tx.TransactionId, tx.Module, tx.TweakId, $"ไม่รองรับการคืนค่าโมดูล '{tx.Module}'");
        }
        catch (Exception ex)
        {
            _backupService.WriteAuditLog("ERROR", "RollbackCenter", $"Rollback failed for {tx.TransactionId}: {ex.Message}");
            return Failed(tx.TransactionId, tx.Module, tx.TweakId, $"คืนค่าไม่สำเร็จ: {ex.Message}",
                tx.AfterDisplayValue, tx.BeforeDisplayValue);
        }
    }

    public BatchRollbackResult RollbackAllActive()
    {
        var ordered = BackupRollbackHelper.OrderActiveForLifoRollback(_backupService.GetTransactions());
        var results = new List<RollbackItemResult>(ordered.Count);

        int succeeded = 0, skipped = 0, failed = 0;
        bool anyReboot = false;

        foreach (var tx in ordered)
        {
            var r = RollbackTransaction(tx.TransactionId);
            results.Add(r);

            if (r.Skipped) skipped++;
            else if (r.Success)
            {
                succeeded++;
                if (r.RequiresReboot) anyReboot = true;
            }
            else failed++;
        }

        _backupService.WriteAuditLog("INFO", "RollbackCenter",
            $"Batch LIFO rollback completed: total={ordered.Count}, ok={succeeded}, skipped={skipped}, fail={failed}");

        return new BatchRollbackResult(ordered.Count, succeeded, skipped, failed, anyReboot, results);
    }

    public bool TryDeleteArtifact(string filePath, out string message)
    {
        string backupsRoot = Path.GetFullPath(_backupService.BackupsDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string fullTarget = Path.GetFullPath(filePath);

        if (!fullTarget.StartsWith(backupsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            message = "ปฏิเสธการลบ: ไฟล์อยู่นอกโฟลเดอร์ Backups ของ SOUL OPTIMIZER";
            return false;
        }

        if (Path.GetFileName(fullTarget).Equals("change_history.json", StringComparison.OrdinalIgnoreCase))
        {
            message = "ไม่อนุญาตให้ลบไฟล์หลัก change_history.json";
            return false;
        }

        if (!File.Exists(fullTarget))
        {
            message = "ไม่พบไฟล์ที่ต้องการลบ";
            return false;
        }

        var activeReferencers = _backupService.GetTransactions()
            .Where(t => BackupRollbackHelper.IsActiveTransaction(t) &&
                        t.BackupArtifactPaths.Any(p =>
                        {
                            try { return string.Equals(Path.GetFullPath(p), fullTarget, StringComparison.OrdinalIgnoreCase); }
                            catch { return false; }
                        }))
            .ToList();

        if (activeReferencers.Count > 0)
        {
            message = $"ไม่อนุญาตให้ลบไฟล์นี้ เพราะถูกอ้างอิงโดย {activeReferencers.Count} Transaction ที่ยัง Active (กรุณา Rollback ก่อน)";
            return false;
        }

        File.Delete(fullTarget);
        _backupService.WriteAuditLog("INFO", "RollbackCenter", $"Deleted unreferenced backup artifact: {Path.GetFileName(fullTarget)}");
        message = $"ลบไฟล์ '{Path.GetFileName(fullTarget)}' สำเร็จ";
        return true;
    }

    public string ExportHistoryCsv(string outputFilePath, BackupTransactionFilter? filter = null)
    {
        var items = LoadTransactions(filter).Select(i => i.Transaction);
        string csv = BackupRollbackHelper.BuildHistoryCsv(items);
        File.WriteAllText(outputFilePath, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return outputFilePath;
    }

    private RollbackItemResult RollbackRegistryTransaction(ChangeTransaction tx)
    {
        for (int i = tx.RegistryOriginals.Count - 1; i >= 0; i--)
            RegistryValueHelper.RestoreState(tx.RegistryOriginals[i]);

        if (tx.TweakId.Equals("mouse_enhance_pointer_precision", StringComparison.OrdinalIgnoreCase))
        {
            int spd = int.TryParse(RegistryValueHelper.ReadState(MouseKey, "MouseSpeed").SerializedValue, out var s) ? s : 0;
            int t1 = int.TryParse(RegistryValueHelper.ReadState(MouseKey, "MouseThreshold1").SerializedValue, out var a) ? a : 0;
            int t2 = int.TryParse(RegistryValueHelper.ReadState(MouseKey, "MouseThreshold2").SerializedValue, out var b) ? b : 0;
            Win32MouseInterop.ApplyMouseAccelerationLive(t1, t2, spd);
        }

        bool allVerified = true;
        var summaryParts = new List<string>();
        foreach (var orig in tx.RegistryOriginals)
        {
            var actual = RegistryValueHelper.ReadState(orig.FullKeyPath, orig.ValueName);
            if (!orig.ExistedBefore)
            {
                if (actual.ExistedBefore) allVerified = false;
                summaryParts.Add($"{orig.ValueName}={(actual.ExistedBefore ? "StillExists" : "Deleted")}");
            }
            else
            {
                bool match = actual.ExistedBefore &&
                             string.Equals(actual.SerializedValue, orig.SerializedValue, StringComparison.Ordinal);
                if (!match) allVerified = false;
                summaryParts.Add($"{orig.ValueName}={actual.SerializedValue ?? "Missing"}");
            }
        }

        string afterDisplay = string.Join(", ", summaryParts);
        bool reboot = BackupRollbackHelper.RequiresRebootAfterRollback(tx);

        if (allVerified)
        {
            _backupService.MarkTransactionRolledBack(tx.TransactionId);
            _backupService.WriteAuditLog("INFO", "RollbackCenter", $"Rolled back {tx.TweakId} ({tx.TransactionId}) -> {afterDisplay}");
        }

        return new RollbackItemResult(
            Success: allVerified,
            Skipped: false,
            TransactionId: tx.TransactionId,
            Module: tx.Module,
            TweakId: tx.TweakId,
            Message: allVerified
                ? $"คืนค่า {tx.TweakId} สำเร็จ ({afterDisplay})" + (reboot ? " — กรุณารีสตาร์ตเครื่อง" : string.Empty)
                : $"คืนค่าแล้วแต่การตรวจสอบไม่ตรงต้นฉบับ ({afterDisplay})",
            BeforeRestoreValue: tx.AfterDisplayValue,
            ExpectedOriginalValue: tx.BeforeDisplayValue,
            ActualAfterValue: afterDisplay,
            RequiresReboot: reboot);
    }

    private RollbackItemResult RollbackPowerPlanTransaction(ChangeTransaction tx)
    {
        RunPowerCfg("/setactive", tx.OriginalPowerPlanGuid!);
        var activeAfter = PowerPlanParser.ParseActiveScheme(RunPowerCfg("/getactivescheme"));
        bool ok = activeAfter is not null &&
                  activeAfter.Guid.Equals(tx.OriginalPowerPlanGuid, StringComparison.OrdinalIgnoreCase);

        string afterDisplay = activeAfter is null ? "Unknown" : $"{activeAfter.Name} ({activeAfter.Guid[..8]}...)";
        if (ok)
        {
            _backupService.MarkTransactionRolledBack(tx.TransactionId);
            _backupService.WriteAuditLog("INFO", "RollbackCenter", $"Restored power plan to {afterDisplay}");
        }

        return new RollbackItemResult(
            ok, false, tx.TransactionId, tx.Module, tx.TweakId,
            ok ? $"คืนค่า Power Plan กลับเป็น '{afterDisplay}' สำเร็จ" : $"คืนค่า Power Plan ไม่ตรงเป้าหมาย (อ่านได้: {afterDisplay})",
            tx.AfterDisplayValue, tx.BeforeDisplayValue, afterDisplay, false);
    }

    private RollbackItemResult RollbackQosTransaction(ChangeTransaction tx)
    {
        string? snapshotPath = tx.BackupArtifactPaths.FirstOrDefault(p =>
            p.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && File.Exists(p));

        if (snapshotPath is null)
            return Failed(tx.TransactionId, tx.Module, tx.TweakId, "ไม่พบไฟล์ QoS Snapshot JSON");

        var snapshot = JsonSerializer.Deserialize<QosPolicyBackupSnapshot>(File.ReadAllText(snapshotPath), JsonOptions);
        if (snapshot is null || snapshot.SoulPolicies is null)
            return Failed(tx.TransactionId, tx.Module, tx.TweakId, "ไฟล์ QoS Snapshot JSON เสียหาย");

        const string clearScript = @"
$prefix = $env:SOULOPT_PREFIX
Get-NetQosPolicy -ErrorAction SilentlyContinue | Where-Object { $_.Name -like ($prefix + '*') } | ForEach-Object { Remove-NetQosPolicy -Name $_.Name -Confirm:$false }
";
        var clearRes = _ps.RunScript(clearScript, new Dictionary<string, string>
        {
            ["SOULOPT_PREFIX"] = NetworkParsers.SoulPolicyPrefix
        });
        if (!clearRes.Success)
            return Failed(tx.TransactionId, tx.Module, tx.TweakId, $"ล้าง QoS Policy ปัจจุบันไม่สำเร็จ: {clearRes.StdErr}");

        var policiesToRestore = snapshot.SoulPolicies
            .Where(p => NetworkParsers.IsSoulOptimizerPolicyName(p.Name) &&
                        NetworkDiagnosticMath.ValidateDscpValue(p.DscpValue))
            .ToList();

        const string addScript = @"
$name = $env:SOULOPT_POLICY_NAME
$app = $env:SOULOPT_APP_PATH
$dscp = [int]$env:SOULOPT_DSCP
$proto = $env:SOULOPT_PROTO
New-NetQosPolicy -Name $name -AppPathNameMatchCondition $app -IPProtocolMatchCondition $proto -DSCPAction $dscp -NetworkProfile All | Out-Null
";
        foreach (var p in policiesToRestore)
        {
            string proto = AllowedProtocols.Contains(p.Protocol) ? p.Protocol : "Both";
            var addRes = _ps.RunScript(addScript, new Dictionary<string, string>
            {
                ["SOULOPT_POLICY_NAME"] = p.Name,
                ["SOULOPT_APP_PATH"] = p.AppPathName,
                ["SOULOPT_DSCP"] = p.DscpValue.ToString(),
                ["SOULOPT_PROTO"] = proto
            });
            if (!addRes.Success)
                return Failed(tx.TransactionId, tx.Module, tx.TweakId, $"คืนค่า Policy '{p.Name}' ไม่สำเร็จ: {addRes.StdErr}");
        }

        const string countScript = @"
$prefix = $env:SOULOPT_PREFIX
Write-Output @(Get-NetQosPolicy -ErrorAction SilentlyContinue | Where-Object { $_.Name -like ($prefix + '*') }).Count
";
        var countRes = _ps.RunScript(countScript, new Dictionary<string, string>
        {
            ["SOULOPT_PREFIX"] = NetworkParsers.SoulPolicyPrefix
        });

        bool ok = countRes.Success &&
                  int.TryParse(countRes.StdOut.Trim(), out int actualCount) &&
                  actualCount == policiesToRestore.Count;

        string afterDisplay = $"{countRes.StdOut.Trim()} SOULOPT policies";
        if (ok)
        {
            _backupService.MarkTransactionRolledBack(tx.TransactionId);
            _backupService.WriteAuditLog("INFO", "RollbackCenter", $"Restored QoS snapshot {Path.GetFileName(snapshotPath)} ({afterDisplay})");
        }

        return new RollbackItemResult(
            ok, false, tx.TransactionId, tx.Module, tx.TweakId,
            ok ? $"คืนค่า QoS จาก '{Path.GetFileName(snapshotPath)}' สำเร็จ ({afterDisplay})" : $"จำนวน Policy หลังคืนค่าไม่ตรง Snapshot ({afterDisplay})",
            tx.AfterDisplayValue, $"{policiesToRestore.Count} SOULOPT policies", afterDisplay, false);
    }

    private RollbackItemResult RollbackTcpTransaction(ChangeTransaction tx)
    {
        const string prefix = "net_tcp_";
        if (!tx.TweakId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return Failed(tx.TransactionId, tx.Module, tx.TweakId, $"รูปแบบ TweakId ไม่ถูกต้อง: {tx.TweakId}");

        string key = tx.TweakId[prefix.Length..];
        string originalVal = tx.BeforeDisplayValue;

        string? setScript = key switch
        {
            "AutoTuningLevelLocal" => @"Set-NetTCPSetting -SettingName Internet -AutoTuningLevelLocal $env:SOULOPT_VAL",
            "EcnCapability" => @"Set-NetTCPSetting -SettingName Internet -EcnCapability $env:SOULOPT_VAL",
            "ReceiveSideScaling" => @"Set-NetOffloadGlobalSetting -ReceiveSideScaling $env:SOULOPT_VAL",
            "ReceiveSegmentCoalescing" => @"Set-NetOffloadGlobalSetting -ReceiveSegmentCoalescing $env:SOULOPT_VAL",
            _ => null
        };

        if (setScript is null)
            return Failed(tx.TransactionId, tx.Module, tx.TweakId, $"ไม่รองรับ TCP Key '{key}'");

        var setRes = _ps.RunScript(setScript, new Dictionary<string, string> { ["SOULOPT_VAL"] = originalVal });
        if (!setRes.Success)
            return Failed(tx.TransactionId, tx.Module, tx.TweakId, $"คืนค่า TCP '{key}' ไม่สำเร็จ: {setRes.StdErr}");

        const string readScript = @"
$tcp = Get-NetTCPSetting -SettingName Internet -ErrorAction Stop
$off = Get-NetOffloadGlobalSetting -ErrorAction Stop
[PSCustomObject]@{
    AutoTuningLevelLocal = $tcp.AutoTuningLevelLocal.ToString()
    EcnCapability = $tcp.EcnCapability.ToString()
    ReceiveSideScaling = $off.ReceiveSideScaling.ToString()
    ReceiveSegmentCoalescing = $off.ReceiveSegmentCoalescing.ToString()
} | ConvertTo-Json -Compress
";
        var readRes = _ps.RunScript(readScript);
        var snap = readRes.Success ? NetworkParsers.ParseTcpGlobalJson(readRes.StdOut) : null;
        string actual = snap is null ? "Unknown" : key switch
        {
            "AutoTuningLevelLocal" => snap.AutoTuningLevelLocal,
            "EcnCapability" => snap.EcnCapability,
            "ReceiveSideScaling" => snap.ReceiveSideScaling,
            "ReceiveSegmentCoalescing" => snap.ReceiveSegmentCoalescing,
            _ => "Unknown"
        };

        bool ok = actual.Equals(originalVal, StringComparison.OrdinalIgnoreCase);
        if (ok)
        {
            _backupService.MarkTransactionRolledBack(tx.TransactionId);
            _backupService.WriteAuditLog("INFO", "RollbackCenter", $"Rolled back TCP {key} -> {actual}");
        }

        return new RollbackItemResult(
            ok, false, tx.TransactionId, tx.Module, tx.TweakId,
            ok ? $"คืนค่า TCP '{key}' เป็น {actual} สำเร็จ" : $"คืนค่าแล้วแต่อ่านได้ '{actual}' (คาดหวัง '{originalVal}')",
            tx.AfterDisplayValue, originalVal, actual, false);
    }

    private RollbackItemResult RollbackAdapterTransaction(ChangeTransaction tx)
    {
        var parsed = BackupRollbackHelper.ParseAdapterTweakId(tx.TweakId);
        if (parsed is null)
            return Failed(tx.TransactionId, tx.Module, tx.TweakId, $"แยกชื่อ Adapter จาก '{tx.TweakId}' ไม่ได้");

        var (isPm, adapterName, keyword) = parsed.Value;
        string originalVal = tx.BeforeDisplayValue;

        if (isPm)
        {
            const string pmScript = @"
$pm = Get-NetAdapterPowerManagement -Name $env:SOULOPT_ADAPTER
$pm.AllowComputerToTurnOffDevice = $env:SOULOPT_VAL
$pm | Set-NetAdapterPowerManagement
Write-Output (Get-NetAdapterPowerManagement -Name $env:SOULOPT_ADAPTER).AllowComputerToTurnOffDevice.ToString()
";
            var res = _ps.RunScript(pmScript, new Dictionary<string, string>
            {
                ["SOULOPT_ADAPTER"] = adapterName,
                ["SOULOPT_VAL"] = originalVal
            });
            if (!res.Success)
                return Failed(tx.TransactionId, tx.Module, tx.TweakId, $"คืนค่า Power Management ของ '{adapterName}' ไม่สำเร็จ: {res.StdErr}");

            string actual = res.StdOut.Trim();
            bool ok = actual.Equals(originalVal, StringComparison.OrdinalIgnoreCase);
            if (ok)
                _backupService.MarkTransactionRolledBack(tx.TransactionId);

            return new RollbackItemResult(ok, false, tx.TransactionId, tx.Module, tx.TweakId,
                ok ? $"คืนค่า NIC Power Off ของ '{adapterName}' เป็น {actual} สำเร็จ" : $"คืนค่าไม่ตรงเป้าหมาย (อ่านได้ {actual})",
                tx.AfterDisplayValue, originalVal, actual, false);
        }

        const string propScript = @"
Set-NetAdapterAdvancedProperty -Name $env:SOULOPT_ADAPTER -RegistryKeyword $env:SOULOPT_KEY -DisplayValue $env:SOULOPT_VAL
$after = Get-NetAdapterAdvancedProperty -Name $env:SOULOPT_ADAPTER -RegistryKeyword $env:SOULOPT_KEY -ErrorAction Stop
Write-Output ([string]$after.DisplayValue)
";
        var propRes = _ps.RunScript(propScript, new Dictionary<string, string>
        {
            ["SOULOPT_ADAPTER"] = adapterName,
            ["SOULOPT_KEY"] = keyword!,
            ["SOULOPT_VAL"] = originalVal
        });

        if (!propRes.Success)
            return Failed(tx.TransactionId, tx.Module, tx.TweakId, $"คืนค่า {adapterName}/{keyword} ไม่สำเร็จ: {propRes.StdErr}");

        string actualProp = propRes.StdOut.Trim();
        bool propOk = actualProp.Equals(originalVal, StringComparison.OrdinalIgnoreCase);
        if (propOk)
            _backupService.MarkTransactionRolledBack(tx.TransactionId);

        return new RollbackItemResult(propOk, false, tx.TransactionId, tx.Module, tx.TweakId,
            propOk ? $"คืนค่า {adapterName} :: {keyword} เป็น '{actualProp}' สำเร็จ" : $"คืนค่าแล้วแต่อ่านได้ '{actualProp}' (คาดหวัง '{originalVal}')",
            tx.AfterDisplayValue, originalVal, actualProp, false);
    }

    private static string RunPowerCfg(params string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "powercfg.exe"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Cannot start powercfg.exe");
        string output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(4000);
        return output;
    }

    private static RollbackItemResult Failed(
        string txId,
        string module,
        string tweakId,
        string message,
        string before = "N/A",
        string target = "N/A")
        => new(false, false, txId, module, tweakId, message, before, target, before, false);
}
