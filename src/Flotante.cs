using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace ValleTokens
{
    // Lo que comparten las burbujas de la derecha: siempre visibles, sin robar el teclado y apiladas por orden.
    // Colores y letra, los de Look.
    abstract class Flotante : Window
    {
        const int Separacion = 8, MargenDerecho = 16, MargenArriba = 72, EsperaClicMs = 500;

        readonly long orden;
        IntPtr hwnd;
        DateTime quietaDesde = DateTime.MaxValue;
        int vueltas;

        protected static Application Aplicacion()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.Resources = (ResourceDictionary)XamlReader.Parse(Estilos.Xaml());
            return app;
        }

        protected Flotante(string titulo, long orden)
        {
            this.orden = orden;
            Title = titulo;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            Topmost = true; ShowActivated = false; SizeToContent = SizeToContent.Height; Width = 380;
            WindowStartupLocation = WindowStartupLocation.Manual; Left = -4000; Top = 0;
            UseLayoutRounding = true; FontSize = 14;
            FontFamily = new FontFamily("Segoe UI");
            SetResourceReference(BackgroundProperty, "Fondo");
            SetResourceReference(ForegroundProperty, "Texto");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            SourceInitialized += (s, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Win.PrepararVentana(hwnd, orden);
                Native.RoundCorners(hwnd, Look.Border);
            };
            Loaded += (s, e) => { Colocar(); Reloj(); };
        }

        protected static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas");

        protected static Style Estilo(string clave) { return (Style)Application.Current.Resources[clave]; }

        protected static TextBlock Texto(string s, double tam, FontWeight peso, string color, Thickness margen)
        {
            var t = new TextBlock { Text = s, FontSize = tam, FontWeight = peso, Margin = margen, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, color);
            return t;
        }

        protected Button Boton(string texto, string estilo, Action hacer)
        {
            var b = new Button { Content = texto, Style = Estilo(estilo) };
            b.Click += (s, e) => { if (Quieta) hacer(); };
            return b;
        }

        // Si la burbuja acaba de salir o de moverse, ese clic iba para otra cosa: se ignora.
        protected bool Quieta { get { return (DateTime.UtcNow - quietaDesde).TotalMilliseconds >= EsperaClicMs; } }
        protected void NoTocar() { quietaDesde = DateTime.UtcNow; }

        protected virtual void CadaSegundo() { }
        // y: dónde empieza; limite: hasta dónde puede llegar; en píxeles de la pantalla
        protected virtual void Ajustar(int y, int alto, int limite, int delante) { }

        protected double Escala { get { return PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11; } }

        void Reloj()
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            t.Tick += (s, e) =>
            {
                Colocar();
                if (++vueltas % 8 == 0) { Win.SiempreEncima(hwnd); CadaSegundo(); }
            };
            t.Start();
        }

        // Las burbujas (cada una es su propio proceso) se apilan por orden: primero los permisos, según llegan.
        void Colocar()
        {
            var zona = Win.ZonaPrincipal();
            double escala = Escala;
            int sep = (int)(Separacion * escala), y = zona.Top + (int)(MargenArriba * escala), delante = 0;
            foreach (var otra in Win.Burbujas().Where(b => b.Value < orden))
            {
                var o = Win.Rect(otra.Key);
                y += o.Bottom - o.Top + sep; delante++;
            }
            int limite = zona.Bottom - sep;
            var yo = Win.Rect(hwnd);
            Ajustar(y, yo.Bottom - yo.Top, limite, delante);
            yo = Win.Rect(hwnd);
            y = Math.Max(zona.Top, Math.Min(y, limite - (yo.Bottom - yo.Top)));
            int x = zona.Right - (yo.Right - yo.Left) - (int)(MargenDerecho * escala);
            if (yo.Left != x || yo.Top != y) { Win.Mover(hwnd, x, y); NoTocar(); }
            else if (quietaDesde == DateTime.MaxValue) NoTocar();
        }
    }

    static class Estilos
    {
        static string Hex(System.Drawing.Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }

        public static string Xaml()
        {
            var c = new[] { Hex(Look.Bg), Hex(Look.Fg), Hex(Look.Dim), "#2C2C2C", "#7A7A7A", "#E8E8E8", "#181818", "#FFFFFF", Hex(Look.HoverBg), "#4A4A4A", Hex(Look.Red), Hex(Look.Line), "#282828", "#00FFFFFF" };
            var claves = new[] { "Fondo", "Texto", "Suave", "Bloque", "Borde", "Accion", "SobreAccion", "AccionEncima", "Encima", "EncimaDeEncima", "Error", "Linea", "FilaEncima", "Nada" };
            var s = new StringBuilder("<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:sys='clr-namespace:System;assembly=mscorlib'>");
            for (int i = 0; i < c.Length; i++) s.Append("<SolidColorBrush x:Key='" + claves[i] + "' Color='" + c[i] + "'/>");
            s.Append(Boton("Principal", 44, 14, "SemiBold", "Accion", "SobreAccion", "AccionEncima", "20,0", "None"));
            s.Append(Boton("Secundario", 44, 14, "SemiBold", "Encima", "Texto", "EncimaDeEncima", "20,0", "None"));
            s.Append(Boton("Terciario", 44, 14, "Normal", "Nada", "Texto", "Nada", "0", "Underline"));
            s.Append(Boton("Enlace", 32, 13, "Normal", "Nada", "Texto", "Nada", "0", "Underline"));
            s.Append(@"
    <Style x:Key='Icono' TargetType='Button'>
      <Setter Property='Width' Value='36'/><Setter Property='Height' Value='36'/>
      <Setter Property='FontFamily' Value='Segoe Fluent Icons, Segoe MDL2 Assets'/><Setter Property='FontSize' Value='12'/><Setter Property='TextOptions.TextRenderingMode' Value='Grayscale'/>
      <Setter Property='Foreground' Value='{DynamicResource Suave}'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='b' CornerRadius='6' Background='{DynamicResource Nada}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
        <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Encima}'/></Trigger></ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style x:Key='Opcion' TargetType='ToggleButton'>
      <Setter Property='Foreground' Value='{DynamicResource Texto}'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Margin' Value='0,0,0,4'/><Setter Property='MinHeight' Value='40'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToggleButton'>
        <Border x:Name='f' CornerRadius='6' Background='{DynamicResource Fondo}' Padding='8,10' Margin='-8,0,-8,0'>
          <DockPanel>
            <Border x:Name='m' DockPanel.Dock='Left' Width='20' Height='20' CornerRadius='4' BorderThickness='1.5' BorderBrush='{DynamicResource Borde}' Background='{DynamicResource Fondo}' VerticalAlignment='Top' Margin='0,1,12,0'>
              <TextBlock x:Name='v' Text='&#xE73E;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='12' Foreground='{DynamicResource SobreAccion}' HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='Hidden'/>
            </Border>
            <ContentPresenter VerticalAlignment='Center'/>
          </DockPanel>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='f' Property='Background' Value='{DynamicResource Encima}'/></Trigger>
          <Trigger Property='IsChecked' Value='True'>
            <Setter TargetName='m' Property='Background' Value='{DynamicResource Accion}'/><Setter TargetName='m' Property='BorderBrush' Value='{DynamicResource Accion}'/>
            <Setter TargetName='v' Property='Visibility' Value='Visible'/>
          </Trigger>
          <DataTrigger Binding='{Binding Uid, RelativeSource={RelativeSource Self}}' Value='una'>
            <Setter TargetName='m' Property='CornerRadius' Value='10'/><Setter TargetName='v' Property='FontSize' Value='11'/>
          </DataTrigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType='ScrollBar'>
      <Style.Resources><sys:Double x:Key='{x:Static SystemParameters.VerticalScrollBarButtonHeightKey}'>80</sys:Double></Style.Resources>
      <Setter Property='Width' Value='12'/><Setter Property='MinWidth' Value='12'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
        <Track x:Name='PART_Track' IsDirectionReversed='True'>
          <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
            <Border Background='Transparent'><Border CornerRadius='3' Margin='3,3,3,3' Background='{DynamicResource Borde}'/></Border>
          </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
        </Track>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    </ResourceDictionary>");
            return s.ToString();
        }

        static string Boton(string clave, int alto, int letra, string peso, string fondo, string texto, string encima, string relleno, string subrayado)
        {
            return @"
    <Style x:Key='" + clave + @"' TargetType='Button'>
      <Setter Property='Height' Value='" + alto + @"'/><Setter Property='MinWidth' Value='48'/><Setter Property='FontSize' Value='" + letra + @"'/><Setter Property='FontWeight' Value='" + peso + @"'/>
      <Setter Property='Foreground' Value='{DynamicResource " + texto + @"}'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='b' CornerRadius='6' Background='{DynamicResource " + fondo + @"}' Padding='" + relleno + @"'>
          <TextBlock Text='{TemplateBinding Content}' TextDecorations='" + subrayado + @"' HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource " + encima + @"}'/></Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.75'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>";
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
        const string Marca = "BurbujaPermisosOrden";

        public static void PrepararVentana(IntPtr h, long orden)
        {
            SetProp(h, Marca, new IntPtr(orden));
            const int NoActivar = 0x08000000, SinAltTab = 0x80;     // no roba el teclado ni sale en Alt+Tab
            SetWindowLongPtr(h, -20, new IntPtr(GetWindowLongPtr(h, -20).ToInt64() | NoActivar | SinAltTab));
        }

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

        public static RECT Rect(IntPtr h) { RECT r; GetWindowRect(h, out r); return r; }
        public static RECT ZonaPrincipal() { var r = new RECT(); SystemParametersInfo(0x30, 0, ref r, 0); return r; }
        public static void Mover(IntPtr h, int x, int y) { SetWindowPos(h, new IntPtr(-1), x, y, 0, 0, 0x0001 | 0x0010); }
        public static void SiempreEncima(IntPtr h) { SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); }

        // Un enlace a la sesión, si lo hay; si no, la aplicación sin más
        public static void Abrir(string enlace, string aumid)
        {
            AllowSetForegroundWindow(-1);
            try
            {
                if (enlace != null) { Process.Start(enlace); return; }
            }
            catch (Exception e) { Registro.Anotar("abrir", "", "error", e.Message); }
            try { Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + aumid) { UseShellExecute = false }); }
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
