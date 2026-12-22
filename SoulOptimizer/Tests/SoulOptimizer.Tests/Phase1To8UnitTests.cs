using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using SoulOptimizer.Core.BackupManager;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;
using SoulOptimizer.Core.NetworkEngine;
using SoulOptimizer.Core.OptimizationEngine;
using SoulOptimizer.Core.SettingsManager;
using Xunit;

namespace SoulOptimizer.Tests;

public sealed class Phase1To8UnitTests
{
    private sealed class FakeEnvService(bool isAdmin) : ISystemEnvironmentService
    {
        public SystemEnvironmentInfo GetEnvironmentInfo()
            => new("Windows 11 (Build 22631)", 22631, true, isAdmin, true);
    }

    private sealed class FakeAppInfoProvider(string root) : IAppInfoProvider
    {
        public AppAboutInfo GetAboutInfo() => new(
            "SOUL OPTIMIZER", "1.0.0", ".NET 8.0", "X64", "Phase 1-9",
            root, Path.Combine(root, "Backups"), Path.Combine(root, "Logs"));
    }

    private sealed class FakePowerShellRunner(Func<string, IReadOnlyDictionary<string, string>?, PowerShellResult> handler) : IPowerShellRunner
    {
        public List<(string Script, IReadOnlyDictionary<string, string>? Env)> Calls { get; } = [];
        public PowerShellResult RunScript(string script, IReadOnlyDictionary<string, string>? environmentVars = null, int timeoutMs = 15000)
        {
            Calls.Add((script, environmentVars));
            return handler(script, environmentVars);
        }
    }

    [Fact]
    public void PowerPlanParser_ParsesActiveSchemeCorrectly()
    {
        string sample = "Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced) *";
        var parsed = PowerPlanParser.ParseActiveScheme(sample);
        Assert.NotNull(parsed);
        Assert.Equal("381b4222-f694-41f0-9685-ff5bb260df2e", parsed!.Guid);
        Assert.Equal("Balanced", parsed.Name);
    }

    [Fact]
    public void NetworkDiagnosticMath_ValidatesDscpAndComputesJitter()
    {
        Assert.True(NetworkDiagnosticMath.ValidateDscpValue(0));
        Assert.True(NetworkDiagnosticMath.ValidateDscpValue(46));
        Assert.True(NetworkDiagnosticMath.ValidateDscpValue(63));
        Assert.False(NetworkDiagnosticMath.ValidateDscpValue(-1));
        Assert.False(NetworkDiagnosticMath.ValidateDscpValue(64));

        double jitter = NetworkDiagnosticMath.ComputeJitterMs([20, 22, 18, 20]);
        Assert.Equal((2 + 4 + 2) / 3.0, jitter, precision: 3);
    }

    [Fact]
    public void BackupRollbackHelper_ParsesAdapterTweakIdWithUnderscore()
    {
        var prop = BackupRollbackHelper.ParseAdapterTweakId("net_nic_LAN_Gaming_2_*InterruptModeration");
        Assert.NotNull(prop);
        Assert.False(prop!.Value.IsPowerManagement);
        Assert.Equal("LAN_Gaming_2", prop.Value.AdapterName);
        Assert.Equal("*InterruptModeration", prop.Value.RegistryKeyword);

        var pm = BackupRollbackHelper.ParseAdapterTweakId("net_nic_pm_Ethernet_Main");
        Assert.NotNull(pm);
        Assert.True(pm!.Value.IsPowerManagement);
        Assert.Equal("Ethernet_Main", pm.Value.AdapterName);
    }

    [Fact]
    public void BackupArtifactInspector_ValidatesUtf16RegAndQosJson()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"soul_p7_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string regPath = Path.Combine(tempDir, "reg_test.reg");
            File.WriteAllText(regPath, "Windows Registry Editor Version 5.00\r\n\r\n[HKEY_CURRENT_USER\\Software\\SoulTest]\r\n\"Val\"=dword:00000001\r\n", Encoding.Unicode);
            var regInfo = BackupArtifactInspector.InspectFile(regPath, []);
            Assert.Equal(BackupArtifactIntegrity.Valid, regInfo.Integrity);
            Assert.Single(regInfo.DetectedRegistryKeys);

            string qosPath = Path.Combine(tempDir, "qos_backup_bad.json");
            var snap = new QosPolicyBackupSnapshot(DateTime.UtcNow, "test",
                [new QosPolicyItem("SOULOPT_FiveM_FiveM", "LocalStore", "FiveM.exe", "All", "UDP", 70, 127, "Local", true)]);
            File.WriteAllText(qosPath, JsonSerializer.Serialize(snap));
            var qosInfo = BackupArtifactInspector.InspectFile(qosPath, []);
            Assert.Equal(BackupArtifactIntegrity.Warning, qosInfo.Integrity);
        }
        finally { Directory.Delete(tempDir, recursive: true); }
    }

    [Fact]
    public void BackupRollbackEngine_LifoRollbackRestoresHkcuToOriginalState()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"soul_lifo_{Guid.NewGuid():N}");
        string subKey = $@"Software\SoulOptimizerUnitTest_{Guid.NewGuid():N}";
        string fullKey = $@"HKCU\{subKey}";
        try
        {
            var backup = new ChangeBackupService(tempRoot);
            var engine = new BackupRollbackEngine(backup, new FakePowerShellRunner((_, _) => new(0, "", "")), new FakeEnvService(false));

            RegistryValueHelper.WriteValue(fullKey, "TestVal", RegistryValueKind.DWord, 1);
            var orig1 = RegistryValueHelper.ReadState(fullKey, "TestVal");
            RegistryValueHelper.WriteValue(fullKey, "TestVal", RegistryValueKind.DWord, 2);
            backup.RecordTransaction(new ChangeTransaction("tx_1", DateTime.UtcNow.AddSeconds(-5), "LowInputLag", "t1", "T1", "1", "2", "2", "VerifiedMatch", "Applied", [orig1], null, [], null, null));

            var orig2 = RegistryValueHelper.ReadState(fullKey, "TestVal");
            RegistryValueHelper.WriteValue(fullKey, "TestVal", RegistryValueKind.DWord, 3);
            backup.RecordTransaction(new ChangeTransaction("tx_2", DateTime.UtcNow, "LowInputLag", "t1", "T1", "2", "3", "3", "VerifiedMatch", "Applied", [orig2], null, [], null, null));

            var batch = engine.RollbackAllActive();
            Assert.Equal(2, batch.SucceededCount);
            Assert.Equal("1", RegistryValueHelper.ReadState(fullKey, "TestVal").SerializedValue);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void SettingsService_SavesLoadsAndRecoversCorruptJson()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"soul_set_{Guid.NewGuid():N}");
        try
        {
            var svc = new SettingsService(tempRoot);
            svc.Save(new AppSettings(ThemeId: "Suo", ConfirmBeforeRollback: false, RedactUserPathsInBundle: false, MaxLogFilesInBundle: 99, LogRetentionDays: 0));
            var loaded = svc.Load();
            Assert.Equal("Suo", loaded.ThemeId);
            Assert.Equal(20, loaded.MaxLogFilesInBundle);
            Assert.Equal(1, loaded.LogRetentionDays);

            File.WriteAllText(svc.SettingsFilePath, "{ broken json");
            Assert.Equal("Bofurin", svc.Load().ThemeId);
        }
        finally { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
    }

    [Fact]
    public void DiagnosticBundleService_CreatesZipAndRedactsUserPaths()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"soul_bundle_{Guid.NewGuid():N}");
        try
        {
            var settingsSvc = new SettingsService(tempRoot);
            settingsSvc.Save(AppSettings.Default with { ThemeId = "Umemiya" });
            var backupSvc = new ChangeBackupService(tempRoot);
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            backupSvc.WriteAuditLog("INFO", "BundleTest", $@"Sample path: {profile}\AppData\Local\FiveM");

            var bundleSvc = new DiagnosticBundleService(
                new FakeEnvService(true), settingsSvc, backupSvc, new LogReaderService(), new FakeAppInfoProvider(tempRoot));

            string outZip = Path.Combine(tempRoot, "support.zip");
            var res = bundleSvc.CreateSupportBundle(outZip, redactUserPaths: true, maxLogFiles: 5);
            Assert.True(res.Success);
            Assert.True(File.Exists(outZip));

            using var zip = ZipFile.OpenRead(outZip);
            var logEntry = zip.Entries.First(e => e.FullName.StartsWith("logs/"));
            using var sr = new StreamReader(logEntry.Open());
            string content = sr.ReadToEnd();
            Assert.Contains(@"C:\Users\<USER>", content);
            if (!string.IsNullOrWhiteSpace(profile))
                Assert.DoesNotContain(profile, content, StringComparison.OrdinalIgnoreCase);
        }
        finally { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); }
    }
}
