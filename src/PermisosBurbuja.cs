using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace ValleTokens
{
    // La burbuja: siempre visible a la derecha, sin robar el teclado, hasta que se contesta.
    class Burbuja : Flotante
    {
        const int MaxCaracteres = 60000;

        readonly Peticion p;
        readonly Respuesta r = new Respuesta();
        readonly List<KeyValuePair<Pregunta, List<ToggleButton>>> grupos = new List<KeyValuePair<Pregunta, List<ToggleButton>>>();
        StackPanel cuerpo;
        Button cabecera;
        FrameworkElement plegar;
        ToggleButton recordar;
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

        // Para las pruebas: la tarjeta, sin abrir la ventana
        public static FrameworkElement Muestra(Peticion p) { var v = new Burbuja(p); var x = (FrameworkElement)v.Content; v.Content = null; return x; }

        Burbuja(Peticion p) : base(p.Nombre + " espera tu respuesta", DateTime.UtcNow.Ticks, p.App)
        {
            this.p = p;
            Content = Lista.Tarjeta(Construir());
        }

        // ---------- contenido ----------

        UIElement Construir()
        {
            var raiz = new StackPanel();
            raiz.Children.Add(Cabecera());
            cuerpo = new StackPanel();
            var g = new Grupo(FilaSesion(), p.Detalle.Trim() == "" ? null : Bloque(), FilaRecordar());
            if (!g.Vacio) cuerpo.Children.Add(g);
            foreach (var q in p.Preguntas) BloquePregunta(q);

            falta = Lista.Texto(p.Preguntas.Count > 1 ? "Elige una opción en cada pregunta" : "Elige una opción", 14, "Mal", FontWeights.SemiBold);
            falta.Margin = new Thickness(16, 12, 16, 0); falta.Visibility = Visibility.Collapsed;
            cuerpo.Children.Add(falta);

            var si = Boton(p.TextoSi, true, Aceptar);
            si.Margin = new Thickness(0, 12, 0, 0);
            cuerpo.Children.Add(si);
            if (p.TextoNo != null) cuerpo.Children.Add(Boton(p.TextoNo, false, () => Contestar(Decision.No)));
            raiz.Children.Add(cuerpo);
            return raiz;
        }

        // Quién pide y qué. Pulsarla pliega y despliega, por si tapa algo; la flecha sale al pasar el ratón.
        UIElement Cabecera()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var figura = Figuras.Crear(p.App, 3, 34, Gesto.Pide, "Tinta");
            figura.Width = p.App == "claude" ? 48 : 34;
            figura.Margin = new Thickness(p.App == "claude" ? 0 : 7, 0, 0, 0);
            figura.HorizontalAlignment = HorizontalAlignment.Left; figura.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(figura);
            string que = p.Descripcion.Trim();
            var t = Lista.Pila(Lista.Texto(p.Titulo, 17, "Tinta", FontWeights.SemiBold), que == "" ? null : Lista.Pequeno(que.Length <= 300 ? que : que.Substring(0, 300) + "…"));
            Grid.SetColumn(t, 1);
            g.Children.Add(t);

            plegar = Lista.Trazo("M5,12.5 L10,7.5 L15,12.5", 20, 1.75, "Suave");
            plegar.RenderTransformOrigin = new Point(0.5, 0.5);
            var fondo = new Border { Child = plegar, Padding = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, -6, 0), Opacity = 0 };
            fondo.SetResourceReference(Border.BackgroundProperty, "Pulsado");
            Grid.SetColumn(fondo, 1);
            g.Children.Add(fondo);

            cabecera = new Button { Style = Lista.Estilo("Cabecera"), Content = g };
            cabecera.MouseEnter += (s, e) => fondo.Opacity = 1;
            cabecera.MouseLeave += (s, e) => fondo.Opacity = cuerpo.Visibility == Visibility.Visible ? 0 : 1;
            cabecera.Click += (s, e) => { if (!Quieta) return; plegadaPorMi = cuerpo.Visibility == Visibility.Visible; plegadaPorSitio = false; Plegar(plegadaPorMi); };
            AutomationProperties.SetName(cabecera, p.Titulo);
            return cabecera;
        }

        // De qué sesión viene: su título o, si no tiene, la carpeta. Lleva a ella.
        UIElement FilaSesion()
        {
            string cual = p.Conversacion != "" ? p.Conversacion : string.Join("\\", p.Carpeta.Replace('/', '\\').TrimEnd('\\').Split('\\').Reverse().Take(2).Reverse());
            if (cual == "" && p.TextoAbrir == null) return null;
            if (cual == "") cual = p.Nombre;
            string ayuda = string.Join("\n", new[] { p.TextoAbrir, cual, p.Carpeta }.Where(x => !string.IsNullOrEmpty(x)).Distinct());
            FrameworkElement f;
            if (p.TextoAbrir == null) f = Lista.Fila(Lista.Linea(Lista.Normal("Sesión"), Lista.Valor(cual)));
            else
            {
                f = Lista.Ir("Sesión", cual, () =>
                {
                    if (!Quieta) return;
                    p.Abrir();
                    if (p.AbrirCierra) Contestar(Decision.Ninguna);     // Codex lo pregunta entonces en su ventana
                });
                AutomationProperties.SetName(f, p.TextoAbrir + ": " + cual);
            }
            f.ToolTip = ayuda;
            return f;
        }

        UIElement Bloque()
        {
            string s = p.Detalle.Replace("\r\n", "\n").TrimEnd();
            var t = Lista.Texto("", p.Monoespaciado ? 14 : 15, "Tinta", FontWeights.Normal);
            if (p.Monoespaciado) t.FontFamily = Lista.Mono;
            Colorear(t, s.Length > MaxCaracteres ? s.Substring(0, MaxCaracteres) : s);
            var caja = new StackPanel { Margin = new Thickness(16, 14, 16, 16) };
            caja.Children.Add(t);
            if (s.Length > MaxCaracteres)
            {
                var m = Lista.Texto("Faltan " + (s.Length - MaxCaracteres).ToString("N0") + " caracteres por enseñar. Míralo entero en " + p.Nombre + " antes de permitirlo", 14, "Mal", FontWeights.SemiBold);
                m.Margin = new Thickness(0, 12, 0, 0);
                caja.Children.Add(m);
            }
            var sv = new ScrollViewer { MaxHeight = p.Monoespaciado ? 228 : 330, Content = caja };
            AutomationProperties.SetName(sv, "Detalle");
            return sv;
        }

        // En los cambios de un archivo: su ruta en gris, lo que se quita en rojo y lo que se pone en verde
        void Colorear(TextBlock t, string s)
        {
            if (!p.EsCambio) { t.Text = s; return; }
            var lineas = s.Split('\n');
            Func<int, string> color = i => lineas[i].StartsWith("-") ? "Mal" : lineas[i].StartsWith("+") ? "Mas" : lineas[i].StartsWith("*** ") || i == 0 ? "Suave" : "Tinta";
            for (int i = 0; i < lineas.Length;)
            {
                int desde = i;
                string c = color(i);
                while (i < lineas.Length && color(i) == c) i++;
                var r = new Run(string.Join("\n", lineas.Skip(desde).Take(i - desde)) + (i < lineas.Length ? "\n" : ""));
                r.SetResourceReference(TextElement.ForegroundProperty, c);
                t.Inlines.Add(r);
            }
        }

        UIElement FilaRecordar()
        {
            if (p.Regla == null) return null;
            return recordar = Lista.Interruptor("No volver a preguntar", p.Regla, false, null);
        }

        void BloquePregunta(Pregunta q)
        {
            bool primera = cuerpo.Children.Count == 0;
            if (p.Preguntas.Count > 1 || q.Varias)
            {
                string t = p.Preguntas.Count > 1 ? Traductor.Visible(q.Texto) : "Puedes elegir varias";
                if (p.Preguntas.Count > 1 && q.Varias) t += " Puedes elegir varias.";
                cuerpo.Children.Add(Lista.Rotulo(t, null, primera));
                primera = true;
            }
            var botones = new List<ToggleButton>();
            string grupo = Guid.NewGuid().ToString("N");
            foreach (var o in q.Opciones)
            {
                ToggleButton b = q.Varias ? (ToggleButton)new CheckBox() : new RadioButton { GroupName = grupo };
                b.Style = Lista.Estilo("Opcion"); b.Tag = o.Etiqueta;
                if (q.Varias) b.Uid = "varias";     // cuadro en vez de círculo
                b.Content = Lista.Pila(Lista.Normal(Traductor.Visible(o.Etiqueta)), o.Descripcion == "" ? null : Lista.Pequeno(Traductor.Visible(o.Descripcion)));
                b.Checked += (s, e) => falta.Visibility = Visibility.Collapsed;
                AutomationProperties.SetName(b, o.Etiqueta);
                botones.Add(b);
            }
            grupos.Add(new KeyValuePair<Pregunta, List<ToggleButton>>(q, botones));
            cuerpo.Children.Add(new Grupo(botones.ToArray()) { Margin = new Thickness(0, primera ? 0 : 12, 0, 0) });
        }

        Button Boton(string texto, bool principal, Action hacer) { return Lista.Orden(texto, principal, () => { if (Quieta) hacer(); }); }

        void Aceptar()
        {
            foreach (var g in grupos)
            {
                var marcadas = g.Value.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToArray();
                if (marcadas.Length == 0) { falta.Visibility = Visibility.Visible; r.Contestado.Clear(); return; }
                r.Contestado[g.Key.Texto] = string.Join(", ", marcadas);
            }
            r.Recordar = recordar != null && recordar.IsChecked == true;
            Contestar(Decision.Si);
        }

        void Contestar(Decision d) { r.Decision = d; Close(); }

        // ---------- comportamiento ----------

        void Plegar(bool si)
        {
            cuerpo.Visibility = si ? Visibility.Collapsed : Visibility.Visible;
            plegar.RenderTransform = new RotateTransform(si ? 180 : 0);
            ((UIElement)plegar.Parent).Opacity = si || cabecera.IsMouseOver ? 1 : 0;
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
