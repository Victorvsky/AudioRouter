using System.Text;

namespace AudioRouter;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--selftest")
            return SelfTest(args[1]);

        if (args.Length == 2 && args[0] == "--make-icon")
        {
            // Regenerates app.ico (the exe icon) from the drawing code, plus a large PNG to look at.
            AppIcon.WriteIco(args[1]);
            using var large = AppIcon.Draw(256);
            large.Save(Path.ChangeExtension(args[1], ".png"));
            using var strip = new Bitmap(160, 48);
            using (var g = Graphics.FromImage(strip))
            {
                g.Clear(Color.FromArgb(32, 32, 32));
                int x = 4;
                foreach (int size in new[] { 16, 24, 32, 48 })
                {
                    using var icon = AppIcon.Draw(size);
                    g.DrawImageUnscaled(icon, x, (48 - size) / 2);
                    x += size + 8;
                }
            }
            strip.Save(Path.ChangeExtension(args[1], ".sizes.png"));
            return 0;
        }

        if (args.Length >= 2 && args[0] == "--preview")
            return Preview(args[1], openMenu: args.Contains("menu"),
                screenIndex: args.FirstOrDefault(a => a.StartsWith("screen=")) is { } sc ? int.Parse(sc[7..]) : -1);

        using var mutex = new Mutex(true, "AudioRouter.SingleInstance", out bool isFirst);
        if (!isFirst) return 0;

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
        return 0;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);

    /// <summary>Opens the popup, saves a screenshot of it to a PNG, and exits. For checking the design.</summary>
    private static int Preview(string imagePath, bool openMenu, int screenIndex)
    {
        // Never leave an error dialog up; this must be set before any window exists.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, _) => Environment.Exit(2);
        ApplicationConfiguration.Initialize();
        var form = new MixerForm(Settings.Load()) { StayOpen = true, ForceNote = Environment.GetCommandLineArgs().Contains("note") };
        if (screenIndex >= 0 && screenIndex < Screen.AllScreens.Length) form.ScreenOverride = Screen.AllScreens[screenIndex];
        form.ShowNearTray();

        var timer = new System.Windows.Forms.Timer { Interval = 700 };
        int step = 0;
        timer.Tick += (_, _) =>
        {
            if (step++ == 0 && openMenu && form.FirstRow is { } row)
            {
                row.ShowMenu();
                return;
            }
            timer.Stop();
            var bounds = form.Bounds;
            if (openMenu && form.FirstRow?.Menu is { Visible: true } menu)
                bounds = Rectangle.Union(bounds, menu.Bounds);
            bounds.Inflate(20, 20);
            using (var bitmap = new Bitmap(bounds.Width, bounds.Height))
            {
                using (var g = Graphics.FromImage(bitmap))
                {
                    // BitBlt with CAPTUREBLT so layered (fading) windows are included.
                    IntPtr screen = GetDC(IntPtr.Zero), dest = g.GetHdc();
                    BitBlt(dest, 0, 0, bounds.Width, bounds.Height, screen, bounds.X, bounds.Y, 0x00CC0020 | 0x40000000);
                    g.ReleaseHdc(dest);
                    ReleaseDC(IntPtr.Zero, screen);
                }
                bitmap.Save(imagePath);
            }
            Application.Exit();
        };
        timer.Start();
        Application.Run();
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

                // Volume: write the current value back to itself, so nothing audible changes.
                using var volume = AppVolume.Open(a.ExeName);
                volume.VerifyWritable();
                ok &= volume.SessionCount > 0;
                report.AppendLine($"    volume {a.Volume:P0}{(a.Muted ? " (muted)" : "")}, {volume.SessionCount} session(s), write-back ok");
            }

            report.AppendLine("Sessions by actual device:");
            foreach (string line in AudioCatalog.DescribeSessions()) report.AppendLine("  " + line);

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
