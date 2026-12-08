using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace AudioRouter;

internal abstract class PaintedControl : Control
{
    private readonly int _dpi;

    protected PaintedControl(int dpi)
    {
        _dpi = dpi;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected int S(float logical) => (int)Math.Round(logical * _dpi / 96f);

    protected Font F(FontKind kind) => Theme.Get(kind, _dpi);

    protected Graphics Prepare(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Theme.Window);
        return g;
    }
}

/// <summary>One app: icon, name, a pill button that opens the device menu, and a volume slider.</summary>
internal sealed class AppRow : PaintedControl
{
    private enum Zone { None, Pill, Slider, Mute }

    private readonly AudioApp _app;
    private readonly List<OutputDevice> _devices;
    private readonly Action<string> _onPick;
    private readonly Action<bool> _onMenuOpenChanged;
    private readonly Image? _icon;
    private string _currentId;
    private Zone _hover;
    private float _volume;
    private bool _muted;
    private bool _dragging;
    private AppVolume? _dragVolume;
    private readonly string? _note;

    public ContextMenuStrip? Menu { get; private set; }

    public AppRow(AudioApp app, List<OutputDevice> devices, string currentId, string? note, int width, int dpi,
        Action<string> onPick, Action<bool> onMenuOpenChanged) : base(dpi)
    {
        _note = note;
        _app = app;
        _devices = devices;
        _currentId = devices.Any(d => SameId(d.Id, currentId)) ? currentId : "";
        _onPick = onPick;
        _onMenuOpenChanged = onMenuOpenChanged;
        _volume = app.Volume;
        _muted = app.Muted;
        Size = new Size(width, S(96) + (note is null ? 0 : S(24)));
        Margin = new Padding(0, 0, 0, S(6));
        _icon = LoadIcon(app.Path, S(32));
    }

    // The card has two lines: the app line (60 logical px tall) and the volume line below it.
    private int AppLineHeight => S(60);
    private int VolumeLineY => S(73);
    private int TextLeft => S(16) + S(32) + S(12);

    private Rectangle PillRect
    {
        get
        {
            int w = S(236), h = S(32);
            return new Rectangle(Width - w - S(14), (AppLineHeight - h) / 2, w, h);
        }
    }

    private Rectangle MuteRect => new(S(16) + S(4), VolumeLineY - S(12), S(24), S(24));
    private int TrackLeft => TextLeft + S(2);
    private int TrackRight => Width - S(14) - S(48);
    private Rectangle SliderHitRect => Rectangle.FromLTRB(TrackLeft - S(10), VolumeLineY - S(13), TrackRight + S(10), VolumeLineY + S(13));

    private string CurrentName =>
        _currentId == "" ? "System default" : _devices.First(d => SameId(d.Id, _currentId)).Name;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Prepare(e);
        Gfx.FillRounded(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), S(8), Theme.Card, Theme.Border);

        if (_currentId != "")
            Gfx.FillRounded(g, new RectangleF(S(4), S(19), S(3), AppLineHeight - S(38)), S(1.5f), Theme.Accent);

        int iconSize = S(32), mid = AppLineHeight / 2;
        var iconRect = new Rectangle(S(16), mid - iconSize / 2, iconSize, iconSize);
        if (_icon is not null) g.DrawImage(_icon, iconRect);

        var pill = PillRect;
        int textWidth = pill.Left - S(12) - TextLeft;
        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                                      TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, _app.DisplayName, F(FontKind.Name),
            new Rectangle(TextLeft, mid - S(19), textWidth, S(20)), Theme.Text, Theme.Card, flags);
        TextRenderer.DrawText(g, _app.ExeName + ".exe", F(FontKind.Small),
            new Rectangle(TextLeft, mid + S(1), textWidth, S(17)), Theme.SubText, Theme.Card, flags);

        var fill = _hover == Zone.Pill ? Theme.FieldHover : Theme.Field;
        Gfx.FillRounded(g, new RectangleF(pill.X + 0.5f, pill.Y + 0.5f, pill.Width - 1, pill.Height - 1), S(6), fill, Theme.Border);
        TextRenderer.DrawText(g, CurrentName, F(FontKind.Body),
            new Rectangle(pill.Left + S(10), pill.Top, pill.Width - S(36), pill.Height),
            _currentId == "" ? Theme.SubText : Theme.Text, fill, flags);

        float cx = pill.Right - S(15), cy = pill.Top + pill.Height / 2f, a = S(4);
        using (var pen = new Pen(Theme.SubText, Math.Max(1.3f, S(1.3f))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, [new PointF(cx - a, cy - a / 2), new PointF(cx, cy + a / 2), new PointF(cx + a, cy - a / 2)]);

        PaintVolumeLine(g);

        if (_note is not null)
        {
            // Third line: the app has not moved to the chosen device yet.
            int y = S(102);
            float r = S(3.5f), dotX = MuteRect.Left + MuteRect.Width / 2f;
            using (var brush = new SolidBrush(Theme.Warning))
                g.FillEllipse(brush, dotX - r, y - r, r * 2, r * 2);
            TextRenderer.DrawText(g, _note, F(FontKind.Small),
                new Rectangle(TrackLeft, y - S(10), Width - S(14) - TrackLeft, S(20)), Theme.Warning, Theme.Card, flags);
        }
    }

    private void PaintVolumeLine(Graphics g)
    {
        int y = VolumeLineY;
        float u = S(100) / 100f;

        // Mute button: a small speaker, with waves by loudness or a cross when muted.
        var mute = MuteRect;
        if (_hover == Zone.Mute)
            Gfx.FillRounded(g, new RectangleF(mute.X, mute.Y, mute.Width, mute.Height), S(4), Theme.FieldHover);
        var glyph = _muted ? Theme.SubText : Theme.Text;
        float sx = mute.Left + mute.Width / 2f + 1.5f * u, sy = y;
        using (var brush = new SolidBrush(glyph))
            g.FillPolygon(brush,
            [
                new PointF(sx - 8 * u, sy - 2.5f * u), new PointF(sx - 5 * u, sy - 2.5f * u), new PointF(sx - 1.5f * u, sy - 6 * u),
                new PointF(sx - 1.5f * u, sy + 6 * u), new PointF(sx - 5 * u, sy + 2.5f * u), new PointF(sx - 8 * u, sy + 2.5f * u),
            ]);
        using (var pen = new Pen(glyph, Math.Max(1.3f, 1.4f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            if (_muted || _volume <= 0.001f)
            {
                g.DrawLine(pen, sx + 1.5f * u, sy - 3 * u, sx + 7 * u, sy + 3 * u);
                g.DrawLine(pen, sx + 1.5f * u, sy + 3 * u, sx + 7 * u, sy - 3 * u);
            }
            else
            {
                g.DrawArc(pen, sx - 5 * u, sy - 3.5f * u, 7 * u, 7 * u, -50, 100);
                if (_volume > 0.5f) g.DrawArc(pen, sx - 8.5f * u, sy - 7 * u, 14 * u, 14 * u, -50, 100);
            }
        }

        // Track, filled part and thumb.
        int left = TrackLeft, right = TrackRight;
        float thumbX = left + (right - left) * _volume;
        float trackH = S(4);
        var active = _muted ? Theme.SubText : Theme.Accent;
        Gfx.FillRounded(g, new RectangleF(left, y - trackH / 2, right - left, trackH), trackH / 2, Theme.Dark ? Color.FromArgb(90, 90, 90) : Color.FromArgb(200, 200, 200));
        if (thumbX - left > trackH)
            Gfx.FillRounded(g, new RectangleF(left, y - trackH / 2, thumbX - left, trackH), trackH / 2, active);

        float outer = S(9), inner = _dragging ? S(4) : _hover == Zone.Slider ? S(6) : S(5);
        using (var brush = new SolidBrush(Theme.Dark ? Color.FromArgb(69, 69, 69) : Color.White))
            g.FillEllipse(brush, thumbX - outer, y - outer, outer * 2, outer * 2);
        using (var pen = new Pen(Theme.Dark ? Color.FromArgb(30, 30, 30) : Color.FromArgb(200, 200, 200)))
            g.DrawEllipse(pen, thumbX - outer, y - outer, outer * 2, outer * 2);
        using (var brush = new SolidBrush(active))
            g.FillEllipse(brush, thumbX - inner, y - inner, inner * 2, inner * 2);

        TextRenderer.DrawText(g, $"{(int)Math.Round(_volume * 100)}%", F(FontKind.Body),
            new Rectangle(right + S(12), y - S(11), Width - S(14) - right - S(12), S(22)),
            _muted ? Theme.SubText : Theme.Text, Theme.Card,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    private Zone HitTest(Point p) =>
        PillRect.Contains(p) ? Zone.Pill :
        MuteRect.Contains(p) ? Zone.Mute :
        SliderHitRect.Contains(p) ? Zone.Slider : Zone.None;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            SetVolumeFromX(e.X);
            return;
        }
        var zone = HitTest(e.Location);
        if (zone == _hover) return;
        _hover = zone;
        Cursor = zone is Zone.Pill or Zone.Mute ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover == Zone.None) return;
        _hover = Zone.None;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        switch (HitTest(e.Location))
        {
            case Zone.Pill:
                ShowMenu();
                break;
            case Zone.Mute:
                _muted = !_muted;
                using (var volume = AppVolume.Open(_app.ExeName)) volume.SetMute(_muted);
                Invalidate();
                break;
            case Zone.Slider:
                // Keep the app's audio sessions open for the whole drag so every mouse move is cheap.
                _dragVolume = AppVolume.Open(_app.ExeName);
                _dragging = true;
                SetVolumeFromX(e.X);
                break;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_dragging) return;
        _dragging = false;
        _dragVolume?.Dispose();
        _dragVolume = null;
        Invalidate();
    }

    private void SetVolumeFromX(int x)
    {
        _volume = Math.Clamp((x - TrackLeft) / (float)(TrackRight - TrackLeft), 0f, 1f);
        if (_muted && _volume > 0)
        {
            _muted = false;
            _dragVolume?.SetMute(false);
        }
        _dragVolume?.SetVolume(_volume);
        Invalidate();
    }

    public void ShowMenu()
    {
        var pill = PillRect;
        var renderer = new MenuRenderer();
        var menu = new ContextMenuStrip
        {
            Renderer = renderer,
            ShowImageMargin = false,
            ShowCheckMargin = true,
            BackColor = Theme.Card,
            ForeColor = Theme.Text,
            // WinForms rescales a menu's font itself when it opens on a monitor with different scaling,
            // so start from the system DPI rather than the target monitor's.
            Font = Theme.Get(FontKind.Body, (int)GetDpiForSystem()),
            MinimumSize = new Size(pill.Width, 0),
        };

        foreach (var device in _devices.Prepend(new OutputDevice("", "System default")))
        {
            var item = new ToolStripMenuItem(device.Name)
            {
                Checked = SameId(device.Id, _currentId),
                Padding = new Padding(0, S(5), S(8), S(5)),
            };
            string id = device.Id;
            item.Click += (_, _) =>
            {
                _currentId = id;
                Invalidate();
                _onPick(id);
            };
            menu.Items.Add(item);
        }

        // The drop-down ignores its own top padding, so space the first and last items instead.
        menu.Items[0].Margin = new Padding(0, S(4), 0, 0);
        menu.Items[^1].Margin = new Padding(0, 0, 0, S(4));

        menu.Opened += (_, _) => renderer.Rounded = Gfx.RoundWindow(menu.Handle);
        menu.Closed += (_, _) =>
        {
            _onMenuOpenChanged(false);
            BeginInvoke(menu.Dispose);
        };

        Menu = menu;
        _onMenuOpenChanged(true);
        menu.Show(this, new Point(pill.Left, pill.Bottom + S(4)));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _icon?.Dispose();
            _dragVolume?.Dispose();
        }
        base.Dispose(disposing);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    private static bool SameId(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static Image? LoadIcon(string? path, int size)
    {
        try
        {
            if (path is not null)
            {
                using var icon = Icon.ExtractIcon(path, 0, size) ?? Icon.ExtractAssociatedIcon(path);
                if (icon is not null) return icon.ToBitmap();
            }
        }
        catch { }
        return SystemIcons.Application.ToBitmap();
    }
}

/// <summary>Title and subtitle at the top of the popup.</summary>
internal sealed class Header : PaintedControl
{
    public Header(int width, int dpi) : base(dpi)
    {
        Size = new Size(width, S(46));
        Margin = new Padding(0, 0, 0, S(12));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Prepare(e);
        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, "Audio Router", F(FontKind.Title), new Rectangle(S(1), 0, Width, S(26)), Theme.Text, Theme.Window, flags);
        TextRenderer.DrawText(g, "Choose where each app plays", F(FontKind.Body), new Rectangle(S(1), S(26), Width, S(20)), Theme.SubText, Theme.Window, flags);
    }
}

/// <summary>Shown instead of rows when nothing has audio open.</summary>
internal sealed class EmptyCard : PaintedControl
{
    public EmptyCard(int width, int dpi) : base(dpi)
    {
        Size = new Size(width, S(84));
        Margin = new Padding(0, 0, 0, S(6));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Prepare(e);
        Gfx.FillRounded(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), S(8), Theme.Card, Theme.Border);
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, "Nothing is playing", F(FontKind.Name),
            new Rectangle(0, Height / 2 - S(22), Width, S(22)), Theme.Text, Theme.Card, flags);
        TextRenderer.DrawText(g, "Apps appear here once they open audio.", F(FontKind.Small),
            new Rectangle(0, Height / 2 + S(1), Width, S(18)), Theme.SubText, Theme.Card, flags);
    }
}

/// <summary>Footer line that draws the hotkey as key caps followed by a description.</summary>
internal sealed class HotkeyHint : PaintedControl
{
    private readonly string[] _keys;
    private readonly string _text;

    public HotkeyHint(string hotkey, string text, int width, int dpi) : base(dpi)
    {
        _keys = hotkey.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        _text = text;
        Size = new Size(width, S(24));
        Margin = new Padding(0, S(6), 0, 0);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Prepare(e);
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                      TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        int x = S(2), h = S(20), y = (Height - h) / 2;
        foreach (string key in _keys)
        {
            int w = Math.Max(h, TextRenderer.MeasureText(g, key, F(FontKind.Small), Size.Empty, flags).Width + S(12));
            Gfx.FillRounded(g, new RectangleF(x + 0.5f, y + 0.5f, w - 1, h - 1), S(4), Theme.Field, Theme.Border);
            TextRenderer.DrawText(g, key, F(FontKind.Small), new Rectangle(x, y, w, h), Theme.Text, Theme.Field, flags);
            x += w + S(4);
        }
        TextRenderer.DrawText(g, _text, F(FontKind.Small), new Rectangle(x + S(4), 0, Width - x - S(4), Height), Theme.SubText, Theme.Window,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }
}

/// <summary>Draws the device menu in the app's theme instead of the default light WinForms look.</summary>
internal sealed class MenuRenderer : ToolStripProfessionalRenderer
{
    /// <summary>True when Windows draws the rounded border itself, so no square one is painted.</summary>
    public bool Rounded { get; set; }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(Theme.Card);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (Rounded) return;
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Gfx.FillRounded(e.Graphics, new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2), 4, Theme.FieldHover);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = Theme.Text;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = e.ImageRectangle;
        float cx = r.Left + r.Width / 2f, cy = e.Item.Height / 2f, u = r.Height / 16f;
        using var pen = new Pen(Theme.Accent, Math.Max(1.6f, 1.8f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, [new PointF(cx - 4.5f * u, cy), new PointF(cx - 1.5f * u, cy + 3 * u), new PointF(cx + 5 * u, cy - 4 * u)]);
    }
}
