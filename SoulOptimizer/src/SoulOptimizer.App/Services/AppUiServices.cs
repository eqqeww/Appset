using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;
using SoulOptimizer.Core.SettingsManager;

namespace SoulOptimizer.App.Services;

public interface IUserDialogService
{
    bool ConfirmGenericAction(string title, string description, string note, string confirmButtonText);
}

public interface IBenchmarkFilePicker
{
    string? PickExportFilePath(string defaultFileName, string filter);
}

public sealed class WpfUserDialogService : IUserDialogService
{
    public bool ConfirmGenericAction(string title, string description, string note, string confirmButtonText)
    {
        string body = string.IsNullOrWhiteSpace(note)
            ? description
            : $"{description}\n\nหมายเหตุ: {note}";

        var result = MessageBox.Show(
            body,
            title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }
}

public sealed class WpfFilePickerService : IBenchmarkFilePicker
{
    public string? PickExportFilePath(string defaultFileName, string filter)
    {
        var dlg = new SaveFileDialog
        {
            FileName = defaultFileName,
            Filter = filter,
            AddExtension = true,
            OverwritePrompt = true
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}

public sealed class WpfThemeManagerService : IThemeManagerService
{
    public string CurrentThemeId { get; private set; } = ThemeCatalog.DefaultThemeId;
    public IReadOnlyList<ThemePreset> AvailableThemes => ThemeCatalog.All;

    public ThemePreset ApplyTheme(string themeId)
    {
        var preset = ThemeCatalog.Resolve(themeId);
        CurrentThemeId = preset.Id;

        var app = Application.Current;
        if (app is null)
            return preset;

        void ApplyOnUi()
        {
            var res = app.Resources;
            res["AccentBrush"] = CreateFrozenBrush(preset.AccentHex);
            res["AccentHoverBrush"] = CreateFrozenBrush(preset.AccentHoverHex);
            res["BorderSubtleBrush"] = CreateFrozenBrush(preset.BorderSubtleHex);
            res["CardSurfaceBrush"] = CreateFrozenBrush(preset.CardSurfaceHex);
            res["WindowBackgroundBrush"] = CreateFrozenBrush(preset.WindowBgHex);

            var hero = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(preset.HeroStartHex),
                (Color)ColorConverter.ConvertFromString(preset.HeroEndHex),
                new Point(0, 0),
                new Point(1, 1));
            hero.Freeze();
            res["HeroBannerGradientBrush"] = hero;
        }

        if (app.Dispatcher.CheckAccess())
            ApplyOnUi();
        else
            app.Dispatcher.Invoke(ApplyOnUi);

        return preset;
    }

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}

public sealed class AppInfoProvider : IAppInfoProvider
{
    private readonly ISettingsService _settingsService;
    private readonly IChangeBackupService _backupService;

    public AppInfoProvider(ISettingsService settingsService, IChangeBackupService backupService)
    {
        _settingsService = settingsService;
        _backupService = backupService;
    }

    public AppAboutInfo GetAboutInfo()
    {
        var asm = Assembly.GetEntryAssembly() ?? typeof(AppInfoProvider).Assembly;
        string rawVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                        ?? asm.GetName().Version?.ToString(3)
                        ?? "1.0.0";
        string cleanVer = rawVer.Split('+')[0];

        return new AppAboutInfo(
            ProductName: "SOUL OPTIMIZER",
            Version: cleanVer,
            RuntimeVersion: RuntimeInformation.FrameworkDescription,
            Architecture: RuntimeInformation.ProcessArchitecture.ToString(),
            PhaseSummary: "Phase 1–9 Complete (Telemetry, Benchmark, Optimization, Network/QoS, Backup/LIFO Rollback, Themes/Logs/Bundle, Release)",
            AppDataDirectory: _settingsService.AppDataDirectory,
            BackupsDirectory: _backupService.BackupsDirectory,
            LogsDirectory: _backupService.LogsDirectory);
    }
}

public static class ElevationHelper
{
    public static bool TryRestartAsAdministrator(out string statusMessage)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            statusMessage = "ไม่สามารถระบุตำแหน่งไฟล์โปรแกรมเพื่อรีสตาร์ตด้วยสิทธิ์ Administrator ได้";
            return false;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            Application.Current?.Shutdown();
            statusMessage = "กำลังรีสตาร์ตด้วยสิทธิ์ Administrator...";
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            statusMessage = "ผู้ใช้ยกเลิกหน้าต่าง UAC — แอปยังคงทำงานในโหมด Standard User";
            return false;
        }
        catch (Exception ex)
        {
            statusMessage = $"รีสตาร์ตด้วยสิทธิ์ Administrator ไม่สำเร็จ: {ex.Message}";
            return false;
        }
    }
}
