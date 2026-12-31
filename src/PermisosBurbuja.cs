using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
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
        const double Plegada = 46;      // la cabecera, plegada

        readonly Peticion p;
        readonly Respuesta r = new Respuesta();
        readonly List<ToggleButton> opciones = new List<ToggleButton>();
        readonly ScrollViewer marco = new ScrollViewer();
        StackPanel cuerpo, medio;
        Button cabecera;
        FrameworkElement textos, resumen, abrir, derecha;
        TextBlock ocultas;
        ToggleButton recordar;
        TextBlock falta;
        ScrollViewer detalle;       // lo que se pide, si es largo; null = no hay
        double altoEntera, altoJusto;
        bool desplegado;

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
            medio = new StackPanel();
            var g = new Grupo(FilaSesion(), p.Aviso == "" ? null : Lista.Fila(Lista.Texto(p.Aviso, Lista.Letra_, "Mal", FontWeights.SemiBold)),
                p.Nota == "" ? null : Lista.Fila(Pintor.En(Lista.Normal(""), p.Nota)), p.Detalle.Trim() == "" ? null : Bloque(), FilaRecordar());
            if (!g.Vacio) medio.Children.Add(g);
            if (p.Pregunta != null) Opciones(medio);
            marco.Content = medio;
            Lista.BarraAlMargen(marco, medio);
            cuerpo = new StackPanel();
            cuerpo.Children.Add(marco);
            if (p.Pregunta != null)
            {
                var sigue = new Sigue(marco, x => "Más opciones", null);
                sigue.Cerrar();
                cuerpo.Children.Add(sigue);
            }

            falta = Lista.Texto("Elige una opción", Lista.Letrita, "Mal", FontWeights.SemiBold);
            falta.Margin = new Thickness(12, 8, 12, 0); falta.Visibility = Visibility.Collapsed;
            cuerpo.Children.Add(falta);

            var botones = new List<Button>();
            if (p.TextoSi != null) botones.Add(Boton(p.TextoSi, true, Aceptar));
            if (p.TextoNo != null) botones.Add(Boton(p.TextoNo, false, () => Contestar(p.SoloAviso ? Decision.Ninguna : Decision.No)));
            if (botones.Count > 0) botones[0].Margin = new Thickness(0, 8, 0, 0);
            foreach (var b in botones) cuerpo.Children.Add(b);
            raiz.Children.Add(cuerpo);
            Plegar(false);
            return raiz;
        }

        // Quién pide y qué, y la forma de quitarla sin contestar. Plegada, pulsarla la abre.
        UIElement Cabecera()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var figura = Figuras.Crear(p.App, 2, 24, Gesto.Pide, "Tinta");
            figura.Width = p.App == "claude" ? 32 : 24;
            figura.Margin = new Thickness(p.App == "claude" ? 0 : 4, 0, 0, 0);
            figura.HorizontalAlignment = HorizontalAlignment.Left; figura.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(figura);
            string que = p.Descripcion.Trim();
            textos = (FrameworkElement)Lista.Pila(Lista.Texto(p.Titulo, Lista.Titulo, "Tinta", FontWeights.SemiBold), que == "" ? null : Lista.Pequeno(que));
            Grid.SetColumn(textos, 1);
            g.Children.Add(textos);
            // Plegada: una línea con lo que pide y otra con la sesión
            var linea1 = Lista.Texto(p.Titulo, Lista.Letra_, "Tinta", FontWeights.SemiBold);
            var linea2 = Lista.Pequeno(Sesion());
            foreach (var t in new[] { linea1, linea2 }) { t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; }
            resumen = (FrameworkElement)Lista.Pila(linea1, linea2.Text == "" ? null : linea2);
            Grid.SetColumn(resumen, 1);
            g.Children.Add(resumen);

            cabecera = new Button { Style = Lista.Estilo("Cabecera"), Content = g };
            cabecera.Click += (s, e) => { if (Quieta) Elegir(); };
            AutomationProperties.SetName(cabecera, string.Join(". ", new[] { p.Titulo, Sesion() }.Where(x => x != "")));

            var quitar = Lista.Aspa(() => { if (Quieta) Contestar(Decision.Ninguna); });
            quitar.ToolTip = p.AbrirCierra ? "Quitar. Te lo preguntará " + p.Nombre : "Quitar. Te sigue esperando en " + p.Nombre;
            abrir = Lista.Trazo("M5,7.5 L10,12.5 L15,7.5", 16, 2, "Suave");
            abrir.IsHitTestVisible = false;
            ocultas = Lista.Pequeno("");
            ocultas.VerticalAlignment = VerticalAlignment.Center; ocultas.Margin = new Thickness(0, 0, 6, 0); ocultas.Visibility = Visibility.Collapsed;
            var d = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            d.Children.Add(ocultas); d.Children.Add(abrir); d.Children.Add(quitar);
            derecha = d;
            var todo = new Grid();
            todo.Children.Add(cabecera); todo.Children.Add(derecha);
            return todo;
        }

        // De qué sesión viene: su título o, si no tiene, la carpeta
        string Sesion() { return p.Conversacion != "" ? p.Conversacion : string.Join("\\", p.Carpeta.Replace('/', '\\').TrimEnd('\\').Split('\\').Reverse().Take(2).Reverse()); }

        // Lleva a ella
        UIElement FilaSesion()
        {
            string cual = Sesion();
            bool abre = p.TextoAbrir != null && !p.SoloAviso;       // si solo avisa, para ir está el botón
            if (cual == "" && !abre) return null;
            if (cual == "") cual = p.Nombre;
            string ayuda = string.Join("\n", new[] { p.TextoAbrir, cual, p.Carpeta }.Where(x => !string.IsNullOrEmpty(x)).Distinct());
            FrameworkElement f;
            if (!abre) f = Lista.Fila(Lista.Linea(Lista.Normal("Sesión"), Lista.Valor(cual)));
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

        double Tope { get { return p.Pregunta != null ? 120 : p.Monoespaciado ? 190 : 280; } }

        UIElement Bloque()
        {
            var t = Lista.Texto("", p.Monoespaciado ? Lista.Letrita : Lista.Letra_, "Tinta", FontWeights.Normal);
            if (p.Monoespaciado) t.FontFamily = Lista.Mono;
            Colorear(t, p.Detalle.TrimEnd());
            detalle = new ScrollViewer { MaxHeight = Tope, Content = new Border { Padding = new Thickness(12, 9, 12, 10), Child = t } };
            AutomationProperties.SetName(detalle, "Detalle");
            detalle.ToolTip = p.Herramienta;
            var sigue = new Sigue(detalle, x => { int n = Math.Max(1, (int)Math.Round((x - 10) / t.LineHeight)); return n == 1 ? "Falta 1 línea" : "Faltan " + n.ToString("N0") + " líneas"; }, () =>
            {
                // La primera vez crece todo lo que deje la pantalla; después, baja
                if (desplegado) return false;
                desplegado = true;
                NoTocar(); Elegir();
                return true;
            });
            return Lista.Pila(detalle, sigue);
        }

        // En los cambios de un archivo, lo que se quita en rojo y lo que se pone en verde
        void Colorear(TextBlock t, string s)
        {
            if (!p.EsPlan && !p.EsCambio) { Pintor.En(t, s); return; }
            var pinta = new Pintor(t);
            if (p.EsPlan) Marcas(pinta, s);
            else foreach (var l in s.Split('\n').Select((x, i) => i == 0 ? x : "\n" + x))
            {
                string x = l.TrimStart('\n');
                pinta.Pon(l, x.StartsWith("-") || x.StartsWith("*** Borrar ") ? "Mal" : x.StartsWith("+") ? "Mas" : x.StartsWith("*** ") ? "Suave" : "Tinta");
            }
            pinta.Fin();
        }

        // El plan, letra por letra: es lo que se aprueba. Los títulos y las negritas se ven como tales, y sus marcas, en gris.
        static void Marcas(Pintor pinta, string s)
        {
            bool codigo = false;
            var l = s.Split('\n');
            for (int i = 0; i < l.Length; i++)
            {
                string fin = i < l.Length - 1 ? "\n" : "";
                if (Regex.IsMatch(l[i], @"^\s*(```|~~~)")) { codigo = !codigo; pinta.Pon(l[i] + fin, "Suave"); continue; }
                var titulo = codigo ? Match.Empty : Regex.Match(l[i], @"^(#{1,6}[ \t]+)(\S.*)$");
                if (titulo.Success) { pinta.Pon(titulo.Groups[1].Value, "Suave"); pinta.Pon(titulo.Groups[2].Value + fin, "Tinta", true); continue; }
                int hecho = 0;
                if (!codigo)
                    foreach (Match m in Regex.Matches(l[i], @"`[^`]*`|(?<![\w*/\\])\*\*([\w¿¡«(""][^*/\\`]*)\*\*(?![\w*/\\])"))
                    {
                        if (!m.Groups[1].Success) continue;     // entre comillas de código los asteriscos son otra cosa
                        pinta.Pon(l[i].Substring(hecho, m.Index - hecho), "Tinta");
                        pinta.Pon("**", "Suave"); pinta.Pon(m.Groups[1].Value, "Tinta", true); pinta.Pon("**", "Suave");
                        hecho = m.Index + m.Length;
                    }
                pinta.Pon(l[i].Substring(hecho) + fin, "Tinta");
            }
        }

        UIElement FilaRecordar()
        {
            if (p.Regla == null) return null;
            return recordar = Lista.Interruptor("No volver a preguntar", p.Regla, false, null);
        }

        void Opciones(StackPanel donde)
        {
            if (p.Pregunta.Varias) donde.Children.Add(Lista.Rotulo("Puedes elegir varias", null, donde.Children.Count == 0));
            foreach (var o in p.Pregunta.Opciones)
            {
                ToggleButton b = p.Pregunta.Varias ? (ToggleButton)new CheckBox() : new RadioButton { GroupName = "opciones" };
                b.Style = Lista.Estilo("Opcion"); b.Tag = o.Etiqueta;
                if (p.Pregunta.Varias) b.Uid = "varias";     // cuadro en vez de círculo
                string t = Traductor.Visible(o.Etiqueta).Replace("(Recommended)", "(recomendada)");
                b.Content = Lista.Pila(Lista.Normal(t), o.Descripcion == "" ? null : Lista.Pequeno(Traductor.Visible(o.Descripcion)));
                b.Checked += (s, e) => falta.Visibility = Visibility.Collapsed;
                AutomationProperties.SetName(b, o.Etiqueta);
                opciones.Add(b);
            }
            donde.Children.Add(new Grupo(opciones.ToArray()) { Margin = new Thickness(0, p.Pregunta.Varias || donde.Children.Count == 0 ? 0 : 8, 0, 0) });
        }

        Button Boton(string texto, bool principal, Action hacer) { return Lista.Orden(texto, principal, () => { if (Quieta) hacer(); }); }

        void Aceptar()
        {
            if (p.SoloAviso) { p.Abrir(); Contestar(Decision.Ninguna); return; }     // se contesta allí
            if (p.Pregunta != null)
            {
                var marcadas = opciones.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToArray();
                if (marcadas.Length == 0) { falta.Visibility = Visibility.Visible; return; }
                r.Contestado[p.Pregunta.Texto] = string.Join(", ", marcadas);
            }
            r.Recordar = recordar != null && recordar.IsChecked == true;
            Contestar(Decision.Si);
        }

        void Contestar(Decision d) { r.Decision = d; Close(); }

        // ---------- comportamiento ----------

        void Plegar(bool si)
        {
            cuerpo.Visibility = si ? Visibility.Collapsed : Visibility.Visible;
            abrir.Visibility = si ? Visibility.Visible : Visibility.Collapsed;
            cabecera.IsHitTestVisible = cabecera.Focusable = si;
            textos.Visibility = si ? Visibility.Collapsed : Visibility.Visible;
            resumen.Visibility = si ? Visibility.Visible : Visibility.Collapsed;
            textos.Margin = new Thickness(0, 0, 26, 0);
            cabecera.Height = si ? Plegada : double.NaN;
            cabecera.Padding = si ? new Thickness(8, 0, 8, 0) : new Thickness(8, 10, 8, 14);
            derecha.Margin = new Thickness(0, si ? 7 : 5, 0, 0);
            UpdateLayout();
            NoTocar();
        }

        protected override void CadaSegundo()
        {
            if (p.SigueViva != null && !p.SigueViva()) Contestar(Decision.Ninguna);
        }

        protected override double AltoMinimo { get { return Plegada + 2 * Lista.Margen; } }
        protected override double AltoEntera { get { Medir(); return altoEntera; } }
        protected override double AltoJusto { get { Medir(); return altoJusto; } }
        void Medir()
        {
            if (cuerpo.Visibility != Visibility.Visible || medio.DesiredSize.Height == 0) return;
            double resto = Fijo + medio.DesiredSize.Height, texto = 0;
            if (detalle != null)
            {
                resto -= detalle.DesiredSize.Height;
                texto = desplegado ? detalle.ExtentHeight : Math.Min(Tope, detalle.ExtentHeight);
            }
            altoEntera = resto + texto;
            altoJusto = Math.Min(altoEntera, p.Pregunta != null ? Fijo + 200 : resto + 80);
        }
        // Todo menos lo de en medio, que es lo que se desplaza si no cabe: los botones quedan siempre a la vista
        double Fijo { get { return cabecera.DesiredSize.Height + cuerpo.Children.Cast<UIElement>().Where(x => x != marco).Sum(x => x.DesiredSize.Height) + 2 * Lista.Margen; } }

        protected override void Ajustar(Sitio s)
        {
            if (s.Entera == (cuerpo.Visibility != Visibility.Visible)) Plegar(!s.Entera);
            if (s.Entera)
            {
                double alto = Math.Max(60, s.Alto - Fijo);
                if (Math.Abs(alto - marco.MaxHeight) > 1) { marco.MaxHeight = alto; if (alto < medio.DesiredSize.Height) NoTocar(); }
                if (detalle != null && p.Pregunta == null)
                {
                    double cabe = Math.Max(60, alto - (medio.DesiredSize.Height - detalle.DesiredSize.Height));
                    double tope = desplegado ? cabe : Math.Min(Tope, cabe);
                    if (Math.Abs(tope - detalle.MaxHeight) > 1) detalle.MaxHeight = tope;
                }
                else if (detalle != null && desplegado) detalle.MaxHeight = double.PositiveInfinity;
            }
            ocultas.Text = "+" + s.Ocultas;
            ocultas.ToolTip = s.Ocultas + " más esperando";
            ocultas.Visibility = s.Ocultas > 0 ? Visibility.Visible : Visibility.Collapsed;
            resumen.Margin = new Thickness(0, 0, s.Ocultas > 0 ? 72 : 44, 0);
        }
    }

    // Escribe por trozos de color. Lo que va entre las marcas de Json.Rotulo lo pone la burbuja: siempre en gris.
    class Pintor
    {
        readonly TextBlock t;
        readonly System.Text.StringBuilder junto = new System.Text.StringBuilder();
        string color = ""; bool negrita; int hondo;
        public Pintor(TextBlock t) { this.t = t; }

        public static TextBlock En(TextBlock t, string s) { var p = new Pintor(t); p.Pon(s, "Tinta"); p.Fin(); return t; }

        public void Pon(string s, string de, bool fuerte = false)
        {
            foreach (var x in Regex.Split(s, "([" + Json.Abre + Json.Cierra + "])"))
            {
                if (x == "") continue;
                if (x[0] == Json.Abre) { hondo++; continue; }
                if (x[0] == Json.Cierra) { hondo--; continue; }
                string c = hondo > 0 ? "Suave" : de; bool n = hondo <= 0 && fuerte;
                if (c != color || n != negrita) { Fin(); color = c; negrita = n; }
                junto.Append(x);
            }
        }

        public void Fin()
        {
            if (junto.Length == 0) return;
            var r = new Run(junto.ToString());
            r.SetResourceReference(TextElement.ForegroundProperty, color);
            if (negrita) r.FontWeight = FontWeights.SemiBold;
            t.Inlines.Add(r);
            junto.Clear();
        }
    }
}
