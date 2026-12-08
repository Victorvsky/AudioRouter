using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AudioRouter;

/// <summary>Tray icon, menu, rule enforcement timer and the global hotkey.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "AudioRouter";

    private readonly Settings _settings = Settings.Load();
    private readonly NotifyIcon _tray;
    private readonly MixerForm _mixer;
    private readonly System.Windows.Forms.Timer _enforceTimer;
    private readonly HotkeyWindow _hotkey;

    public TrayApp()
    {
        _mixer = new MixerForm(_settings);

        var startup = new ToolStripMenuItem("Start with Windows") { Checked = IsStartupEnabled(), CheckOnClick = true };
        startup.CheckedChanged += (_, _) => SetStartup(startup.Checked);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => _mixer.ShowNearTray());
        menu.Items.Add(startup);
        menu.Items.Add("Reset all apps to system default", null, (_, _) => ResetAll());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = CreateIcon(),
            Text = "Audio Router",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            // Clicking the tray icon while the popup is open deactivates (hides) it first; don't reopen.
            if ((DateTime.UtcNow - _mixer.LastHidden).TotalMilliseconds < 300) return;
            _mixer.ShowNearTray();
        };

        _enforceTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        _enforceTimer.Tick += (_, _) =>
        {
            try { Router.Enforce(_settings); } catch { }
        };
        _enforceTimer.Start();

        _hotkey = new HotkeyWindow(CycleForegroundApp);
        if (!_hotkey.Register(_settings.Hotkey))
            _tray.ShowBalloonTip(4000, "Audio Router", $"The hotkey {_settings.Hotkey} is already in use by another app.", ToolTipIcon.Warning);
    }

    protected override void ExitThreadCore()
    {
        _enforceTimer.Stop();
        _hotkey.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        base.ExitThreadCore();
    }

    private void ResetAll()
    {
        try
        {
            AudioPolicy.ClearAll();
            _settings.Rules.Clear();
            _settings.Save();
        }
        catch (Exception ex)
        {
            _tray.ShowBalloonTip(4000, "Audio Router", ex.Message, ToolTipIcon.Error);
        }
    }

    private void CycleForegroundApp()
    {
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            if (pid == 0 || pid == Environment.ProcessId) return;

            string exe;
            using (var process = Process.GetProcessById((int)pid))
                exe = process.ProcessName;

            var devices = AudioCatalog.GetDevices();
            if (devices.Count == 0) return;

            // Prefer the pid that actually owns the audio session (browsers play from a child process).
            var app = AudioCatalog.GetApps().FirstOrDefault(a => string.Equals(a.ExeName, exe, StringComparison.OrdinalIgnoreCase));
            string current = AudioPolicy.GetDevice(app?.Pids[0] ?? (int)pid);
            if (current == "") current = AudioCatalog.GetDefaultDeviceId();

            int index = devices.FindIndex(d => string.Equals(d.Id, current, StringComparison.OrdinalIgnoreCase));
            var next = devices[(index + 1) % devices.Count];

            Router.Assign(_settings, exe, next.Id);
            _tray.ShowBalloonTip(2500, "Audio Router", $"{exe} → {next.Name}", ToolTipIcon.None);
        }
        catch (Exception ex)
        {
            _tray.ShowBalloonTip(4000, "Audio Router", ex.Message, ToolTipIcon.Error);
        }
    }

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunValue) is not null;
    }

    private static void SetStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(RunValue, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(RunValue, throwOnMissingValue: false);
    }

    private static Icon CreateIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(Color.White);
            // Speaker body
            g.FillPolygon(brush, [new Point(3, 12), new Point(9, 12), new Point(16, 5), new Point(16, 27), new Point(9, 20), new Point(3, 20)]);
            // Two outgoing branches, to suggest routing
            using var pen = new Pen(Color.White, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, 20, 13, 28, 7);
            g.DrawLine(pen, 20, 19, 28, 25);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        private const int WmHotkey = 0x0312;
        private const int HotkeyId = 1;
        private const uint ModNoRepeat = 0x4000;

        private readonly Action _onPressed;
        private bool _registered;

        public HotkeyWindow(Action onPressed)
        {
            _onPressed = onPressed;
            CreateHandle(new CreateParams());
        }

        public bool Register(string hotkey)
        {
            uint modifiers = 0;
            Keys key = Keys.None;
            foreach (var part in hotkey.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                switch (part.ToLowerInvariant())
                {
                    case "alt": modifiers |= 0x1; break;
                    case "ctrl" or "control": modifiers |= 0x2; break;
                    case "shift": modifiers |= 0x4; break;
                    case "win": modifiers |= 0x8; break;
                    default:
                        if (!Enum.TryParse(part, ignoreCase: true, out key)) return false;
                        break;
                }
            }
            if (key == Keys.None) return false;
            _registered = RegisterHotKey(Handle, HotkeyId, modifiers | ModNoRepeat, (uint)key);
            return _registered;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey && m.WParam == HotkeyId) _onPressed();
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (_registered) UnregisterHotKey(Handle, HotkeyId);
            DestroyHandle();
        }

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    }
}
