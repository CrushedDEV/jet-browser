using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Pluma.UI;

/// <summary>Iconos vectoriales dibujados con GDI+ sobre una rejilla de 20×20 (sin recursos que cargar).</summary>
static class Icons
{
    static PointF P(RectangleF r, float x, float y) => new(r.X + x * r.Width / 20f, r.Y + y * r.Height / 20f);

    static Pen Stroke(Color c, RectangleF r, float w = 1.6f)
        => new(c, w * r.Width / 20f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    public static void Back(Graphics g, RectangleF r, Color c)
    {
        using var p = Stroke(c, r);
        g.DrawLine(p, P(r, 15.5f, 10), P(r, 4.5f, 10));
        g.DrawLines(p, [P(r, 9.5f, 5), P(r, 4.5f, 10), P(r, 9.5f, 15)]);
    }

    public static void Forward(Graphics g, RectangleF r, Color c)
    {
        using var p = Stroke(c, r);
        g.DrawLine(p, P(r, 4.5f, 10), P(r, 15.5f, 10));
        g.DrawLines(p, [P(r, 10.5f, 5), P(r, 15.5f, 10), P(r, 10.5f, 15)]);
    }

    public static void Reload(Graphics g, RectangleF r, Color c)
    {
        using var p = Stroke(c, r);
        var s = r.Width / 20f;
        var box = new RectangleF(r.X + 4 * s, r.Y + 4 * s, 12 * s, 12 * s);
        g.DrawArc(p, box, 0, 290);
        // Punta de flecha en el extremo (290°), apuntando en sentido horario.
        double a = 290 * Math.PI / 180;
        var tip = new PointF(r.X + (10 + 6 * (float)Math.Cos(a)) * s, r.Y + (10 + 6 * (float)Math.Sin(a)) * s);
        using var b = new SolidBrush(c);
        var t = new PointF((float)-Math.Sin(a), (float)Math.Cos(a)); // tangente
        var n = new PointF((float)Math.Cos(a), (float)Math.Sin(a));  // normal
        float L = 3.6f * s, W = 2.6f * s;
        var head = new[]
        {
            new PointF(tip.X + t.X * L * 0.6f, tip.Y + t.Y * L * 0.6f),
            new PointF(tip.X - t.X * L * 0.4f + n.X * W, tip.Y - t.Y * L * 0.4f + n.Y * W),
            new PointF(tip.X - t.X * L * 0.4f - n.X * W, tip.Y - t.Y * L * 0.4f - n.Y * W),
        };
        g.FillPolygon(b, head);
    }

    public static void Cross(Graphics g, RectangleF r, Color c, float w = 1.6f)
    {
        using var p = Stroke(c, r, w);
        g.DrawLine(p, P(r, 5.5f, 5.5f), P(r, 14.5f, 14.5f));
        g.DrawLine(p, P(r, 14.5f, 5.5f), P(r, 5.5f, 14.5f));
    }

    public static void Plus(Graphics g, RectangleF r, Color c)
    {
        using var p = Stroke(c, r);
        g.DrawLine(p, P(r, 10, 4.5f), P(r, 10, 15.5f));
        g.DrawLine(p, P(r, 4.5f, 10), P(r, 15.5f, 10));
    }

    public static void Menu(Graphics g, RectangleF r, Color c)
    {
        using var p = Stroke(c, r);
        foreach (var y in new[] { 5.5f, 10f, 14.5f }) g.DrawLine(p, P(r, 4.5f, y), P(r, 15.5f, y));
    }

    static GraphicsPath ShieldPath(RectangleF r)
    {
        var gp = new GraphicsPath();
        gp.AddLine(P(r, 10, 2.2f), P(r, 16.2f, 4.6f));
        gp.AddBezier(P(r, 16.2f, 4.6f), P(r, 16.4f, 11.5f), P(r, 14.2f, 15.6f), P(r, 10, 18.2f));
        gp.AddBezier(P(r, 10, 18.2f), P(r, 5.8f, 15.6f), P(r, 3.6f, 11.5f), P(r, 3.8f, 4.6f));
        gp.CloseFigure();
        return gp;
    }

    public static void Shield(Graphics g, RectangleF r, bool on)
    {
        using var gp = ShieldPath(r);
        if (on)
        {
            using var b = new LinearGradientBrush(r, Color.FromArgb(255, 138, 76), Color.FromArgb(236, 72, 56), 90f);
            g.FillPath(b, gp);
            using var p = Stroke(Color.White, r, 1.5f);
            g.DrawLines(p, [P(r, 7.2f, 10.2f), P(r, 9.3f, 12.3f), P(r, 13, 8.2f)]);
        }
        else
        {
            using var p = Stroke(Theme.ShieldOff, r, 1.4f);
            g.DrawPath(p, gp);
            g.DrawLine(p, P(r, 6.5f, 6.5f), P(r, 13.5f, 14f));
        }
    }

    public static void Moon(Graphics g, RectangleF r, Color c, bool filled)
    {
        // Media luna = circulo exterior menos circulo desplazado (calculado con intersecciones).
        var s = r.Width / 20f;
        float cx = 10, cy = 10.5f, R = 6.4f, ix = 13.6f, iy = 6.8f, ir = 5.6f;
        double d = Math.Sqrt((ix - cx) * (ix - cx) + (iy - cy) * (iy - cy));
        double a = (R * R - ir * ir + d * d) / (2 * d);
        double h = Math.Sqrt(Math.Max(0, R * R - a * a));
        double mx = cx + a * (ix - cx) / d, my = cy + a * (iy - cy) / d;
        var p1 = (x: mx + h * (iy - cy) / d, y: my - h * (ix - cx) / d);
        var p2 = (x: mx - h * (iy - cy) / d, y: my + h * (ix - cx) / d);
        static float Ang(double px, double py, double ox, double oy) => (float)(Math.Atan2(py - oy, px - ox) * 180 / Math.PI);
        static float Norm(float a) => ((a % 360) + 360) % 360;
        static bool Within(float a, float start, float sweep) => Norm(a - start) < sweep;
        using var gp = new GraphicsPath();
        var outer = new RectangleF(r.X + (cx - R) * s, r.Y + (cy - R) * s, 2 * R * s, 2 * R * s);
        var inner = new RectangleF(r.X + (ix - ir) * s, r.Y + (iy - ir) * s, 2 * ir * s, 2 * ir * s);
        // Arco exterior que NO mira hacia el círculo interior.
        float a1 = Ang(p1.x, p1.y, cx, cy), a2 = Ang(p2.x, p2.y, cx, cy), toI = Ang(ix, iy, cx, cy);
        float start = a1, sweep = Norm(a2 - a1);
        var endPt = p2;
        if (Within(toI, start, sweep)) { start = a2; sweep = Norm(a1 - a2); endPt = p1; }
        var startPt = endPt == p1 ? p2 : p1;
        gp.AddArc(outer, start, sweep);
        // Arco interior de vuelta, por el lado que mira al centro exterior.
        float e = Ang(endPt.x, endPt.y, ix, iy), b0 = Ang(startPt.x, startPt.y, ix, iy), toO = Ang(cx, cy, ix, iy);
        float sw2 = Norm(b0 - e);
        gp.AddArc(inner, e, Within(toO, e, sw2) ? sw2 : -(360 - sw2));
        gp.CloseFigure();
        if (filled) { using var b = new SolidBrush(c); g.FillPath(b, gp); }
        else { using var p = Stroke(c, r, 1.5f); g.DrawPath(p, gp); }
    }

    public static void Lock(Graphics g, RectangleF r, Color c)
    {
        using var p = Stroke(c, r, 1.5f);
        using var body = RoundRect(new RectangleF(P(r, 5.5f, 9).X, P(r, 5.5f, 9).Y, 9 * r.Width / 20, 7.5f * r.Height / 20), 1.8f * r.Width / 20);
        g.DrawPath(p, body);
        var s = r.Width / 20f;
        g.DrawArc(p, new RectangleF(r.X + 7.2f * s, r.Y + 4.2f * s, 5.6f * s, 7f * s), 180, 180);
    }

    public static void Info(Graphics g, RectangleF r, Color c)
    {
        using var p = Stroke(c, r, 1.5f);
        var s = r.Width / 20f;
        g.DrawEllipse(p, r.X + 3.5f * s, r.Y + 3.5f * s, 13 * s, 13 * s);
        g.DrawLine(p, P(r, 10, 9.3f), P(r, 10, 13.3f));
        using var b = new SolidBrush(c);
        g.FillEllipse(b, r.X + 9.1f * s, r.Y + 6f * s, 1.8f * s, 1.8f * s);
    }

    public static void Search(Graphics g, RectangleF r, Color c)
    {
        using var p = Stroke(c, r, 1.6f);
        var s = r.Width / 20f;
        g.DrawEllipse(p, r.X + 4 * s, r.Y + 4 * s, 9 * s, 9 * s);
        g.DrawLine(p, P(r, 11.8f, 11.8f), P(r, 15.8f, 15.8f));
    }

    public static void Globe(Graphics g, RectangleF r, Color c)
    {
        using var p = Stroke(c, r, 1.3f);
        var s = r.Width / 20f;
        g.DrawEllipse(p, r.X + 3 * s, r.Y + 3 * s, 14 * s, 14 * s);
        g.DrawEllipse(p, r.X + 7 * s, r.Y + 3 * s, 6 * s, 14 * s);
        g.DrawLine(p, P(r, 3.3f, 10), P(r, 16.7f, 10));
    }

    public static void Speaker(Graphics g, RectangleF r, Color c, bool muted)
    {
        using var b = new SolidBrush(c);
        g.FillPolygon(b, [P(r, 3.5f, 8), P(r, 7, 8), P(r, 11, 4.5f), P(r, 11, 15.5f), P(r, 7, 12), P(r, 3.5f, 12)]);
        using var p = Stroke(c, r, 1.5f);
        var s = r.Width / 20f;
        if (muted)
        {
            g.DrawLine(p, P(r, 13.5f, 8), P(r, 17.5f, 12));
            g.DrawLine(p, P(r, 17.5f, 8), P(r, 13.5f, 12));
        }
        else
        {
            g.DrawArc(p, r.X + 9.5f * s, r.Y + 7f * s, 5f * s, 6f * s, -55, 110);
            g.DrawArc(p, r.X + 9f * s, r.Y + 4.2f * s, 8.5f * s, 11.6f * s, -55, 110);
        }
    }

    public static void WinMinimize(Graphics g, RectangleF r, Color c)
    {
        using var p = new Pen(c, Math.Max(1f, r.Width / 20f));
        g.DrawLine(p, P(r, 5, 10), P(r, 15, 10));
    }

    public static void WinMaximize(Graphics g, RectangleF r, Color c, bool maximized)
    {
        using var p = new Pen(c, Math.Max(1f, r.Width / 20f));
        var s = r.Width / 20f;
        if (!maximized) g.DrawRectangle(p, r.X + 5 * s, r.Y + 5 * s, 10 * s, 10 * s);
        else
        {
            g.DrawRectangle(p, r.X + 5 * s, r.Y + 7 * s, 8 * s, 8 * s);
            g.DrawLines(p, [P(r, 7, 7), P(r, 7, 5), P(r, 15, 5), P(r, 15, 13), P(r, 13, 13)]);
        }
    }

    public static void WinClose(Graphics g, RectangleF r, Color c)
    {
        using var p = new Pen(c, Math.Max(1f, r.Width / 20f));
        g.DrawLine(p, P(r, 5, 5), P(r, 15, 15));
        g.DrawLine(p, P(r, 15, 5), P(r, 5, 15));
    }

    public static void Spinner(Graphics g, RectangleF r, Color c, float angle)
    {
        using var p = Stroke(c, r, 2f);
        var s = r.Width / 20f;
        g.DrawArc(p, r.X + 3 * s, r.Y + 3 * s, 14 * s, 14 * s, angle, 260);
    }

    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var gp = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { gp.AddRectangle(r); return gp; }
        gp.AddArc(r.X, r.Y, d, d, 180, 90);
        gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        gp.CloseFigure();
        return gp;
    }

    // ------------------------------------------------------------------ logotipo

    /// <summary>Índigo de marca de Jet (#5B5BF6).</summary>
    public static readonly Color Brand = Color.FromArgb(0x5B, 0x5B, 0xF6);

    /// <summary>
    /// El símbolo de Jet: una J maciza con el remate cortado a 45°, como el borde de un ala.
    /// Geometría en una caja de 256 (igual que el SVG de la marca), escalada al rectángulo pedido.
    /// </summary>
    public static GraphicsPath JetMark(RectangleF r)
    {
        float s = r.Width / 256f;
        PointF P(float x, float y) => new(r.X + x * s, r.Y + y * s);
        var gp = new GraphicsPath();
        gp.AddLine(P(164, 72), P(208, 28));
        gp.AddLine(P(208, 28), P(208, 150));
        gp.AddArc(r.X + 48 * s, r.Y + 70 * s, 160 * s, 160 * s, 0, 180);   // panza exterior (r 80)
        gp.AddLine(P(48, 150), P(48, 140));
        gp.AddLine(P(48, 140), P(92, 140));
        gp.AddLine(P(92, 140), P(92, 150));
        gp.AddArc(r.X + 92 * s, r.Y + 114 * s, 72 * s, 72 * s, 180, -180);  // panza interior (r 36)
        gp.CloseFigure();
        return gp;
    }

    /// <summary>Icono de Jet: la J blanca sobre una loseta índigo con esquinas redondeadas.</summary>
    public static void Logo(Graphics g, RectangleF r)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = RoundRect(r, r.Width * 0.23f))
        using (var b = new SolidBrush(Brand))
            g.FillPath(b, bg);
        // La J ocupa el 66 % de la loseta, centrada (como en jet-app-icon.svg).
        float k = r.Width * 0.66f;
        var mr = new RectangleF(r.X + (r.Width - k) / 2f, r.Y + (r.Height - k) / 2f + r.Height * 0.004f, k, k);
        using var mark = JetMark(mr);
        using var w = new SolidBrush(Color.White);
        g.FillPath(w, mark);
    }

    public static Bitmap LogoBitmap(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        float pad = size <= 16 ? 0 : size * 0.02f;
        Logo(g, new RectangleF(pad, pad, size - 2 * pad, size - 2 * pad));
        return bmp;
    }

    public static Icon AppIcon()
    {
        var ms = new MemoryStream();
        WriteIco(ms, [16, 20, 24, 32, 40, 48, 64, 256]);
        ms.Position = 0;
        return new Icon(ms);
    }

    public static void WriteAppIcon(string path)
    {
        using var fs = File.Create(path);
        WriteIco(fs, [16, 20, 24, 32, 40, 48, 64, 256]);
    }

    static void WriteIco(Stream s, int[] sizes)
    {
        var pngs = sizes.Select(sz =>
        {
            using var bmp = LogoBitmap(sz);
            using var m = new MemoryStream();
            bmp.Save(m, ImageFormat.Png);
            return m.ToArray();
        }).ToArray();
        var w = new BinaryWriter(s);
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((short)1); w.Write((short)32);
            w.Write(pngs[i].Length); w.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) w.Write(p);
        w.Flush();
    }
}
