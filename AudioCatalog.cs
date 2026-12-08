using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace AudioRouter;

internal sealed record OutputDevice(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <param name="ActiveDeviceIds">Devices the app is actually playing on right now.</param>
internal sealed record AudioApp(string ExeName, string DisplayName, string? Path, int[] Pids, float Volume, bool Muted, string[] ActiveDeviceIds);

/// <summary>Lists output devices and the apps that currently have audio sessions.</summary>
internal static class AudioCatalog
{
    public static List<OutputDevice> GetDevices()
    {
        var result = new List<OutputDevice>();
        using var enumerator = new MMDeviceEnumerator();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
                result.Add(new OutputDevice(device.ID, device.FriendlyName));
        }
        return result.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static string GetDefaultDeviceId()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device.ID;
        }
        catch
        {
            return "";
        }
    }

    public static List<AudioApp> GetApps()
    {
        var pidsByExe = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        var pathByExe = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var volumeByExe = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        var unmutedExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var activeDevicesByExe = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        int self = Environment.ProcessId;

        using var enumerator = new MMDeviceEnumerator();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                try
                {
                    var manager = device.AudioSessionManager;
                    manager.RefreshSessions();
                    var sessions = manager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        var session = sessions[i];
                        if (session.IsSystemSoundsSession) continue;
                        if (session.State == AudioSessionState.AudioSessionStateExpired) continue;
                        int pid = (int)session.GetProcessID;
                        if (pid == 0 || pid == self) continue;

                        try
                        {
                            using var process = Process.GetProcessById(pid);
                            string exe = process.ProcessName;
                            if (!pidsByExe.TryGetValue(exe, out var set))
                                pidsByExe[exe] = set = new HashSet<int>();
                            set.Add(pid);
                            if (!pathByExe.ContainsKey(exe) || pathByExe[exe] is null)
                                pathByExe[exe] = TryGetPath(process);

                            // An app can have several sessions; show the loudest, and "muted" only if all are.
                            var volume = session.SimpleAudioVolume;
                            volumeByExe[exe] = Math.Max(volumeByExe.GetValueOrDefault(exe), volume.Volume);
                            if (!volume.Mute) unmutedExes.Add(exe);

                            if (session.State == AudioSessionState.AudioSessionStateActive)
                            {
                                if (!activeDevicesByExe.TryGetValue(exe, out var active))
                                    activeDevicesByExe[exe] = active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                active.Add(device.ID);
                            }
                        }
                        catch
                        {
                            // The process exited between enumeration and lookup.
                        }
                    }
                }
                catch
                {
                    // A device can disappear mid-enumeration; skip it.
                }
            }
        }

        return pidsByExe
            .Select(kv => new AudioApp(kv.Key, GetDisplayName(kv.Key, pathByExe[kv.Key]), pathByExe[kv.Key], kv.Value.ToArray(),
                volumeByExe.GetValueOrDefault(kv.Key, 1f), !unmutedExes.Contains(kv.Key),
                activeDevicesByExe.TryGetValue(kv.Key, out var active) ? active.ToArray() : []))
            .OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>One line per audio session: which device it is really on, its state and current level.</summary>
    public static List<string> DescribeSessions()
    {
        var lines = new List<string>();
        using var enumerator = new MMDeviceEnumerator();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                var manager = device.AudioSessionManager;
                manager.RefreshSessions();
                var sessions = manager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    if (session.IsSystemSoundsSession) continue;
                    string name;
                    try
                    {
                        using var process = Process.GetProcessById((int)session.GetProcessID);
                        name = process.ProcessName;
                    }
                    catch { continue; }
                    var volume = session.SimpleAudioVolume;
                    lines.Add($"{name} (pid {session.GetProcessID}) on {device.FriendlyName}: {session.State}, " +
                              $"volume {volume.Volume:P0}{(volume.Mute ? " muted" : "")}, level {session.AudioMeterInformation.MasterPeakValue:N3}");
                }
            }
        }
        return lines;
    }

    private static string? TryGetPath(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch { return null; } // elevated or protected process
    }

    private static string GetDisplayName(string exe, string? path)
    {
        if (path is not null)
        {
            try
            {
                var description = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(description)) return description.Trim();
            }
            catch { }
        }
        return exe;
    }
}

/// <summary>Holds every audio session of one app so its volume can be changed quickly while a slider is dragged.</summary>
internal sealed class AppVolume : IDisposable
{
    private readonly List<MMDevice> _devices = new();
    private readonly List<AudioSessionControl> _sessions = new();

    public static AppVolume Open(string exeName)
    {
        var result = new AppVolume();
        using var enumerator = new MMDeviceEnumerator();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            result._devices.Add(device);
            try
            {
                var manager = device.AudioSessionManager;
                manager.RefreshSessions();
                var sessions = manager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    if (session.IsSystemSoundsSession) continue;
                    try
                    {
                        using var process = Process.GetProcessById((int)session.GetProcessID);
                        if (string.Equals(process.ProcessName, exeName, StringComparison.OrdinalIgnoreCase))
                            result._sessions.Add(session);
                    }
                    catch { }
                }
            }
            catch { }
        }
        return result;
    }

    public int SessionCount => _sessions.Count;

    /// <summary>Writes each session's current volume back to itself; throws if the volume call fails.</summary>
    public void VerifyWritable()
    {
        foreach (var session in _sessions)
        {
            var volume = session.SimpleAudioVolume;
            volume.Volume = volume.Volume;
        }
    }

    public void SetVolume(float volume)
    {
        foreach (var session in _sessions)
        {
            try { session.SimpleAudioVolume.Volume = Math.Clamp(volume, 0f, 1f); } catch { }
        }
    }

    public void SetMute(bool mute)
    {
        foreach (var session in _sessions)
        {
            try { session.SimpleAudioVolume.Mute = mute; } catch { }
        }
    }

    public void Dispose()
    {
        foreach (var device in _devices) device.Dispose();
        _devices.Clear();
        _sessions.Clear();
    }
}
