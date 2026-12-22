using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using SoulOptimizer.App.Services;
using SoulOptimizer.App.ViewModels;
using SoulOptimizer.Core.BackupManager;
using SoulOptimizer.Core.Benchmark;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.NetworkEngine;
using SoulOptimizer.Core.OptimizationEngine;
using SoulOptimizer.Core.SettingsManager;
using SoulOptimizer.Core.SystemInfo;

namespace SoulOptimizer.App;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();

        // Core Services (Phase 1–8)
        services.AddSingleton<ISystemEnvironmentService, SystemEnvironmentService>();
        services.AddSingleton<IHardwareTelemetryService, HardwareTelemetryService>();
        services.AddSingleton<IBenchmarkService, BenchmarkService>();
        services.AddSingleton<IChangeBackupService>(_ => new ChangeBackupService());
        services.AddSingleton<IPowerShellRunner, PowerShellRunner>();
        services.AddSingleton<IOptimizationService, OptimizationService>();
        services.AddSingleton<INetworkOptimizationService, NetworkOptimizationService>();
        services.AddSingleton<IBackupRollbackEngine, BackupRollbackEngine>();
        services.AddSingleton<ISettingsService>(_ => new SettingsService());
        services.AddSingleton<ILogReaderService, LogReaderService>();
        services.AddSingleton<IDiagnosticBundleService, DiagnosticBundleService>();

        // WPF UI Services
        services.AddSingleton<IThemeManagerService, WpfThemeManagerService>();
        services.AddSingleton<IAppInfoProvider, AppInfoProvider>();
        services.AddSingleton<IUserDialogService, WpfUserDialogService>();
        services.AddSingleton<IBenchmarkFilePicker, WpfFilePickerService>();

        // ViewModels & MainWindow
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<OptimizationViewModel>();
        services.AddSingleton<NetworkQosViewModel>();
        services.AddSingleton<BenchmarkViewModel>();
        services.AddSingleton<BackupRollbackViewModel>();
        services.AddSingleton<SettingsDiagnosticsViewModel>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<MainWindow>();

        _serviceProvider = services.BuildServiceProvider();

        // Load saved theme & write startup audit entry
        var settingsService = _serviceProvider.GetRequiredService<ISettingsService>();
        var themeManager = _serviceProvider.GetRequiredService<IThemeManagerService>();
        var backupService = _serviceProvider.GetRequiredService<IChangeBackupService>();
        var envService = _serviceProvider.GetRequiredService<ISystemEnvironmentService>();

        var saved = settingsService.Load();
        themeManager.ApplyTheme(saved.ThemeId);
        var env = envService.GetEnvironmentInfo();
        backupService.WriteAuditLog("INFO", "Startup", $"SOUL OPTIMIZER launched (OS={env.OsVersionString}, Admin={env.IsAdministrator}, Theme={saved.ThemeId})");

        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }
}
