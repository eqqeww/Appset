using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SoulOptimizer.Core.Models;
using SoulOptimizer.Core.NetworkEngine;

namespace SoulOptimizer.Core.BackupManager;

public static class BackupArtifactInspector
{
    private const int MaxPreviewChars = 12_000;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static BackupArtifactInfo InspectFile(
        string filePath,
        IReadOnlyCollection<ChangeTransaction> allTransactions)
    {
        string normalizedPath = Path.GetFullPath(filePath);
        string fileName = Path.GetFileName(normalizedPath);
        var kind = ClassifyKind(fileName);

        int activeRefs = 0;
        int totalRefs = 0;
        foreach (var tx in allTransactions)
        {
            if (tx.BackupArtifactPaths.Any(p => PathsEqual(p, normalizedPath)))
            {
                totalRefs++;
                if (BackupRollbackHelper.IsActiveTransaction(tx))
                    activeRefs++;
            }
        }

        if (!File.Exists(normalizedPath))
        {
            return new BackupArtifactInfo(
                fileName, normalizedPath, kind, BackupArtifactIntegrity.Missing,
                0, DateTime.MinValue, "-", "ไม่พบไฟล์บนดิสก์ (อาจถูกย้ายหรือลบ)",
                activeRefs, totalRefs, [], [], string.Empty);
        }

        try
        {
            var fi = new FileInfo(normalizedPath);
            byte[] rawBytes = File.ReadAllBytes(normalizedPath);
            string shaShort = Convert.ToHexString(SHA256.HashData(rawBytes))[..12];

            return kind switch
            {
                BackupArtifactKind.RegistryExport => InspectRegistryFile(fileName, normalizedPath, fi, rawBytes, shaShort, activeRefs, totalRefs),
                BackupArtifactKind.QosSnapshotJson => InspectQosSnapshotFile(fileName, normalizedPath, fi, rawBytes, shaShort, activeRefs, totalRefs),
                BackupArtifactKind.CorruptHistoryBackup => new BackupArtifactInfo(
                    fileName, normalizedPath, kind, BackupArtifactIntegrity.Warning,
                    fi.Length, fi.LastWriteTimeUtc, shaShort,
                    "ไฟล์สำรองฉุกเฉินจาก change_history.json ที่เคยเสียหาย",
                    activeRefs, totalRefs, [], [], TruncatePreview(DecodeTextWithBom(rawBytes))),
                _ => new BackupArtifactInfo(
                    fileName, normalizedPath, kind, BackupArtifactIntegrity.Valid,
                    fi.Length, fi.LastWriteTimeUtc, shaShort, "ไฟล์สำรองทั่วไป",
                    activeRefs, totalRefs, [], [], TruncatePreview(DecodeTextWithBom(rawBytes)))
            };
        }
        catch (Exception ex)
        {
            return new BackupArtifactInfo(
                fileName, normalizedPath, kind, BackupArtifactIntegrity.Corrupt,
                0, DateTime.UtcNow, "-", $"อ่านไฟล์ไม่สำเร็จ: {ex.Message}",
                activeRefs, totalRefs, [], [], string.Empty);
        }
    }

    public static BackupArtifactKind ClassifyKind(string fileName)
    {
        if (fileName.EndsWith(".reg", StringComparison.OrdinalIgnoreCase))
            return BackupArtifactKind.RegistryExport;

        if (fileName.StartsWith("qos_", StringComparison.OrdinalIgnoreCase) &&
            fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return BackupArtifactKind.QosSnapshotJson;

        if (fileName.Contains(".corrupt_", StringComparison.OrdinalIgnoreCase) &&
            fileName.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
            return BackupArtifactKind.CorruptHistoryBackup;

        return BackupArtifactKind.Other;
    }

    public static string DecodeTextWithBom(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        return Encoding.UTF8.GetString(bytes);
    }

    private static BackupArtifactInfo InspectRegistryFile(
        string fileName,
        string fullPath,
        FileInfo fi,
        byte[] rawBytes,
        string shaShort,
        int activeRefs,
        int totalRefs)
    {
        if (rawBytes.Length == 0)
        {
            return new BackupArtifactInfo(
                fileName, fullPath, BackupArtifactKind.RegistryExport, BackupArtifactIntegrity.Corrupt,
                0, fi.LastWriteTimeUtc, shaShort, "ไฟล์ .reg ว่างเปล่า",
                activeRefs, totalRefs, [], [], string.Empty);
        }

        string text = DecodeTextWithBom(rawBytes);
        var lines = text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);
        string firstLine = lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim() ?? string.Empty;

        bool validHeader = firstLine.Equals("Windows Registry Editor Version 5.00", StringComparison.OrdinalIgnoreCase) ||
                           firstLine.Equals("REGEDIT4", StringComparison.OrdinalIgnoreCase);

        if (!validHeader)
        {
            return new BackupArtifactInfo(
                fileName, fullPath, BackupArtifactKind.RegistryExport, BackupArtifactIntegrity.Corrupt,
                fi.Length, fi.LastWriteTimeUtc, shaShort, "Header ไม่ใช่รูปแบบ .reg มาตรฐาน (อาจถูกแก้ไขหรือเสียหาย)",
                activeRefs, totalRefs, [], [], TruncatePreview(text));
        }

        var keys = lines
            .Select(l => l.Trim())
            .Where(l => l.StartsWith('[') && l.EndsWith(']') &&
                        (l.Contains("HKEY_", StringComparison.OrdinalIgnoreCase) ||
                         l.Contains("-HKEY_", StringComparison.OrdinalIgnoreCase)))
            .Select(l => l[1..^1])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var integrity = keys.Count > 0 ? BackupArtifactIntegrity.Valid : BackupArtifactIntegrity.Warning;
        string summary = keys.Count > 0
            ? $"Valid .reg ({firstLine}) — พบ {keys.Count} Registry Key"
            : "พบ Header ถูกต้องแต่ไม่พบรายการ [HKEY_...] ในไฟล์";

        return new BackupArtifactInfo(
            fileName, fullPath, BackupArtifactKind.RegistryExport, integrity,
            fi.Length, fi.LastWriteTimeUtc, shaShort, summary,
            activeRefs, totalRefs, keys, [], TruncatePreview(text));
    }

    private static BackupArtifactInfo InspectQosSnapshotFile(
        string fileName,
        string fullPath,
        FileInfo fi,
        byte[] rawBytes,
        string shaShort,
        int activeRefs,
        int totalRefs)
    {
        string text = DecodeTextWithBom(rawBytes);
        try
        {
            var snap = JsonSerializer.Deserialize<QosPolicyBackupSnapshot>(text, JsonOptions);
            if (snap is null || snap.SoulPolicies is null)
            {
                return new BackupArtifactInfo(
                    fileName, fullPath, BackupArtifactKind.QosSnapshotJson, BackupArtifactIntegrity.Corrupt,
                    fi.Length, fi.LastWriteTimeUtc, shaShort, "โครงสร้าง QoS Snapshot JSON ไม่สมบูรณ์",
                    activeRefs, totalRefs, [], [], TruncatePreview(text));
            }

            var invalidPolicies = snap.SoulPolicies
                .Where(p => !NetworkParsers.IsSoulOptimizerPolicyName(p.Name) ||
                            !NetworkDiagnosticMath.ValidateDscpValue(p.DscpValue))
                .ToList();

            var integrity = invalidPolicies.Count > 0
                ? BackupArtifactIntegrity.Warning
                : BackupArtifactIntegrity.Valid;

            string summary = invalidPolicies.Count > 0
                ? $"พบ {snap.SoulPolicies.Count} Policy แต่มี {invalidPolicies.Count} รายการที่ชื่อไม่ใช่ SOULOPT_FiveM_ หรือ DSCP ผิดช่วง"
                : $"Valid QoS Snapshot — {snap.SoulPolicies.Count} SOULOPT_FiveM_ Policies ({snap.Reason})";

            return new BackupArtifactInfo(
                fileName, fullPath, BackupArtifactKind.QosSnapshotJson, integrity,
                fi.Length, fi.LastWriteTimeUtc, shaShort, summary,
                activeRefs, totalRefs, [], snap.SoulPolicies, TruncatePreview(text));
        }
        catch (JsonException ex)
        {
            return new BackupArtifactInfo(
                fileName, fullPath, BackupArtifactKind.QosSnapshotJson, BackupArtifactIntegrity.Corrupt,
                fi.Length, fi.LastWriteTimeUtc, shaShort, $"JSON เสียหาย: {ex.Message}",
                activeRefs, totalRefs, [], [], TruncatePreview(text));
        }
    }

    private static string TruncatePreview(string text)
        => text.Length <= MaxPreviewChars
            ? text
            : text[..MaxPreviewChars] + $"{Environment.NewLine}... [ตัดแสดงผลเพื่อความลื่นไหล รวม {text.Length:N0} ตัวอักษร]";

    private static bool PathsEqual(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
