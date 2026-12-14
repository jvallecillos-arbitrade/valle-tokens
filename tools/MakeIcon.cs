using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// Crea app.ico: un cuadro oscuro redondeado con dos barras de uso (blanca y naranja)
static class MakeIcon
{
    static int Main(string[] args)
    {
        int[] sizes = { 16, 20, 24, 32, 48, 64, 256 };
        var pngs = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++) pngs[i] = Draw(sizes[i]);
        using (var fs = File.Create(args.Length > 0 ? args[0] : "app.ico"))
        using (var w = new BinaryWriter(fs))
        {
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
        }
        return 0;
    }

    static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static byte[] Draw(int n)
    {
        using (var bmp = new Bitmap(n, n, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float f = n / 32f;
                using (var bg = new LinearGradientBrush(new RectangleF(0, 0, n, n), Color.FromArgb(52, 52, 56), Color.FromArgb(24, 24, 26), 90f))
                using (var p = Round(new RectangleF(0.5f * f, 0.5f * f, n - 1 * f, n - 1 * f), 7 * f))
                    g.FillPath(bg, p);
                // tres barras: pista gris y relleno
                float x = 6 * f, w = 20 * f, h = Math.Max(2.4f * f, 2f);
                float[] ys = { 8.5f * f, 14.8f * f, 21.1f * f };
                float[] fill = { 0.45f, 0.72f, 0.92f };
                Color[] cols = { Color.FromArgb(235, 235, 235), Color.FromArgb(245, 166, 35), Color.FromArgb(255, 99, 88) };
                for (int i = 0; i < 3; i++)
                {
                    using (var tb = new SolidBrush(Color.FromArgb(80, 80, 84)))
                    using (var tp = Round(new RectangleF(x, ys[i], w, h), h / 2)) g.FillPath(tb, tp);
                    using (var fb = new SolidBrush(cols[i]))
                    using (var fp = Round(new RectangleF(x, ys[i], w * fill[i], h), h / 2)) g.FillPath(fb, fp);
                }
            }
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }
}
