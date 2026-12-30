using System;
using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace ValleTokens
{
    // Quién habla, de un vistazo: el bichito de Claude Code y el icono de Codex (el que tenga instalado su aplicación).
    // Hacen su gesto al salir la burbuja y lo repiten cada vez menos mientras espera. Con las animaciones de Windows
    // desactivadas, se quedan quietos.
    enum Gesto { Quieta, Pide, Termina }

    static class Figuras
    {
        // El bichito tal como lo pinta Claude Code en la terminal: 16 x 5 puntos, el doble de altos que de anchos
        static readonly string[] Quieto = { "..############..", "..##.######.##..", "################", "..############..", "...#.#....#.#..." };
        static readonly string[] Cerrados = { "..############..", "..############..", "################", "..############..", "...#.#....#.#..." };
        static readonly string[] MiraIzq = { "..############..", "..#.######.###..", "################", "..############..", "...#.#....#.#..." };
        static readonly string[] MiraDer = { "..############..", "..###.######.#..", "################", "..############..", "...#.#....#.#..." };
        static readonly string[] Brazos = { "..############..", "####.######.####", ".##############.", "..############..", "...#.#....#.#..." };

        public static readonly System.Drawing.Color Naranja = System.Drawing.Color.FromArgb(217, 119, 87);

        public class Paso
        {
            public readonly string[] Dibujo; public readonly int Salto, Ms;
            public Paso(string[] dibujo, int salto, int ms) { Dibujo = dibujo; Salto = salto; Ms = ms; }
        }

        // Pide algo: levanta los brazos dando dos saltos
        static readonly Paso[] Pide =
        {
            new Paso(Brazos, 0, 110), new Paso(Brazos, 1, 130), new Paso(Brazos, 0, 110), new Paso(Quieto, 0, 130),
            new Paso(Brazos, 0, 110), new Paso(Brazos, 1, 130), new Paso(Brazos, 0, 110), new Paso(Quieto, 0, 700), new Paso(Cerrados, 0, 120),
        };
        // Ha terminado: un salto y mira a los lados
        static readonly Paso[] Termina =
        {
            new Paso(Brazos, 0, 110), new Paso(Brazos, 1, 130), new Paso(Quieto, 0, 500),
            new Paso(MiraIzq, 0, 450), new Paso(MiraDer, 0, 450), new Paso(Quieto, 0, 600), new Paso(Cerrados, 0, 120),
        };

        static bool ConMovimiento { get { return Lista.ConMovimiento; } }

        // Pausa entre gestos: 4 s, 8 s, 16 s… y desde ahí cada medio minuto
        static TimeSpan Pausa(int vez) { return TimeSpan.FromSeconds(Math.Min(30, 4 << Math.Min(vez, 3))); }

        // punto = ancho de cada punto del bichito (son 16 x 10); lado = el del icono de Codex, que va del color que se diga
        public static FrameworkElement Crear(string app, double punto, double lado, Gesto gesto, string color)
        {
            if (app == "claude") return new Bichito(punto, gesto == Gesto.Quieta ? null : gesto == Gesto.Pide ? Pide : Termina);
            var x = Codex(lado, color);
            if (gesto == Gesto.Quieta || !ConMovimiento) return x;
            var giro = new RotateTransform();
            x.RenderTransform = giro; x.RenderTransformOrigin = new Point(0.5, 0.5);
            x.Loaded += (s, e) => Girar(giro, 0);
            return x;
        }

        static FrameworkElement Codex(double lado, string color)
        {
            var img = IconoDeCodex((int)Math.Round(lado * 2));
            if (img == null) return Lista.Trazo(Terminal, lado, 2, color);
            if (!codexLiso)
            {
                var i = new Image { Source = img, Width = lado, Height = lado };
                RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
                return i;
            }
            var molde = new ImageBrush(img);
            RenderOptions.SetBitmapScalingMode(molde, BitmapScalingMode.HighQuality);
            var r = new System.Windows.Shapes.Rectangle { Width = lado, Height = lado, OpacityMask = molde };
            r.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, color);
            return r;
        }

        static void Girar(RotateTransform giro, int vez)
        {
            var a = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(1100)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.Stop };
            a.Completed += (s, e) =>
            {
                var t = new DispatcherTimer { Interval = Pausa(vez) };
                t.Tick += (s2, e2) => { t.Stop(); Girar(giro, vez + 1); };
                t.Start();
            };
            giro.BeginAnimation(RotateTransform.AngleProperty, a);
        }

        class Bichito : FrameworkElement
        {
            static readonly Brush Tinta = Pincel();
            readonly double ancho;
            readonly Paso[] gesto;
            readonly DispatcherTimer reloj = new DispatcherTimer();
            Paso ahora = new Paso(Quieto, 0, 0);
            int i, vez;

            static Brush Pincel() { var b = new SolidColorBrush(Color.FromRgb(Naranja.R, Naranja.G, Naranja.B)); b.Freeze(); return b; }

            public Bichito(double punto, Paso[] gesto)
            {
                ancho = punto; this.gesto = gesto;
                Width = 16 * punto; Height = 10 * punto;
                RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
                if (gesto == null || !ConMovimiento) return;
                reloj.Tick += (s, e) => Avanzar();
                Loaded += (s, e) => Avanzar();
                Unloaded += (s, e) => reloj.Stop();
            }

            void Avanzar()
            {
                reloj.Stop();
                if (i < gesto.Length) { ahora = gesto[i]; reloj.Interval = TimeSpan.FromMilliseconds(ahora.Ms); i++; }
                else { ahora = new Paso(Quieto, 0, 0); reloj.Interval = Pausa(vez++); i = 0; }
                InvalidateVisual();
                reloj.Start();
            }

            protected override void OnRender(DrawingContext d)
            {
                Dibujar(ahora.Dibujo, (x, y, w) => d.DrawRectangle(Tinta, null, new Rect(x * ancho, (y - ahora.Salto * 0.5) * 2 * ancho, w * ancho, 2 * ancho)));
            }
        }

        // Tramos seguidos de cada fila, para no dejar rayas entre puntos
        static void Dibujar(string[] dibujo, Action<int, int, int> tramo)
        {
            for (int y = 0; y < dibujo.Length; y++)
                for (int x = 0; x < dibujo[y].Length; x++)
                {
                    int desde = x;
                    while (x < dibujo[y].Length && dibujo[y][x] == '#') x++;
                    if (x > desde) tramo(desde, y, x - desde);
                }
        }

        // ---------- el icono de Codex: el de su aplicación, si está instalada ----------

        const string Terminal = "M4,5 L9,10 L4,15 M11,15 L16.5,15";    // si no lo está: el símbolo de una terminal
        static System.Drawing.Bitmap codex;
        static bool buscado, codexLiso;     // liso: de un solo color, se puede teñir

        static System.Drawing.Bitmap MapaDeCodex()
        {
            if (!buscado) { buscado = true; codex = Iconos.DeApp(Peticion.AumidCodex, 256, out codexLiso); }
            return codex;
        }

        // Se reduce aquí al doble de lo que va a ocupar: WPF, de una vez desde 256, lo deja con dientes
        static readonly Dictionary<int, BitmapSource> fuentes = new Dictionary<int, BitmapSource>();
        static BitmapSource IconoDeCodex(int lado)
        {
            BitmapSource f;
            var grande = MapaDeCodex();
            if (grande == null || fuentes.TryGetValue(lado, out f)) return grande == null ? null : fuentes[lado];
            using (var b = new System.Drawing.Bitmap(lado, lado, PixelFormat.Format32bppPArgb))
            {
                using (var g = System.Drawing.Graphics.FromImage(b))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(grande, 0, 0, lado, lado);
                }
                var d = b.LockBits(new System.Drawing.Rectangle(0, 0, lado, lado), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try { f = BitmapSource.Create(lado, lado, 96, 96, PixelFormats.Pbgra32, null, d.Scan0, d.Stride * lado, d.Stride); }
                finally { b.UnlockBits(d); }
            }
            f.Freeze();
            return fuentes[lado] = f;
        }

        // ---------- para el icono del reloj, que se dibuja con GDI+ ----------

        // En un cuadro de 16: el bichito, 16 x 10 desde la altura «y», a píxeles enteros para que salga nítido
        public static void PintarBichito(System.Drawing.Graphics g, float u, float y)
        {
            Func<double, int> p = v => (int)Math.Round(v * u);
            using (var b = new System.Drawing.SolidBrush(Naranja))
                Dibujar(Quieto, (cx, cy, w) => g.FillRectangle(b, p(cx), p(y + cy * 2), p(cx + w) - p(cx), p(y + cy * 2 + 2) - p(y + cy * 2)));
        }

        public static void PintarCodex(System.Drawing.Graphics g, System.Drawing.RectangleF r, System.Drawing.Color c)
        {
            var b = MapaDeCodex();
            if (b == null)
            {
                using (var p = new System.Drawing.Pen(c, r.Width * 0.12f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    Func<float, float, System.Drawing.PointF> q = (x, y) => new System.Drawing.PointF(r.X + r.Width * x / 20, r.Y + r.Height * y / 20);
                    g.DrawLines(p, new[] { q(3, 4), q(9, 10), q(3, 16) });
                    g.DrawLine(p, q(11, 16), q(18, 16));
                }
                return;
            }
            using (var ia = new ImageAttributes())
            {
                if (codexLiso) ia.SetColorMatrix(new ColorMatrix(new[] { new float[5], new float[5], new float[5], new float[] { 0, 0, 0, 1, 0 }, new[] { c.R / 255f, c.G / 255f, c.B / 255f, 0, 1 } }));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(b, new[] { r.Location, new System.Drawing.PointF(r.Right, r.Y), new System.Drawing.PointF(r.X, r.Bottom) }, new System.Drawing.RectangleF(0, 0, b.Width, b.Height), System.Drawing.GraphicsUnit.Pixel, ia);
            }
        }
    }

    // El icono de una aplicación instalada, tal como lo enseña Windows en el menú Inicio
    static class Iconos
    {
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE s, int f, out IntPtr h); }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Tipo, Ancho, Alto, Fila; public short Planos, Bits; public IntPtr Datos; }
        [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string s, IntPtr c, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory o);
        [DllImport("gdi32", EntryPoint = "GetObjectW")] static extern int GetObject(IntPtr h, int n, out BITMAP b);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr h);

        // liso: es una silueta de un solo color (blanca o negra, según el tema de Windows). Se devuelve en blanco.
        public static System.Drawing.Bitmap DeApp(string aumid, int lado, out bool liso)
        {
            liso = false;
            IntPtr h = IntPtr.Zero;
            try
            {
                var iid = typeof(IShellItemImageFactory).GUID;
                IShellItemImageFactory f;
                SHCreateItemFromParsingName("shell:AppsFolder\\" + aumid, IntPtr.Zero, ref iid, out f);
                BITMAP m;
                if (f.GetImage(new SIZE { cx = lado, cy = lado }, 0x4, out h) != 0) return null;
                if (GetObject(h, Marshal.SizeOf(typeof(BITMAP)), out m) == 0 || m.Bits != 32 || m.Datos == IntPtr.Zero) return null;
                var px = new byte[m.Ancho * m.Alto * 4];
                Marshal.Copy(m.Datos, px, 0, px.Length);
                AlReves(px, m.Ancho * 4, m.Alto);
                liso = Silueta(px);
                var b = new System.Drawing.Bitmap(m.Ancho, m.Alto, PixelFormat.Format32bppPArgb);
                var d = b.LockBits(new System.Drawing.Rectangle(0, 0, m.Ancho, m.Alto), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                for (int y = 0; y < m.Alto; y++) Marshal.Copy(px, y * m.Ancho * 4, d.Scan0 + y * d.Stride, m.Ancho * 4);
                b.UnlockBits(d);
                return b;
            }
            catch (Exception) { return null; }   // no está instalada: se queda el nombre solo
            finally { if (h != IntPtr.Zero) DeleteObject(h); }
        }

        // Windows lo entrega con la última fila primero
        static void AlReves(byte[] px, int fila, int alto)
        {
            var t = new byte[fila];
            for (int y = 0; y < alto / 2; y++)
            {
                Buffer.BlockCopy(px, y * fila, t, 0, fila);
                Buffer.BlockCopy(px, (alto - 1 - y) * fila, px, y * fila, fila);
                Buffer.BlockCopy(t, 0, px, (alto - 1 - y) * fila, fila);
            }
        }

        static bool Silueta(byte[] px)
        {
            int min = 255, max = 0, n = 0;
            for (int i = 0; i < px.Length; i += 4)
                if (px[i + 3] > 200)
                {
                    n++;
                    for (int k = 0; k < 3; k++) { int v = px[i + k]; min = Math.Min(min, v); max = Math.Max(max, v); }
                }
            // si lo llena todo no es una silueta, es un cuadro
            if (n == 0 || max - min > 60 || n > px.Length / 4 * 0.85) return false;
            for (int i = 0; i < px.Length; i += 4) px[i] = px[i + 1] = px[i + 2] = px[i + 3];
            return true;
        }
    }
}
