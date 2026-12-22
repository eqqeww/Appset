using System.Diagnostics;
using Microsoft.Win32;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.OptimizationEngine;

public sealed class OptimizationService : IOptimizationService
{
    private const string GameBarKey = @"HKCU\Software\Microsoft\GameBar";
    private const string MouseKey = @"HKCU\Control Panel\Mouse";
    private const string GraphicsDriversKey = @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    private const string PowerThrottlingKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling";
    private const string HighPerfGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";

    private readonly IChangeBackupService _backup;
    private readonly ISystemEnvironmentService _env;

    public OptimizationService(IChangeBackupService backup, ISystemEnvironmentService env)
    {
        _backup = backup;
        _env = env;
    }

    public IReadOnlyList<OptimizationTweakItem> GetOptimizationTweaks()
    {
        var gameMode = RegistryValueHelper.ReadState(GameBarKey, "AutoGameModeEnabled");
        var mouseSpeed = RegistryValueHelper.ReadState(MouseKey, "MouseSpeed");
        var hags = RegistryValueHelper.ReadState(GraphicsDriversKey, "HwSchMode");
        var powerThrottling = RegistryValueHelper.ReadState(PowerThrottlingKey, "PowerThrottlingOff");
        var activePlan = GetActivePowerPlan();

        return
        [
            new OptimizationTweakItem(
                "win_game_mode",
                "Windows Game Mode (เปิดใช้งาน)",
                "Low Input Lag",
                "เปิด AutoGameModeEnabled เพื่อจัดลำดับความสำคัญทรัพยากรให้เกมและลดงานเบื้องหลัง",
                gameMode.ExistedBefore ? gameMode.SerializedValue! : "Default (Not Set)",
                "1 (Enabled)",
                gameMode.SerializedValue == "1",
                RequiresAdmin: false,
                RequiresReboot: false,
                ScopeBadge: "USER (HKCU)"),
            new OptimizationTweakItem(
                "mouse_enhance_pointer_precision",
                "Disable Mouse Acceleration (Raw Input)",
                "Low Input Lag",
                "ปิด Enhance Pointer Precision (MouseSpeed=0) และอัปเดตผ่าน Win32 SPI_SETMOUSE ทันที",
                mouseSpeed.ExistedBefore ? $"MouseSpeed={mouseSpeed.SerializedValue}" : "Default",
                "0 (Off / Raw)",
                mouseSpeed.SerializedValue == "0",
                RequiresAdmin: false,
                RequiresReboot: false,
                ScopeBadge: "USER (HKCU)"),
            new OptimizationTweakItem(
                "power_plan_high_perf",
                "High Performance Power Plan",
                "Power & CPU",
                "สลับแผนพลังงานเป็น High Performance ลดอาการ CPU Core Parking และ Micro-Stutter",
                activePlan is null ? "Unknown" : activePlan.Name,
                "High performance",
                activePlan?.Guid.Equals(HighPerfGuid, StringComparison.OrdinalIgnoreCase) == true,
                RequiresAdmin: true,
                RequiresReboot: false,
                ScopeBadge: "ADMIN (PowerCfg)"),
            new OptimizationTweakItem(
                "win_hags",
                "Hardware-Accelerated GPU Scheduling (HAGS)",
                "Graphics",
                "ตั้งค่า HwSchMode=2 เพื่อลดภาระการจัดคิวเฟรมบน CPU (ต้องรีสตาร์ตเครื่อง)",
                hags.ExistedBefore ? hags.SerializedValue! : "Default",
                "2 (Enabled)",
                hags.SerializedValue == "2",
                RequiresAdmin: true,
                RequiresReboot: true,
                ScopeBadge: "ADMIN (HKLM)"),
            new OptimizationTweakItem(
                "win_power_throttling_off",
                "Disable Windows Power Throttling",
                "Power & CPU",
                "ตั้งค่า PowerThrottlingOff=1 ป้องกัน Windows ลด Clock ของเกมหรือโปรเซสหลัก (ต้องรีสตาร์ตเครื่อง)",
                powerThrottling.ExistedBefore ? powerThrottling.SerializedValue! : "Default (0)",
                "1 (Off)",
                powerThrottling.SerializedValue == "1",
                RequiresAdmin: true,
                RequiresReboot: true,
                ScopeBadge: "ADMIN (HKLM)")
        ];
    }

    public OperationResult ApplyTweak(string tweakId)
    {
        bool isAdmin = _env.GetEnvironmentInfo().IsAdministrator;

        try
        {
            return tweakId switch
            {
                "win_game_mode" => ApplySingleDword(
                    tweakId, "Windows Game Mode", GameBarKey, "AutoGameModeEnabled", 1, false),
                "mouse_enhance_pointer_precision" => ApplyMouseDisableAcceleration(),
                "power_plan_high_perf" => isAdmin
                    ? ApplyHighPerfPowerPlan()
                    : new OperationResult(false, "ต้องรันด้วยสิทธิ์ Administrator เพื่อเปลี่ยน Power Plan"),
                "win_hags" => isAdmin
                    ? ApplySingleDword(tweakId, "HAGS (HwSchMode)", GraphicsDriversKey, "HwSchMode", 2, true)
                    : new OperationResult(false, "ต้องรันด้วยสิทธิ์ Administrator เพื่อแก้ไข HKLM (HAGS)"),
                "win_power_throttling_off" => isAdmin
                    ? ApplySingleDword(tweakId, "Disable Power Throttling", PowerThrottlingKey, "PowerThrottlingOff", 1, true)
                    : new OperationResult(false, "ต้องรันด้วยสิทธิ์ Administrator เพื่อแก้ไข HKLM (Power Throttling)"),
                _ => new OperationResult(false, $"ไม่รู้จัก Tweak '{tweakId}'")
            };
        }
        catch (Exception ex)
        {
            _backup.WriteAuditLog("ERROR", "Optimization", $"ApplyTweak({tweakId}) failed: {ex.Message}");
            return new OperationResult(false, $"ปรับค่าไม่สำเร็จ: {ex.Message}");
        }
    }

    public IReadOnlyList<StartupEntryItem> GetStartupEntries()
    {
        var items = new List<StartupEntryItem>();
        ReadRunKey(Registry.CurrentUser, @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run", @"Software\Microsoft\Windows\CurrentVersion\Run", "HKCU", false, items);
        ReadRunKey(Registry.LocalMachine, @"HKLM\Software\Microsoft\Windows\CurrentVersion\Run", @"Software\Microsoft\Windows\CurrentVersion\Run", "HKLM", true, items);
        return items.OrderBy(i => i.Hive).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public OperationResult DisableStartupEntry(StartupEntryItem entry)
    {
        if (entry.RequiresAdmin && !_env.GetEnvironmentInfo().IsAdministrator)
            return new OperationResult(false, "ต้องรันด้วยสิทธิ์ Administrator เพื่อลบรายการ Startup ใน HKLM");

        try
        {
            var before = RegistryValueHelper.ReadState(entry.RegistryKeyPath, entry.Name);
            if (!before.ExistedBefore)
                return new OperationResult(false, $"ไม่พบรายการ '{entry.Name}' ใน Registry แล้ว");

            string regPath = Path.Combine(_backup.BackupsDirectory, $"reg_startup_{entry.Hive}_{DateTime.UtcNow:yyyyMMdd_HHmmss}.reg");
            string? exported = RegistryValueHelper.ExportKeyToRegFile(entry.RegistryKeyPath, regPath);

            var deleteState = before with { ExistedBefore = false };
            RegistryValueHelper.RestoreState(deleteState);

            var verify = RegistryValueHelper.ReadState(entry.RegistryKeyPath, entry.Name);
            bool ok = !verify.ExistedBefore;
            string txId = $"tx_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..6]}";

            if (ok)
            {
                _backup.RecordTransaction(new ChangeTransaction(
                    txId, DateTime.UtcNow, "StartupManager", $"startup_{entry.Hive}_{entry.Name}",
                    $"Disable Startup: {entry.Name} ({entry.Hive})",
                    entry.Command, "Disabled (Removed)", "Disabled (Removed)",
                    "VerifiedMatch", "Applied", [before], null,
                    exported is not null ? [exported] : [], null, null));
                _backup.WriteAuditLog("INFO", "StartupManager", $"Disabled startup '{entry.Name}' ({entry.Hive})");
            }

            return new OperationResult(ok, ok ? $"ปิด Startup '{entry.Name}' และสำรองค่าเดิมเรียบร้อยแล้ว" : "ไม่สามารถยืนยันการลบรายการ Startup ได้", txId);
        }
        catch (Exception ex)
        {
            _backup.WriteAuditLog("ERROR", "StartupManager", $"DisableStartupEntry({entry.Name}) failed: {ex.Message}");
            return new OperationResult(false, $"ปิด Startup ไม่สำเร็จ: {ex.Message}");
        }
    }

    private OperationResult ApplySingleDword(string tweakId, string summary, string keyPath, string valueName, int target, bool requiresReboot)
    {
        var before = RegistryValueHelper.ReadState(keyPath, valueName);
        string regPath = Path.Combine(_backup.BackupsDirectory, $"reg_{tweakId}_{DateTime.UtcNow:yyyyMMdd_HHmmss}.reg");
        string? exported = RegistryValueHelper.ExportKeyToRegFile(keyPath, regPath);

        RegistryValueHelper.WriteValue(keyPath, valueName, RegistryValueKind.DWord, target);
        var after = RegistryValueHelper.ReadState(keyPath, valueName);
        bool ok = after.ExistedBefore && after.SerializedValue == target.ToString();

        string txId = $"tx_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..6]}";
        _backup.RecordTransaction(new ChangeTransaction(
            txId, DateTime.UtcNow, "LowInputLag", tweakId, $"{summary} ({keyPath}\\{valueName})",
            before.ExistedBefore ? before.SerializedValue! : "Missing",
            target.ToString(),
            after.ExistedBefore ? after.SerializedValue! : "Missing",
            ok ? "VerifiedMatch" : "Mismatch",
            ok ? "Applied" : "Failed",
            [before], null, exported is not null ? [exported] : [], null, null));

        _backup.WriteAuditLog(ok ? "INFO" : "WARN", "Optimization", $"Apply {tweakId}: {before.SerializedValue ?? "Missing"} -> {after.SerializedValue ?? "Missing"}");
        return new OperationResult(ok, ok ? $"ปรับค่า '{summary}' สำเร็จ (Verified={target})" + (requiresReboot ? " — ต้องรีสตาร์ตเครื่อง" : "") : "เขียนค่าแล้วแต่ Read-Back ไม่ตรงเป้าหมาย", txId, requiresReboot);
    }

    private OperationResult ApplyMouseDisableAcceleration()
    {
        var bSpeed = RegistryValueHelper.ReadState(MouseKey, "MouseSpeed");
        var bT1 = RegistryValueHelper.ReadState(MouseKey, "MouseThreshold1");
        var bT2 = RegistryValueHelper.ReadState(MouseKey, "MouseThreshold2");

        string regPath = Path.Combine(_backup.BackupsDirectory, $"reg_mouse_{DateTime.UtcNow:yyyyMMdd_HHmmss}.reg");
        string? exported = RegistryValueHelper.ExportKeyToRegFile(MouseKey, regPath);

        RegistryValueHelper.WriteValue(MouseKey, "MouseSpeed", RegistryValueKind.String, "0");
        RegistryValueHelper.WriteValue(MouseKey, "MouseThreshold1", RegistryValueKind.String, "0");
        RegistryValueHelper.WriteValue(MouseKey, "MouseThreshold2", RegistryValueKind.String, "0");
        Win32MouseInterop.ApplyMouseAccelerationLive(0, 0, 0);

        var aSpeed = RegistryValueHelper.ReadState(MouseKey, "MouseSpeed");
        bool ok = aSpeed.SerializedValue == "0";
        string txId = $"tx_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..6]}";

        _backup.RecordTransaction(new ChangeTransaction(
            txId, DateTime.UtcNow, "LowInputLag", "mouse_enhance_pointer_precision",
            "Mouse Acceleration (MouseSpeed/Threshold1/Threshold2)",
            $"Speed={bSpeed.SerializedValue ?? "1"}, T1={bT1.SerializedValue ?? "6"}, T2={bT2.SerializedValue ?? "10"}",
            "Speed=0, T1=0, T2=0",
            $"Speed={aSpeed.SerializedValue ?? "?"}",
            ok ? "VerifiedMatch" : "Mismatch",
            ok ? "Applied" : "Failed",
            [bSpeed, bT1, bT2], null, exported is not null ? [exported] : [], null, null));

        _backup.WriteAuditLog("INFO", "Optimization", $"Disabled mouse acceleration (verified={ok})");
        return new OperationResult(ok, ok ? "ปิด Mouse Acceleration และอัปเดตสดทันที (Verified)" : "ตรวจสอบค่า MouseSpeed หลังปรับไม่ตรง", txId);
    }

    private OperationResult ApplyHighPerfPowerPlan()
    {
        var before = GetActivePowerPlan();
        RunPowerCfg("/setactive", HighPerfGuid);
        var after = GetActivePowerPlan();
        bool ok = after?.Guid.Equals(HighPerfGuid, StringComparison.OrdinalIgnoreCase) == true;

        string txId = $"tx_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..6]}";
        _backup.RecordTransaction(new ChangeTransaction(
            txId, DateTime.UtcNow, "LowInputLag", "power_plan_high_perf",
            "Windows Active Power Plan",
            before is null ? "Unknown" : $"{before.Name} ({before.Guid[..8]}...)",
            "High performance",
            after is null ? "Unknown" : $"{after.Name} ({after.Guid[..8]}...)",
            ok ? "VerifiedMatch" : "Mismatch",
            ok ? "Applied" : "Failed",
            [], before?.Guid, [], null, null));

        _backup.WriteAuditLog("INFO", "Optimization", $"Power plan change: {before?.Name} -> {after?.Name}");
        return new OperationResult(ok, ok ? $"สลับ Power Plan เป็น '{after!.Name}' สำเร็จ" : "ไม่สามารถสลับเป็น High Performance ได้ (อาจถูกจำกัดโดย Modern Standby)", txId);
    }

    private static PowerPlanInfo? GetActivePowerPlan()
        => PowerPlanParser.ParseActiveScheme(RunPowerCfg("/getactivescheme"));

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
        using var proc = Process.Start(psi);
        if (proc is null) return string.Empty;
        string output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(4000);
        return output;
    }

    private static void ReadRunKey(RegistryKey root, string fullPath, string subKey, string hive, bool reqAdmin, List<StartupEntryItem> dest)
    {
        try
        {
            using var key = root.OpenSubKey(subKey, writable: false);
            if (key is null) return;
            foreach (var name in key.GetValueNames())
            {
                string cmd = key.GetValue(name)?.ToString() ?? string.Empty;
                dest.Add(new StartupEntryItem($"{hive}_{name}", hive, fullPath, name, cmd, true, reqAdmin));
            }
        }
        catch { /* ignore access errors */ }
    }
}
