// Draws a profile icon: a coloured tile with a white burst and a letter badge, saved as a multi-size .ico.
// These are drawn from scratch; no Anthropic artwork is used or copied.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;

static class Palette
{
    public static readonly string[,] Named = {
        { "blue", "#2563EB" }, { "orange", "#EA580C" }, { "green", "#16A34A" }, { "purple", "#7C3AED" },
        { "red", "#DC2626" }, { "teal", "#0D9488" }, { "pink", "#DB2777" }, { "yellow", "#CA8A04" },
        { "gray", "#475569" }, { "black", "#111827" }
    };

    public static string Names()
    {
        var l = new List<string>();
        for (int i = 0; i < Named.GetLength(0); i++) l.Add(Named[i, 0]);
        return string.Join(", ", l.ToArray());
    }

    /// "blue" or "#2563EB" or "2563eb" -> "#2563EB". Throws UserError on anything else.
    public static string Resolve(string input)
    {
        string s = (input ?? "").Trim();
        for (int i = 0; i < Named.GetLength(0); i++)
            if (string.Equals(Named[i, 0], s, StringComparison.OrdinalIgnoreCase)) return Named[i, 1];
        if (s.Equals("grey", StringComparison.OrdinalIgnoreCase)) return Resolve("gray");
        string hex = s.TrimStart('#');
        int n;
        if (hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n)) return "#" + hex.ToUpperInvariant();
        throw new UserError("Unknown colour '" + input + "'. Use one of: " + Names() + ", or a hex value like #2563EB.");
    }

    public static string NameOf(string hex)
    {
        for (int i = 0; i < Named.GetLength(0); i++)
            if (string.Equals(Named[i, 1], hex, StringComparison.OrdinalIgnoreCase)) return Named[i, 0];
        return hex;
    }

    /// First palette colour no existing profile uses.
    public static string NextUnused(List<Profile> profiles)
    {
        for (int i = 0; i < Named.GetLength(0); i++)
        {
            bool used = false;
            foreach (var p in profiles) if (string.Equals(p.Color, Named[i, 1], StringComparison.OrdinalIgnoreCase)) used = true;
            if (!used) return Named[i, 1];
        }
        return Named[0, 1];
    }
}

static class IconMaker
{
    static Color Hex(string h) { return ColorTranslator.FromHtml(h); }
    static Color Shade(Color c, double f)   // f < 1 darker, f > 1 lighter
    {
        Func<int, int> ch = delegate(int v) { return Math.Max(0, Math.Min(255, (int)Math.Round(f <= 1 ? v * f : v + (255 - v) * (f - 1)))); };
        return Color.FromArgb(ch(c.R), ch(c.G), ch(c.B));
    }

    static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath(); float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }

    static Bitmap Draw(int S, Color baseColor, string letter)
    {
        var bmp = new Bitmap(S, S, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            float m = S * 0.03f;
            var rect = new RectangleF(m, m, S - 2 * m, S - 2 * m);
            using (GraphicsPath tile = RoundRect(m, m, S - 2 * m, S - 2 * m, S * 0.2f))
            using (var br = new LinearGradientBrush(rect, Shade(baseColor, 1.08), Shade(baseColor, 0.62), 45f))
                g.FillPath(br, tile);

            bool badge = !string.IsNullOrEmpty(letter);
            float cx = badge ? S * 0.43f : S * 0.5f, cy = cx;
            // a white burst vanishes on a pale tile
            bool pale = (0.299 * baseColor.R + 0.587 * baseColor.G + 0.114 * baseColor.B) / 255 > 0.7;
            using (var pen = new Pen(pale ? Color.FromArgb(15, 23, 42) : Color.White, Math.Max(1.5f, S * 0.065f)))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                const int rays = 10;
                for (int i = 0; i < rays; i++)
                {
                    double a = Math.PI * 2 * i / rays + 0.2;
                    double len = (i % 2 == 0 ? 0.30 : 0.24) * S;
                    g.DrawLine(pen, (float)(cx + Math.Cos(a) * S * 0.05), (float)(cy + Math.Sin(a) * S * 0.05),
                                    (float)(cx + Math.Cos(a) * len), (float)(cy + Math.Sin(a) * len));
                }
            }

            if (badge)
            {
                float bd = S * 0.46f, bx = S - bd - S * 0.02f, by = bx;
                g.FillEllipse(Brushes.White, bx, by, bd, bd);
                float inner = bd * 0.84f, off = (bd - inner) / 2;
                using (var b = new SolidBrush(Color.FromArgb(15, 23, 42)))
                    g.FillEllipse(b, bx + off, by + off, inner, inner);
                float size = inner * (letter.Length > 1 ? 0.46f : 0.62f);
                using (var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(letter, font, Brushes.White, new RectangleF(bx + off, by + off + inner * 0.03f, inner, inner), sf);
                }
            }
        }
        return bmp;
    }

    /// Write a .ico holding 256, 128, 64, 48, 32, 24 and 16 px images (PNG-compressed).
    public static void Make(string icoPath, string colorHex, string letter)
    {
        int[] sizes = { 256, 128, 64, 48, 32, 24, 16 };
        var pngs = new List<byte[]>();
        Color c = Hex(colorHex);
        foreach (int s in sizes)
        {
            using (Bitmap b = Draw(s, c, letter))
            using (var ms = new MemoryStream())
            {
                b.Save(ms, ImageFormat.Png);
                pngs.Add(ms.ToArray());
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(icoPath));
        using (var fs = File.Create(icoPath))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                byte d = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                w.Write(d); w.Write(d); w.Write((byte)0); w.Write((byte)0);
                w.Write((ushort)1); w.Write((ushort)32);
                w.Write((uint)pngs[i].Length); w.Write((uint)offset);
                offset += pngs[i].Length;
            }
            foreach (byte[] p in pngs) w.Write(p);
        }
    }

    /// Save the 256 px picture as a PNG (for READMEs and previews).
    public static void MakePng(string pngPath, string colorHex, string letter)
    {
        using (Bitmap b = Draw(256, Hex(colorHex), letter)) b.Save(pngPath, ImageFormat.Png);
    }
}
