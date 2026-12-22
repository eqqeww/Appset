using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoulOptimizer.App.Services;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.App.ViewModels;

public sealed partial class NetworkQosViewModel : ViewModelBase
{
    private readonly INetworkOptimizationService _netService;
    private readonly IUserDialogService _dialogService;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusBanner = "ตรวจสอบค่า TCP Global, NIC และ QoS Policy ของเครื่อง";

    [ObservableProperty] private string _tcpAutoTuning = "-";
    [ObservableProperty] private string _tcpEcn = "-";
    [ObservableProperty] private string _tcpRss = "-";
    [ObservableProperty] private string _tcpRsc = "-";

    [ObservableProperty] private string _qosPolicySuffix = "FiveM";
    [ObservableProperty] private string _qosAppExe = "FiveM.exe";
    [ObservableProperty] private string _qosProtocol = "UDP";
    [ObservableProperty] private int _qosDscp = 46;

    public IReadOnlyList<string> Protocols { get; } = ["UDP", "TCP", "Both"];
    public ObservableCollection<NetworkAdapterSummary> Adapters { get; } = [];
    public ObservableCollection<QosPolicyItem> QosPolicies { get; } = [];

    public NetworkQosViewModel(INetworkOptimizationService netService, IUserDialogService dialogService)
    {
        _netService = netService;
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
            var tcp = await Task.Run(_netService.GetTcpGlobalSnapshot);
            var nics = await Task.Run(_netService.GetNetworkAdapters);
            var qos = await Task.Run(_netService.GetQosPolicies);

            TcpAutoTuning = tcp?.AutoTuningLevelLocal ?? "Unavailable";
            TcpEcn = tcp?.EcnCapability ?? "Unavailable";
            TcpRss = tcp?.ReceiveSideScaling ?? "Unavailable";
            TcpRsc = tcp?.ReceiveSegmentCoalescing ?? "Unavailable";

            Adapters.Clear();
            foreach (var n in nics) Adapters.Add(n);

            QosPolicies.Clear();
            foreach (var q in qos) QosPolicies.Add(q);

            StatusBanner = $"โหลดข้อมูล Network สำเร็จ: {Adapters.Count} Adapters, {QosPolicies.Count} QoS Policies";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ApplyRecommendedTcpAsync()
    {
        if (IsBusy) return;
        bool confirmed = _dialogService.ConfirmGenericAction(
            "ยืนยันปรับ TCP Global (Gaming Profile)",
            "ตั้งค่า AutoTuning=Normal, ECN=Disabled, RSS=Enabled (ต้องใช้สิทธิ์ Administrator)",
            "ระบบบันทึกค่าเดิมทุกตัวลง Transaction History สามารถ Rollback คืนได้",
            "ยืนยันปรับค่า");
        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var r1 = await Task.Run(() => _netService.SetTcpGlobalParameter("AutoTuningLevelLocal", "Normal"));
            var r2 = await Task.Run(() => _netService.SetTcpGlobalParameter("EcnCapability", "Disabled"));
            var r3 = await Task.Run(() => _netService.SetTcpGlobalParameter("ReceiveSideScaling", "Enabled"));
            StatusBanner = $"TCP Profile: AutoTuning={r1.Success}, ECN={r2.Success}, RSS={r3.Success} ({r1.Message})";
        }
        finally
        {
            IsBusy = false;
        }
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task SaveFiveMQosAsync()
    {
        if (IsBusy) return;
        bool confirmed = _dialogService.ConfirmGenericAction(
            "ยืนยันสร้าง/อัปเดต QoS Policy",
            $"ชื่อ Policy: SOULOPT_FiveM_{QosPolicySuffix}\nApp: {QosAppExe}\nProtocol: {QosProtocol}\nDSCP: {QosDscp}",
            "ระบบจะบันทึก qos_backup_*.json ไว้ในโฟลเดอร์ Backups ก่อนสร้าง Policy เสมอ",
            "บันทึก QoS");
        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var res = await Task.Run(() => _netService.UpsertFiveMQosPolicy(QosPolicySuffix, QosAppExe, QosProtocol, QosDscp));
            StatusBanner = res.Message;
        }
        finally
        {
            IsBusy = false;
        }
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ClearSoulQosAsync()
    {
        if (IsBusy) return;
        bool confirmed = _dialogService.ConfirmGenericAction(
            "ลบ QoS Policy เฉพาะของ SOUL OPTIMIZER",
            "จะลบเฉพาะ Policy ที่ขึ้นต้นด้วย SOULOPT_FiveM_ เท่านั้น ไม่กระทบ Policy อื่นของระบบ",
            "ระบบจะสร้าง Snapshot สำรองก่อนลบ",
            "ลบ Policy");
        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var res = await Task.Run(_netService.RemoveSoulQosPolicies);
            StatusBanner = res.Message;
        }
        finally
        {
            IsBusy = false;
        }
        await RefreshAsync();
    }
}
