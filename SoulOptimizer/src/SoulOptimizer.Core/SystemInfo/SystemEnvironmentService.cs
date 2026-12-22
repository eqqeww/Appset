using System.Security.Principal;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.SystemInfo;

public sealed class SystemEnvironmentService : ISystemEnvironmentService
{
    public SystemEnvironmentInfo GetEnvironmentInfo()
    {
        var ver = Environment.OSVersion.Version;
        int build = ver.Build;
        string osLabel = build >= 22000
            ? $"Windows 11 (Build {build})"
            : build >= 10240
                ? $"Windows 10 (Build {build})"
                : Environment.OSVersion.VersionString;

        bool isAdmin = false;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            isAdmin = false;
        }

        return new SystemEnvironmentInfo(
            OsVersionString: osLabel,
            BuildNumber: build,
            IsSupportedWindows: OperatingSystem.IsWindows() && build >= 10240,
            IsAdministrator: isAdmin,
            Is64BitProcess: Environment.Is64BitProcess);
    }
}
