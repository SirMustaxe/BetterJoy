using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using BetterJoyForCemu.Properties;

namespace BetterJoyForCemu;

/// <summary>Which picture a controller slot shows.</summary>
public enum SlotArtKind
{
    ProController,
    JoyConLeft,
    JoyConRight,
    JoyConPairLeft,
    JoyConPairRight,
    Snes,
    DualSense,
    DualShock4
}

/// <summary>
/// Pictures for the "Connected controllers" slots: the controller's drawing, painted with its real body and
/// button colours (read from the controller's SPI memory) when known, and its name underneath, so it is clear at a
/// glance which controller sits in which slot. Generic drawings only, no brand logos (they are trademarks).
/// Results are cached per kind/name/colour, since slots refresh on every battery change.
/// </summary>
public static class ControllerSlotArt
{
    private const int Width = 204;   // 2x the slot button, drawn with Zoom layout
    private const int Height = 124;
    private const int TextBand = 34;

    private static readonly ConcurrentDictionary<string, Bitmap> Cache = new();
    private static readonly ConcurrentDictionary<SlotArtKind, (Bitmap Image, Rectangle Bounds)> Sources = new();

    public static string NameFor(SlotArtKind kind) => kind switch
    {
        SlotArtKind.ProController => "Pro Controller",
        SlotArtKind.JoyConLeft => Loc.Pick("Joy-Con (E)", "Joy-Con (L)"),
        SlotArtKind.JoyConRight => Loc.Pick("Joy-Con (D)", "Joy-Con (R)"),
        SlotArtKind.JoyConPairLeft or SlotArtKind.JoyConPairRight => Loc.Pick("Joy-Con (par)", "Joy-Con (pair)"),
        SlotArtKind.Snes => Loc.Pick("Comando SNES", "SNES Controller"),
        SlotArtKind.DualSense => "DualSense",
        SlotArtKind.DualShock4 => "DualShock 4",
        _ => ""
    };

    /// <summary>Slot picture for a Nintendo controller (colours from its SPI memory when available).</summary>
    public static Bitmap For(Joycon jc)
    {
        SlotArtKind kind = jc.isSnes ? SlotArtKind.Snes
            : jc.isPro ? SlotArtKind.ProController
            : jc.other != null ? (jc.isLeft ? SlotArtKind.JoyConPairLeft : SlotArtKind.JoyConPairRight)
            : jc.isLeft ? SlotArtKind.JoyConLeft : SlotArtKind.JoyConRight;
        return Render(kind, jc.BodyColor, jc.ButtonsColor);
    }

    public static Bitmap For(SonyController pad) =>
        Render(pad.Model == Controller.SonyModel.DualSense ? SlotArtKind.DualSense : SlotArtKind.DualShock4, Color.Empty, Color.Empty);

    public static Bitmap Render(SlotArtKind kind, Color body, Color buttons)
    {
        string key = $"{kind}|{Loc.IsPortuguese}|{body.ToArgb()}|{buttons.ToArgb()}";
        return Cache.GetOrAdd(key, _ => Draw(kind, body, buttons));
    }

    private static Bitmap Draw(SlotArtKind kind, Color body, Color buttons)
    {
        var (source, bounds) = Sources.GetOrAdd(kind, LoadSource);
        using Bitmap tinted = body.IsEmpty || body.A == 0 ? null : Tint(source, body, buttons);

        var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        var area = new Rectangle(10, 6, Width - 20, Height - TextBand - 8);
        float scale = Math.Min((float)area.Width / bounds.Width, (float)area.Height / bounds.Height);
        int w = (int)(bounds.Width * scale), h = (int)(bounds.Height * scale);
        var dest = new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        g.DrawImage(tinted ?? source, dest, bounds, GraphicsUnit.Pixel);

        using var font = new Font("Segoe UI", 19f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(Color.FromArgb(40, 48, 62));
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
        g.DrawString(NameFor(kind), font, brush, new RectangleF(0, Height - TextBand, Width, TextBand - 2), format);
        return bmp;
    }

    private static (Bitmap, Rectangle) LoadSource(SlotArtKind kind)
    {
        Bitmap src = kind switch
        {
            SlotArtKind.ProController => Resources.pro,
            SlotArtKind.JoyConLeft => Resources.jc_left_s,
            SlotArtKind.JoyConRight => Resources.jc_right_s,
            SlotArtKind.JoyConPairLeft => Resources.jc_left,
            SlotArtKind.JoyConPairRight => Resources.jc_right,
            SlotArtKind.Snes => Resources.snes,
            SlotArtKind.DualSense => DrawPlayStation(dualSense: true),
            _ => DrawPlayStation(dualSense: false)
        };
        return (src, ContentBounds(src));
    }

    /// <summary>Smallest rectangle containing visible pixels (the source drawings have wide transparent margins).</summary>
    internal static Rectangle ContentBounds(Bitmap src)
    {
        int minX = src.Width, minY = src.Height, maxX = -1, maxY = -1;
        BitmapData data = src.LockBits(new Rectangle(0, 0, src.Width, src.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[data.Stride];
            for (int y = 0; y < src.Height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, data.Stride);
                for (int x = 0; x < src.Width; x++)
                {
                    if (row[x * 4 + 3] < 16) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }
        finally
        {
            src.UnlockBits(data);
        }
        return maxX < 0 ? new Rectangle(0, 0, src.Width, src.Height) : Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
    }

    /// <summary>
    /// Paints the white body with the controller's body colour, and the black outline with its button colour when
    /// that stays readable against the body (otherwise black or white, whichever contrasts). Grey sticks keep their shade.
    /// </summary>
    internal static Bitmap Tint(Bitmap src, Color body, Color buttons)
    {
        Color outline = PickOutline(body, buttons);
        var dst = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, src.Width, src.Height);
        BitmapData s = src.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        BitmapData d = dst.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var px = new byte[s.Stride * src.Height];
            Marshal.Copy(s.Scan0, px, 0, px.Length);
            for (int i = 0; i < px.Length; i += 4)
            {
                byte b = px[i], gr = px[i + 1], r = px[i + 2], a = px[i + 3];
                if (a == 0) continue;
                int lum = (r + gr + b) / 3;
                Color c = lum > 200 ? body : lum < 70 ? outline : Color.Empty;
                if (c.IsEmpty) continue;
                px[i] = c.B;
                px[i + 1] = c.G;
                px[i + 2] = c.R;
            }
            Marshal.Copy(px, 0, d.Scan0, px.Length);
        }
        finally
        {
            src.UnlockBits(s);
            dst.UnlockBits(d);
        }
        return dst;
    }

    internal static Color PickOutline(Color body, Color buttons)
    {
        if (!buttons.IsEmpty && Math.Abs(Luma(buttons) - Luma(body)) > 0.35f) return buttons;
        return Luma(body) < 0.45f ? Color.FromArgb(235, 235, 235) : Color.Black;
    }

    private static float Luma(Color c) => (0.299f * c.R + 0.587f * c.G + 0.114f * c.B) / 255f;

    /// <summary>Generic PlayStation-style pad: white/black DualSense or dark DualShock 4 with light bar.</summary>
    private static Bitmap DrawPlayStation(bool dualSense)
    {
        var bmp = new Bitmap(420, 280, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color bodyColor = dualSense ? Color.FromArgb(240, 240, 242) : Color.FromArgb(48, 52, 62);
        Color lineColor = dualSense ? Color.FromArgb(25, 25, 28) : Color.FromArgb(185, 190, 200);
        using var outline = new Pen(lineColor, 9f) { LineJoin = LineJoin.Round };

        using (var bodyPath = new GraphicsPath())
        {
            bodyPath.AddArc(30, 40, 120, 110, 180, 90);            // top-left shoulder
            bodyPath.AddArc(270, 40, 120, 110, 270, 90);           // top-right shoulder
            bodyPath.AddArc(285, 120, 110, 150, 0, 140);           // right grip
            bodyPath.AddLine(300, 245, 250, 190);
            bodyPath.AddLine(250, 190, 170, 190);
            bodyPath.AddLine(170, 190, 120, 245);
            bodyPath.AddArc(25, 120, 110, 150, 40, 140);           // left grip
            bodyPath.CloseFigure();
            using var bodyBrush = new SolidBrush(bodyColor);
            g.FillPath(bodyBrush, bodyPath);
            g.DrawPath(outline, bodyPath);
        }

        // Touchpad (DualSense: black centre panel; DS4: dark pad with the light bar on top).
        using (var pad = new SolidBrush(dualSense ? Color.FromArgb(30, 30, 34) : Color.FromArgb(70, 76, 88)))
        {
            g.FillRectangle(pad, 150, 52, 120, 62);
        }
        if (!dualSense)
        {
            using var light = new SolidBrush(Color.FromArgb(40, 120, 255));
            g.FillRectangle(light, 155, 46, 110, 7);
        }

        // Sticks (symmetric, PlayStation layout).
        using (var stick = new SolidBrush(Color.FromArgb(120, 124, 132)))
        using (var stickLine = new Pen(lineColor, 7f))
        {
            foreach (int cx in new[] { 165, 255 })
            {
                g.FillEllipse(stick, cx - 24, 128, 48, 48);
                g.DrawEllipse(stickLine, cx - 24, 128, 48, 48);
            }
        }

        // D-pad.
        using (var dpad = new SolidBrush(lineColor))
        {
            g.FillRectangle(dpad, 90, 72, 18, 52);
            g.FillRectangle(dpad, 73, 89, 52, 18);
        }

        // Face buttons: triangle, circle, cross, square in their usual colours.
        const int fx = 330, fy = 98, step = 26, r = 13;
        using var faceBg = new SolidBrush(dualSense ? Color.FromArgb(25, 25, 28) : Color.FromArgb(28, 30, 36));
        Point[] centres = { new(fx, fy - step), new(fx + step, fy), new(fx, fy + step), new(fx - step, fy) };
        foreach (Point p in centres) g.FillEllipse(faceBg, p.X - r, p.Y - r, 2 * r, 2 * r);
        using (var green = new Pen(Color.FromArgb(70, 210, 160), 3.5f))
        {
            Point t = centres[0];
            g.DrawPolygon(green, new[] { new Point(t.X, t.Y - 7), new Point(t.X + 7, t.Y + 5), new Point(t.X - 7, t.Y + 5) });
        }
        using (var red = new Pen(Color.FromArgb(255, 90, 100), 3.5f)) g.DrawEllipse(red, centres[1].X - 7, centres[1].Y - 7, 14, 14);
        using (var blue = new Pen(Color.FromArgb(110, 160, 255), 3.5f))
        {
            Point c = centres[2];
            g.DrawLine(blue, c.X - 6, c.Y - 6, c.X + 6, c.Y + 6);
            g.DrawLine(blue, c.X - 6, c.Y + 6, c.X + 6, c.Y - 6);
        }
        using (var pink = new Pen(Color.FromArgb(255, 130, 200), 3.5f)) g.DrawRectangle(pink, centres[3].X - 6, centres[3].Y - 6, 12, 12);

        return bmp;
    }
}
