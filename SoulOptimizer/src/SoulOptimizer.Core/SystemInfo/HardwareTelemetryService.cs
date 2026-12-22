using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;
using SoulOptimizer.Core.OptimizationEngine;

namespace SoulOptimizer.Core.SystemInfo;

public sealed class HardwareTelemetryService : IHardwareTelemetryService
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    public HardwareTelemetrySnapshot CollectSnapshot()
    {
        string cpuName = ReadCpuName();
        var (totalGb, availGb, usedPct) = ReadMemoryInfo();
        string driveInfo = ReadSystemDriveFreeSpace();
        string powerPlan = ReadActivePowerPlanName();

        return new HardwareTelemetrySnapshot(
            CapturedAtUtc: DateTime.UtcNow,
            MachineName: Environment.MachineName,
            CpuName: cpuName,
            LogicalProcessors: Environment.ProcessorCount,
            TotalRamGb: totalGb,
            AvailableRamGb: availGb,
            UsedRamPercent: usedPct,
            SystemDriveFreeText: driveInfo,
            SystemUptime: TimeSpan.FromMilliseconds(Environment.TickCount64),
            ActivePowerPlanName: powerPlan);
    }

    private static string ReadCpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            string? val = key?.GetValue("ProcessorNameString") as string;
            return string.IsNullOrWhiteSpace(val) ? "Unknown Processor" : val.Trim();
        }
        catch
        {
            return "Unknown Processor";
        }
    }

    private static (double TotalGb, double AvailGb, double UsedPct) ReadMemoryInfo()
    {
        var mem = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
        {
            double total = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
            double avail = mem.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
            double pct = Math.Clamp(mem.dwMemoryLoad, 0, 100);
            return (Math.Round(total, 1), Math.Round(avail, 1), pct);
        }
        return (0, 0, 0);
    }

    private static string ReadSystemDriveFreeSpace()
    {
        try
        {
            string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
            var drive = new DriveInfo(sysRoot);
            double freeGb = drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
            double totalGb = drive.TotalSize / (1024.0 * 1024.0 * 1024.0);
            return $"{drive.Name.TrimEnd('\\')} {freeGb:F1} GB free / {totalGb:F0} GB";
        }
        catch
        {
            return "Unavailable";
        }
    }

    private static string ReadActivePowerPlanName()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "powercfg.exe"),
                Arguments = "/getactivescheme",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc is null) return "Unknown";
            string outText = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(3000);
            return PowerPlanParser.ParseActiveScheme(outText)?.Name ?? "Unknown";
        }
        catch
        {
            return "Unknown";
        }
    }
}
