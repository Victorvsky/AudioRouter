namespace AudioRouter;

/// <summary>The popup shown from the tray: one row per app with a device picker.</summary>
internal sealed class MixerForm : Form
{
    private static readonly Color Background = Color.FromArgb(32, 32, 32);
    private static readonly Color Border = Color.FromArgb(70, 70, 70);
    private static readonly Color Muted = Color.FromArgb(170, 170, 170);

    private readonly Settings _settings;
    private readonly TableLayoutPanel _table;
    private readonly Label _empty;
    private readonly System.Windows.Forms.Timer _timer;
    private string _signature = "";

    public DateTime LastHidden { get; private set; } = DateTime.MinValue;

    public MixerForm(Settings settings)
    {
        _settings = settings;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Background;
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9.5f);
        Padding = new Padding(16);

        var layout = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
        };

        var title = new Label
        {
            Text = "Audio output per app",
            Font = new Font("Segoe UI Semibold", 11f),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10),
        };

        _table = new TableLayoutPanel
        {
            ColumnCount = 3,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0),
        };

        _empty = new Label
        {
            Text = "No apps have audio open right now.\nStart playing something and it will appear here.",
            ForeColor = Muted,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 4),
        };

        var hint = new Label
        {
            Text = $"{settings.Hotkey} moves the focused app to the next device.",
            ForeColor = Muted,
            Font = new Font("Segoe UI", 8.5f),
            AutoSize = true,
            Margin = new Padding(0, 12, 0, 0),
        };

        layout.Controls.AddRange([title, _table, _empty, hint]);
        Controls.Add(layout);

        _timer = new System.Windows.Forms.Timer { Interval = 2000 };
        _timer.Tick += (_, _) => RefreshRows(force: false);
    }

    public void ShowNearTray()
    {
        RefreshRows(force: true);
        Show();
        PlaceNearTray();
        Activate();
        _timer.Start();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        _timer.Stop();
        LastHidden = DateTime.UtcNow;
        Hide();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Visible) PlaceNearTray();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Border);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    private void PlaceNearTray()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        int margin = LogicalToDeviceUnits(12);
        Location = new Point(area.Right - Width - margin, area.Bottom - Height - margin);
    }

    private void RefreshRows(bool force)
    {
        List<AudioApp> apps;
        List<OutputDevice> devices;
        try
        {
            apps = AudioCatalog.GetApps();
            devices = AudioCatalog.GetDevices();
        }
        catch
        {
            return;
        }

        string signature = string.Join("|", apps.Select(a => a.ExeName)) + "//" + string.Join("|", devices.Select(d => d.Id));
        if (!force)
        {
            if (signature == _signature) return;
            if (_table.Controls.OfType<ComboBox>().Any(c => c.DroppedDown)) return;
        }
        _signature = signature;

        SuspendLayout();
        foreach (Control old in _table.Controls.Cast<Control>().ToArray())
        {
            _table.Controls.Remove(old);
            old.Dispose();
        }
        _table.RowCount = 0;

        int iconSize = LogicalToDeviceUnits(24);
        foreach (var app in apps)
        {
            var icon = new PictureBox
            {
                Size = new Size(iconSize, iconSize),
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = LoadIcon(app.Path),
                Margin = new Padding(0, 6, 10, 6),
                Anchor = AnchorStyles.Left,
            };

            var name = new Label
            {
                Text = app.DisplayName,
                AutoSize = true,
                AutoEllipsis = true,
                MaximumSize = new Size(LogicalToDeviceUnits(220), 0),
                Margin = new Padding(0, 6, 16, 6),
                Anchor = AnchorStyles.Left,
            };

            var picker = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(48, 48, 48),
                ForeColor = Color.White,
                Width = LogicalToDeviceUnits(280),
                Margin = new Padding(0, 4, 0, 4),
                Anchor = AnchorStyles.Left,
            };
            picker.Items.Add(new OutputDevice("", "System default"));
            foreach (var device in devices) picker.Items.Add(device);

            string current = "";
            try { current = AudioPolicy.GetDevice(app.Pids[0]); } catch { }
            int index = devices.FindIndex(d => string.Equals(d.Id, current, StringComparison.OrdinalIgnoreCase));
            picker.SelectedIndex = index + 1; // 0 is "System default"

            string exe = app.ExeName;
            picker.SelectionChangeCommitted += (_, _) =>
            {
                if (picker.SelectedItem is OutputDevice chosen)
                    Router.Assign(_settings, exe, chosen.Id);
            };

            _table.Controls.Add(icon);
            _table.Controls.Add(name);
            _table.Controls.Add(picker);
        }

        _table.Visible = apps.Count > 0;
        _empty.Visible = apps.Count == 0;
        ResumeLayout(true);
    }

    private static Image? LoadIcon(string? path)
    {
        try
        {
            if (path is not null)
            {
                using var icon = Icon.ExtractAssociatedIcon(path);
                if (icon is not null) return icon.ToBitmap();
            }
        }
        catch { }
        return SystemIcons.Application.ToBitmap();
    }
}
