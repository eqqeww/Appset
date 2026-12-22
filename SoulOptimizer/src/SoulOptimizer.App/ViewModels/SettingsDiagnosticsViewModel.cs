using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoulOptimizer.App.Services;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.App.ViewModels;

public sealed partial class SettingsDiagnosticsViewModel : ViewModelBase
{
    private readonly ISettingsService _settingsService;
    private readonly IThemeManagerService _themeManager;
    private readonly ILogReaderService _logReader;
    private readonly IDiagnosticBundleService _bundleService;
    private readonly IChangeBackupService _backupService;
    private readonly IAppInfoProvider _appInfoProvider;
    private readonly IBenchmarkFilePicker _filePicker;
    private readonly IUserDialogService _dialogService;

    private bool _suppressAutoSave;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusBanner = "พร้อมจัดการธีม การตั้งค่า Log Viewer และส่งออก Support Bundle";

    [ObservableProperty] private string _activeThemeId = "Bofurin";
    [ObservableProperty] private bool _confirmBeforeRollback = true;
    [ObservableProperty] private bool _redactUserPathsInBundle = true;
    [ObservableProperty] private int _maxLogFilesInBundle = 5;
    [ObservableProperty] private int _logRetentionDays = 14;
    [ObservableProperty] private bool _showAdminWarningBanner = true;

    [ObservableProperty] private LogFileSummary? _selectedLogFile;
    [ObservableProperty] private string _selectedLogLevel = "ALL";
    [ObservableProperty] private string _logSearchQuery = string.Empty;
    [ObservableProperty] private int _visibleLogEntryCount;

    [ObservableProperty] private string _lastBundleSummary = "ยังไม่ได้สร้างไฟล์ Support Bundle ในเซสชันนี้";
    [ObservableProperty] private AppAboutInfo? _aboutInfo;

    public IReadOnlyList<ThemePreset> AvailableThemes => _themeManager.AvailableThemes;
    public IReadOnlyList<string> LogLevels { get; } = ["ALL", "INFO", "WARN", "ERROR"];
    public IReadOnlyList<int> BundleLogCountOptions { get; } = [3, 5, 10, 20];
    public IReadOnlyList<int> RetentionDayOptions { get; } = [7, 14, 30, 90];

    public ObservableCollection<LogFileSummary> LogFiles { get; } = [];
    public ObservableCollection<LogEntry> LogEntries { get; } = [];

    public SettingsDiagnosticsViewModel(
        ISettingsService settingsService,
        IThemeManagerService themeManager,
        ILogReaderService logReader,
        IDiagnosticBundleService bundleService,
        IChangeBackupService backupService,
        IAppInfoProvider appInfoProvider,
        IBenchmarkFilePicker filePicker,
        IUserDialogService dialogService)
    {
        _settingsService = settingsService;
        _themeManager = themeManager;
        _logReader = logReader;
        _bundleService = bundleService;
        _backupService = backupService;
        _appInfoProvider = appInfoProvider;
        _filePicker = filePicker;
        _dialogService = dialogService;
    }

    public override async Task OnNavigatedToAsync()
    {
        AboutInfo = _appInfoProvider.GetAboutInfo();
        LoadSettingsIntoForm();
        await RefreshLogsAsync();
    }

    partial void OnConfirmBeforeRollbackChanged(bool value) => PersistCurrentSettings("อัปเดตตัวเลือกยืนยันก่อน Rollback");
    partial void OnRedactUserPathsInBundleChanged(bool value) => PersistCurrentSettings("อัปเดตตัวเลือกซ่อนชื่อผู้ใช้ใน Support Bundle");
    partial void OnMaxLogFilesInBundleChanged(int value) => PersistCurrentSettings("อัปเดตจำนวนไฟล์ Log ใน Support Bundle");
    partial void OnLogRetentionDaysChanged(int value) => PersistCurrentSettings("อัปเดตอายุเก็บไฟล์ Log");
    partial void OnShowAdminWarningBannerChanged(bool value) => PersistCurrentSettings("อัปเดตการแสดง Banner แจ้งเตือนสิทธิ์ Admin");

    partial void OnSelectedLogFileChanged(LogFileSummary? value) => _ = LoadSelectedLogEntriesAsync();
    partial void OnSelectedLogLevelChanged(string value) => _ = LoadSelectedLogEntriesAsync();
    partial void OnLogSearchQueryChanged(string value) => _ = LoadSelectedLogEntriesAsync();

    [RelayCommand]
    private void SelectTheme(string? themeId)
    {
        if (string.IsNullOrWhiteSpace(themeId)) return;
        var applied = _themeManager.ApplyTheme(themeId);
        ActiveThemeId = applied.Id;
        PersistCurrentSettings($"สลับธีมเป็น '{applied.DisplayName}' ({applied.CharacterInspo}) เรียบร้อยแล้ว");
    }

    [RelayCommand]
    private void ResetSettings()
    {
        bool confirmed = _dialogService.ConfirmGenericAction(
            title: "รีเซ็ตการตั้งค่าเป็นค่าเริ่มต้น",
            description: "ระบบจะคืนค่าธีมเป็น Bofurin Emerald และคืนค่าตัวเลือกทั้งหมดใน settings.json เป็นค่าเริ่มต้น",
            note: "การรีเซ็ตนี้ไม่กระทบประวัติ change_history.json หรือไฟล์สำรองในโฟลเดอร์ Backups",
            confirmButtonText: "รีเซ็ตการตั้งค่า");

        if (!confirmed) return;

        var defaults = _settingsService.ResetToDefaults();
        _themeManager.ApplyTheme(defaults.ThemeId);
        LoadSettingsIntoForm();
        StatusBanner = "รีเซ็ตการตั้งค่ากลับเป็นค่าเริ่มต้น (Bofurin Emerald) สำเร็จ";
    }

    [RelayCommand]
    private async Task RefreshLogsAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            string? prevPath = SelectedLogFile?.FullPath;
            var files = await Task.Run(() => _logReader.ListLogFiles(_backupService.LogsDirectory));

            LogFiles.Clear();
            foreach (var f in files) LogFiles.Add(f);

            SelectedLogFile = files.FirstOrDefault(f => string.Equals(f.FullPath, prevPath, StringComparison.OrdinalIgnoreCase))
                              ?? files.FirstOrDefault();

            if (SelectedLogFile is null)
            {
                LogEntries.Clear();
                VisibleLogEntryCount = 0;
                StatusBanner = "ยังไม่พบไฟล์ Log ในโฟลเดอร์ Logs";
            }
        }
        finally
        {
            IsBusy = false;
        }

        await LoadSelectedLogEntriesAsync();
    }

    private async Task LoadSelectedLogEntriesAsync()
    {
        var file = SelectedLogFile;
        if (file is null)
        {
            LogEntries.Clear();
            VisibleLogEntryCount = 0;
            return;
        }

        var filter = new LogFilter(SelectedLogLevel, LogSearchQuery);
        var entries = await Task.Run(() => _logReader.ReadEntries(file.FullPath, filter, newestFirst: true));

        LogEntries.Clear();
        foreach (var e in entries) LogEntries.Add(e);
        VisibleLogEntryCount = entries.Count;
    }

    [RelayCommand]
    private void CopyFilteredLogs()
    {
        if (LogEntries.Count == 0)
        {
            StatusBanner = "ไม่มีรายการ Log ที่แสดงอยู่สำหรับคัดลอก";
            return;
        }

        try
        {
            string text = _logReader.BuildFilteredLogText(LogEntries);
            Clipboard.SetText(text);
            StatusBanner = $"คัดลอก Log จำนวน {LogEntries.Count} บรรทัดลง Clipboard แล้ว";
        }
        catch (Exception ex)
        {
            StatusBanner = $"คัดลอกลง Clipboard ไม่สำเร็จ: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ExportFilteredLogs()
    {
        if (LogEntries.Count == 0)
        {
            StatusBanner = "ไม่มีรายการ Log ที่แสดงอยู่สำหรับส่งออก";
            return;
        }

        string? outPath = _filePicker.PickExportFilePath(
            $"soul_optimizer_filtered_{DateTime.Now:yyyyMMdd_HHmmss}.log",
            "Log Files (*.log)|*.log|Text Files (*.txt)|*.txt");

        if (string.IsNullOrWhiteSpace(outPath)) return;

        try
        {
            File.WriteAllText(outPath, _logReader.BuildFilteredLogText(LogEntries));
            StatusBanner = $"บันทึก Log ที่กรองแล้ว ({LogEntries.Count} บรรทัด): {outPath}";
        }
        catch (Exception ex)
        {
            StatusBanner = $"บันทึกไฟล์ Log ไม่สำเร็จ: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task PruneOldLogsAsync()
    {
        bool confirmed = _dialogService.ConfirmGenericAction(
            title: "ลบไฟล์ Log เก่าที่เกินกำหนด",
            description: $"ระบบจะลบไฟล์ soul_optimizer_*.log ที่มีอายุเกิน {LogRetentionDays} วัน (จะเก็บไฟล์ล่าสุดไว้เสมออย่างน้อย 1 ไฟล์)",
            note: "ไม่กระทบไฟล์สำรอง Registry หรือ change_history.json",
            confirmButtonText: "ลบ Log เก่า");

        if (!confirmed) return;

        int deleted = await Task.Run(() => _logReader.PruneExpiredLogs(_backupService.LogsDirectory, LogRetentionDays));
        StatusBanner = deleted > 0
            ? $"ลบไฟล์ Log เก่าสำเร็จจำนวน {deleted} ไฟล์"
            : $"ไม่พบไฟล์ Log ที่มีอายุเกิน {LogRetentionDays} วัน";

        await RefreshLogsAsync();
    }

    [RelayCommand]
    private async Task ExportSupportBundleAsync()
    {
        if (IsBusy) return;

        string? outZip = _filePicker.PickExportFilePath(
            $"SoulOptimizer_SupportBundle_{DateTime.Now:yyyyMMdd_HHmmss}.zip",
            "ZIP Archive (*.zip)|*.zip");

        if (string.IsNullOrWhiteSpace(outZip)) return;

        IsBusy = true;
        try
        {
            var result = await Task.Run(() =>
                _bundleService.CreateSupportBundle(outZip, RedactUserPathsInBundle, MaxLogFilesInBundle));

            StatusBanner = result.Message;
            LastBundleSummary = result.Success
                ? $"ไฟล์ล่าสุด: {result.OutputZipPath}\nรวม {result.IncludedFileCount} ไฟล์ ({result.SizeBytes / 1024.0:F1} KB) | Redact Path: {(result.UserPathsRedacted ? "เปิด" : "ปิด")}"
                : result.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenDirectory(string? kind)
    {
        string target = kind switch
        {
            "Logs" => _backupService.LogsDirectory,
            "Backups" => _backupService.BackupsDirectory,
            _ => _settingsService.AppDataDirectory
        };

        try
        {
            Directory.CreateDirectory(target);
            Process.Start(new ProcessStartInfo("explorer.exe", target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusBanner = $"เปิดโฟลเดอร์ไม่สำเร็จ: {ex.Message}";
        }
    }

    private void LoadSettingsIntoForm()
    {
        _suppressAutoSave = true;
        try
        {
            var s = _settingsService.Load();
            ActiveThemeId = s.ThemeId;
            ConfirmBeforeRollback = s.ConfirmBeforeRollback;
            RedactUserPathsInBundle = s.RedactUserPathsInBundle;
            MaxLogFilesInBundle = s.MaxLogFilesInBundle;
            LogRetentionDays = s.LogRetentionDays;
            ShowAdminWarningBanner = s.ShowAdminWarningBanner;
        }
        finally
        {
            _suppressAutoSave = false;
        }
    }

    private void PersistCurrentSettings(string statusNote)
    {
        if (_suppressAutoSave) return;

        try
        {
            var updated = new AppSettings(
                ThemeId: ActiveThemeId,
                ConfirmBeforeRollback: ConfirmBeforeRollback,
                RedactUserPathsInBundle: RedactUserPathsInBundle,
                MaxLogFilesInBundle: MaxLogFilesInBundle,
                LogRetentionDays: LogRetentionDays,
                ShowAdminWarningBanner: ShowAdminWarningBanner,
                LastUpdatedUtc: DateTime.UtcNow);

            _settingsService.Save(updated);
            _backupService.WriteAuditLog("INFO", "Settings", $"Saved settings: Theme={updated.ThemeId}, Redact={updated.RedactUserPathsInBundle}, Retention={updated.LogRetentionDays}d");
            StatusBanner = statusNote;
        }
        catch (Exception ex)
        {
            StatusBanner = $"บันทึก settings.json ไม่สำเร็จ: {ex.Message}";
        }
    }
}
