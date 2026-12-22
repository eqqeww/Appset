using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoulOptimizer.App.Services;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.App.ViewModels;

public sealed partial class BenchmarkViewModel : ViewModelBase
{
    private readonly IBenchmarkService _benchmarkService;
    private readonly IBenchmarkFilePicker _filePicker;
    private readonly IChangeBackupService _backupService;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _targetHost = "1.1.1.1";
    [ObservableProperty] private int _pingCount = 8;
    [ObservableProperty] private string _statusBanner = "พร้อมทดสอบ Latency (Ping/Jitter) และ Disk Sequential I/O";
    [ObservableProperty] private BenchmarkRunResult? _latestResult;

    public ObservableCollection<BenchmarkRunResult> History { get; } = [];

    public BenchmarkViewModel(
        IBenchmarkService benchmarkService,
        IBenchmarkFilePicker filePicker,
        IChangeBackupService backupService)
    {
        _benchmarkService = benchmarkService;
        _filePicker = filePicker;
        _backupService = backupService;
    }

    [RelayCommand]
    private async Task RunBenchmarkAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusBanner = $"กำลังทดสอบ Ping ({PingCount} ครั้ง) ไปยัง {TargetHost} และวัดความเร็ว Disk I/O...";
        try
        {
            var res = await _benchmarkService.RunQuickBenchmarkAsync(TargetHost, PingCount);
            LatestResult = res;
            History.Insert(0, res);
            _backupService.WriteAuditLog("INFO", "Benchmark",
                $"Host={res.TargetHost} Avg={res.AvgPingMs}ms Jitter={res.JitterMs}ms Loss={res.PacketLossPercent}% DiskW={res.SequentialWriteMBps}MB/s DiskR={res.SequentialReadMBps}MB/s");
            StatusBanner = $"ทดสอบเสร็จสิ้น: Avg {res.AvgPingMs} ms | Jitter {res.JitterMs} ms | Write {res.SequentialWriteMBps} MB/s | Read {res.SequentialReadMBps} MB/s";
        }
        catch (Exception ex)
        {
            StatusBanner = $"ทดสอบไม่สำเร็จ: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ExportCsv()
    {
        if (History.Count == 0)
        {
            StatusBanner = "ยังไม่มีผล Benchmark สำหรับส่งออก";
            return;
        }

        string? path = _filePicker.PickExportFilePath(
            $"soul_benchmark_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
            "CSV Files (*.csv)|*.csv");
        if (string.IsNullOrWhiteSpace(path)) return;

        _benchmarkService.ExportBenchmarksCsv(path, History);
        StatusBanner = $"ส่งออกผล Benchmark CSV สำเร็จ: {path}";
    }
}
