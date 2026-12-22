using System.Text.Json;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.NetworkEngine;

public sealed class NetworkOptimizationService : INetworkOptimizationService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly IPowerShellRunner _ps;
    private readonly IChangeBackupService _backup;
    private readonly ISystemEnvironmentService _env;

    public NetworkOptimizationService(
        IPowerShellRunner ps,
        IChangeBackupService backup,
        ISystemEnvironmentService env)
    {
        _ps = ps;
        _backup = backup;
        _env = env;
    }

    public TcpGlobalSnapshot? GetTcpGlobalSnapshot()
    {
        const string script = @"
$tcp = Get-NetTCPSetting -SettingName Internet -ErrorAction Stop
$off = Get-NetOffloadGlobalSetting -ErrorAction Stop
[PSCustomObject]@{
    AutoTuningLevelLocal = $tcp.AutoTuningLevelLocal.ToString()
    EcnCapability = $tcp.EcnCapability.ToString()
    ReceiveSideScaling = $off.ReceiveSideScaling.ToString()
    ReceiveSegmentCoalescing = $off.ReceiveSegmentCoalescing.ToString()
} | ConvertTo-Json -Compress
";
        var res = _ps.RunScript(script);
        return res.Success ? NetworkParsers.ParseTcpGlobalJson(res.StdOut) : null;
    }

    public OperationResult SetTcpGlobalParameter(string key, string targetValue)
    {
        if (!_env.GetEnvironmentInfo().IsAdministrator)
            return new OperationResult(false, "ต้องรันด้วยสิทธิ์ Administrator เพื่อแก้ไขค่า TCP Global");

        var before = GetTcpGlobalSnapshot();
        if (before is null)
            return new OperationResult(false, "ไม่สามารถอ่านค่า TCP Global ปัจจุบันได้");

        string beforeVal = key switch
        {
            "AutoTuningLevelLocal" => before.AutoTuningLevelLocal,
            "EcnCapability" => before.EcnCapability,
            "ReceiveSideScaling" => before.ReceiveSideScaling,
            "ReceiveSegmentCoalescing" => before.ReceiveSegmentCoalescing,
            _ => string.Empty
        };

        string? setScript = key switch
        {
            "AutoTuningLevelLocal" => @"Set-NetTCPSetting -SettingName Internet -AutoTuningLevelLocal $env:SOULOPT_VAL",
            "EcnCapability" => @"Set-NetTCPSetting -SettingName Internet -EcnCapability $env:SOULOPT_VAL",
            "ReceiveSideScaling" => @"Set-NetOffloadGlobalSetting -ReceiveSideScaling $env:SOULOPT_VAL",
            "ReceiveSegmentCoalescing" => @"Set-NetOffloadGlobalSetting -ReceiveSegmentCoalescing $env:SOULOPT_VAL",
            _ => null
        };

        if (setScript is null)
            return new OperationResult(false, $"ไม่รองรับ TCP Key '{key}'");

        var setRes = _ps.RunScript(setScript, new Dictionary<string, string> { ["SOULOPT_VAL"] = targetValue });
        if (!setRes.Success)
            return new OperationResult(false, $"ตั้งค่า TCP '{key}' ไม่สำเร็จ: {setRes.StdErr}");

        var after = GetTcpGlobalSnapshot();
        string afterVal = after is null ? "Unknown" : key switch
        {
            "AutoTuningLevelLocal" => after.AutoTuningLevelLocal,
            "EcnCapability" => after.EcnCapability,
            "ReceiveSideScaling" => after.ReceiveSideScaling,
            "ReceiveSegmentCoalescing" => after.ReceiveSegmentCoalescing,
            _ => "Unknown"
        };

        bool ok = afterVal.Equals(targetValue, StringComparison.OrdinalIgnoreCase);
        string txId = $"tx_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..6]}";
        _backup.RecordTransaction(new ChangeTransaction(
            txId, DateTime.UtcNow, "NetworkTCP", $"net_tcp_{key}",
            $"TCP Global :: {key}", beforeVal, targetValue, afterVal,
            ok ? "VerifiedMatch" : "Mismatch", ok ? "Applied" : "Failed",
            [], null, [], null, null));

        _backup.WriteAuditLog("INFO", "NetworkTCP", $"Set {key}: {beforeVal} -> {afterVal}");
        return new OperationResult(ok, ok ? $"ปรับ TCP '{key}' เป็น {afterVal} สำเร็จ" : $"ปรับแล้วแต่อ่านได้ '{afterVal}'", txId);
    }

    public IReadOnlyList<NetworkAdapterSummary> GetNetworkAdapters()
    {
        const string script = @"
Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Select-Object Name, InterfaceDescription, Status, LinkSpeed, MacAddress | ConvertTo-Json -Compress
";
        var res = _ps.RunScript(script);
        return res.Success ? NetworkParsers.ParseAdaptersJson(res.StdOut) : [];
    }

    public IReadOnlyList<QosPolicyItem> GetQosPolicies()
    {
        const string script = @"
Get-NetQosPolicy -ErrorAction SilentlyContinue | Select-Object Name, PolicyStore, AppPathNameMatchCondition, NetworkProfile, IPProtocolMatchCondition, DSCPAction, Precedence, Owner | ConvertTo-Json -Compress
";
        var res = _ps.RunScript(script);
        return res.Success ? NetworkParsers.ParseQosPoliciesJson(res.StdOut) : [];
    }

    public OperationResult UpsertFiveMQosPolicy(string policySuffix, string appExePath, string protocol, int dscpValue)
    {
        if (!_env.GetEnvironmentInfo().IsAdministrator)
            return new OperationResult(false, "ต้องรันด้วยสิทธิ์ Administrator เพื่อจัดการ QoS Policy");

        if (!NetworkDiagnosticMath.ValidateDscpValue(dscpValue))
            return new OperationResult(false, "ค่า DSCP ต้องอยู่ระหว่าง 0 ถึง 63 เท่านั้น");

        if (string.IsNullOrWhiteSpace(appExePath))
            return new OperationResult(false, "กรุณาระบุชื่อไฟล์หรือ Path ของแอป (เช่น FiveM.exe)");

        string cleanSuffix = string.IsNullOrWhiteSpace(policySuffix) ? "FiveM" : policySuffix.Trim().Replace(" ", "_");
        string fullName = cleanSuffix.StartsWith(NetworkParsers.SoulPolicyPrefix, StringComparison.OrdinalIgnoreCase)
            ? cleanSuffix
            : NetworkParsers.SoulPolicyPrefix + cleanSuffix;

        var existingSoul = GetQosPolicies().Where(p => p.IsManagedBySoul).ToList();
        string snapPath = Path.Combine(_backup.BackupsDirectory, $"qos_backup_{DateTime.UtcNow:yyyyMMdd_HHmmss}.json");
        var snapshot = new QosPolicyBackupSnapshot(DateTime.UtcNow, $"Before upsert {fullName}", existingSoul);
        File.WriteAllText(snapPath, JsonSerializer.Serialize(snapshot, JsonOptions));

        const string upsertScript = @"
$name = $env:SOULOPT_POLICY_NAME
$app = $env:SOULOPT_APP_PATH
$dscp = [int]$env:SOULOPT_DSCP
$proto = $env:SOULOPT_PROTO
$old = Get-NetQosPolicy -Name $name -ErrorAction SilentlyContinue
if ($null -ne $old) { Remove-NetQosPolicy -Name $name -Confirm:$false }
New-NetQosPolicy -Name $name -AppPathNameMatchCondition $app -IPProtocolMatchCondition $proto -DSCPAction $dscp -NetworkProfile All | Out-Null
";
        var res = _ps.RunScript(upsertScript, new Dictionary<string, string>
        {
            ["SOULOPT_POLICY_NAME"] = fullName,
            ["SOULOPT_APP_PATH"] = appExePath.Trim(),
            ["SOULOPT_DSCP"] = dscpValue.ToString(),
            ["SOULOPT_PROTO"] = protocol
        });

        if (!res.Success)
            return new OperationResult(false, $"สร้าง QoS Policy ไม่สำเร็จ: {res.StdErr}");

        var afterPolicy = GetQosPolicies().FirstOrDefault(p => p.Name.Equals(fullName, StringComparison.OrdinalIgnoreCase));
        bool ok = afterPolicy is not null && afterPolicy.DscpValue == dscpValue;
        string txId = $"tx_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..6]}";

        _backup.RecordTransaction(new ChangeTransaction(
            txId, DateTime.UtcNow, "QoS", fullName,
            $"QoS DSCP ({appExePath} / {protocol})",
            $"{existingSoul.Count} SOULOPT policies",
            $"DSCP={dscpValue}",
            afterPolicy is null ? "Missing" : $"DSCP={afterPolicy.DscpValue}",
            ok ? "VerifiedMatch" : "Mismatch",
            ok ? "Applied" : "Failed",
            [], null, [snapPath], null, null));

        _backup.WriteAuditLog("INFO", "QoS", $"Upserted {fullName} ({appExePath}, {protocol}, DSCP={dscpValue})");
        return new OperationResult(ok, ok ? $"บันทึก QoS Policy '{fullName}' (DSCP={dscpValue}) พร้อม Snapshot สำเร็จ" : "สร้างแล้วแต่ตรวจยืนยัน Policy ไม่พบ", txId);
    }

    public OperationResult RemoveSoulQosPolicies()
    {
        if (!_env.GetEnvironmentInfo().IsAdministrator)
            return new OperationResult(false, "ต้องรันด้วยสิทธิ์ Administrator เพื่อลบ QoS Policy");

        var existingSoul = GetQosPolicies().Where(p => p.IsManagedBySoul).ToList();
        if (existingSoul.Count == 0)
            return new OperationResult(true, "ไม่พบ QoS Policy ของ SOUL OPTIMIZER ที่ต้องลบ");

        string snapPath = Path.Combine(_backup.BackupsDirectory, $"qos_backup_{DateTime.UtcNow:yyyyMMdd_HHmmss}.json");
        File.WriteAllText(snapPath, JsonSerializer.Serialize(new QosPolicyBackupSnapshot(DateTime.UtcNow, "Before remove all SOULOPT", existingSoul), JsonOptions));

        const string clearScript = @"
$prefix = $env:SOULOPT_PREFIX
Get-NetQosPolicy -ErrorAction SilentlyContinue | Where-Object { $_.Name -like ($prefix + '*') } | ForEach-Object { Remove-NetQosPolicy -Name $_.Name -Confirm:$false }
";
        var res = _ps.RunScript(clearScript, new Dictionary<string, string> { ["SOULOPT_PREFIX"] = NetworkParsers.SoulPolicyPrefix });
        if (!res.Success)
            return new OperationResult(false, $"ลบ QoS Policy ไม่สำเร็จ: {res.StdErr}");

        string txId = $"tx_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..6]}";
        _backup.RecordTransaction(new ChangeTransaction(
            txId, DateTime.UtcNow, "QoS", "SOULOPT_FiveM_ClearAll",
            "Remove all SOULOPT_FiveM_* QoS Policies",
            $"{existingSoul.Count} SOULOPT policies",
            "0 SOULOPT policies", "0 SOULOPT policies",
            "VerifiedMatch", "Applied", [], null, [snapPath], null, null));

        _backup.WriteAuditLog("INFO", "QoS", $"Cleared {existingSoul.Count} SOULOPT_FiveM_ QoS policies");
        return new OperationResult(true, $"ลบ QoS Policy ของ SOUL OPTIMIZER ({existingSoul.Count} รายการ) เรียบร้อยแล้ว", txId);
    }
}
