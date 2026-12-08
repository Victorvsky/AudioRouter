using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AudioRouter;

/// <summary>Colours and fonts that follow the Windows light/dark setting and accent colour.</summary>
internal static class Theme
{
    public static bool Dark { get; private set; } = true;
    public static Color Window { get; private set; }
    public static Color Card { get; private set; }
    public static Color Field { get; private set; }
    public static Color FieldHover { get; private set; }
    public static Color Border { get; private set; }
    public static Color Text { get; private set; }
    public static Color SubText { get; private set; }
    public static Color Accent { get; private set; }
    public static Color Warning => Dark ? Color.FromArgb(252, 200, 80) : Color.FromArgb(157, 93, 0);

    private static readonly Dictionary<(FontKind, int), Font> Fonts = new();

    /// <summary>
    /// Fonts are sized in pixels for a specific monitor DPI, so text stays in proportion when the
    /// popup opens on a monitor whose scaling differs from the primary one.
    /// </summary>
    public static Font Get(FontKind kind, int dpi)
    {
        if (Fonts.TryGetValue((kind, dpi), out var font)) return font;
        var (preferred, fallback, points) = kind switch
        {
            FontKind.Title => ("Segoe UI Variable Display Semib", "Segoe UI Semibold", 13f),
            FontKind.Name => ("Segoe UI Variable Text Semibold", "Segoe UI Semibold", 10f),
            FontKind.Small => ("Segoe UI Variable Text", "Segoe UI", 8.5f),
            _ => ("Segoe UI Variable Text", "Segoe UI", 9.5f),
        };
        return Fonts[(kind, dpi)] = MakeFont(preferred, fallback, points * dpi / 72f);
    }

    static Theme() => Reload();

    public static void Reload()
    {
        Dark = ReadDword(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme") == 0;
        if (Dark)
        {
            Window = Color.FromArgb(32, 32, 32);
            Card = Color.FromArgb(43, 43, 43);
            Field = Color.FromArgb(55, 55, 55);
            FieldHover = Color.FromArgb(66, 66, 66);
            Border = Color.FromArgb(60, 60, 60);
            Text = Color.FromArgb(255, 255, 255);
            SubText = Color.FromArgb(165, 165, 165);
        }
        else
        {
            Window = Color.FromArgb(243, 243, 243);
            Card = Color.FromArgb(255, 255, 255);
            Field = Color.FromArgb(244, 244, 244);
            FieldHover = Color.FromArgb(234, 234, 234);
            Border = Color.FromArgb(222, 222, 222);
            Text = Color.FromArgb(26, 26, 26);
            SubText = Color.FromArgb(96, 96, 96);
        }

        // AccentColor is stored as 0xAABBGGRR.
        int? abgr = ReadDword(@"Software\Microsoft\Windows\DWM", "AccentColor");
        Accent = abgr is int v
            ? Color.FromArgb(v & 0xFF, (v >> 8) & 0xFF, (v >> 16) & 0xFF)
            : Color.FromArgb(76, 194, 255);
        // A very dark accent disappears on the dark card; lift it.
        if (Dark && Accent.GetBrightness() < 0.45f)
            Accent = ControlPaint.Light(Accent, 0.9f);
    }

    private static int? ReadDword(string keyPath, string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            return key?.GetValue(name) as int?;
        }
        catch
        {
            return null;
        }
    }

    private static Font MakeFont(string preferred, string fallback, float pixels)
    {
        var font = new Font(preferred, pixels, FontStyle.Regular, GraphicsUnit.Pixel);
        if (string.Equals(font.Name, preferred, StringComparison.OrdinalIgnoreCase)) return font;
        font.Dispose();
        return new Font(fallback, pixels, FontStyle.Regular, GraphicsUnit.Pixel);
    }
}

internal enum FontKind { Title, Name, Body, Small }

internal static class Gfx
{
    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRounded(Graphics g, RectangleF r, float radius, Color fill, Color? border = null)
    {
        using var path = Rounded(r, radius);
        using var brush = new SolidBrush(fill);
        g.FillPath(brush, path);
        if (border is Color b)
        {
            using var pen = new Pen(b);
            g.DrawPath(pen, path);
        }
    }

    /// <summary>Asks Windows 11 for rounded corners and a themed border. Returns false on older Windows.</summary>
    public static bool RoundWindow(IntPtr handle)
    {
        int round = 2; // DWMWCP_ROUND
        bool ok = DwmSetWindowAttribute(handle, 33, ref round, sizeof(int)) >= 0;
        var c = Theme.Border;
        int colorRef = c.R | (c.G << 8) | (c.B << 16);
        DwmSetWindowAttribute(handle, 34, ref colorRef, sizeof(int));
        return ok;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
