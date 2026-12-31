using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace ValleTokens
{
    // El aspecto de todo ValleTokens, en un solo sitio. Tarjetas de 300 de ancho con filas agrupadas, como los ajustes
    // del móvil. Las reglas: decidir es siempre un botón a todo lo ancho; ir a otro sitio, una fila con flecha;
    // encender o apagar, un interruptor. En oscuro, salvo que se quite en «Más».
    static class Tema
    {
        // Va en un archivo de la carpeta común y no en config.txt: los hooks no ven el AppData de verdad
        static readonly string EnClaro = System.IO.Path.Combine(Permisos.Carpeta, "claro");
        public static bool Oscuro
        {
            get { return !System.IO.File.Exists(EnClaro); }
            set
            {
                System.IO.Directory.CreateDirectory(Permisos.Carpeta);
                if (value) System.IO.File.Delete(EnClaro); else System.IO.File.WriteAllText(EnClaro, "");
                Seguir();
            }
        }

        // Los iconos del reloj sí van con la barra de tareas de Windows: si no, no se verían
        public static bool BarraEnClaro { get { return Claro("SystemUsesLightTheme", false); } }

        static bool Claro(string valor, bool sino)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue(valor);
                    return v is int ? (int)v != 0 : sino;
                }
            }
            catch (Exception) { return sino; }
        }

        static readonly string[] Nombres = { "Fondo", "Hoja", "Tinta", "Suave", "Tenue", "Pulsado", "Linea", "Apagado", "Poco", "Mal", "Mas", "Boton", "SobreBoton", "Filo" };
        static readonly string[] Claros = { "#F2F3F1", "#FEFEFD", "#121316", "#5A5E66", "#868A92", "#E6E8E5", "#E2E4E1", "#8A8E94", "#A85500", "#B3261E", "#1B6B3A", "#121316", "#FEFEFD", "#1F121316" };
        static readonly string[] Oscuros = { "#1B1D20", "#282A2E", "#F4F4F2", "#A9ACB2", "#83878F", "#34373C", "#3A3D42", "#6D7178", "#F2B04A", "#FF9A91", "#7FD49C", "#F4F4F2", "#121316", "#3A3D42" };

        static bool? puesto;

        // Una sola Application por proceso: guarda los estilos. En las burbujas, además, lleva el bucle de mensajes.
        public static Application Aplicacion()
        {
            var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Seguir();
            return app;
        }

        // Cambia los colores si se ha elegido otro modo desde la última vez
        public static void Seguir() { bool claro = !Oscuro; if (puesto != claro) Poner(claro); }

        public static void Poner(bool claro)
        {
            puesto = claro;
            var s = new StringBuilder("<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:sys='clr-namespace:System;assembly=mscorlib'>");
            for (int i = 0; i < Nombres.Length; i++) s.Append("<SolidColorBrush x:Key='" + Nombres[i] + "' Color='" + (claro ? Claros : Oscuros)[i] + "'/>");
            Application.Current.Resources = (ResourceDictionary)XamlReader.Parse(s.Append(Estilos).Append("</ResourceDictionary>").ToString());
        }

        const string Estilos = @"
    <Style x:Key='Foco'><Setter Property='Control.Template'><Setter.Value><ControlTemplate>
      <Rectangle Margin='2' RadiusX='10' RadiusY='10' StrokeThickness='2' Stroke='{DynamicResource Tinta}' SnapsToDevicePixels='True'/>
    </ControlTemplate></Setter.Value></Setter></Style>

    <Style x:Key='Fila' TargetType='Button'>
      <Setter Property='MinHeight' Value='38'/><Setter Property='Padding' Value='12,6'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Foreground' Value='{DynamicResource Tinta}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='b' Background='{DynamicResource Hoja}' Padding='{TemplateBinding Padding}'><ContentPresenter VerticalAlignment='Center'/></Border>
        <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Pulsado}'/></Trigger></ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>

    <Style x:Key='Interruptor' TargetType='ToggleButton'>
      <Setter Property='MinHeight' Value='38'/><Setter Property='Padding' Value='12,6'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Foreground' Value='{DynamicResource Tinta}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToggleButton'>
        <Border x:Name='b' Background='{DynamicResource Hoja}' Padding='{TemplateBinding Padding}'>
          <DockPanel>
            <Grid DockPanel.Dock='Right' Width='34' Height='20' Margin='10,0,0,0' VerticalAlignment='Center'>
              <Border CornerRadius='10' Background='{DynamicResource Apagado}'/>
              <Border x:Name='on' CornerRadius='10' Background='{DynamicResource Boton}' Opacity='0'/>
              <Ellipse x:Name='k' Width='16' Height='16' HorizontalAlignment='Left' Margin='2,0,0,0' Fill='White'><Ellipse.RenderTransform><TranslateTransform x:Name='x'/></Ellipse.RenderTransform></Ellipse>
            </Grid>
            <ContentPresenter VerticalAlignment='Center'/>
          </DockPanel>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Pulsado}'/></Trigger>
          <Trigger Property='IsChecked' Value='True'>
            <Setter TargetName='k' Property='Fill' Value='{DynamicResource SobreBoton}'/><Setter TargetName='k' Property='Margin' Value='16,0,0,0'/><Setter TargetName='on' Property='Opacity' Value='1'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>

    <Style x:Key='Opcion' TargetType='ToggleButton'>
      <Setter Property='MinHeight' Value='38'/><Setter Property='Padding' Value='12,6'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Foreground' Value='{DynamicResource Tinta}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToggleButton'>
        <Border x:Name='b' Background='{DynamicResource Hoja}' Padding='{TemplateBinding Padding}'>
          <DockPanel>
            <Border x:Name='m' DockPanel.Dock='Right' Width='18' Height='18' CornerRadius='9' BorderThickness='1.5' BorderBrush='{DynamicResource Apagado}' Margin='10,0,0,0' VerticalAlignment='Center'>
              <Path x:Name='v' Data='M4,7.7 L6.6,10.3 L11,5' Stroke='{DynamicResource SobreBoton}' StrokeThickness='1.6' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Hidden'/>
            </Border>
            <ContentPresenter VerticalAlignment='Center'/>
          </DockPanel>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Pulsado}'/></Trigger>
          <Trigger Property='IsChecked' Value='True'>
            <Setter TargetName='v' Property='Visibility' Value='Visible'/><Setter TargetName='v' Property='Margin' Value='1.5'/><Setter TargetName='m' Property='Background' Value='{DynamicResource Boton}'/><Setter TargetName='m' Property='BorderThickness' Value='0'/>
          </Trigger>
          <DataTrigger Binding='{Binding Uid, RelativeSource={RelativeSource Self}}' Value='varias'><Setter TargetName='m' Property='CornerRadius' Value='5'/></DataTrigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>

    <Style x:Key='Orden' TargetType='Button'>
      <Setter Property='Height' Value='36'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FontSize' Value='13'/><Setter Property='FontWeight' Value='SemiBold'/>
      <Setter Property='Foreground' Value='{DynamicResource Tinta}'/><Setter Property='Background' Value='{DynamicResource Hoja}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='b' CornerRadius='12' Background='{TemplateBinding Background}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
        <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Pulsado}'/></Trigger></ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style x:Key='OrdenSi' TargetType='Button' BasedOn='{StaticResource Orden}'>
      <Setter Property='Foreground' Value='{DynamicResource SobreBoton}'/><Setter Property='Background' Value='{DynamicResource Boton}'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='b' CornerRadius='12' Background='{TemplateBinding Background}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
        <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.86'/></Trigger></ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style x:Key='Cabecera' TargetType='Button'>
      <Setter Property='MinHeight' Value='46'/><Setter Property='Padding' Value='8,10,8,14'/><Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Foreground' Value='{DynamicResource Tinta}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border Background='Transparent' Padding='{TemplateBinding Padding}'><ContentPresenter VerticalAlignment='Center'/></Border>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style x:Key='Icono' TargetType='Button'>
      <Setter Property='Width' Value='32'/><Setter Property='Height' Value='32'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
        <Border x:Name='b' CornerRadius='10' Background='Transparent'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
        <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Pulsado}'/></Trigger></ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>

    <Style TargetType='ToolTip'>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToolTip'>
        <Border CornerRadius='8' Background='{DynamicResource Boton}' Padding='8,5' MaxWidth='280'><ContentPresenter TextElement.Foreground='{DynamicResource SobreBoton}' TextElement.FontSize='12'>
          <ContentPresenter.Resources><Style TargetType='TextBlock'><Setter Property='TextWrapping' Value='Wrap'/></Style></ContentPresenter.Resources></ContentPresenter></Border>
      </ControlTemplate></Setter.Value></Setter>
    </Style>

    <Style TargetType='ScrollBar'>
      <Style.Resources><sys:Double x:Key='{x:Static SystemParameters.VerticalScrollBarButtonHeightKey}'>60</sys:Double></Style.Resources>
      <Setter Property='Width' Value='10'/><Setter Property='MinWidth' Value='10'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
        <Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>
          <Border Background='Transparent'><Border CornerRadius='2' Margin='4,5,2,5' Background='{DynamicResource Tenue}'/></Border>
        </ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style TargetType='ScrollViewer'>
      <Setter Property='Focusable' Value='False'/><Setter Property='VerticalScrollBarVisibility' Value='Auto'/>
      <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollViewer'><Grid>
        <ScrollContentPresenter CanContentScroll='False'/>
        <ScrollBar x:Name='PART_VerticalScrollBar' HorizontalAlignment='Right' Orientation='Vertical' Maximum='{TemplateBinding ScrollableHeight}' ViewportSize='{TemplateBinding ViewportHeight}'
                   Value='{Binding VerticalOffset, Mode=OneWay, RelativeSource={RelativeSource TemplatedParent}}' Visibility='{TemplateBinding ComputedVerticalScrollBarVisibility}'/>
      </Grid></ControlTemplate></Setter.Value></Setter>
    </Style>";
    }

    // Filas de una misma hoja, separadas por una línea de lado a lado
    class Grupo : Border
    {
        readonly StackPanel filas = new StackPanel();

        public Grupo(params UIElement[] f)
        {
            CornerRadius = new CornerRadius(12);
            SetResourceReference(BackgroundProperty, "Hoja");
            Child = filas;
            filas.SizeChanged += (s, e) => filas.Clip = new RectangleGeometry(new Rect(e.NewSize), 12, 12);
            Poner(f);
        }

        public void Poner(IEnumerable<UIElement> f)
        {
            filas.Children.Clear();
            foreach (var x in f.Where(x => x != null))
            {
                if (filas.Children.Count > 0)
                {
                    var l = new Border { Height = 1 };
                    l.SetResourceReference(BackgroundProperty, "Linea");
                    filas.Children.Add(l);
                }
                filas.Children.Add(x);
            }
        }

        public bool Vacio { get { return filas.Children.Count == 0; } }
    }

    // Fila que dice cuánto queda por ver de algo que se desplaza, y baja al pulsarla. Si se ve todo, no está.
    class Sigue : Button
    {
        readonly TextBlock dice = Lista.Texto("", Lista.Letrita, "Tinta", FontWeights.SemiBold);
        readonly FrameworkElement baja = Lista.Trazo("M5,7.5 L10,12.5 L15,7.5", 14, 2, "Suave"), sube = Lista.Trazo("M5,12.5 L10,7.5 L15,12.5", 14, 2, "Suave");
        bool fin;

        // texto: lo que pone según los píxeles que faltan. alPulsar: si devuelve true, ya no hace falta bajar.
        public Sigue(ScrollViewer s, Func<double, string> texto, Func<bool> alPulsar)
        {
            Style = Lista.Estilo("Fila");
            MinHeight = 30; Padding = new Thickness(12, 0, 12, 0);
            Content = Lista.Linea(dice, baja, sube);
            Visibility = Visibility.Collapsed;
            s.ScrollChanged += (o, e) =>
            {
                if (e.OriginalSource != s) return;
                double falta = s.ExtentHeight - s.ViewportHeight - s.VerticalOffset;
                Visibility = s.ExtentHeight > s.ViewportHeight + 1 ? Visibility.Visible : Visibility.Collapsed;
                fin = falta < 4;
                dice.Text = fin ? "Volver arriba" : texto(falta);
                baja.Visibility = fin ? Visibility.Collapsed : Visibility.Visible;
                sube.Visibility = fin ? Visibility.Visible : Visibility.Collapsed;
                AutomationProperties.SetName(this, dice.Text);
            };
            Click += (o, e) =>
            {
                if (fin) s.ScrollToTop();
                else if (alPulsar == null || !alPulsar()) s.ScrollToVerticalOffset(s.VerticalOffset + s.ViewportHeight * 0.85);
            };
        }

        // Suelta debajo de una lista, le hace las esquinas de abajo
        public void Cerrar() { SizeChanged += (o, e) => Clip = new RectangleGeometry(new Rect(0, -12, e.NewSize.Width, e.NewSize.Height + 12), 12, 12); }
    }

    // Una fila que un lector de pantalla lee de una vez, con una frase, y no trozo a trozo
    class Leida : Border
    {
        readonly string frase;
        public Leida(string frase, UIElement fila) { this.frase = frase; Child = fila; }
        protected override AutomationPeer OnCreateAutomationPeer() { return new Lector(this); }

        class Lector : FrameworkElementAutomationPeer
        {
            public Lector(Leida l) : base(l) { }
            protected override string GetNameCore() { return ((Leida)Owner).frase; }
            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Text; }
            protected override List<AutomationPeer> GetChildrenCore() { return null; }
            protected override bool IsControlElementCore() { return true; }
        }
    }

    // Las piezas con las que se hacen las ventanas
    static class Lista
    {
        public const double Ancho = 300, Radio = 20, Margen = 8, Titulo = 14, Letra_ = 13, Letrita = 12;
        // Lo que sobresale la sombra alrededor de la tarjeta. Las ventanas son así de más grandes, en transparente.
        public static readonly Thickness Sombra = new Thickness(24, 16, 16, 32);
        public static readonly FontFamily Mono = new FontFamily("Consolas, Cascadia Mono");

        static FontFamily letra;
        public static FontFamily Letra { get { return letra ?? (letra = new FontFamily(new Uri("pack://application:,,,/"), "./letra/#Inter, Segoe UI")); } }

        public static void Vestir(Window w)
        {
            w.WindowStyle = WindowStyle.None; w.ResizeMode = ResizeMode.NoResize; w.AllowsTransparency = true; w.Background = Brushes.Transparent;
            w.ShowInTaskbar = false; w.Topmost = true; w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.UseLayoutRounding = true;
        }

        // La tarjeta: fondo, filo y sombra. La sombra va en su propia capa para no emborronar la letra.
        public static FrameworkElement Tarjeta(UIElement contenido)
        {
            var sombra = new Border { CornerRadius = new CornerRadius(Radio), CacheMode = new BitmapCache(),
                Effect = new DropShadowEffect { BlurRadius = 32, ShadowDepth = 8, Direction = 270, Opacity = 0.22, Color = Colors.Black } };
            sombra.SetResourceReference(Border.BackgroundProperty, "Fondo");
            var t = new Border { CornerRadius = new CornerRadius(Radio), BorderThickness = new Thickness(1), Padding = new Thickness(Margen - 1), Child = contenido };
            t.SetResourceReference(Border.BackgroundProperty, "Fondo");
            t.SetResourceReference(Border.BorderBrushProperty, "Filo");
            var g = new Grid { Width = Ancho, Margin = Sombra, UseLayoutRounding = true };
            Letras(g);
            g.Children.Add(sombra); g.Children.Add(t);
            return g;
        }

        static void Letras(FrameworkElement g)
        {
            System.Windows.Documents.TextElement.SetFontFamily(g, Letra);
            System.Windows.Documents.TextElement.SetFontSize(g, Letra_);
            g.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Tinta");
            System.Windows.Documents.Typography.SetNumeralAlignment(g, FontNumeralAlignment.Tabular);
        }

        public static Style Estilo(string clave) { return (Style)Application.Current.Resources[clave]; }

        public static TextBlock Texto(string s, double tam, string color, FontWeight peso)
        {
            var t = new TextBlock { Text = s, FontSize = tam, FontWeight = peso, TextWrapping = TextWrapping.Wrap, LineHeight = Math.Round(tam * 1.45), LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
            t.SetResourceReference(TextBlock.ForegroundProperty, color);
            return t;
        }
        public static TextBlock Normal(string s) { return Texto(s, Letra_, "Tinta", FontWeights.Normal); }
        public static TextBlock Pequeno(string s) { return Texto(s, Letrita, "Suave", FontWeights.Normal); }

        public static TextBlock Valor(string s)
        {
            var t = Texto(s, Letra_, "Suave", FontWeights.Normal);
            t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        // Título de un grupo, con su figura si es de alguien
        public static FrameworkElement Rotulo(string s, FrameworkElement figura, bool primero, string derecha = null)
        {
            var p = new DockPanel { Margin = new Thickness(12, primero ? 6 : 12, 12, 6) };
            if (figura != null) { figura.Margin = new Thickness(0, 0, 8, 0); figura.VerticalAlignment = VerticalAlignment.Center; p.Children.Add(figura); }
            var t = Texto(s, Letrita, "Suave", FontWeights.Medium);
            t.VerticalAlignment = VerticalAlignment.Center;
            p.Children.Add(t);
            if (derecha != null) { var d = Pequeno(derecha); d.HorizontalAlignment = HorizontalAlignment.Right; p.Children.Add(d); }
            return p;
        }

        // Dibujo a trazo en un cuadro de 20 x 20
        public static FrameworkElement Trazo(string d, double lado, double grueso, string color, double baja = 0)
        {
            var p = new Path { Data = Geometry.Parse(d), StrokeThickness = grueso, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 20, Height = 20 };
            p.SetResourceReference(Shape.StrokeProperty, color);
            // baja: para centrarlo con la letra que lleva al lado, que cae un poco por debajo del medio
            return new Viewbox { Width = lado, Height = lado, Child = p, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, baja, 0, 0) };
        }
        public static FrameworkElement Flecha() { return Trazo("M8,5 L13,10 L8,15", 16, 2, "Tenue"); }
        public static FrameworkElement Salida() { return Trazo("M6.5,13.5 L13.5,6.5 M7.5,6.5 L13.5,6.5 L13.5,12.5", 16, 2, "Tenue"); }
        public static FrameworkElement Vuelta() { return Trazo("M16.5,10 A6.5,6.5 0 1 1 14.5,5.3 L17,7.5 M17,3 L17,7.5 L12.5,7.5", 11, 2.2, "Suave", 1); }

        // Una línea: lo de la izquierda ocupa lo que necesita y lo de la derecha se recorta si no cabe
        public static Grid Linea(UIElement izquierda, params UIElement[] derecha)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = derecha.Length > 0 && derecha[0] is TextBlock ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
            g.Children.Add(izquierda);
            for (int i = 0; i < derecha.Length; i++)
            {
                var d = (FrameworkElement)derecha[i];
                bool estira = i == 0 && d is TextBlock;
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = estira ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                if (estira) d.HorizontalAlignment = HorizontalAlignment.Right;
                d.Margin = new Thickness(10, 0, 0, 0);
                Grid.SetColumn(d, i + 1);
                g.Children.Add(d);
            }
            return g;
        }

        public static UIElement Pila(params UIElement[] x)
        {
            var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var u in x) if (u != null) p.Children.Add(u);
            return p;
        }

        // Fila que solo enseña algo
        public static FrameworkElement Fila(UIElement contenido) { return new Border { MinHeight = 38, Padding = new Thickness(12, 6, 12, 6), Child = Centrado(contenido) }; }
        static UIElement Centrado(UIElement x) { var f = x as FrameworkElement; if (f != null) f.VerticalAlignment = VerticalAlignment.Center; return x; }

        // Fila que lleva a algún sitio
        public static Button Ir(string nombre, UIElement contenido, Action hacer)
        {
            var b = new Button { Style = Estilo("Fila"), Content = contenido };
            AutomationProperties.SetName(b, nombre);
            b.Click += (s, e) => hacer();
            return b;
        }
        public static Button Ir(string texto, string valor, Action hacer)
        {
            return Ir(texto + (valor == null ? "" : ", " + valor), valor == null ? Linea(Normal(texto), Flecha()) : Linea(Normal(texto), Valor(valor), Flecha()), hacer);
        }

        // «>» es solo para entrar en otra página: lo que sale fuera lleva «↗» y lo que se hace al momento, nada
        public static Button Fuera(string texto, Action hacer) { return Ir(texto, Linea(Normal(texto), Salida()), hacer); }
        public static Button Hacer(string texto, Action hacer) { return Ir(texto, Linea(Normal(texto)), hacer); }

        // La × de quitar
        public static Button Aspa(Action hacer)
        {
            var b = new Button { Style = Estilo("Icono"), Content = Trazo("M5.5,5.5 L14.5,14.5 M14.5,5.5 L5.5,14.5", 16, 2, "Suave") };
            b.Click += (s, e) => hacer();
            AutomationProperties.SetName(b, "Quitar");
            return b;
        }

        public static ToggleButton Interruptor(string texto, string detalle, bool puesto, Action<bool> hacer)
        {
            var b = new CheckBox { Style = Estilo("Interruptor"), IsChecked = puesto, Content = Pila(Normal(texto), detalle == null ? null : Pequeno(detalle)) };
            AutomationProperties.SetName(b, texto + (detalle == null ? "" : ", " + detalle));
            // Checked y Unchecked, y no Click: es lo único que también salta al accionarlo con un lector de pantalla
            RoutedEventHandler cambia = (s, e) =>
            {
                var t = b.Template == null ? null : b.Template.FindName("x", b) as TranslateTransform;
                if (t != null && ConMovimiento) t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(b.IsChecked == true ? -14 : 14, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } });
                if (hacer != null) hacer(b.IsChecked == true);
            };
            b.Checked += cambia; b.Unchecked += cambia;
            return b;
        }

        // La barra de desplazamiento, en el margen de la tarjeta y no encima de las filas
        public static void BarraAlMargen(ScrollViewer s, FrameworkElement dentro)
        {
            s.Margin = new Thickness(0, 0, 2 - Margen, 0);
            dentro.Margin = new Thickness(0, 0, Margen - 2, 0);
        }

        public static Button Orden(string texto, bool principal, Action hacer)
        {
            var t = new TextBlock { Text = texto, TextTrimming = TextTrimming.CharacterEllipsis };
            var b = new Button { Style = Estilo(principal ? "OrdenSi" : "Orden"), Content = t, Margin = new Thickness(0, 6, 0, 0) };
            AutomationProperties.SetName(b, texto);
            b.Click += (s, e) => hacer();
            return b;
        }

        public static bool ConMovimiento { get { return SystemParameters.ClientAreaAnimation; } }

        // Aparece moviéndose un poco desde donde viene
        public static void Entrar(FrameworkElement x, double dx, double dy, int ms)
        {
            if (!ConMovimiento) return;
            var t = new TranslateTransform();
            x.RenderTransform = t;
            var curva = new QuarticEase { EasingMode = EasingMode.EaseOut };
            var d = TimeSpan.FromMilliseconds(ms);
            x.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, d) { FillBehavior = FillBehavior.Stop });
            if (dx != 0) t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, d) { EasingFunction = curva });
            if (dy != 0) t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, d) { EasingFunction = curva });
        }
    }
}
