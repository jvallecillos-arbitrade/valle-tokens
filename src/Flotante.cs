using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ValleTokens
{
    // Lo que comparten las burbujas de la derecha: siempre visibles, sin robar el teclado y apiladas por orden.
    // El aspecto, en Lista.cs.
    abstract class Flotante : Window
    {
        const int Separacion = 8, MargenDerecho = 16, MargenArriba = 72, EsperaClicMs = 500;

        long orden;
        IntPtr hwnd;
        DateTime quietaDesde = DateTime.MaxValue;
        int vueltas;

        protected static Application Aplicacion()
        {
            var app = Tema.Aplicacion();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            return app;
        }

        // app: de quién es, para que lo diga su icono del reloj
        protected Flotante(string titulo, long orden, string app)
        {
            this.orden = orden;
            Title = titulo;
            Lista.Vestir(this);
            ShowActivated = false; SizeToContent = SizeToContent.Height; Width = Lista.Ancho + Lista.Sombra.Left + Lista.Sombra.Right;
            Left = -4000; Top = 0;
            SourceInitialized += (s, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Win.PrepararVentana(hwnd, orden, app);
            };
            Loaded += (s, e) => { Colocar(); Reloj(); if (Content is FrameworkElement) Lista.Entrar((FrameworkElement)Content, 32, 0, 260); };
        }

        // Se abre en su sitio aunque para eso haya que plegar otras
        protected void Elegir() { Win.Elegir(hwnd); }

        // Si la burbuja acaba de salir o de moverse, ese clic iba para otra cosa: se ignora.
        protected bool Quieta { get { return (DateTime.UtcNow - quietaDesde).TotalMilliseconds >= EsperaClicMs; } }
        protected void NoTocar() { quietaDesde = DateTime.UtcNow; }

        protected virtual void CadaSegundo() { }
        // Lo que mide la tarjeta entera, lo justo para usarla abierta y lo mínimo en lo que se puede quedar, sin la sombra y sin escalar
        protected abstract double AltoEntera { get; }
        protected virtual double AltoJusto { get { return AltoMinimo; } }
        protected abstract double AltoMinimo { get; }
        // Lo que le ha tocado en el reparto
        protected abstract void Ajustar(Sitio s);

        protected double Escala { get { return PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11; } }

        void Reloj()
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            t.Tick += (s, e) =>
            {
                Colocar();
                if (++vueltas % 8 == 0) { Win.SiempreEncima(hwnd); Tema.Seguir(); CadaSegundo(); }
            };
            t.Start();
        }

        // Cada burbuja es su propio proceso: todas hacen el mismo reparto y cada una se pone en el sitio que le toca.
        void Colocar()
        {
            var zona = Win.ZonaPrincipal();
            double escala = Escala;
            int sep = (int)(Separacion * escala), arriba = zona.Top + (int)(MargenArriba * escala);
            Win.Publicar(hwnd, (int)Math.Ceiling(AltoEntera * escala), (int)Math.Ceiling(AltoJusto * escala), (int)Math.Ceiling(AltoMinimo * escala));
            Sitio mio;
            if (!Reparto.Hacer(Win.Burbujas(), arriba, zona.Bottom - sep - arriba, sep).TryGetValue(hwnd, out mio)) return;
            mio.Alto /= escala;
            Ajustar(mio);
            var card = Content as FrameworkElement;
            if (card != null) card.Visibility = mio.Visible ? Visibility.Visible : Visibility.Hidden;
            var yo = Win.Rect(hwnd);
            int y = mio.Y - (int)(Lista.Sombra.Top * escala);
            int x = zona.Right - (yo.Right - yo.Left) - (int)((MargenDerecho - Lista.Sombra.Right) * escala);
            if (yo.Left != x || yo.Top != y) { Win.Mover(hwnd, x, y); NoTocar(); }
            else if (quietaDesde == DateTime.MaxValue) NoTocar();
        }
    }

    // Lo que cada burbuja cuenta a las demás, en píxeles
    class Puesta { public IntPtr H; public long Orden, Elegida; public int Alto, Justo, Minimo; }
    // Ocultas: cuántas no caben ni plegadas; solo lo lleva la última petición que se ve
    class Sitio { public int Y, Ocultas; public double Alto; public bool Entera, Visible; }

    // Por orden de llegada, de arriba abajo. Se ven enteras las que quepan, empezando por la elegida y luego por las más
    // antiguas; el resto, plegadas. Ninguna tapa a otra.
    static class Reparto
    {
        public static Dictionary<IntPtr, Sitio> Hacer(List<Puesta> todas, int y, int hueco, int sep)
        {
            var orden = todas.OrderBy(b => b.Orden).ThenBy(b => b.H.ToInt64()).ToList();
            if (orden.Count == 0) return new Dictionary<IntPtr, Sitio>();
            // Fijas: la primera que se abre y los avisos de sesión terminada, que van en una sola ventana. Las demás, por orden
            // de llegada mientras quepan plegadas.
            var primera = orden.OrderByDescending(b => b.Elegida).First();
            var fijas = orden.Where(b => b == primera || b.Orden == long.MaxValue).ToList();
            int caben = orden.Count + 1;
            List<Puesta> vistas;
            do
            {
                caben--;
                if (caben < fijas.Count) fijas = new List<Puesta> { primera };
                var otras = orden.Except(fijas).Take(caben - fijas.Count).ToList();
                vistas = orden.Where(b => fijas.Contains(b) || otras.Contains(b)).ToList();
            } while (caben > 1 && vistas.Sum(b => b.Minimo) + sep * (caben - 1) + Math.Max(0, primera.Justo - primera.Minimo) > hueco);
            int libre = hueco - vistas.Sum(b => b.Minimo) - sep * (caben - 1);
            var alto = vistas.ToDictionary(b => b.H, b => b.Minimo);
            var enteras = new HashSet<IntPtr>();
            foreach (var b in vistas.OrderByDescending(b => b.Elegida).ThenBy(b => vistas.IndexOf(b)))
            {
                int mas = Math.Max(0, b.Alto - b.Minimo);
                if (mas > libre && enteras.Count > 0) { if (b.Orden == long.MaxValue) alto[b.H] += Math.Max(0, libre); break; }
                mas = Math.Min(mas, Math.Max(0, libre));
                alto[b.H] += mas; libre -= mas; enteras.Add(b.H);
            }
            var r = new Dictionary<IntPtr, Sitio>();
            foreach (var b in vistas)
            {
                r[b.H] = new Sitio { Y = y, Alto = alto[b.H], Entera = enteras.Contains(b.H), Visible = true };
                y += alto[b.H] + sep;
            }
            // Cuántas faltan lo dice la última petición que se ve, no la ventana de los avisos
            var ultima = vistas.LastOrDefault(b => b.Orden != long.MaxValue) ?? vistas[caben - 1];
            foreach (var b in orden.Except(vistas).ToList()) r[b.H] = new Sitio { Y = r[ultima.H].Y, Alto = b.Minimo };
            r[ultima.H].Ocultas = orden.Count - caben;
            return r;
        }
    }

    // Llamadas a Windows que WPF no ofrece
    static class Win
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32
        {
            public int dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public int th32ModuleID, cntThreads, th32ParentProcessID, pcPriClassBase, dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }
        delegate bool EnumProc(IntPtr h, IntPtr l);

        [DllImport("user32")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool SetProp(IntPtr h, string n, IntPtr v);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h, string n);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr tras, int x, int y, int cx, int cy, uint f);
        [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
        [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
        [DllImport("user32")] static extern bool SystemParametersInfo(int a, int b, ref RECT r, int d);
        [DllImport("kernel32")] static extern IntPtr CreateToolhelp32Snapshot(int f, int id);
        [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] static extern bool Process32First(IntPtr s, ref PROCESSENTRY32 e);
        [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] static extern bool Process32Next(IntPtr s, ref PROCESSENTRY32 e);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32")] static extern IntPtr OpenProcess(int acceso, bool heredar, int id);
        [DllImport("ntdll")] static extern int NtQueryInformationProcess(IntPtr p, int que, IntPtr donde, int n, out int usado);
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern IntPtr CommandLineToArgvW(string linea, out int cuantos);
        [DllImport("kernel32")] static extern IntPtr LocalFree(IntPtr p);
        [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")] static extern bool QueryFullProcessImageName(IntPtr p, int f, StringBuilder s, ref int n);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int id);
        [DllImport("user32")] static extern bool AllowSetForegroundWindow(int id);
        [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int n);
        const string Marca = "BurbujaPermisosOrden", MarcaApp = "BurbujaPermisosApp", MarcaAlto = "BurbujaPermisosAlto", MarcaJusto = "BurbujaPermisosJusto", MarcaMinimo = "BurbujaPermisosMinimo", MarcaElegida = "BurbujaPermisosElegida";

        public static void PrepararVentana(IntPtr h, long orden, string app)
        {
            SetProp(h, Marca, new IntPtr(orden));
            if (app != null) SetProp(h, MarcaApp, new IntPtr(app == "codex" ? 2 : 1));
            const int NoActivar = 0x08000000, SinAltTab = 0x80;     // no roba el teclado ni sale en Alt+Tab
            SetWindowLongPtr(h, -20, new IntPtr(GetWindowLongPtr(h, -20).ToInt64() | NoActivar | SinAltTab));
        }

        public static void Elegir(IntPtr h) { SetProp(h, MarcaElegida, new IntPtr(DateTime.UtcNow.Ticks)); }
        public static void Publicar(IntPtr h, int alto, int justo, int minimo) { SetProp(h, MarcaAlto, new IntPtr(alto)); SetProp(h, MarcaJusto, new IntPtr(justo)); SetProp(h, MarcaMinimo, new IntPtr(minimo)); }

        public static List<Puesta> Burbujas()
        {
            var l = new List<Puesta>();
            EnumWindows((h, x) =>
            {
                long o = GetProp(h, Marca).ToInt64();
                if (o == 0 || !IsWindowVisible(h)) return true;
                var b = new Puesta { H = h, Orden = o, Elegida = GetProp(h, MarcaElegida).ToInt64(), Alto = GetProp(h, MarcaAlto).ToInt32(), Justo = GetProp(h, MarcaJusto).ToInt32(), Minimo = GetProp(h, MarcaMinimo).ToInt32() };
                if (b.Minimo == 0) { var r = Rect(h); b.Alto = b.Justo = b.Minimo = r.Bottom - r.Top; }     // recién creada o de una versión anterior
                l.Add(b);
                return true;
            }, IntPtr.Zero);
            return l;
        }

        // Quién espera respuesta en una burbuja: 1 Claude, 2 Codex, 3 los dos
        public static int Esperando() { return Burbujas().Aggregate(0, (n, b) => n | GetProp(b.H, MarcaApp).ToInt32()); }

        public static void Colocar(IntPtr h, int x, int y, int ancho, int alto) { SetWindowPos(h, new IntPtr(-1), x, y, ancho, alto, 0x0010); }

        public static RECT Rect(IntPtr h) { RECT r; GetWindowRect(h, out r); return r; }
        public static RECT ZonaPrincipal() { var r = new RECT(); SystemParametersInfo(0x30, 0, ref r, 0); return r; }
        public static void Mover(IntPtr h, int x, int y) { SetWindowPos(h, new IntPtr(-1), x, y, 0, 0, 0x0001 | 0x0010); }
        public static void SiempreEncima(IntPtr h) { SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); }

        // Abre algo de fuera: una web, una sesión, una consola. En las pruebas solo se apunta, para no mover la pantalla.
        public static void Lanzar(ProcessStartInfo que)
        {
            if (string.IsNullOrEmpty(Permisos.Prueba)) { Process.Start(que); return; }
            System.IO.File.AppendAllText(System.IO.Path.Combine(Permisos.Prueba, "abierto.txt"), que.FileName + " " + que.Arguments + "\r\n");
        }

        // Un enlace a la sesión, si lo hay; si no, la aplicación sin más. false si no se ha podido abrir nada.
        public static bool Abrir(string enlace, string aumid)
        {
            AllowSetForegroundWindow(-1);
            try
            {
                if (enlace != null) { Lanzar(new ProcessStartInfo(enlace)); return true; }
            }
            catch (Exception e) { Registro.Anotar("abrir", "", "error", e.GetType().Name); }
            if (aumid == null) return false;
            try { Lanzar(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + aumid) { UseShellExecute = false }); return true; }
            catch (Exception e) { Registro.Anotar("abrir", "", "error", e.GetType().Name); return false; }
        }

        public static bool TraerDelante(IntPtr h)
        {
            if (!IsWindow(h)) return false;
            if (IsIconic(h)) ShowWindow(h, 9);
            Native.SetForegroundWindow(h);
            return true;
        }

        public static bool Existe(IntPtr h) { return IsWindow(h); }
        public static IntPtr Delante() { return GetForegroundWindow(); }

        // La ventana que el usuario tiene delante: su título y el programa al que pertenece
        public static void Delante(out string titulo, out string programa)
        {
            var h = GetForegroundWindow();
            var t = new StringBuilder(512);
            GetWindowText(h, t, t.Capacity);
            titulo = t.ToString(); programa = "";
            int id;
            GetWindowThreadProcessId(h, out id);
            programa = Programa(id);
        }

        // La ruta de un programa en marcha; vacía si no se puede saber
        public static string Programa(int id)
        {
            IntPtr p = OpenProcess(0x1000, false, id);
            if (p == IntPtr.Zero) return "";
            var r = new StringBuilder(1024);
            int n = r.Capacity;
            bool ok = QueryFullProcessImageName(p, 0, r, ref n);
            CloseHandle(p);
            return ok ? r.ToString() : "";
        }

        // La orden con la que se lanzó, en trozos; vacía si no se puede leer
        public static string[] Orden(int id)
        {
            const int LineaDeOrdenes = 60;
            IntPtr p = OpenProcess(0x1000, false, id), m = IntPtr.Zero, trozos = IntPtr.Zero;
            if (p == IntPtr.Zero) return new string[0];
            try
            {
                int n, cuantos;
                NtQueryInformationProcess(p, LineaDeOrdenes, IntPtr.Zero, 0, out n);
                if (n <= 2 * IntPtr.Size) return new string[0];
                m = Marshal.AllocHGlobal(n);
                if (NtQueryInformationProcess(p, LineaDeOrdenes, m, n, out n) != 0) return new string[0];
                // Un UNICODE_STRING: lo que ocupa, en bytes, y dónde está el texto
                string linea = Marshal.PtrToStringUni(Marshal.ReadIntPtr(m, IntPtr.Size), (ushort)Marshal.ReadInt16(m) / 2);
                if (linea.Trim() == "" || (trozos = CommandLineToArgvW(linea, out cuantos)) == IntPtr.Zero) return new string[0];
                return Enumerable.Range(0, cuantos).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(trozos, i * IntPtr.Size))).ToArray();
            }
            finally { CloseHandle(p); Marshal.FreeHGlobal(m); if (trozos != IntPtr.Zero) LocalFree(trozos); }
        }

        public static Dictionary<int, int> PadresDeProcesos()
        {
            var m = new Dictionary<int, int>();
            IntPtr s = CreateToolhelp32Snapshot(2, 0);
            var e = new PROCESSENTRY32 { dwSize = Marshal.SizeOf(typeof(PROCESSENTRY32)) };
            for (bool ok = Process32First(s, ref e); ok; ok = Process32Next(s, ref e)) m[e.th32ProcessID] = e.th32ParentProcessID;
            CloseHandle(s);
            return m;
        }
    }
}
