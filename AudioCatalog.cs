using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace AudioRouter;

internal sealed record OutputDevice(string Id, string Name)
{
    public override string ToString() => Name;
}

internal sealed record AudioApp(string ExeName, string DisplayName, string? Path, int[] Pids);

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
            .Select(kv => new AudioApp(kv.Key, GetDisplayName(kv.Key, pathByExe[kv.Key]), pathByExe[kv.Key], kv.Value.ToArray()))
            .OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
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
