using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace ValleTokens
{
    // La burbuja: siempre visible a la derecha, sin robar el teclado, hasta que se contesta. Colores y letra, los de Look.
    class Burbuja : Window
    {
        const int Separacion = 8, MargenDerecho = 16, MargenArriba = 72, EsperaClicMs = 500, MaxCaracteres = 60000;

        readonly Peticion p;
        readonly Respuesta r = new Respuesta();
        readonly List<KeyValuePair<Pregunta, List<ToggleButton>>> grupos = new List<KeyValuePair<Pregunta, List<ToggleButton>>>();
        readonly long orden = DateTime.UtcNow.Ticks;
        StackPanel cuerpo;
        Button plegar;
        CheckBox recordar;
        TextBlock falta;
        IntPtr hwnd;
        DateTime quietaDesde = DateTime.MaxValue;
        bool plegadaPorMi, plegadaPorSitio;
        int altoAbierta, vueltas;

        public static Respuesta Mostrar(Peticion p)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.Resources = (ResourceDictionary)XamlReader.Parse(Estilos.Xaml());
            var v = new Burbuja(p);
            app.Run(v);
            return v.r;
        }

        Burbuja(Peticion p)
        {
            this.p = p;
            Title = p.Nombre + " espera tu respuesta";
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            Topmost = true; ShowActivated = false; SizeToContent = SizeToContent.Height; Width = 380;
            WindowStartupLocation = WindowStartupLocation.Manual; Left = -4000; Top = 0;
            UseLayoutRounding = true; FontSize = 14;
            FontFamily = new FontFamily("Segoe UI");
            SetResourceReference(BackgroundProperty, "Fondo");
            SetResourceReference(ForegroundProperty, "Texto");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Content = Construir();
            SourceInitialized += (s, e) => Preparar();
            Loaded += (s, e) => { Colocar(); Reloj(); };
        }

        // ---------- contenido ----------

        UIElement Construir()
        {
            var raiz = new StackPanel { Margin = new Thickness(18, 10, 18, 18) };
            raiz.Children.Add(Cabecera());
            raiz.Children.Add(Texto(p.Titulo, 17, FontWeights.SemiBold, "Texto", new Thickness(0, 6, 0, 0)));

            cuerpo = new StackPanel();
            if (p.Descripcion.Trim() != "") cuerpo.Children.Add(Texto(Recortar(p.Descripcion, 400), 13, FontWeights.Normal, "Suave", new Thickness(0, 4, 0, 0)));
            if (p.Detalle.Trim() != "") cuerpo.Children.Add(Bloque());
            foreach (var q in p.Preguntas) cuerpo.Children.Add(BloquePregunta(q));

            if (p.Regla != null)
            {
                recordar = new CheckBox { Margin = new Thickness(0, 8, 0, 0), Style = (Style)Application.Current.Resources["Opcion"] };
                var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
                t.Inlines.Add("No volver a preguntar por ");
                t.Inlines.Add(new System.Windows.Documents.Run(p.Regla) { FontFamily = Mono });
                recordar.Content = t;
                AutomationProperties.SetName(recordar, "No volver a preguntar por " + p.Regla);
                cuerpo.Children.Add(recordar);
            }

            falta = Texto("Elige una opción en cada pregunta", 13, FontWeights.SemiBold, "Error", new Thickness(0, 12, 0, 0));
            falta.Visibility = Visibility.Collapsed;
            cuerpo.Children.Add(falta);
            cuerpo.Children.Add(Botones());
            raiz.Children.Add(cuerpo);
            return raiz;
        }

        UIElement Cabecera()
        {
            var g = new DockPanel { Height = 30, LastChildFill = true };
            plegar = new Button { Style = (Style)Application.Current.Resources["Icono"], Content = "\uE70E" };
            plegar.Click += (s, e) => { plegadaPorMi = cuerpo.Visibility == Visibility.Visible; plegadaPorSitio = false; Plegar(plegadaPorMi); };
            AutomationProperties.SetName(plegar, "Plegar");
            plegar.ToolTip = "Plegar";
            DockPanel.SetDock(plegar, Dock.Right);
            g.Children.Add(plegar);

            var n = Texto(p.Nombre, 15.5, FontWeights.Bold, "Texto", new Thickness(0, 0, 12, 0));
            n.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(n, Dock.Left);
            g.Children.Add(n);

            string corta = string.Join("\\", p.Carpeta.Replace('/', '\\').TrimEnd('\\').Split('\\').Reverse().Take(2).Reverse());
            var c = Texto(corta, 12, FontWeights.Normal, "Suave", new Thickness(0, 0, 6, 0));
            c.HorizontalAlignment = HorizontalAlignment.Right; c.VerticalAlignment = VerticalAlignment.Center;
            c.TextWrapping = TextWrapping.NoWrap; c.TextTrimming = TextTrimming.CharacterEllipsis;
            if (p.Carpeta != "") c.ToolTip = p.Carpeta;
            g.Children.Add(c);
            return g;
        }

        UIElement Bloque()
        {
            string s = p.Detalle.Replace("\r\n", "\n").TrimEnd();
            var caja = new StackPanel();
            var t = Texto(s.Length > MaxCaracteres ? s.Substring(0, MaxCaracteres) : s, p.Monoespaciado ? 13 : 14, FontWeights.Normal, "Texto", new Thickness(12));
            if (p.Monoespaciado) t.FontFamily = Mono;
            t.LineHeight = p.Monoespaciado ? 18 : 21;
            caja.Children.Add(t);
            if (s.Length > MaxCaracteres)
                caja.Children.Add(Texto("Faltan " + (s.Length - MaxCaracteres).ToString("N0") + " caracteres por enseñar. Míralo entero en " + p.Nombre + " antes de permitirlo",
                    13, FontWeights.SemiBold, "Error", new Thickness(12, 0, 12, 12)));
            var sv = new ScrollViewer { MaxHeight = p.Monoespaciado ? 220 : 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = caja, Focusable = false };
            var b = new Border { CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 12, 0, 0), Child = sv };
            b.SetResourceReference(Border.BackgroundProperty, "Bloque");
            AutomationProperties.SetName(sv, "Detalle");
            return b;
        }

        UIElement BloquePregunta(Pregunta q)
        {
            var s = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            if (p.Preguntas.Count > 1) s.Children.Add(Texto(Traductor.Visible(q.Texto), 14, FontWeights.SemiBold, "Texto", new Thickness(0, 4, 0, 4)));
            var botones = new List<ToggleButton>();
            string grupo = Guid.NewGuid().ToString("N");
            foreach (var o in q.Opciones)
            {
                ToggleButton b = q.Varias ? (ToggleButton)new CheckBox() : new RadioButton { GroupName = grupo };
                b.Style = (Style)Application.Current.Resources["Opcion"];
                b.Tag = o.Etiqueta;
                if (!q.Varias) b.Uid = "una";   // una sola respuesta: círculo en vez de casilla
                var c = new StackPanel();
                c.Children.Add(Texto(Traductor.Visible(o.Etiqueta), 14, FontWeights.SemiBold, "Texto", new Thickness(0)));
                if (o.Descripcion != "") c.Children.Add(Texto(Traductor.Visible(o.Descripcion), 13, FontWeights.Normal, "Suave", new Thickness(0, 2, 0, 0)));
                b.Content = c;
                AutomationProperties.SetName(b, o.Etiqueta);
                botones.Add(b);
                s.Children.Add(b);
            }
            grupos.Add(new KeyValuePair<Pregunta, List<ToggleButton>>(q, botones));
            return s;
        }

        UIElement Botones()
        {
            var w = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
            w.Children.Add(Boton(p.TextoSi, "Principal", () =>
            {
                foreach (var g in grupos)
                {
                    var marcadas = g.Value.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToArray();
                    if (marcadas.Length == 0) { falta.Visibility = Visibility.Visible; r.Contestado.Clear(); return; }
                    r.Contestado[g.Key.Texto] = string.Join(", ", marcadas);
                }
                r.Recordar = recordar != null && recordar.IsChecked == true;
                Contestar(Decision.Si);
            }));
            if (p.TextoNo != null) w.Children.Add(Boton(p.TextoNo, "Secundario", () => Contestar(Decision.No)));
            if (p.TextoAbrir != null) w.Children.Add(Boton(p.TextoAbrir, "Terciario", () =>
            {
                Win.AbrirApp(p.Aumid);
                if (p.AbrirCierra) Contestar(Decision.Ninguna);
            }));
            return w;
        }

        Button Boton(string texto, string estilo, Action hacer)
        {
            var b = new Button { Content = texto, Style = (Style)Application.Current.Resources[estilo], Margin = new Thickness(0, 0, 10, 0) };
            // Si la burbuja acaba de salir o de moverse, ese clic iba para otra cosa: se ignora.
            b.Click += (s, e) => { if ((DateTime.UtcNow - quietaDesde).TotalMilliseconds >= EsperaClicMs) hacer(); };
            return b;
        }

        void Contestar(Decision d) { r.Decision = d; Close(); }

        static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas");

        static TextBlock Texto(string s, double tam, FontWeight peso, string color, Thickness margen)
        {
            var t = new TextBlock { Text = s, FontSize = tam, FontWeight = peso, Margin = margen, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, color);
            return t;
        }

        static string Recortar(string s, int n) { return s.Length <= n ? s : s.Substring(0, n) + "…"; }

        // ---------- comportamiento ----------

        void Preparar()
        {
            hwnd = new WindowInteropHelper(this).Handle;
            Win.PrepararVentana(hwnd, orden);
            Native.RoundCorners(hwnd, Look.Border);
        }

        void Plegar(bool si)
        {
            cuerpo.Visibility = si ? Visibility.Collapsed : Visibility.Visible;
            plegar.Content = si ? "\uE70D" : "\uE70E";
            AutomationProperties.SetName(plegar, si ? "Desplegar" : "Plegar");
            plegar.ToolTip = si ? "Desplegar" : "Plegar";
            UpdateLayout();
            quietaDesde = DateTime.UtcNow;
        }

        void Reloj()
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            t.Tick += (s, e) =>
            {
                Colocar();
                if (++vueltas % 8 == 0)
                {
                    Win.SiempreEncima(hwnd);
                    if (p.SigueViva != null && !p.SigueViva()) Contestar(Decision.Ninguna);
                }
            };
            t.Start();
        }

        // Las burbujas (cada una es su propio proceso) se apilan por orden de llegada.
        void Colocar()
        {
            var zona = Win.ZonaPrincipal();
            double escala = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11;
            int sep = (int)(Separacion * escala), y = zona.Top + (int)(MargenArriba * escala);
            var yo = Win.Rect(hwnd);
            int alto = yo.Bottom - yo.Top, ancho = yo.Right - yo.Left, delante = 0;
            foreach (var otra in Win.Burbujas().Where(b => b.Value < orden))
            {
                var o = Win.Rect(otra.Key);
                y += o.Bottom - o.Top + sep; delante++;
            }
            bool abierta = cuerpo.Visibility == Visibility.Visible;
            if (abierta) altoAbierta = alto;
            int limite = zona.Bottom - sep;
            if (abierta && delante > 0 && y + alto > limite) { plegadaPorSitio = true; Plegar(true); }
            else if (!abierta && plegadaPorSitio && !plegadaPorMi && y + altoAbierta <= limite) { plegadaPorSitio = false; Plegar(false); }
            y = Math.Max(zona.Top, Math.Min(y, limite - alto));
            int x = zona.Right - ancho - (int)(MargenDerecho * escala);
            if (yo.Left != x || yo.Top != y) { Win.Mover(hwnd, x, y); quietaDesde = DateTime.UtcNow; }
            else if (quietaDesde == DateTime.MaxValue) quietaDesde = DateTime.UtcNow;
        }
    }

    static class Estilos
    {
        static string Hex(System.Drawing.Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }

        public static string Xaml()
        {
            var c = new[] { Hex(Look.Bg), Hex(Look.Fg), Hex(Look.Dim), "#2C2C2C", "#7A7A7A", "#E8E8E8", "#181818", "#FFFFFF", Hex(Look.HoverBg), "#4A4A4A", Hex(Look.Red) };
            var claves = new[] { "Fondo", "Texto", "Suave", "Bloque", "Borde", "Accion", "SobreAccion", "AccionEncima", "Encima", "EncimaDeEncima", "Error" };
            var s = new StringBuilder("<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:sys='clr-namespace:System;assembly=mscorlib'>");
            for (int i = 0; i < c.Length; i++) s.Append("<SolidColorBrush x:Key='" + claves[i] + "' Color='" + c[i] + "'/>");
            s.Append(Boton("Principal", "Accion", "SobreAccion", "AccionEncima", "18,0", "None"));
            s.Append(Boton("Secundario", "Encima", "Texto", "EncimaDeEncima", "18,0", "None"));
            s.Append(Boton("Terciario", "Fondo", "Texto", "Fondo", "0", "Underline"));
            s.Append(@"
    <Style x:Key='Icono' TargetType='Button'>
      <Setter Property='Width' Value='30'/><Setter Property='Height' Value='30'/><Setter Property='Margin' Value='0,0,-8,0'/>
      <Setter Property='FontFamily' Value='Segoe Fluent Icons, Segoe MDL2 Assets'/><Setter Property='FontSize' Value='12'/><Setter Property='TextOptions.TextRenderingMode' Value='Grayscale'/>
      <Setter Property='Foreground' Value='{DynamicResource Suave}'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='b' CornerRadius='6' Background='{DynamicResource Fondo}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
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

        static string Boton(string clave, string fondo, string texto, string encima, string relleno, string subrayado)
        {
            return @"
    <Style x:Key='" + clave + @"' TargetType='Button'>
      <Setter Property='Height' Value='40'/><Setter Property='MinWidth' Value='48'/><Setter Property='FontSize' Value='14'/><Setter Property='FontWeight' Value='SemiBold'/>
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

        public static void AbrirApp(string aumid)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + aumid) { UseShellExecute = false }); }
            catch (Exception e) { Registro.Anotar("abrir", "", "error", e.Message); }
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
