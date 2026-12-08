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

/// <summary>One app: icon, name, and a pill button that opens the device menu.</summary>
internal sealed class AppRow : PaintedControl
{
    private readonly AudioApp _app;
    private readonly List<OutputDevice> _devices;
    private readonly Action<string> _onPick;
    private readonly Action<bool> _onMenuOpenChanged;
    private readonly Image? _icon;
    private string _currentId;
    private bool _hover;

    public ContextMenuStrip? Menu { get; private set; }

    public AppRow(AudioApp app, List<OutputDevice> devices, string currentId, int width, int dpi,
        Action<string> onPick, Action<bool> onMenuOpenChanged) : base(dpi)
    {
        _app = app;
        _devices = devices;
        _currentId = devices.Any(d => SameId(d.Id, currentId)) ? currentId : "";
        _onPick = onPick;
        _onMenuOpenChanged = onMenuOpenChanged;
        Size = new Size(width, S(60));
        Margin = new Padding(0, 0, 0, S(6));
        _icon = LoadIcon(app.Path, S(32));
    }

    private Rectangle PillRect
    {
        get
        {
            int w = S(236), h = S(32);
            return new Rectangle(Width - w - S(14), (Height - h) / 2, w, h);
        }
    }

    private string CurrentName =>
        _currentId == "" ? "System default" : _devices.First(d => SameId(d.Id, _currentId)).Name;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Prepare(e);
        Gfx.FillRounded(g, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), S(8), Theme.Card, Theme.Border);

        if (_currentId != "")
            Gfx.FillRounded(g, new RectangleF(S(4), S(21), S(3), Height - S(42)), S(1.5f), Theme.Accent);

        int iconSize = S(32);
        var iconRect = new Rectangle(S(16), (Height - iconSize) / 2, iconSize, iconSize);
        if (_icon is not null) g.DrawImage(_icon, iconRect);

        var pill = PillRect;
        int textLeft = iconRect.Right + S(12);
        int textWidth = pill.Left - S(12) - textLeft;
        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                                      TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, _app.DisplayName, F(FontKind.Name),
            new Rectangle(textLeft, Height / 2 - S(19), textWidth, S(20)), Theme.Text, Theme.Card, flags);
        TextRenderer.DrawText(g, _app.ExeName + ".exe", F(FontKind.Small),
            new Rectangle(textLeft, Height / 2 + S(1), textWidth, S(17)), Theme.SubText, Theme.Card, flags);

        var fill = _hover ? Theme.FieldHover : Theme.Field;
        Gfx.FillRounded(g, new RectangleF(pill.X + 0.5f, pill.Y + 0.5f, pill.Width - 1, pill.Height - 1), S(6), fill, Theme.Border);
        TextRenderer.DrawText(g, CurrentName, F(FontKind.Body),
            new Rectangle(pill.Left + S(10), pill.Top, pill.Width - S(36), pill.Height),
            _currentId == "" ? Theme.SubText : Theme.Text, fill, flags);

        float cx = pill.Right - S(15), cy = pill.Top + pill.Height / 2f, a = S(4);
        using var pen = new Pen(Theme.SubText, Math.Max(1.3f, S(1.3f))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, [new PointF(cx - a, cy - a / 2), new PointF(cx, cy + a / 2), new PointF(cx + a, cy - a / 2)]);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool hover = PillRect.Contains(e.Location);
        if (hover == _hover) return;
        _hover = hover;
        Cursor = hover ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_hover) return;
        _hover = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && PillRect.Contains(e.Location)) ShowMenu();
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
        if (disposing) _icon?.Dispose();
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
