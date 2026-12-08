using System.Text;

namespace AudioRouter;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--selftest")
            return SelfTest(args[1]);

        using var mutex = new Mutex(true, "AudioRouter.SingleInstance", out bool isFirst);
        if (!isFirst) return 0;

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
        return 0;
    }

    /// <summary>
    /// Writes a report to a file: devices, apps with audio, and a routing round trip performed
    /// on this process only, so nothing the user is listening to is touched.
    /// </summary>
    private static int SelfTest(string reportPath)
    {
        var report = new StringBuilder();
        bool ok = true;
        try
        {
            var devices = AudioCatalog.GetDevices();
            report.AppendLine($"Devices ({devices.Count}):");
            foreach (var d in devices) report.AppendLine($"  {d.Name}  [{d.Id}]");
            report.AppendLine($"Default: {AudioCatalog.GetDefaultDeviceId()}");

            var apps = AudioCatalog.GetApps();
            report.AppendLine($"Apps ({apps.Count}):");
            foreach (var a in apps)
            {
                string routed = AudioPolicy.GetDevice(a.Pids[0]);
                report.AppendLine($"  {a.DisplayName} ({a.ExeName}, pids {string.Join(",", a.Pids)}) -> {(routed == "" ? "system default" : routed)}");
            }

            int self = Environment.ProcessId;
            report.AppendLine($"Round trip on own pid {self}:");
            report.AppendLine($"  initial: '{AudioPolicy.GetDevice(self)}'");
            foreach (var d in devices)
            {
                bool set = AudioPolicy.SetDevice(self, d.Id);
                string got = AudioPolicy.GetDevice(self);
                bool match = string.Equals(got, d.Id, StringComparison.OrdinalIgnoreCase);
                ok &= set && match;
                report.AppendLine($"  set {d.Name}: set={set} readback={(match ? "match" : $"MISMATCH '{got}'")}");
            }
            bool cleared = AudioPolicy.SetDevice(self, null);
            string after = AudioPolicy.GetDevice(self);
            ok &= cleared && after == "";
            report.AppendLine($"  clear: set={cleared} readback='{after}'");
        }
        catch (Exception ex)
        {
            ok = false;
            report.AppendLine("EXCEPTION: " + ex);
        }
        report.AppendLine(ok ? "RESULT: PASS" : "RESULT: FAIL");
        File.WriteAllText(reportPath, report.ToString());
        return ok ? 0 : 1;
    }
}
