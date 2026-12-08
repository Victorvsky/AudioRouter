using System.Runtime.InteropServices;

namespace AudioRouter;

/// <summary>The popup shown from the tray: one card per app with a device picker.</summary>
internal sealed class MixerForm : Form
{
    private const int ContentWidth = 470; // logical pixels
    private const int WmDpiChanged = 0x02E0;

    private readonly Settings _settings;
    private readonly FlowLayoutPanel _layout;
    private readonly System.Windows.Forms.Timer _refreshTimer;
    private string _signature = "";
    private bool _menuOpen;
    private Rectangle _workArea;
    private readonly Dictionary<string, DateTime> _lastPick = new(StringComparer.OrdinalIgnoreCase);

    public DateTime LastHidden { get; private set; } = DateTime.MinValue;

    /// <summary>Keeps the popup open when it loses focus (used for screenshots).</summary>
    public bool StayOpen;

    /// <summary>Opens on this screen instead of the one under the cursor (used for screenshots).</summary>
    public Screen? ScreenOverride;

    /// <summary>Shows the "still playing on" note on the first app regardless of state (used for screenshots).</summary>
    public bool ForceNote;

    public AppRow? FirstRow => _layout.Controls.OfType<AppRow>().FirstOrDefault();

    public MixerForm(Settings settings)
    {
        _settings = settings;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        // All sizes and fonts are computed from the monitor DPI by hand, so WinForms must not rescale them too.
        AutoScaleMode = AutoScaleMode.None;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        _layout = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = Padding.Empty,
        };
        Controls.Add(_layout);

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        _refreshTimer.Tick += (_, _) => Rebuild(force: false);
    }

    private int Dpi => (int)GetDpiForWindow(Handle);

    private int S(float logical) => (int)Math.Round(logical * Dpi / 96f);

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x00020000;           // CS_DROPSHADOW
            cp.ExStyle |= 0x00000080 | 0x00000008; // WS_EX_TOOLWINDOW (no Alt+Tab entry) | WS_EX_TOPMOST
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmDpiChanged)
        {
            // Skip WinForms' own rescaling; rebuild the content for the new monitor instead.
            BeginInvoke(() =>
            {
                Rebuild(force: true);
                PlaceNearTray();
            });
            return;
        }
        base.WndProc(ref m);
    }

    public void ShowNearTray()
    {
        Theme.Reload();
        BackColor = Theme.Window;

        // Move onto the target monitor first so the content is built for that monitor's DPI.
        _workArea = (ScreenOverride ?? Screen.FromPoint(Cursor.Position)).WorkingArea;
        Location = new Point(_workArea.Right - Width - 1, _workArea.Bottom - Height - 1);
        Rebuild(force: true);
        PlaceNearTray();

        Show();
        Gfx.RoundWindow(Handle);
        // Re-assert topmost on every open so the popup also shows above borderless fullscreen games.
        SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // NOSIZE | NOMOVE | NOACTIVATE
        Activate();
        _refreshTimer.Start();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_menuOpen || StayOpen) return;
        HidePopup();
    }

    private void HidePopup()
    {
        _refreshTimer.Stop();
        LastHidden = DateTime.UtcNow;
        Hide();
    }

    private void OnMenuOpenChanged(bool open)
    {
        _menuOpen = open;
        if (open) return;
        // The menu closed: if focus went to another app meanwhile, close the popup too.
        BeginInvoke(() =>
        {
            if (Visible && !StayOpen && ActiveForm != this) HidePopup();
        });
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Visible) PlaceNearTray();
    }

    private void PlaceNearTray()
    {
        int margin = S(12);
        Location = new Point(_workArea.Right - Width - margin, _workArea.Bottom - Height - margin);
    }

    private void Rebuild(bool force)
    {
        List<AudioApp> apps;
        List<OutputDevice> devices;
        var routes = new Dictionary<string, string>();
        try
        {
            apps = AudioCatalog.GetApps();
            devices = AudioCatalog.GetDevices();
            foreach (var app in apps)
            {
                string current = "";
                try { current = AudioPolicy.GetDevice(app.Pids[0]); } catch { }
                routes[app.ExeName] = current;
            }
        }
        catch
        {
            return;
        }

        // An app that keeps playing on a device other than the one it is routed to has not picked up
        // the change (games often choose their device once, at startup). Flag it on its card.
        var notes = new Dictionary<string, string?>();
        string defaultId = AudioCatalog.GetDefaultDeviceId();
        foreach (var app in apps)
        {
            string wanted = devices.Any(d => SameId(d.Id, routes[app.ExeName])) ? routes[app.ExeName] : defaultId;
            bool justPicked = _lastPick.TryGetValue(app.ExeName, out var at) && (DateTime.UtcNow - at).TotalSeconds < 3;
            bool stuck = app.ActiveDeviceIds.Length > 0 && !app.ActiveDeviceIds.Any(id => SameId(id, wanted)) && !justPicked;
            if (ForceNote && app == apps[0]) stuck = true;
            string actual = devices.FirstOrDefault(d => app.ActiveDeviceIds.Any(id => SameId(id, d.Id)))?.Name ?? "another device";
            notes[app.ExeName] = stuck ? $"Restart its audio to apply – still playing on {actual}" : null;
        }

        int dpi = Dpi;
        string signature = string.Join("|", apps.Select(a => a.ExeName + "=" + routes[a.ExeName] + (notes[a.ExeName] is null ? "" : "!")))
                           + "//" + string.Join("|", devices.Select(d => d.Id))
                           + "//" + Theme.Dark + dpi;
        if (!force && (signature == _signature || _menuOpen)) return;
        _signature = signature;

        int width = S(ContentWidth);
        SuspendLayout();
        foreach (Control old in _layout.Controls.Cast<Control>().ToArray())
        {
            _layout.Controls.Remove(old);
            old.Dispose();
        }

        // Padding only adds space on the right and bottom of an auto-sized form, so offset the content too.
        int pad = S(16);
        Padding = new Padding(pad);
        _layout.Location = new Point(pad, pad - S(2));

        _layout.Controls.Add(new Header(width, dpi));
        foreach (var app in apps)
        {
            string exe = app.ExeName;
            _layout.Controls.Add(new AppRow(app, devices, routes[exe], notes[exe], width, dpi,
                id =>
                {
                    _lastPick[exe] = DateTime.UtcNow; // give the app a moment to move before flagging it
                    Router.Assign(_settings, exe, id);
                }, OnMenuOpenChanged));
        }
        if (apps.Count == 0) _layout.Controls.Add(new EmptyCard(width, dpi));
        _layout.Controls.Add(new HotkeyHint(_settings.Hotkey, "moves the focused app to the next device", width, dpi));
        ResumeLayout(true);
    }

    private static bool SameId(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}
