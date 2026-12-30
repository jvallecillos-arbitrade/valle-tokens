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
    class Burbuja : Flotante
    {
        const int MaxCaracteres = 60000;

        readonly Peticion p;
        readonly Respuesta r = new Respuesta();
        readonly List<KeyValuePair<Pregunta, List<ToggleButton>>> grupos = new List<KeyValuePair<Pregunta, List<ToggleButton>>>();
        StackPanel cuerpo;
        Button plegar;
        CheckBox recordar;
        TextBlock falta;
        bool plegadaPorMi, plegadaPorSitio;
        int altoAbierta;

        public static Respuesta Mostrar(Peticion p)
        {
            var app = Aplicacion();
            var v = new Burbuja(p);
            app.Run(v);
            return v.r;
        }

        Burbuja(Peticion p) : base(p.Nombre + " espera tu respuesta", DateTime.UtcNow.Ticks)
        {
            this.p = p;
            Content = Construir();
        }

        // ---------- contenido ----------

        UIElement Construir()
        {
            var raiz = new StackPanel { Margin = new Thickness(18, 12, 18, 18) };
            raiz.Children.Add(Cabecera());
            raiz.Children.Add(Texto(p.Titulo, 17, FontWeights.SemiBold, "Texto", new Thickness(0, 10, 0, 0)));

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
            var g = new DockPanel { Height = 36, LastChildFill = true };
            plegar = new Button { Style = (Style)Application.Current.Resources["Icono"], Content = "\uE70E" };
            plegar.Click += (s, e) => { plegadaPorMi = cuerpo.Visibility == Visibility.Visible; plegadaPorSitio = false; Plegar(plegadaPorMi); };
            AutomationProperties.SetName(plegar, "Plegar");
            plegar.ToolTip = "Plegar";
            plegar.Margin = new Thickness(4, 0, -10, 0);
            DockPanel.SetDock(plegar, Dock.Right);
            g.Children.Add(plegar);

            var figura = Figuras.Crear(p.App, 3, true);
            if (figura != null)
            {
                figura.VerticalAlignment = VerticalAlignment.Center; figura.Margin = new Thickness(0, 0, 12, 0);
                DockPanel.SetDock(figura, Dock.Left);
                g.Children.Add(figura);
            }

            var n = Texto(p.Nombre, 15.5, FontWeights.Bold, "Texto", new Thickness(0, 0, 12, 0));
            n.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(n, Dock.Left);
            g.Children.Add(n);

            // De qué sesión viene: su título o, si no tiene, la carpeta
            string corta = p.Conversacion != "" ? p.Conversacion : string.Join("\\", p.Carpeta.Replace('/', '\\').TrimEnd('\\').Split('\\').Reverse().Take(2).Reverse());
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
            Poner(w, Boton(p.TextoSi, "Principal", () =>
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
            if (p.TextoNo != null) Poner(w, Boton(p.TextoNo, "Secundario", () => Contestar(Decision.No)));
            if (p.TextoAbrir != null) ((Button)w.Children[w.Children.Count - 1]).Margin = new Thickness(0, 0, 12, 0);
            if (p.TextoAbrir != null) Poner(w, Boton(p.TextoAbrir, "Terciario", () =>
            {
                p.Abrir();
                if (p.AbrirCierra) Contestar(Decision.Ninguna);
            }));
            return w;
        }

        // 12 de separación con el que va sin fondo; si no cabe y baja de línea, queda a ras de los demás
        static void Poner(Panel w, Button b)
        {
            b.Margin = new Thickness(0, 0, 8, 0);
            w.Children.Add(b);
        }

        void Contestar(Decision d) { r.Decision = d; Close(); }

        static string Recortar(string s, int n) { return s.Length <= n ? s : s.Substring(0, n) + "…"; }

        // ---------- comportamiento ----------

        void Plegar(bool si)
        {
            cuerpo.Visibility = si ? Visibility.Collapsed : Visibility.Visible;
            plegar.Content = si ? "\uE70D" : "\uE70E";
            AutomationProperties.SetName(plegar, si ? "Desplegar" : "Plegar");
            plegar.ToolTip = si ? "Desplegar" : "Plegar";
            UpdateLayout();
            NoTocar();
        }

        protected override void CadaSegundo()
        {
            if (p.SigueViva != null && !p.SigueViva()) Contestar(Decision.Ninguna);
        }

        // Si no cabe debajo de las demás, se queda en su cabecera hasta que haya sitio.
        protected override void Ajustar(int y, int alto, int limite, int delante)
        {
            bool abierta = cuerpo.Visibility == Visibility.Visible;
            if (abierta) altoAbierta = alto;
            if (abierta && delante > 0 && y + alto > limite) { plegadaPorSitio = true; Plegar(true); }
            else if (!abierta && plegadaPorSitio && !plegadaPorMi && y + altoAbierta <= limite) { plegadaPorSitio = false; Plegar(false); }
        }
    }
}
