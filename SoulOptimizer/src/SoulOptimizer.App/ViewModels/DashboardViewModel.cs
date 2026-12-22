using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoulOptimizer.App.Services;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.App.ViewModels;

public sealed partial class DashboardViewModel : ViewModelBase
{
    private readonly ISystemEnvironmentService _envService;
    private readonly IHardwareTelemetryService _telemetryService;
    private readonly IChangeBackupService _backupService;

    [ObservableProperty] private string _osVersionText = "-";
    [ObservableProperty] private string _privilegeBadge = "STANDARD USER";
    [ObservableProperty] private bool _isAdministrator;
    [ObservableProperty] private string _cpuName = "กำลังอ่านข้อมูล...";
    [ObservableProperty] private string _ramSummary = "-";
    [ObservableProperty] private string _driveSummary = "-";
    [ObservableProperty] private string _powerPlanSummary = "-";
    [ObservableProperty] private string _uptimeSummary = "-";
    [ObservableProperty] private int _activeTxCount;
    [ObservableProperty] private string _statusBanner = "พร้อมใช้งาน — กด Refresh เพื่ออัปเดตสถานะเครื่องล่าสุด";

    public DashboardViewModel(
        ISystemEnvironmentService envService,
        IHardwareTelemetryService telemetryService,
        IChangeBackupService backupService)
    {
        _envService = envService;
        _telemetryService = telemetryService;
        _backupService = backupService;
    }

    public override Task OnNavigatedToAsync() => RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var env = _envService.GetEnvironmentInfo();
        IsAdministrator = env.IsAdministrator;
        OsVersionText = $"{env.OsVersionString} | {(env.Is64BitProcess ? "x64" : "x86")}";
        PrivilegeBadge = env.IsAdministrator ? "ADMINISTRATOR" : "STANDARD USER";

        var snap = await Task.Run(_telemetryService.CollectSnapshot);
        CpuName = $"{snap.CpuName} ({snap.LogicalProcessors} Threads)";
        RamSummary = $"{snap.TotalRamGb:F1} GB Total | {snap.AvailableRamGb:F1} GB Free ({snap.UsedRamPercent:F0}% Used)";
        DriveSummary = snap.SystemDriveFreeText;
        PowerPlanSummary = snap.ActivePowerPlanName;
        UptimeSummary = $"{(int)snap.SystemUptime.TotalHours}h {snap.SystemUptime.Minutes}m";

        var txs = await Task.Run(_backupService.GetTransactions);
        ActiveTxCount = txs.Count(t => t.RolledBackAtUtc is null && t.Status.Equals("Applied", StringComparison.OrdinalIgnoreCase));
        StatusBanner = $"อัปเดต Telemetry ล่าสุดเมื่อ {DateTime.Now:HH:mm:ss} | Active Transactions: {ActiveTxCount}";
    }

    [RelayCommand]
    private void RestartAsAdmin()
    {
        if (!ElevationHelper.TryRestartAsAdministrator(out string msg))
            StatusBanner = msg;
    }
}
