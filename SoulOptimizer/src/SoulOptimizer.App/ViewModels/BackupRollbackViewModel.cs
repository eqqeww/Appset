using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoulOptimizer.App.Services;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.App.ViewModels;

public sealed partial class BackupRollbackViewModel : ViewModelBase
{
    private readonly IBackupRollbackEngine _engine;
    private readonly IChangeBackupService _backupService;
    private readonly ISystemEnvironmentService _envService;
    private readonly IUserDialogService _dialogService;
    private readonly IBenchmarkFilePicker _filePicker;
    private readonly ISettingsService _settingsService;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isAdministrator;
    [ObservableProperty] private string _statusBanner = "พร้อมตรวจสอบประวัติการเปลี่ยนแปลงและคืนค่าเดิม";

    [ObservableProperty] private string _selectedModuleFilter = "All";
    [ObservableProperty] private string _selectedStatusFilter = "All";
    [ObservableProperty] private string _searchQuery = string.Empty;

    [ObservableProperty] private int _totalTransactionsCount;
    [ObservableProperty] private int _activeTransactionsCount;
    [ObservableProperty] private int _rolledBackCount;
    [ObservableProperty] private int _artifactFilesCount;
    [ObservableProperty] private int _corruptOrWarningCount;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RollbackSelectedCommand))]
    private BackupTransactionItem? _selectedTransaction;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedArtifactCommand))]
    private BackupArtifactInfo? _selectedArtifact;

    [ObservableProperty] private string _lastBatchReport = string.Empty;

    public IReadOnlyList<string> ModuleFilters { get; } =
        ["All", "LowInputLag", "StartupManager", "QoS", "NetworkTCP", "NetworkAdapter"];

    public IReadOnlyList<string> StatusFilters { get; } =
        ["All", "Active", "RolledBack", "Failed"];

    public ObservableCollection<BackupTransactionItem> Transactions { get; } = [];
    public ObservableCollection<BackupArtifactInfo> Artifacts { get; } = [];

    public BackupRollbackViewModel(
        IBackupRollbackEngine engine,
        IChangeBackupService backupService,
        ISystemEnvironmentService envService,
        IUserDialogService dialogService,
        IBenchmarkFilePicker filePicker,
        ISettingsService settingsService)
    {
        _engine = engine;
        _backupService = backupService;
        _envService = envService;
        _dialogService = dialogService;
        _filePicker = filePicker;
        _settingsService = settingsService;
    }

    public override Task OnNavigatedToAsync() => RefreshAllAsync();

    partial void OnSelectedModuleFilterChanged(string value) => ApplyTransactionFilterOnly();
    partial void OnSelectedStatusFilterChanged(string value) => ApplyTransactionFilterOnly();
    partial void OnSearchQueryChanged(string value) => ApplyTransactionFilterOnly();

    [RelayCommand]
    private async Task RefreshAllAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            IsAdministrator = _envService.GetEnvironmentInfo().IsAdministrator;
            var allTx = await Task.Run(() => _engine.LoadTransactions());
            var filtered = await Task.Run(() => _engine.LoadTransactions(BuildCurrentFilter()));
            var artifacts = await Task.Run(_engine.ScanAndInspectArtifacts);

            TotalTransactionsCount = allTx.Count;
            ActiveTransactionsCount = allTx.Count(t => t.IsActive);
            RolledBackCount = allTx.Count(t => t.Status.Equals("RolledBack", StringComparison.OrdinalIgnoreCase));
            ArtifactFilesCount = artifacts.Count;
            CorruptOrWarningCount = artifacts.Count(a => a.Integrity is BackupArtifactIntegrity.Corrupt or BackupArtifactIntegrity.Warning);

            Transactions.Clear();
            foreach (var tx in filtered) Transactions.Add(tx);

            Artifacts.Clear();
            foreach (var art in artifacts) Artifacts.Add(art);

            if (SelectedArtifact is null && Artifacts.Count > 0)
                SelectedArtifact = Artifacts[0];

            StatusBanner = $"โหลดข้อมูลล่าสุดแล้ว: {ActiveTransactionsCount} Active Transactions, {ArtifactFilesCount} ไฟล์สำรองใน Backups";
            RollbackAllActiveCommand.NotifyCanExecuteChanged();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyTransactionFilterOnly()
    {
        var filtered = _engine.LoadTransactions(BuildCurrentFilter());
        Transactions.Clear();
        foreach (var tx in filtered) Transactions.Add(tx);
    }

    private bool CanRollbackSelected() => !IsBusy && SelectedTransaction is { CanRollback: true };

    [RelayCommand(CanExecute = nameof(CanRollbackSelected))]
    private async Task RollbackSelectedAsync()
    {
        var item = SelectedTransaction;
        if (item is null) return;

        bool needConfirm = _settingsService.Load().ConfirmBeforeRollback;
        if (needConfirm)
        {
            string extraNote = item.WillDeleteCreatedRegistryValues
                ? "รายการนี้มีการสร้างค่า Registry ใหม่ — การ Rollback จะลบค่านั้นออกเพื่อคืนสภาพก่อนปรับ 100%"
                : "ระบบจะคืนค่าเดิมและตรวจ Read-Back อัตโนมัติ";

            bool confirmed = _dialogService.ConfirmGenericAction(
                title: $"ยืนยันการคืนค่า (Rollback): {item.TweakId}",
                description: $"โมดูล: {item.Module}\nเป้าหมาย: {item.TargetSummary}\nค่าปัจจุบัน: {item.AfterDisplayValue}\nจะคืนเป็นค่าเดิม: {item.BeforeDisplayValue}",
                note: extraNote,
                confirmButtonText: "ยืนยันคืนค่าเดิม");

            if (!confirmed) return;
        }

        IsBusy = true;
        try
        {
            var result = await Task.Run(() => _engine.RollbackTransaction(item.TransactionId));
            StatusBanner = result.Message;
            LastBatchReport = $"[{DateTime.Now:HH:mm:ss}] {result.TweakId}: {result.Message}";
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshAllAsync();
    }

    private bool CanRollbackAllActive() => !IsBusy && ActiveTransactionsCount > 0;

    [RelayCommand(CanExecute = nameof(CanRollbackAllActive))]
    private async Task RollbackAllActiveAsync()
    {
        bool needConfirm = _settingsService.Load().ConfirmBeforeRollback;
        if (needConfirm)
        {
            bool confirmed = _dialogService.ConfirmGenericAction(
                title: "ยืนยันคืนค่าทั้งหมด (Rollback All Active — LIFO)",
                description: $"ระบบจะไล่คืนค่ารายการที่ยัง Active ทั้งหมด {ActiveTransactionsCount} รายการ โดยเริ่มจากรายการล่าสุดย้อนกลับไปยังรายการแรกสุด",
                note: IsAdministrator
                    ? "ตรวจพบสิทธิ์ Administrator — สามารถคืนค่าได้ครบทั้ง HKCU, HKLM, Power Plan, QoS และ Network"
                    : "กำลังรันในโหมด Standard User — รายการที่ต้องใช้สิทธิ์ Admin จะถูกข้ามอย่างปลอดภัย",
                confirmButtonText: "คืนค่าทั้งหมดทันที");

            if (!confirmed) return;
        }

        IsBusy = true;
        try
        {
            var batch = await Task.Run(_engine.RollbackAllActive);
            StatusBanner = batch.SummaryText;
            LastBatchReport = string.Join(Environment.NewLine,
                batch.Results.Select(r =>
                    $"[{(r.Skipped ? "SKIP" : r.Success ? "OK" : "FAIL")}] {r.Module}/{r.TweakId}: {r.Message}"));
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshAllAsync();
    }

    private bool CanDeleteSelectedArtifact()
        => !IsBusy && SelectedArtifact is { IsProtectedByActiveTx: false };

    [RelayCommand(CanExecute = nameof(CanDeleteSelectedArtifact))]
    private async Task DeleteSelectedArtifactAsync()
    {
        var artifact = SelectedArtifact;
        if (artifact is null) return;

        bool confirmed = _dialogService.ConfirmGenericAction(
            title: "ยืนยันลบไฟล์สำรองที่ไม่ถูกใช้งาน",
            description: $"ไฟล์: {artifact.FileName} ({artifact.SizeText})\nสถานะอ้างอิง: {artifact.ReferenceBadge}",
            note: "ไฟล์นี้ไม่ได้ถูกอ้างอิงโดย Transaction ที่ยัง Active การลบจะช่วยประหยัดพื้นที่ดิสก์",
            confirmButtonText: "ลบไฟล์สำรอง");

        if (!confirmed) return;

        bool ok = _engine.TryDeleteArtifact(artifact.FullPath, out string msg);
        StatusBanner = msg;
        if (ok)
        {
            SelectedArtifact = null;
            await RefreshAllAsync();
        }
    }

    [RelayCommand]
    private void ExportHistoryCsv()
    {
        string? path = _filePicker.PickExportFilePath(
            $"soul_optimizer_history_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
            "CSV Files (*.csv)|*.csv");

        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            _engine.ExportHistoryCsv(path, BuildCurrentFilter());
            StatusBanner = $"ส่งออกประวัติการเปลี่ยนแปลงเป็น CSV สำเร็จ: {path}";
        }
        catch (Exception ex)
        {
            StatusBanner = $"ส่งออก CSV ไม่สำเร็จ: {ex.Message}";
        }
    }

    [RelayCommand]
    private void OpenBackupsFolder()
    {
        try
        {
            Directory.CreateDirectory(_backupService.BackupsDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", _backupService.BackupsDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusBanner = $"เปิดโฟลเดอร์ Backups ไม่สำเร็จ: {ex.Message}";
        }
    }

    private BackupTransactionFilter BuildCurrentFilter()
        => new(SelectedModuleFilter, SelectedStatusFilter, SearchQuery);
}
