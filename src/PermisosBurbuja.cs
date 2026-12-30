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
        readonly List<ToggleButton> opciones = new List<ToggleButton>();
        readonly ScrollViewer marco = new ScrollViewer();
        StackPanel cuerpo;
        Button cabecera;
        FrameworkElement textos, abrir;
        ToggleButton recordar;
        TextBlock falta;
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
            var medio = new StackPanel();
            var g = new Grupo(FilaSesion(), p.Detalle.Trim() == "" ? null : Bloque(), FilaRecordar());
            if (!g.Vacio) medio.Children.Add(g);
            if (p.Pregunta != null) Opciones(medio);
            marco.Content = medio;
            Lista.BarraAlMargen(marco, medio);
            cuerpo = new StackPanel();
            cuerpo.Children.Add(marco);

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
            textos = (FrameworkElement)Lista.Pila(Lista.Texto(p.Titulo, Lista.Titulo, "Tinta", FontWeights.SemiBold), que == "" ? null : Lista.Pequeno(que.Length <= 300 || p.Pregunta != null ? que : que.Substring(0, 300) + "…"));
            Grid.SetColumn(textos, 1);
            g.Children.Add(textos);

            cabecera = new Button { Style = Lista.Estilo("Cabecera"), Content = g };
            cabecera.Click += (s, e) => { if (Quieta) { PonerPrimera(); Plegar(false); } };
            AutomationProperties.SetName(cabecera, p.Titulo);

            var quitar = new Button { Style = Lista.Estilo("Icono"), Content = Lista.Trazo("M5.5,5.5 L14.5,14.5 M14.5,5.5 L5.5,14.5", 16, 2, "Suave") };
            quitar.Click += (s, e) => { if (Quieta) Contestar(Decision.Ninguna); };
            quitar.ToolTip = p.AbrirCierra ? "Quitar. Te lo preguntará " + p.Nombre : "Quitar. Te sigue esperando en " + p.Nombre;
            AutomationProperties.SetName(quitar, "Quitar");
            abrir = Lista.Trazo("M5,7.5 L10,12.5 L15,7.5", 16, 2, "Suave");
            abrir.IsHitTestVisible = false;
            var derecha = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0) };
            derecha.Children.Add(abrir); derecha.Children.Add(quitar);
            var todo = new Grid();
            todo.Children.Add(cabecera); todo.Children.Add(derecha);
            return todo;
        }

        // De qué sesión viene: su título o, si no tiene, la carpeta. Lleva a ella.
        UIElement FilaSesion()
        {
            string cual = p.Conversacion != "" ? p.Conversacion : string.Join("\\", p.Carpeta.Replace('/', '\\').TrimEnd('\\').Split('\\').Reverse().Take(2).Reverse());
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

        UIElement Bloque()
        {
            string s = p.Detalle.Replace("\r\n", "\n").TrimEnd();
            var t = Lista.Texto("", p.Monoespaciado ? Lista.Letrita : Lista.Letra_, "Tinta", FontWeights.Normal);
            if (p.Monoespaciado) t.FontFamily = Lista.Mono;
            Colorear(t, s.Length > MaxCaracteres ? s.Substring(0, MaxCaracteres) : s);
            var caja = new StackPanel { Margin = new Thickness(12, 9, 12, 10) };
            caja.Children.Add(t);
            if (s.Length > MaxCaracteres)
            {
                var m = Lista.Texto("Faltan " + (s.Length - MaxCaracteres).ToString("N0") + " caracteres por enseñar. Míralo entero en " + p.Nombre + " antes de permitirlo", Lista.Letrita, "Mal", FontWeights.SemiBold);
                m.Margin = new Thickness(0, 8, 0, 0);
                caja.Children.Add(m);
            }
            var sv = new ScrollViewer { MaxHeight = p.Monoespaciado ? 190 : 280, Content = caja };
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
            textos.Margin = new Thickness(0, 0, si ? 44 : 26, 0);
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
            // Nunca más alta que la pantalla: lo de en medio se desplaza y los botones quedan siempre a la vista
            if (abierta)
            {
                double fijo = cabecera.DesiredSize.Height + cuerpo.Children.Cast<UIElement>().Where(x => x != marco).Sum(x => x.DesiredSize.Height) + 2 * Lista.Margen;
                marco.MaxHeight = Math.Max(120, (limite - Win.ZonaPrincipal().Top) / Escala - 8 - fijo);
            }
            if (abierta) altoAbierta = alto;
            if (abierta && delante > 0 && y + alto > limite) Plegar(true);
            else if (!abierta && (delante == 0 || y + altoAbierta <= limite)) Plegar(false);
        }
    }
}
