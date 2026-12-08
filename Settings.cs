using System.Diagnostics;
using System.Text.Json;

namespace AudioRouter;

/// <summary>Saved rules (exe name -> device id) and the hotkey, stored in %AppData%\AudioRouter.</summary>
internal sealed class Settings
{
    public Dictionary<string, string> Rules { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string Hotkey { get; set; } = "Ctrl+Alt+O";

    private static string FilePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioRouter", "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath));
                if (loaded is not null)
                {
                    loaded.Rules = new Dictionary<string, string>(loaded.Rules, StringComparer.OrdinalIgnoreCase);
                    return loaded;
                }
            }
        }
        catch { }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

internal static class Router
{
    /// <summary>Routes every running process of an app to a device and remembers the choice.</summary>
    public static void Assign(Settings settings, string exeName, string deviceId)
    {
        foreach (var process in Process.GetProcessesByName(exeName))
        {
            using (process)
            {
                try { AudioPolicy.SetDevice(process.Id, deviceId); }
                catch { }
            }
        }

        if (string.IsNullOrEmpty(deviceId)) settings.Rules.Remove(exeName);
        else settings.Rules[exeName] = deviceId;
        settings.Save();
    }

    /// <summary>Re-applies saved rules to apps whose routing has drifted (new process, device reconnected).</summary>
    public static void Enforce(Settings settings)
    {
        if (settings.Rules.Count == 0) return;
        var available = AudioCatalog.GetDevices().Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var app in AudioCatalog.GetApps())
        {
            if (!settings.Rules.TryGetValue(app.ExeName, out var wanted) || !available.Contains(wanted)) continue;
            foreach (int pid in app.Pids)
            {
                if (!string.Equals(AudioPolicy.GetDevice(pid), wanted, StringComparison.OrdinalIgnoreCase))
                    AudioPolicy.SetDevice(pid, wanted);
            }
        }
    }
}
