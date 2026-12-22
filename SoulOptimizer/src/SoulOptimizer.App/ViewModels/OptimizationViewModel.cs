using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoulOptimizer.App.Services;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.App.ViewModels;

public sealed partial class OptimizationViewModel : ViewModelBase
{
    private readonly IOptimizationService _optService;
    private readonly IUserDialogService _dialogService;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusBanner = "เลือก Tweak ที่ต้องการปรับค่า ระบบจะสำรองค่าเดิมก่อนเขียนทุกครั้ง";

    public ObservableCollection<OptimizationTweakItem> Tweaks { get; } = [];
    public ObservableCollection<StartupEntryItem> StartupEntries { get; } = [];

    public OptimizationViewModel(IOptimizationService optService, IUserDialogService dialogService)
    {
        _optService = optService;
        _dialogService = dialogService;
    }

    public override Task OnNavigatedToAsync() => RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var tweaks = await Task.Run(_optService.GetOptimizationTweaks);
            var startups = await Task.Run(_optService.GetStartupEntries);

            Tweaks.Clear();
            foreach (var t in tweaks) Tweaks.Add(t);

            StartupEntries.Clear();
            foreach (var s in startups) StartupEntries.Add(s);

            StatusBanner = $"โหลดรายการแล้ว: {Tweaks.Count} Tweaks, {StartupEntries.Count} Startup Entries";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ApplyTweakAsync(OptimizationTweakItem? tweak)
    {
        if (tweak is null || IsBusy) return;
        bool confirmed = _dialogService.ConfirmGenericAction(
            $"ยืนยันการปรับค่า: {tweak.Title}",
            $"ค่าปัจจุบัน: {tweak.CurrentValue}\nค่าเป้าหมาย: {tweak.RecommendedValue}\n\n{tweak.Description}",
            "ระบบจะสำรองค่าเดิมลง change_history.json + ไฟล์ .reg อัตโนมัติ สามารถย้อนกลับได้ใน Backup & Rollback Center",
            "ยืนยันปรับค่า");
        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var res = await Task.Run(() => _optService.ApplyTweak(tweak.TweakId));
            StatusBanner = res.Message;
        }
        finally
        {
            IsBusy = false;
        }
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task DisableStartupAsync(StartupEntryItem? entry)
    {
        if (entry is null || IsBusy) return;
        bool confirmed = _dialogService.ConfirmGenericAction(
            $"ยืนยันปิด Startup: {entry.Name}",
            $"Hive: {entry.Hive}\nCommand: {entry.Command}",
            "ระบบจะสำรองค่า Registry เดิมไว้ให้ สามารถกด Rollback คืนได้ตลอดเวลา",
            "ปิด Startup");
        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var res = await Task.Run(() => _optService.DisableStartupEntry(entry));
            StatusBanner = res.Message;
        }
        finally
        {
            IsBusy = false;
        }
        await RefreshAsync();
    }
}
