using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.OptimizationEngine;

public static class RegistryValueHelper
{
    public static OriginalRegistryValueState ReadState(string fullKeyPath, string valueName)
    {
        var (hive, subKeyPath) = ParseKeyPath(fullKeyPath);
        using var key = hive.OpenSubKey(subKeyPath, writable: false);
        if (key is null)
            return new OriginalRegistryValueState(fullKeyPath, valueName, false, null, null);

        object? val = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (val is null)
            return new OriginalRegistryValueState(fullKeyPath, valueName, false, null, null);

        var kind = key.GetValueKind(valueName);
        return new OriginalRegistryValueState(
            FullKeyPath: fullKeyPath,
            ValueName: valueName,
            ExistedBefore: true,
            ValueKind: kind.ToString(),
            SerializedValue: SerializeValue(kind, val));
    }

    public static void WriteValue(string fullKeyPath, string valueName, RegistryValueKind kind, object value)
    {
        var (hive, subKeyPath) = ParseKeyPath(fullKeyPath);
        using var key = hive.CreateSubKey(subKeyPath, writable: true)
            ?? throw new InvalidOperationException($"Cannot open or create registry key '{fullKeyPath}'.");
        key.SetValue(valueName, value, kind);
    }

    public static void RestoreState(OriginalRegistryValueState state)
    {
        var (hive, subKeyPath) = ParseKeyPath(state.FullKeyPath);
        if (!state.ExistedBefore)
        {
            using var key = hive.OpenSubKey(subKeyPath, writable: true);
            key?.DeleteValue(state.ValueName, throwOnMissingValue: false);
            return;
        }

        var kind = Enum.TryParse<RegistryValueKind>(state.ValueKind, ignoreCase: true, out var parsed)
            ? parsed
            : RegistryValueKind.String;

        object restoredValue = DeserializeValue(kind, state.SerializedValue);
        WriteValue(state.FullKeyPath, state.ValueName, kind, restoredValue);
    }

    public static string? ExportKeyToRegFile(string fullKeyPath, string outputRegPath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(outputRegPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "reg.exe"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("export");
            psi.ArgumentList.Add(fullKeyPath);
            psi.ArgumentList.Add(outputRegPath);
            psi.ArgumentList.Add("/y");

            using var proc = Process.Start(psi);
            if (proc is null) return null;
            proc.WaitForExit(5000);
            return proc.ExitCode == 0 && File.Exists(outputRegPath) ? outputRegPath : null;
        }
        catch
        {
            return null;
        }
    }

    private static (RegistryKey Hive, string SubKeyPath) ParseKeyPath(string fullKeyPath)
    {
        int idx = fullKeyPath.IndexOf('\\');
        if (idx <= 0 || idx >= fullKeyPath.Length - 1)
            throw new ArgumentException($"Invalid registry path: {fullKeyPath}", nameof(fullKeyPath));

        string root = fullKeyPath[..idx].ToUpperInvariant();
        string sub = fullKeyPath[(idx + 1)..];

        RegistryKey hive = root switch
        {
            "HKCU" or "HKEY_CURRENT_USER" => Registry.CurrentUser,
            "HKLM" or "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            "HKCR" or "HKEY_CLASSES_ROOT" => Registry.ClassesRoot,
            "HKU" or "HKEY_USERS" => Registry.Users,
            _ => throw new NotSupportedException($"Unsupported registry hive: {root}")
        };
        return (hive, sub);
    }

    private static string SerializeValue(RegistryValueKind kind, object value) => kind switch
    {
        RegistryValueKind.DWord => Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        RegistryValueKind.QWord => Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        RegistryValueKind.Binary => Convert.ToBase64String((byte[])value),
        RegistryValueKind.MultiString => string.Join("\u001F", (string[])value),
        _ => value.ToString() ?? string.Empty
    };

    private static object DeserializeValue(RegistryValueKind kind, string? serialized) => kind switch
    {
        RegistryValueKind.DWord => int.TryParse(serialized, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : 0,
        RegistryValueKind.QWord => long.TryParse(serialized, NumberStyles.Integer, CultureInfo.InvariantCulture, out var q) ? q : 0L,
        RegistryValueKind.Binary => string.IsNullOrEmpty(serialized) ? Array.Empty<byte>() : Convert.FromBase64String(serialized),
        RegistryValueKind.MultiString => string.IsNullOrEmpty(serialized) ? Array.Empty<string>() : serialized.Split('\u001F'),
        _ => serialized ?? string.Empty
    };
}
