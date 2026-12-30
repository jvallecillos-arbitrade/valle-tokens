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

        // Pasa a ser la de arriba: las demás se corren hacia abajo
        protected void PonerPrimera()
        {
            orden = Math.Min(orden, Win.Burbujas().Min(b => b.Value) - 1);
            Win.CambiarOrden(hwnd, orden);
        }

        // Si la burbuja acaba de salir o de moverse, ese clic iba para otra cosa: se ignora.
        protected bool Quieta { get { return (DateTime.UtcNow - quietaDesde).TotalMilliseconds >= EsperaClicMs; } }
        protected void NoTocar() { quietaDesde = DateTime.UtcNow; }

        protected virtual void CadaSegundo() { }
        // y: dónde empieza la tarjeta; limite: hasta dónde puede llegar; en píxeles de la pantalla y sin contar la sombra
        protected virtual void Ajustar(int y, int alto, int limite, int delante) { }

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

        // Las burbujas (cada una es su propio proceso) se apilan por orden: primero los permisos, según llegan.
        void Colocar()
        {
            var zona = Win.ZonaPrincipal();
            double escala = Escala;
            int sombra = (int)((Lista.Sombra.Top + Lista.Sombra.Bottom) * escala);
            int sep = (int)(Separacion * escala), y = zona.Top + (int)(MargenArriba * escala), delante = 0;
            foreach (var otra in Win.Burbujas().Where(b => b.Value < orden))
            {
                var o = Win.Rect(otra.Key);
                y += o.Bottom - o.Top - sombra + sep; delante++;
            }
            int limite = zona.Bottom - sep;
            var yo = Win.Rect(hwnd);
            Ajustar(y, yo.Bottom - yo.Top - sombra, limite, delante);
            yo = Win.Rect(hwnd);
            y = Math.Max(zona.Top, Math.Min(y, limite - (yo.Bottom - yo.Top - sombra))) - (int)(Lista.Sombra.Top * escala);
            int x = zona.Right - (yo.Right - yo.Left) - (int)((MargenDerecho - Lista.Sombra.Right) * escala);
            if (yo.Left != x || yo.Top != y) { Win.Mover(hwnd, x, y); NoTocar(); }
            else if (quietaDesde == DateTime.MaxValue) NoTocar();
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
        [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")] static extern bool QueryFullProcessImageName(IntPtr p, int f, StringBuilder s, ref int n);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int id);
        [DllImport("user32")] static extern bool AllowSetForegroundWindow(int id);
        [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int n);
        const string Marca = "BurbujaPermisosOrden", MarcaApp = "BurbujaPermisosApp";

        public static void PrepararVentana(IntPtr h, long orden, string app)
        {
            SetProp(h, Marca, new IntPtr(orden));
            if (app != null) SetProp(h, MarcaApp, new IntPtr(app == "codex" ? 2 : 1));
            const int NoActivar = 0x08000000, SinAltTab = 0x80;     // no roba el teclado ni sale en Alt+Tab
            SetWindowLongPtr(h, -20, new IntPtr(GetWindowLongPtr(h, -20).ToInt64() | NoActivar | SinAltTab));
        }

        public static void CambiarOrden(IntPtr h, long orden) { SetProp(h, Marca, new IntPtr(orden)); }

        public static List<KeyValuePair<IntPtr, long>> Burbujas()
        {
            var l = new List<KeyValuePair<IntPtr, long>>();
            EnumWindows((h, x) =>
            {
                long o = GetProp(h, Marca).ToInt64();
                if (o != 0 && IsWindowVisible(h)) l.Add(new KeyValuePair<IntPtr, long>(h, o));
                return true;
            }, IntPtr.Zero);
            return l;
        }

        // Quién espera respuesta en una burbuja: 1 Claude, 2 Codex, 3 los dos
        public static int Esperando() { return Burbujas().Aggregate(0, (n, b) => n | GetProp(b.Key, MarcaApp).ToInt32()); }

        public static void Colocar(IntPtr h, int x, int y, int ancho, int alto) { SetWindowPos(h, new IntPtr(-1), x, y, ancho, alto, 0x0010); }

        public static RECT Rect(IntPtr h) { RECT r; GetWindowRect(h, out r); return r; }
        public static RECT ZonaPrincipal() { var r = new RECT(); SystemParametersInfo(0x30, 0, ref r, 0); return r; }
        public static void Mover(IntPtr h, int x, int y) { SetWindowPos(h, new IntPtr(-1), x, y, 0, 0, 0x0001 | 0x0010); }
        public static void SiempreEncima(IntPtr h) { SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); }

        // Un enlace a la sesión, si lo hay; si no, la aplicación sin más
        // Abre algo de fuera: una web, una sesión, una consola. En las pruebas solo se apunta, para no mover la pantalla.
        public static void Lanzar(ProcessStartInfo que)
        {
            if (string.IsNullOrEmpty(Permisos.Prueba)) { Process.Start(que); return; }
            System.IO.File.AppendAllText(System.IO.Path.Combine(Permisos.Prueba, "abierto.txt"), que.FileName + " " + que.Arguments + "\r\n");
        }

        public static void Abrir(string enlace, string aumid)
        {
            AllowSetForegroundWindow(-1);
            try
            {
                if (enlace != null) { Lanzar(new ProcessStartInfo(enlace)); return; }
            }
            catch (Exception e) { Registro.Anotar("abrir", "", "error", e.Message); }
            try { Lanzar(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + aumid) { UseShellExecute = false }); }
            catch (Exception e) { Registro.Anotar("abrir", "", "error", e.Message); }
        }

        public static void TraerDelante(IntPtr h)
        {
            if (IsIconic(h)) ShowWindow(h, 9);
            Native.SetForegroundWindow(h);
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
            IntPtr p = OpenProcess(0x1000, false, id);
            if (p == IntPtr.Zero) return;
            var r = new StringBuilder(1024);
            int n = r.Capacity;
            if (QueryFullProcessImageName(p, 0, r, ref n)) programa = r.ToString();
            CloseHandle(p);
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
