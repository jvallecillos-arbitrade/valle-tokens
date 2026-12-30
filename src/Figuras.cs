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

        static bool ConMovimiento { get { return SystemParameters.ClientAreaAnimation; } }

        // Pausa entre gestos: 4 s, 8 s, 16 s… y desde ahí cada medio minuto
        static TimeSpan Pausa(int vez) { return TimeSpan.FromSeconds(Math.Min(30, 4 << Math.Min(vez, 3))); }

        // punto = ancho de cada punto del bichito; el icono de Codex ocupa el mismo alto
        public static FrameworkElement Crear(string app, int punto, bool pide)
        {
            if (app == "claude") return new Bichito(punto, pide ? Pide : Termina);
            var img = IconoDeCodex(256);
            if (img == null) return null;
            double lado = punto * 10;
            var giro = new RotateTransform();
            var i = new Image { Source = img, Width = lado, Height = lado, RenderTransform = giro, RenderTransformOrigin = new Point(0.5, 0.5) };
            RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
            if (ConMovimiento) i.Loaded += (s, e) => Girar(giro, 0);
            return i;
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

            public Bichito(int punto, Paso[] gesto)
            {
                ancho = punto; this.gesto = gesto;
                Width = 16 * punto; Height = 10 * punto;
                RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
                if (!ConMovimiento) return;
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

        // ---------- para la ventana junto al reloj, que se dibuja con GDI+ ----------

        static System.Drawing.Bitmap codex;
        static bool buscado;

        // Devuelve el ancho dibujado; 0 si no hay icono que enseñar
        public static int Pintar(System.Drawing.Graphics g, string nombre, int x, int y, int alto)
        {
            if (nombre == "Claude")
            {
                int p = Math.Max(1, alto / 10);
                using (var b = new System.Drawing.SolidBrush(Naranja))
                    Dibujar(Quieto, (cx, cy, w) => g.FillRectangle(b, x + cx * p, y + (alto - 10 * p) / 2 + cy * 2 * p, w * p, 2 * p));
                return 16 * p;
            }
            if (!buscado) { buscado = true; codex = Iconos.DeApp(Peticion.AumidCodex, 256); }
            if (codex == null) return 0;
            var antes = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(codex, new System.Drawing.Rectangle(x, y, alto, alto));
            g.Restore(antes);
            return alto;
        }

        static BitmapSource IconoDeCodex(int lado)
        {
            using (var b = Iconos.DeApp(Peticion.AumidCodex, lado))
            {
                if (b == null) return null;
                var d = b.LockBits(new System.Drawing.Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    var s = BitmapSource.Create(b.Width, b.Height, 96, 96, PixelFormats.Pbgra32, null, d.Scan0, d.Stride * d.Height, d.Stride);
                    s.Freeze();
                    return s;
                }
                finally { b.UnlockBits(d); }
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

        public static System.Drawing.Bitmap DeApp(string aumid, int lado)
        {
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
                Aclarar(px);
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

        // Con Windows en claro, el icono viene en negro y sobre el fondo oscuro no se vería: se pasa a blanco
        static void Aclarar(byte[] px)
        {
            long suma = 0, n = 0;
            for (int i = 0; i < px.Length; i += 4) if (px[i + 3] > 200) { suma += Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])); n++; }
            if (n == 0 || suma / n > 60) return;
            for (int i = 0; i < px.Length; i += 4) px[i] = px[i + 1] = px[i + 2] = px[i + 3];
        }
    }
}
