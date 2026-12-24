using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Trackle.Models;

namespace Trackle.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _settingsPath;

    public AppSettings Current { get; private set; }

    public event Action<AppSettings>? SettingsChanged;

    public SettingsService()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string dir = Path.Combine(appData, "AltControlPad");
        Directory.CreateDirectory(dir);
        _settingsPath = Path.Combine(dir, "settings.json");
        Current = Load();
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                string json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null && loaded.SchemaVersion >= 2)
                {
                    loaded.Opacity = Math.Clamp(loaded.Opacity, 0.50, 1.00);
                    loaded.Scale = Math.Clamp(loaded.Scale, 0.75, 1.50);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to fresh v2 defaults if unreadable or older schema.
        }

        var defaults = new AppSettings();
        Save(defaults);
        return defaults;
    }

    public void Save(AppSettings updated)
    {
        updated.SchemaVersion = 2;
        updated.Opacity = Math.Clamp(updated.Opacity, 0.50, 1.00);
        updated.Scale = Math.Clamp(updated.Scale, 0.75, 1.50);
        Current = updated.Clone();

        try
        {
            string? dir = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(Current, JsonOptions);
            File.WriteAllText(_settingsPath, json);
        }
        catch
        {
            // Ignore write errors on read-only profiles.
        }

        SettingsChanged?.Invoke(Current);
    }
}
