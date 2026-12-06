#:property TargetFramework=net10.0-windows
#:property PublishAot=false
#:property UseWindowsForms=true

// Draws the program icon (app.ico): a sorted list of overlay badges with an up/down arrow.
// Run from the repository root:  dotnet run --file tools/MakeIcon.cs
// Writes app.ico (16-256 px) and app-preview.png (all sizes side by side, for a look; not committed).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

var sizes = new[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
var images = new List<(int size, byte[] png)>();
foreach (var s in sizes)
{
    using var bmp = Draw(s);
    using var ms = new MemoryStream();
    bmp.Save(ms, ImageFormat.Png);
    images.Add((s, ms.ToArray()));
}

// ICO: header, directory, then the PNG images (Windows Vista and later read PNG entries)
using (var f = new BinaryWriter(File.Create("app.ico")))
{
    f.Write((short)0);
    f.Write((short)1);
    f.Write((short)images.Count);
    var offset = 6 + 16 * images.Count;
    foreach (var (size, png) in images)
    {
        f.Write((byte)(size >= 256 ? 0 : size));
        f.Write((byte)(size >= 256 ? 0 : size));
        f.Write((byte)0);
        f.Write((byte)0);
        f.Write((short)1);
        f.Write((short)32);
        f.Write(png.Length);
        f.Write(offset);
        offset += png.Length;
    }

    foreach (var (_, png) in images) f.Write(png);
}

using (var preview = new Bitmap(sizes.Sum() + 10 * sizes.Length + 10, 276))
using (var g = Graphics.FromImage(preview))
{
    g.Clear(Color.FromArgb(240, 240, 240));
    var x = 10;
    foreach (var s in sizes)
    {
        using var b = Draw(s);
        g.DrawImage(b, x, 10, s, s);
        x += s + 10;
    }

    preview.Save("app-preview.png", ImageFormat.Png);
}

Console.WriteLine("Wrote app.ico and app-preview.png");

static Bitmap Draw(int size)
{
    var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using var g = Graphics.FromImage(bmp);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    g.Clear(Color.Transparent);

    // Everything is drawn on a 256-unit canvas and scaled
    var k = size / 256f;
    g.ScaleTransform(k, k);
    var small = size <= 24;

    // Tile
    using (var path = RoundRect(new RectangleF(12, 12, 232, 232), small ? 36 : 48))
    using (var brush = new LinearGradientBrush(new PointF(0, 12), new PointF(0, 244),
               Color.FromArgb(0x3B, 0x82, 0xD6), Color.FromArgb(0x1D, 0x4E, 0x96)))
        g.FillPath(brush, path);

    var badges = new[]
    {
        Color.FromArgb(0x2F, 0x9E, 0x44), // synced
        Color.FromArgb(0x1C, 0x7E, 0xD6), // syncing
        Color.FromArgb(0xE0, 0x31, 0x31) // error
    };

    // Rows: wider and taller when small, where the arrow is left out
    float rowX = small ? 36 : 36, rowW = small ? 184 : 148, rowH = small ? 52 : 46, gap = small ? 16 : 14;
    var top = (256 - (3 * rowH + 2 * gap)) / 2;

    for (var i = 0; i < 3; i++)
    {
        var y = top + i * (rowH + gap);
        using (var path = RoundRect(new RectangleF(rowX, y, rowW, rowH), rowH * 0.28f))
            g.FillPath(Brushes.White, path);

        var r = rowH * 0.34f;
        var cx = rowX + rowH * 0.5f;
        var cy = y + rowH / 2;
        using (var b = new SolidBrush(badges[i]))
            g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);

        if (!small)
        {
            DrawGlyph(g, i, cx, cy, r);
            using var line = new SolidBrush(Color.FromArgb(0xC5, 0xD0, 0xDE));
            g.FillRectangle(line, cx + r + 12, cy - 5, rowW - (cx - rowX) - r - 26, 10);
        }
        else
        {
            using var line = new SolidBrush(Color.FromArgb(0xB0, 0xBE, 0xCF));
            g.FillRectangle(line, cx + r + 14, cy - 8, rowW - (cx - rowX) - r - 30, 16);
        }
    }

    // Up/down arrow
    if (!small)
    {
        using var pen = new Pen(Color.White, 14) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float ax = 210, a1 = top + 8, a2 = top + 3 * rowH + 2 * gap - 8;
        g.DrawLine(pen, ax, a1, ax, a2);
        g.DrawLines(pen, new[] { new PointF(ax - 18, a1 + 20), new PointF(ax, a1), new PointF(ax + 18, a1 + 20) });
        g.DrawLines(pen, new[] { new PointF(ax - 18, a2 - 20), new PointF(ax, a2), new PointF(ax + 18, a2 - 20) });
    }

    return bmp;
}

static void DrawGlyph(Graphics g, int kind, float cx, float cy, float r)
{
    using var pen = new Pen(Color.White, r * 0.32f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
    var s = r * 0.5f;
    switch (kind)
    {
        case 0: // check
            g.DrawLines(pen, new[] { new PointF(cx - s, cy), new PointF(cx - s * 0.25f, cy + s * 0.7f), new PointF(cx + s, cy - s * 0.6f) });
            break;
        case 1: // sync: two arcs
            g.DrawArc(pen, cx - s, cy - s, 2 * s, 2 * s, 200, 120);
            g.DrawArc(pen, cx - s, cy - s, 2 * s, 2 * s, 20, 120);
            break;
        default: // cross
            g.DrawLine(pen, cx - s * 0.75f, cy - s * 0.75f, cx + s * 0.75f, cy + s * 0.75f);
            g.DrawLine(pen, cx + s * 0.75f, cy - s * 0.75f, cx - s * 0.75f, cy + s * 0.75f);
            break;
    }
}

static GraphicsPath RoundRect(RectangleF r, float radius)
{
    var d = radius * 2;
    var p = new GraphicsPath();
    p.AddArc(r.X, r.Y, d, d, 180, 90);
    p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
    p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
    p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
    p.CloseFigure();
    return p;
}
