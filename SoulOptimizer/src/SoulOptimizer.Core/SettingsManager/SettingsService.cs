using System.Text;
using System.Text.Json;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.SettingsManager;

public sealed class SettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _sync = new();

    public string AppDataDirectory { get; }
    public string SettingsFilePath { get; }

    public SettingsService(string? appDataDirectory = null)
    {
        AppDataDirectory = string.IsNullOrWhiteSpace(appDataDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoulOptimizer")
            : Path.GetFullPath(appDataDirectory);

        SettingsFilePath = Path.Combine(AppDataDirectory, "settings.json");
    }

    public AppSettings Load()
    {
        lock (_sync)
        {
            if (!File.Exists(SettingsFilePath))
                return AppSettings.Default;

            try
            {
                string json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
                var parsed = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                return Normalize(parsed ?? AppSettings.Default);
            }
            catch
            {
                TryBackupCorruptFile();
                return AppSettings.Default;
            }
        }
    }

    public void Save(AppSettings settings)
    {
        lock (_sync)
        {
            Directory.CreateDirectory(AppDataDirectory);
            var normalized = Normalize(settings) with { LastUpdatedUtc = DateTime.UtcNow };
            string json = JsonSerializer.Serialize(normalized, JsonOptions);
            string tmpPath = SettingsFilePath + ".tmp";

            try
            {
                File.WriteAllText(tmpPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(tmpPath, SettingsFilePath, overwrite: true);
            }
            catch
            {
                if (File.Exists(tmpPath))
                {
                    try { File.Delete(tmpPath); } catch { /* ignore */ }
                }
                throw;
            }
        }
    }

    public AppSettings ResetToDefaults()
    {
        var defaults = AppSettings.Default;
        Save(defaults);
        return defaults;
    }

    private static AppSettings Normalize(AppSettings s) => s with
    {
        ThemeId = ThemeCatalog.Resolve(s.ThemeId).Id,
        MaxLogFilesInBundle = Math.Clamp(s.MaxLogFilesInBundle, 1, 20),
        LogRetentionDays = Math.Clamp(s.LogRetentionDays, 1, 365)
    };

    private void TryBackupCorruptFile()
    {
        try
        {
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            string backupPath = Path.Combine(AppDataDirectory, $"settings.corrupt_{stamp}.json.bak");
            File.Move(SettingsFilePath, backupPath, overwrite: true);
        }
        catch { /* ignore */ }
    }
}
