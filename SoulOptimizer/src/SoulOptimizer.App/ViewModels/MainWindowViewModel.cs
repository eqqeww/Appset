using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SoulOptimizer.App.Services;
using SoulOptimizer.Core.Interfaces;

namespace SoulOptimizer.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly DashboardViewModel _dashboardVm;
    private readonly OptimizationViewModel _optimizationVm;
    private readonly NetworkQosViewModel _networkVm;
    private readonly BenchmarkViewModel _benchmarkVm;
    private readonly BackupRollbackViewModel _backupVm;
    private readonly SettingsDiagnosticsViewModel _settingsVm;
    private readonly ISystemEnvironmentService _envService;
    private readonly ISettingsService _settingsService;

    [ObservableProperty] private ViewModelBase _currentViewModel;
    [ObservableProperty] private AppPageKey _activePage = AppPageKey.Dashboard;
    [ObservableProperty] private bool _isAdministrator;
    [ObservableProperty] private bool _showStandardUserBanner;
    [ObservableProperty] private string _headerBadgeText = "STANDARD USER";

    public MainWindowViewModel(
        DashboardViewModel dashboardVm,
        OptimizationViewModel optimizationVm,
        NetworkQosViewModel networkVm,
        BenchmarkViewModel benchmarkVm,
        BackupRollbackViewModel backupVm,
        SettingsDiagnosticsViewModel settingsVm,
        ISystemEnvironmentService envService,
        ISettingsService settingsService)
    {
        _dashboardVm = dashboardVm;
        _optimizationVm = optimizationVm;
        _networkVm = networkVm;
        _benchmarkVm = benchmarkVm;
        _backupVm = backupVm;
        _settingsVm = settingsVm;
        _envService = envService;
        _settingsService = settingsService;

        var env = _envService.GetEnvironmentInfo();
        IsAdministrator = env.IsAdministrator;
        HeaderBadgeText = env.IsAdministrator ? "ADMIN MODE" : "USER MODE";
        ShowStandardUserBanner = !env.IsAdministrator && _settingsService.Load().ShowAdminWarningBanner;

        _currentViewModel = _dashboardVm;
    }

    public async Task InitializeAsync()
    {
        await CurrentViewModel.OnNavigatedToAsync();
    }

    [RelayCommand]
    private async Task NavigateAsync(string? keyName)
    {
        if (!Enum.TryParse<AppPageKey>(keyName, ignoreCase: true, out var page))
            return;

        ActivePage = page;
        CurrentViewModel = page switch
        {
            AppPageKey.Dashboard => _dashboardVm,
            AppPageKey.Optimization => _optimizationVm,
            AppPageKey.NetworkQos => _networkVm,
            AppPageKey.Benchmark => _benchmarkVm,
            AppPageKey.BackupRollback => _backupVm,
            AppPageKey.Settings => _settingsVm,
            _ => _dashboardVm
        };

        ShowStandardUserBanner = !IsAdministrator && _settingsService.Load().ShowAdminWarningBanner;
        await CurrentViewModel.OnNavigatedToAsync();
    }

    [RelayCommand]
    private void RestartAsAdmin()
    {
        ElevationHelper.TryRestartAsAdministrator(out _);
    }
}
