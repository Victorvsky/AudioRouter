using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace AudioRouter;

/// <summary>
/// The app icon: a speaker whose sound splits into two routes, on a violet-to-cyan tile.
/// Drawn in code so the tray icon is crisp at any size; <see cref="WriteIco"/> exports app.ico for the exe.
/// </summary>
internal static class AppIcon
{
    public static Bitmap Draw(int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        float u = size / 32f;

        // Tile
        var tile = new RectangleF(1 * u, 1 * u, 30 * u, 30 * u);
        using (var path = Gfx.Rounded(tile, 7.5f * u))
        using (var gradient = new LinearGradientBrush(new PointF(0, 0), new PointF(size, size),
                   Color.FromArgb(132, 76, 255), Color.FromArgb(0, 200, 255)))
        {
            g.FillPath(gradient, path);
            // Soft highlight along the top edge
            using var shine = new LinearGradientBrush(new PointF(0, 0), new PointF(0, size),
                Color.FromArgb(70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255));
            g.FillPath(shine, path);
        }

        // Speaker
        using var white = new SolidBrush(Color.White);
        using (var speaker = new GraphicsPath())
        {
            speaker.AddPolygon(
            [
                new PointF(6 * u, 13 * u), new PointF(9.5f * u, 13 * u), new PointF(14.5f * u, 8.5f * u),
                new PointF(14.5f * u, 23.5f * u), new PointF(9.5f * u, 19 * u), new PointF(6 * u, 19 * u),
            ]);
            using var outline = new Pen(Color.White, 1.6f * u) { LineJoin = LineJoin.Round };
            g.FillPath(white, speaker);
            g.DrawPath(outline, speaker); // rounds the corners
        }

        // Two routes branching out to their destinations
        using var route = new Pen(Color.White, 2.3f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawBezier(route, 17.5f * u, 16 * u, 21 * u, 16 * u, 20 * u, 10 * u, 24 * u, 10 * u);
        g.DrawBezier(route, 17.5f * u, 16 * u, 21 * u, 16 * u, 20 * u, 22 * u, 24 * u, 22 * u);
        float dot = 2.6f * u;
        g.FillEllipse(white, 25 * u - dot, 10 * u - dot, dot * 2, dot * 2);
        g.FillEllipse(white, 25 * u - dot, 22 * u - dot, dot * 2, dot * 2);

        return bitmap;
    }

    /// <summary>An icon handle-backed <see cref="Icon"/> at the given pixel size, for the tray.</summary>
    public static Icon Create(int size)
    {
        using var bitmap = Draw(size);
        return Icon.FromHandle(bitmap.GetHicon());
    }

    /// <summary>Writes a multi-size .ico (PNG-compressed frames).</summary>
    public static void WriteIco(string path)
    {
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        var frames = sizes.Select(size =>
        {
            using var bitmap = Draw(size);
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }).ToArray();

        using var file = new BinaryWriter(File.Create(path));
        file.Write((short)0);
        file.Write((short)1);
        file.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            file.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
            file.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
            file.Write((byte)0);
            file.Write((byte)0);
            file.Write((short)1);
            file.Write((short)32);
            file.Write(frames[i].Length);
            file.Write(offset);
            offset += frames[i].Length;
        }
        foreach (var frame in frames) file.Write(frame);
    }
}
