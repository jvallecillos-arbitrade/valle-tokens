using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ValleTokens
{
    // Lo que enseña la ventana
    class Model
    {
        public ServiceState Claude, Codex;
        public TokenTotals Tokens;
        public Dictionary<string, Reinicio> Resets;    // null si no se han pedido
        public bool Busy;
    }

    enum Pagina { Uso, Mas, Novedades }

    // La ventana que sale junto al reloj al pulsar un icono. Ocupa todo el alto de la pantalla en transparente, con la
    // tarjeta pegada al reloj: así puede crecer y encoger sin moverse. Lo transparente deja pasar los clics.
    class Popup : Window
    {
        readonly TrayApp app;
        readonly Model model;
        readonly StackPanel cuerpo = new StackPanel();
        readonly ScrollViewer marco = new ScrollViewer();
        readonly Border arriba = new Border();
        readonly FrameworkElement tarjeta;
        Pagina pagina;
        string pintado = "", buscar = "Buscar actualizaciones";
        Updater.Info encontrada;
        public DateTime LastHidden = DateTime.MinValue;

        public Popup(TrayApp app, Model model)
        {
            this.app = app; this.model = model;
            Title = "ValleTokens";
            Lista.Vestir(this);
            var todo = new DockPanel();
            DockPanel.SetDock(arriba, Dock.Top);
            marco.Content = cuerpo;
            Lista.BarraAlMargen(marco, cuerpo);
            todo.Children.Add(arriba); todo.Children.Add(marco);
            tarjeta = Lista.Tarjeta(todo);
            tarjeta.VerticalAlignment = VerticalAlignment.Bottom; tarjeta.HorizontalAlignment = HorizontalAlignment.Left;
            Content = tarjeta;
            Deactivated += (s, e) => HideNow();
            KeyDown += (s, e) =>
            {
                if (e.Key == Key.F5) app.RefreshNow();
                else if (e.Key == Key.Escape && pagina != Pagina.Uso) Ir(pagina == Pagina.Novedades ? Pagina.Mas : Pagina.Uso, -1);
                else if (e.Key == Key.Escape) HideNow();
            };
            // Las novedades son para leer: con las flechas se baja de tres en tres líneas
            PreviewKeyDown += (s, e) =>
            {
                if (pagina != Pagina.Novedades || (e.Key != Key.Down && e.Key != Key.Up)) return;
                marco.ScrollToVerticalOffset(marco.VerticalOffset + (e.Key == Key.Down ? 57 : -57));
                e.Handled = true;
            };
        }

        // Alt+F4 la esconde, como Esc: la misma ventana sirve mientras dure el icono
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { e.Cancel = true; HideNow(); }

        public void HideNow()
        {
            if (!IsVisible) return;
            Hide();
            LastHidden = DateTime.Now;
        }

        // Crea la ventana sin enseñarla, para que la primera vez salga al momento
        public void Preparar()
        {
            new WindowInteropHelper(this).EnsureHandle();
            System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this);
            Pintar();
        }

        // La coloca encima del reloj del monitor donde está el ratón
        public void ShowNear(System.Drawing.Point cursor, Pagina p)
        {
            Tema.Seguir();
            pagina = p; pintado = "";
            Pintar();
            marco.ScrollToTop();
            var scr = System.Windows.Forms.Screen.FromPoint(cursor);
            var wa = scr.WorkingArea;
            double s = Native.DpiAt(cursor) / 96.0;
            const int hueco = 12;
            bool barraArriba = wa.Top > scr.Bounds.Top;
            tarjeta.VerticalAlignment = barraArriba ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            tarjeta.Margin = new Thickness(Lista.Sombra.Left, hueco, Lista.Sombra.Left, hueco);
            tarjeta.MaxHeight = wa.Height / s - 2 * hueco;
            int ancho = (int)Math.Round(Lista.Ancho * s), m = (int)Math.Round(hueco * s), borde = (int)Math.Round(Lista.Sombra.Left * s);
            int x = Math.Min(Math.Max(cursor.X - ancho / 2, wa.Left + m), wa.Right - ancho - m);
            x = AlLado(x, ancho, m, borde, wa);
            var h = new WindowInteropHelper(this).Handle;
            Win.Colocar(h, x - borde, wa.Top, ancho + 2 * borde, wa.Height);
            Show();
            Win.Colocar(h, x - borde, wa.Top, ancho + 2 * borde, wa.Height);   // al cambiar de monitor, Windows la reescala
            Activate();
            Native.SetForegroundWindow(h);
            Lista.Entrar(tarjeta, 0, barraArriba ? -12 : 12, 200);
            // Si sale una burbuja con la ventana abierta, se aparta
            if (aparta != null) aparta.Stop();
            aparta = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            aparta.Tick += (o, e) =>
            {
                if (!IsVisible) { ((System.Windows.Threading.DispatcherTimer)o).Stop(); return; }
                int otra = AlLado(x, ancho, m, borde, wa);
                if (otra == x) return;
                x = otra;
                Win.Colocar(h, x - borde, wa.Top, ancho + 2 * borde, wa.Height);
            };
            aparta.Start();
        }
        System.Windows.Threading.DispatcherTimer aparta;

        // Las burbujas van siempre por encima: si llegan a la altura de la tarjeta, la ventana va a su lado
        int AlLado(int x, int ancho, int m, int borde, System.Drawing.Rectangle wa)
        {
            tarjeta.UpdateLayout();
            double s = (double)ancho / Lista.Ancho;
            int alto = (int)(tarjeta.ActualHeight * s) + m, desde = tarjeta.VerticalAlignment == VerticalAlignment.Top ? wa.Top : wa.Bottom - alto;
            var b = Win.Burbujas().Select(z => Win.Rect(z.H)).Where(z => z.Right - borde > x && z.Left + borde < x + ancho && z.Top < desde + alto && z.Bottom - borde > desde).ToList();
            return b.Count == 0 ? x : Math.Max(wa.Left + m, Math.Min(x, b.Min(z => z.Left) + borde - ancho - m));
        }

        // Los datos han cambiado
        public void Redraw() { if (IsVisible) Pintar(); }

        void Ir(Pagina p, int lado)
        {
            var antes = pagina;
            pagina = p; pintado = "";
            Pintar();
            marco.ScrollToTop();
            // Al entrar, el teclado queda en «Volver»; al volver, en la fila por la que se entró
            Enfocar(lado > 0 ? "Volver" : antes == Pagina.Novedades ? "Novedades, " + Log.Version : "Más");
            Lista.Entrar(cuerpo, 24 * lado, 0, 200);
        }

        // Solo se rehace si hay algo distinto que enseñar: así no se pierde dónde estaba el ratón o el teclado
        void Pintar()
        {
            string firma = pagina + "|" + Firma();
            if (firma == pintado) return;
            pintado = firma;
            var con = IsKeyboardFocusWithin ? Keyboard.FocusedElement as DependencyObject : null;
            string foco = con == null ? "" : AutomationProperties.GetName(con);
            cuerpo.Children.Clear();
            arriba.Child = pagina == Pagina.Uso ? null : Vuelta(pagina == Pagina.Mas ? "Más" : "Novedades", pagina == Pagina.Mas ? Pagina.Uso : Pagina.Mas);
            foreach (var x in pagina == Pagina.Uso ? Uso() : pagina == Pagina.Mas ? Mas() : Novedades()) if (x != null) cuerpo.Children.Add(x);
            if (foco != "") Enfocar(foco);
        }

        // Al rehacer la ventana, el teclado sigue donde estaba
        void Enfocar(string nombre)
        {
            tarjeta.UpdateLayout();
            var x = Dentro(tarjeta).OfType<Control>().FirstOrDefault(z => z.Focusable && AutomationProperties.GetName(z) == nombre);
            if (x != null) x.Focus();
        }

        static IEnumerable<DependencyObject> Dentro(DependencyObject de)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(de); i++)
            {
                var h = System.Windows.Media.VisualTreeHelper.GetChild(de, i);
                yield return h;
                foreach (var n in Dentro(h)) yield return n;
            }
        }

        string Firma()
        {
            if (pagina == Pagina.Novedades) return buscar;
            if (pagina == Pagina.Mas) return string.Join("|", De(Conexion.DePermisos), De(Conexion.DeTerminadas), Settings.GetBool("alerts", true), Tema.Oscuro, Reinicios.Activo, Installer.Autostart, model.Tokens == null ? "" : model.Tokens.Today + " " + model.Tokens.Week);
            return string.Join("|", Servicios().Select(s => s.Error + s.ActionLabel + Edad(s) + string.Join(",", s.Limits.Select(l => l.Label + Math.Round(l.Percent) + Cuando(l))) + Extra(s)));
        }

        static string De(string que) { var e = Conexion.Mirar(que); return e.Puesto + e.Nota; }

        UIElement Vuelta(string titulo, Pagina a)
        {
            var p = new DockPanel { Margin = new Thickness(2, 0, 4, 4) };
            var b = new Button { Style = Lista.Estilo("Icono"), Content = Lista.Trazo("M12,5 L7,10 L12,15", 16, 2, "Tinta", 1), Margin = new Thickness(0, 0, 4, 0) };
            b.Click += (s, e) => Ir(a, -1);
            AutomationProperties.SetName(b, "Volver");
            var t = Lista.Texto(titulo, Lista.Titulo, "Tinta", FontWeights.SemiBold);
            t.VerticalAlignment = VerticalAlignment.Center;
            p.Children.Add(b); p.Children.Add(t);
            return p;
        }

        // ---------- Uso ----------

        ServiceState[] Servicios() { return new[] { model.Claude ?? new ServiceState { Name = "Claude" }, model.Codex ?? new ServiceState { Name = "Codex" } }; }

        static string Cuando(Limit l) { return l.Resets.HasValue ? Look.ResetShort(l.Resets.Value) : ""; }

        // Los datos son de ahora: solo se dice de cuándo son si no se han podido actualizar
        static string Edad(ServiceState s)
        {
            if (s.Limits.Count == 0 || s.Error == null && (DateTime.Now - s.Updated).TotalMinutes < Math.Max(10, 2 * Settings.GetInt("refresh.minutes", 5) + 1)) return "";
            return Look.DataAge(s.Updated);
        }

        string Extra(ServiceState s)
        {
            Reinicio r;
            if (model.Resets == null || !model.Resets.TryGetValue(s.Name.ToLowerInvariant(), out r)) return "";
            return r.Anunciado ? (r.Proximo.HasValue ? J.Cap(Look.Before(r.Proximo.Value)) : "Anunciado, sin hora") : r.Tarde ? "Anunciado, aún no ha llegado" : "";
        }

        IEnumerable<UIElement> Uso()
        {
            bool primero = true;
            foreach (var s in Servicios())
            {
                yield return Lista.Rotulo(s.Name, Figuras.Crear(s.Name.ToLowerInvariant(), 1.25, 14, Gesto.Quieta, "Suave"), primero, s.Limits.Count > 0 ? "Te queda" : null);
                primero = false;
                var g = new List<UIElement>();
                foreach (var l in s.Limits) g.Add(Limite(l));
                string edad = Edad(s), extra = Extra(s);
                if (edad != "") g.Add(new Border { Padding = new Thickness(12, 8, 12, 8), Child = Lista.Pila(s.Error == null || s.ActionLabel != null ? null : Lista.Pequeno(s.Error), Lista.Pequeno(edad)) });
                if (s.ActionLabel != null)
                {
                    string error = s.Error ?? "";
                    g.Add(Lista.Ir(s.ActionLabel + ". " + error, Lista.Linea(Lista.Pila(Lista.Normal(s.ActionLabel), error == "" ? null : Lista.Pequeno(error)), Lista.Salida()), s.Action ?? (() => { })));
                }
                else if (s.Limits.Count == 0) g.Add(Lista.Fila(Lista.Pequeno(s.Error ?? "Consultando…")));
                if (extra != "")
                    g.Add(Lista.Ir("Reinicio extra, " + extra + ", " + Reinicios.Credito, Lista.Linea(Lista.Pila(Lista.Normal("Reinicio extra"), Lista.Pequeno(extra), Lista.Pequeno(Reinicios.Credito)), Lista.Salida()), () => Abrir(Reinicios.Web)));
                yield return new Grupo(g.ToArray());
            }
            yield return new Grupo(Lista.Ir("Más", (string)null, () => Ir(Pagina.Mas, 1))) { Margin = new Thickness(0, 8, 0, 0) };
        }

        static UIElement Limite(Limit l)
        {
            int nivel = Look.LevelOf(l.Percent);
            var n = Lista.Texto(Look.Pct(Look.Left(l.Percent)), Lista.Letra_, nivel == 3 ? "Mal" : nivel > 0 ? "Poco" : "Tinta", FontWeights.SemiBold);
            n.MinWidth = 38; n.TextAlignment = TextAlignment.Right; n.VerticalAlignment = VerticalAlignment.Center;
            string nombre = l.Label == "Sesión de 5 horas" ? "Sesión" : l.Label;
            var t = Lista.Normal(nombre);
            t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis;
            var d = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(n, Dock.Right);
            d.Children.Add(n);
            if (l.Resets.HasValue)
            {
                var c = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                var v = Lista.Valor(Cuando(l));
                v.Margin = new Thickness(4, 0, 0, 0);
                c.Children.Add(Lista.Vuelta()); c.Children.Add(v);
                DockPanel.SetDock(c, Dock.Right);
                d.Children.Add(c);
            }
            d.Children.Add(t);
            string cuando = l.Resets.HasValue ? Look.ResetText(l.Resets.Value) : null;
            return new Leida(nombre + ": te queda el " + Look.Pct(Look.Left(l.Percent)) + (cuando == null ? "" : ". " + cuando), Lista.Fila(d)) { ToolTip = cuando };
        }

        // ---------- Más ----------

        IEnumerable<UIElement> Mas()
        {
            yield return Lista.Rotulo("Avisarme", null, true);
            yield return new Grupo(
                Burbujas("Permisos", Conexion.DePermisos), Burbujas("Sesiones terminadas", Conexion.DeTerminadas),
                Ajuste("Queda poco", Settings.GetBool("alerts", true), si => Settings.Cambiar("alerts", si)),
                Ajuste("Reinicios extra", Reinicios.Activo, si => app.ToggleResets(si)));
            if (model.Tokens != null && model.Tokens.Any)
            {
                yield return Lista.Rotulo("Tokens de Claude Code", null, false);
                yield return new Grupo(Dato("Hoy", Look.Tokens(model.Tokens.Today)), Dato("7 días", Look.Tokens(model.Tokens.Week)));
            }
            yield return Lista.Rotulo("ValleTokens", null, false);
            yield return new Grupo(
                Ajuste("Modo oscuro", Tema.Oscuro, si => { Tema.Oscuro = si; return true; }),
                Installer.IsInstalled ? Ajuste("Arrancar con Windows", Installer.Autostart, si => Installer.SetAutostart(si) && Settings.Cambiar("autostart", si)) : null,
                Lista.Hacer("Probar los avisos", () => { HideNow(); app.Probar(); }),
                Lista.Ir("Novedades", Log.Version, () => Ir(Pagina.Novedades, 1)));
            yield return new Grupo(
                Lista.Fuera("Uso en claude.ai", () => Abrir("https://claude.ai/settings/usage")),
                Lista.Fuera("Uso en ChatGPT", () => Abrir("https://chatgpt.com/codex/settings/usage")),
                Lista.Fuera("The Reset Index", () => Abrir(Reinicios.Web))) { Margin = new Thickness(0, 8, 0, 0) };
        }

        UIElement Burbujas(string texto, string que)
        {
            var e = Conexion.Mirar(que);
            return Lista.Interruptor(texto, e.Nota, e.Puesto, si => { app.ToggleBubbles(que, si); Repintar(); });
        }

        UIElement Ajuste(string texto, bool puesto, Func<bool, bool> cambiar)
        {
            return Lista.Interruptor(texto, null, puesto, si =>
            {
                bool bien = false;
                try { bien = cambiar(si); } catch (Exception ex) { Log.Error("Cambiar «" + texto + "»", ex); }
                if (!bien) app.NoGuardado();
                Repintar();
            });
        }

        // Tras tocar un ajuste se vuelve a leer, cuando el interruptor ha acabado de moverse: si no se ha podido cambiar, lo dice
        void Repintar()
        {
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            t.Tick += (s, e) => { t.Stop(); pintado = ""; Pintar(); };
            t.Start();
        }

        static UIElement Dato(string nombre, string valor)
        {
            var v = Lista.Texto(valor, Lista.Letra_, "Tinta", FontWeights.SemiBold);
            v.VerticalAlignment = VerticalAlignment.Center;
            return new Leida(nombre + ": " + valor, Lista.Fila(Lista.Linea(Lista.Normal(nombre), v)));
        }

        void Abrir(string url)
        {
            HideNow();
            try { Win.Lanzar(new System.Diagnostics.ProcessStartInfo(url)); } catch (Exception ex) { Log.Error("Abrir " + url, ex); }
        }

        // ---------- Novedades ----------

        IEnumerable<UIElement> Novedades()
        {
            yield return new Grupo(Lista.Hacer(buscar, Buscar));
            var v = Changelog.All[0];
            yield return Lista.Rotulo(v.Version + " · " + v.Date, null, false);
            yield return new Grupo(Parrafos(v.Title, v.Items), Lista.Fuera("Versiones anteriores", () => Abrir(Updater.Web)));
            yield return Lista.Rotulo("Tus datos", null, false);
            yield return new Grupo(
                Parrafos(null, "Salen de las sesiones de Claude Code y de Codex de este equipo y se piden solo a Anthropic y a OpenAI."),
                Lista.Fuera("Ver el registro", () => Abrir(Log.File_)));
        }

        // Texto para leer: sin separadores, que son de las filas que se pulsan
        static UIElement Parrafos(string titulo, params string[] textos)
        {
            var p = new StackPanel { Margin = new Thickness(12, 10, 12, 12) };
            if (titulo != null) p.Children.Add(Lista.Texto(titulo, Lista.Letra_, "Tinta", FontWeights.SemiBold));
            foreach (var x in textos)
            {
                var t = Lista.Normal(x);
                if (p.Children.Count > 0) t.Margin = new Thickness(0, 8, 0, 0);
                p.Children.Add(t);
            }
            return p;
        }

        void Buscar()
        {
            if (encontrada != null) { HideNow(); app.InstallUpdate(encontrada); return; }
            Dice("Buscando…");
            Updater.CheckAsync(app.Hilo, (info, err) =>
            {
                encontrada = info;
                Dice(err != null ? "No se ha podido buscar" : info == null ? "Tienes la última versión" : "Instalar la " + info.Version);
            });
        }
        void Dice(string s) { buscar = s; if (pagina == Pagina.Novedades) Pintar(); }

        // ---------- para las pruebas: la tarjeta en una imagen, sin abrir la ventana ----------

        public static System.Windows.Media.Imaging.BitmapSource Foto(Model m, Pagina p, double escala)
        {
            var v = new Popup(null, m) { pagina = p };
            v.Pintar();
            v.Content = null;
            v.tarjeta.Margin = new Thickness(24);
            return Foto(v.tarjeta, escala);
        }

        public static System.Windows.Media.Imaging.BitmapSource Foto(FrameworkElement x, double escala)
        {
            var g = new Grid();
            g.Children.Add(x);
            g.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            g.Arrange(new Rect(g.DesiredSize));
            g.UpdateLayout();
            var b = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(g.ActualWidth * escala), (int)Math.Ceiling(g.ActualHeight * escala), 96 * escala, 96 * escala, PixelFormats.Pbgra32);
            b.Render(g);
            return b;
        }
    }
}
