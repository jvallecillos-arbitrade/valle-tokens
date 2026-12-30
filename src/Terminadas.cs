using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Dic = System.Collections.Generic.Dictionary<string, object>;

namespace ValleTokens
{
    // Avisa de que una sesión ha terminado y lo deja a la vista hasta que se entra en ella. Tres pasos, para no frenar
    // nunca a Claude ni a Codex: su hook («/terminada claude») deja un archivo y sale; el icono del reloj lo ve y abre
    // la ventana («/terminadas»); la ventana enseña una fila por archivo y se cierra cuando no queda ninguno.
    class Fin
    {
        public string App, Sesion, Titulo, Texto, Transcripcion, Archivo;
        public string Web = "";         // el anuncio, si no es una sesión sino un reinicio extra de los límites
        public bool Reinicio;
        public bool Escritorio, Fallo;
        public long Ventana;            // la de la terminal o el editor, si no es la aplicación de escritorio
        public DateTime Cuando;         // UTC
        public string Nombre { get { return App == "codex" ? "Codex" : "Claude"; } }
        public string Clave { get { return Archivo + Cuando.Ticks; } }
    }

    static class Terminadas
    {
        public const string Orden = "/terminada", OrdenVentana = "/terminadas";
        const string UnaSola = @"Local\ValleTokens.Terminadas";
        static readonly string Carpeta = Path.Combine(Permisos.Carpeta, "terminadas");

        // ---------- 1. El hook: apuntar y salir ----------

        public static int Apuntar(string app)
        {
            string crudo;
            using (var r = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false))) crudo = r.ReadToEnd();
            var d = J.Parse(crudo);
            string suceso = Json.Texto(d, "hook_event_name");
            if (d == null || suceso != "Stop" && suceso != "StopFailure" || Permisos.EnPausa("terminadas")) return 0;
            if (Json.Texto(d, "agent_id") != "") return 0;

            var f = new Fin
            {
                App = app, Sesion = Json.Texto(d, "session_id"), Transcripcion = Json.Texto(d, "transcript_path"),
                Texto = Resumen(Json.Texto(d, "last_assistant_message")), Fallo = suceso == "StopFailure", Cuando = DateTime.UtcNow
            };
            if (app == "claude")
            {
                if (!Hook.ConAlguien || SigueTrabajando(d)) return 0;
                string local = Environment.GetEnvironmentVariable("CLAUDE_CODE_HOST_SESSION_ID");
                f.Escritorio = Environment.GetEnvironmentVariable("CLAUDE_CODE_ENTRYPOINT") == "claude-desktop" && !string.IsNullOrEmpty(local);
                if (f.Escritorio) f.Sesion = local;
            }
            else
            {
                // Sin conversación guardada es un encargo interno de Codex (poner un título, por ejemplo)
                var meta = J.Obj(PrimeraLinea(f.Transcripcion), "payload");
                if (meta == null || !(Json.Ver(meta, "source") is string) || Json.Texto(meta, "source") == "exec") return 0;
                if (Json.Ver(meta, "thread_source") is string && Json.Texto(meta, "thread_source") != "user") return 0;
                f.Escritorio = Json.Texto(meta, "originator").IndexOf("Desktop", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            if (f.Sesion == "") return 0;
            f.Titulo = Titulo(app, f.Sesion, f.Transcripcion);
            if (f.Titulo == "") f.Titulo = Path.GetFileName(Json.Texto(d, "cwd").Replace('/', '\\').TrimEnd('\\'));
            if (!f.Escritorio) f.Ventana = Padres.Ventana().ToInt64();
            Guardar(f);
            Registro.Anotar(app, f.Sesion, f.Fallo ? "parada" : "terminada", "");
            return 0;
        }

        // Claude para también mientras espera a sus agentes; al acabar ellos sigue solo, y entonces ya avisará.
        static bool SigueTrabajando(Dic d)
        {
            return Json.Lista(d, "background_tasks").Any(t => Regex.IsMatch(Json.Texto(t, "type"), "^(subagent|workflow|teammate)$") &&
                !Regex.IsMatch(Json.Texto(t, "status"), "^(completed|failed|killed|stopped)$"));
        }

        static void Guardar(Fin f)
        {
            Directory.CreateDirectory(Carpeta);
            string ruta = Path.Combine(Carpeta, Regex.Replace(f.App + "-" + f.Sesion, @"[^\w-]", "") + ".json");
            string texto = J.Serialize(new Dic
            {
                { "app", f.App }, { "sesion", f.Sesion }, { "titulo", f.Titulo }, { "texto", f.Texto }, { "transcripcion", f.Transcripcion },
                { "escritorio", f.Escritorio }, { "fallo", f.Fallo }, { "ventana", f.Ventana.ToString() }, { "cuando", f.Cuando.ToString("o") },
                { "reinicio", f.Reinicio }, { "web", f.Web }
            });
            File.WriteAllText(ruta + ".nuevo", texto, new UTF8Encoding(false));
            if (File.Exists(ruta)) File.Replace(ruta + ".nuevo", ruta, null); else File.Move(ruta + ".nuevo", ruta);
        }

        // De la respuesta, la frase que dice si hace falta ir ya: la pregunta final si la hay; si no, cómo empieza.
        public static string Resumen(string md)
        {
            string s = Regex.Replace(md ?? "", @"```[\s\S]*?(```|$)", "\n");
            s = Regex.Replace(s, @"!?\[([^\]]*)\]\([^)]*\)", "$1");
            s = Regex.Replace(s, @"(\*\*|__|`|~~)", "");
            var l = s.Split('\n').Select(x => Regex.Replace(x.Trim(), @"^(#{1,6}|>|[-*+]|\d+[.)])\s+", "").Trim())
                .Where(x => x != "" && !x.StartsWith("|") && !Regex.IsMatch(x, @"^[-=_*\s]+$")).ToList();
            if (l.Count == 0) return "";
            string t = l[0], fin = l[l.Count - 1];
            if (fin.EndsWith("?"))
            {
                int p = Math.Max(fin.LastIndexOf('¿'), fin.LastIndexOf(". ", StringComparison.Ordinal) + 1);
                t = p > 0 ? fin.Substring(p).Trim() : fin;
            }
            t = Traductor.Visible(Regex.Replace(t, @"\s+", " "));
            return t.Length > 220 ? t.Substring(0, 220) + "…" : t;
        }

        // ---------- títulos ----------

        public static string Titulo(string app, string sesion, string ruta) { return app == "codex" ? TituloDeCodex(sesion) : TituloDeClaude(ruta); }

        static string TituloDeClaude(string ruta)
        {
            // El título se vuelve a escribir cada poco: basta con el final del archivo
            string t = "";
            foreach (var l in Cola(ruta, 2000000))
            {
                bool propio = l.Contains("\"custom-title\""), puesto = l.Contains("\"ai-title\"");
                if (!propio && !puesto) continue;
                Dic o;
                try { o = J.Parse(l); } catch (Exception) { continue; }
                string tipo = Json.Texto(o, "type");
                if (tipo == "custom-title") t = Json.Texto(o, "customTitle");
                else if (tipo == "ai-title" && t == "") t = Json.Texto(o, "aiTitle");
            }
            return Traductor.Visible(t);
        }

        static string TituloDeCodex(string sesion)
        {
            foreach (var l in Cola(Path.Combine(CodexSource.Dir, "session_index.jsonl"), 2000000).Reverse())
            {
                if (!l.Contains(sesion)) continue;
                try { var o = J.Parse(l); if (Json.Texto(o, "id") == sesion) return Traductor.Visible(Json.Texto(o, "thread_name")); }
                catch (Exception) { }
            }
            return "";
        }

        static FileStream Abrir(string ruta) { return new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }

        static string[] Cola(string ruta, long bytes)
        {
            try
            {
                if (!File.Exists(ruta)) return new string[0];
                using (var f = Abrir(ruta)) { f.Seek(Math.Max(0, f.Length - bytes), SeekOrigin.Begin); return Lineas(f); }
            }
            catch (Exception) { return new string[0]; }
        }

        static string[] Lineas(Stream f) { using (var r = new StreamReader(f, Encoding.UTF8)) return r.ReadToEnd().Split('\n'); }

        static Dic PrimeraLinea(string ruta)
        {
            try
            {
                if (!File.Exists(ruta)) return null;
                using (var f = Abrir(ruta)) using (var r = new StreamReader(f, Encoding.UTF8)) return J.Parse(r.ReadLine());
            }
            catch (Exception) { return null; }
        }

        // ---------- 2. El icono del reloj: una vez por segundo ----------

        public static void Repasar()
        {
            if (!Directory.Exists(Carpeta) || Directory.GetFiles(Carpeta, "*.json").Length == 0) return;
            Mutex abierta;
            if (Mutex.TryOpenExisting(UnaSola, out abierta)) { abierta.Dispose(); return; }   // ya se ocupa ella
            if (Pendientes().Any(EnSuPunto)) Process.Start(Conexion.Exe, OrdenVentana);
        }

        // Codex tarda un momento en apuntar lo que hace: antes de eso no se sabe si ya la ha visto
        static bool EnSuPunto(Fin f) { return f.App != "codex" || f.Reinicio || (DateTime.UtcNow - f.Cuando).TotalSeconds > 3; }

        // Las que faltan por ver. Quita las que ya no hacen falta: vistas, retomadas o de otro día.
        static List<Fin> Pendientes()
        {
            var l = new List<Fin>();
            foreach (var ruta in Directory.GetFiles(Carpeta, "*.json"))
            {
                Fin f = Leer(ruta);
                if (f == null) continue;
                bool vieja = (DateTime.UtcNow - f.Cuando).TotalHours > 12;
                string porque = vieja ? "caducada" : f.Reinicio ? "" : Permisos.EnPausa("terminadas") ? "en pausa" :
                    EnSuPunto(f) && LaEstaViendo(f) ? "vista" : Retomada(f) ? "retomada" : "";
                if (porque == "") { l.Add(f); continue; }
                Quitar(f);
                Registro.Anotar(f.App, f.Sesion, porque, "");
            }
            return l.OrderByDescending(f => f.Cuando).ToList();
        }

        static Fin Leer(string ruta)
        {
            try
            {
                var d = J.Parse(File.ReadAllText(ruta));
                return new Fin
                {
                    App = Json.Texto(d, "app"), Sesion = Json.Texto(d, "sesion"), Titulo = Json.Texto(d, "titulo"), Texto = Json.Texto(d, "texto"),
                    Transcripcion = Json.Texto(d, "transcripcion"), Escritorio = J.Bool(d, "escritorio"), Fallo = J.Bool(d, "fallo"),
                    Reinicio = J.Bool(d, "reinicio"), Web = Reinicios.SoloWeb(Json.Texto(d, "web")),
                    Ventana = long.Parse(Json.Texto(d, "ventana")), Archivo = ruta,
                    Cuando = DateTime.Parse(Json.Texto(d, "cuando"), null, System.Globalization.DateTimeStyles.RoundtripKind)
                };
            }
            catch (IOException) { return null; }
            catch (Exception) { try { File.Delete(ruta); } catch (Exception) { } return null; }
        }

        // Solo si sigue siendo el mismo aviso: la sesión puede haber vuelto a terminar entretanto
        public static void Quitar(Fin f)
        {
            try { var hay = Leer(f.Archivo); if (hay != null && hay.Cuando == f.Cuando) File.Delete(f.Archivo); } catch (Exception) { }
        }

        static bool LaEstaViendo(Fin f)
        {
            if (!f.Escritorio) return f.Ventana != 0 && Win.Delante().ToInt64() == f.Ventana;
            string titulo, programa;
            Win.Delante(out titulo, out programa);
            // La aplicación de Claude pone en su ventana el título de la sesión que enseña
            if (f.App == "claude") return programa.EndsWith(@"\claude.exe", StringComparison.OrdinalIgnoreCase) && f.Titulo != "" && titulo.StartsWith(f.Titulo + " ", StringComparison.Ordinal);
            return programa.IndexOf(@"\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) >= 0 && VistaEnCodex(f.Sesion);
        }

        // Codex apunta qué conversación tiene abierta y cuáles están sin leer. Hacen falta las dos cosas: tarda unos segundos
        // en guardar lo que está sin leer. Si algún día cambia y no se entiende, el aviso se queda: mejor que sobre a que falte.
        static bool VistaEnCodex(string sesion)
        {
            try
            {
                string ruta = Path.Combine(CodexSource.Dir, ".codex-global-state.sqlite");
                if (File.Exists(ruta))
                {
                    bool abierta = false, sinLeer = false;
                    bool bien = Sqlite.Consultar(ruta, "SELECT key, value FROM settings WHERE key IN ('desktop-last-route-v1','electron-thread-read-state-v1')", f =>
                    {
                        string valor = f.Texto(1);
                        if (f.Texto(0) == "electron-thread-read-state-v1") sinLeer |= valor.Contains(sesion);
                        else abierta |= Regex.IsMatch(valor, "(^|\"route\":)\"[^\"]*" + Regex.Escape(sesion));
                    });
                    return bien && abierta && !sinLeer;
                }
                // Las versiones de antes de diciembre de 2026 lo guardaban en un JSON, sin la conversación abierta
                using (var f = Abrir(Path.Combine(CodexSource.Dir, ".codex-global-state.json"))) using (var r = new StreamReader(f, Encoding.UTF8))
                {
                    var leido = J.Obj(J.Obj(J.Parse(r.ReadToEnd()), "electron-thread-read-state-v1"), "unreadByIdentity");
                    return leido != null && !J.Serialize(leido).Contains(sesion);
                }
            }
            catch (Exception) { return false; }
        }

        // Dónde acababa la conversación de cada aviso. Se mira con unos segundos de margen: el final tarda en escribirse.
        static readonly Dictionary<string, long> finales = new Dictionary<string, long>();

        // Si la conversación ha seguido (otro mensaje, o Claude que continúa solo), ya no está terminada.
        static bool Retomada(Fin f)
        {
            try
            {
                if ((DateTime.UtcNow - f.Cuando).TotalSeconds < 4 || !File.Exists(f.Transcripcion)) return false;
                long largo = new FileInfo(f.Transcripcion).Length, desde;
                if (!finales.TryGetValue(f.Clave, out desde)) { finales[f.Clave] = largo; return false; }
                if (largo <= desde) return false;
                using (var s = Abrir(f.Transcripcion))
                {
                    s.Seek(desde, SeekOrigin.Begin);
                    var l = Lineas(s);
                    if (l.Any(x => f.App == "codex" ? x.Contains("\"task_started\"") : x.Contains("\"type\":\"assistant\"") || x.Contains("\"type\":\"user\""))) return true;
                    if (l[l.Length - 1] == "") finales[f.Clave] = largo;
                }
            }
            catch (Exception) { }
            return false;
        }

        // ---------- 3. La ventana ----------

        public static int Mostrar()
        {
            bool primera;
            using (new Mutex(true, UnaSola, out primera))
            {
                if (!primera) return 0;
                var l = Pendientes();
                if (l.Count > 0) VentanaTerminadas.Abrir(l, Pendientes);
            }
            return 0;
        }

        // Los reinicios extra usan la misma ventana. Uno por aplicación: el nuevo sustituye al anterior.
        public static void AvisarReinicio(string app, string titulo, string texto, string web)
        {
            Guardar(new Fin { App = app, Sesion = "reinicio", Titulo = titulo, Texto = texto, Transcripcion = "", Cuando = DateTime.UtcNow, Reinicio = true, Web = web ?? "" });
        }

        public static void QuitarReinicio(string app)
        {
            try { if (Directory.Exists(Carpeta)) File.Delete(Path.Combine(Carpeta, app + "-reinicio.json")); } catch (Exception) { }
        }

        public static void Probar()
        {
            Guardar(new Fin { App = "claude", Sesion = "prueba", Titulo = "Sesión de prueba", Texto = "Aquí verás cómo empieza su respuesta o lo que te pregunta", Transcripcion = "", Cuando = DateTime.UtcNow });
        }
    }

    class VentanaTerminadas : Flotante
    {
        const int AnchoFigura = 48;
        readonly Func<List<Fin>> leer;
        readonly StackPanel filas = new StackPanel();
        readonly ScrollViewer marco;
        string pintado = "";

        public static void Abrir(List<Fin> l, Func<List<Fin>> leer)
        {
            var app = Aplicacion();
            app.Run(new VentanaTerminadas(l, leer));
        }

        // Siempre debajo de los permisos, que son los que bloquean
        VentanaTerminadas(List<Fin> l, Func<List<Fin>> leer) : base("Avisos de ValleTokens", long.MaxValue)
        {
            this.leer = leer;
            marco = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = filas, Focusable = false };
            Content = marco;
            Pintar(l);
        }

        protected override void CadaSegundo() { Pintar(leer()); }

        protected override void Ajustar(int y, int alto, int limite, int delante)
        {
            double hueco = (limite - y) / Escala;
            // Sin sitio ni para una, espera escondida a que se contesten los permisos
            Visibility = hueco < 120 && delante > 0 ? Visibility.Hidden : Visibility.Visible;
            marco.MaxHeight = Math.Max(120, hueco);
        }

        void Pintar(List<Fin> l)
        {
            if (l.Count == 0) { Close(); return; }
            string clave = string.Join("|", l.Select(f => f.Clave));
            if (clave != pintado)
            {
                if (pintado != "") NoTocar();
                pintado = clave;
                // Las que siguen conservan su fila, para no reiniciar el gesto de su figura
                var antes = filas.Children.OfType<Fila>().ToDictionary(x => x.Fin.Clave);
                filas.Children.Clear();
                foreach (var f in l)
                {
                    Fila x;
                    if (!antes.TryGetValue(f.Clave, out x)) x = new Fila(f, this);
                    x.Separada = filas.Children.Count > 0;
                    filas.Children.Add(x);
                }
            }
            foreach (Fila x in filas.Children) x.Reloj();
        }

        void Ir(Fin f)
        {
            if (!Quieta) return;
            if (f.Web != "") System.Diagnostics.Process.Start(f.Web);
            else if (f.Escritorio) Win.Abrir(Peticion.EnlaceA(f.App, f.Sesion), f.App == "codex" ? Peticion.AumidCodex : Peticion.AumidClaude);
            else if (f.Ventana != 0 && Win.Existe(new IntPtr(f.Ventana))) Win.TraerDelante(new IntPtr(f.Ventana));
            Olvidar(f);
        }

        void Olvidar(Fin f)
        {
            if (!Quieta) return;
            Terminadas.Quitar(f);
            Pintar(leer());
        }

        class Fila : Border
        {
            public readonly Fin Fin;
            readonly TextBlock hora;

            public bool Separada { set { BorderThickness = new Thickness(0, value ? 1 : 0, 0, 0); } }
            public void Reloj() { hora.Text = Look.Ago(Fin.Cuando.ToLocalTime()); }

            public Fila(Fin f, VentanaTerminadas v)
            {
                Fin = f;
                bool sitio = f.Escritorio || f.Ventana != 0 || f.Web != "";
                Padding = new Thickness(18, 14, 10, 14);
                SetResourceReference(BorderBrushProperty, "Linea");
                SetResourceReference(BackgroundProperty, "Fondo");

                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AnchoFigura + 14) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var figura = Figuras.Crear(f.App, 3, false);
                if (figura != null)
                {
                    figura.HorizontalAlignment = HorizontalAlignment.Center; figura.VerticalAlignment = VerticalAlignment.Top;
                    figura.Margin = new Thickness(0, 4, 14, 0);
                    g.Children.Add(figura);
                }

                var c = new StackPanel();
                Grid.SetColumn(c, 1);
                var t = Texto("", 15, FontWeights.Normal, "Texto", new Thickness(0));
                t.Inlines.Add(new System.Windows.Documents.Run(f.Titulo) { FontWeight = FontWeights.SemiBold });
                if (!f.Reinicio) t.Inlines.Add(f.Fallo ? " se ha parado" : " ha terminado");
                c.Children.Add(t);
                if (f.Texto != "")
                {
                    var r = Texto(f.Texto, 13, FontWeights.Normal, f.Fallo ? "Error" : "Suave", new Thickness(0, 3, 0, 0));
                    r.LineHeight = 18; r.MaxHeight = f.Reinicio ? 72 : 36; r.TextTrimming = TextTrimming.CharacterEllipsis;
                    c.Children.Add(r);
                }
                var pie = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
                hora = Texto("", 12, FontWeights.Normal, "Suave", new Thickness(0));
                hora.VerticalAlignment = VerticalAlignment.Center;
                if (sitio)
                {
                    var abrir = v.Boton(f.Reinicio ? "Ver el anuncio" : f.Escritorio ? "Abrir en " + f.Nombre : "Ir a su ventana", "Enlace", () => v.Ir(f));
                    AutomationProperties.SetName(abrir, f.Reinicio ? "Ver el anuncio: " + f.Titulo : "Abrir " + f.Titulo + " en " + f.Nombre);
                    DockPanel.SetDock(abrir, Dock.Left);
                    pie.Children.Add(abrir);
                    hora.Margin = new Thickness(14, 1, 0, 0);   // 1: misma línea de base que el enlace
                }
                pie.Children.Add(hora);
                c.Children.Add(pie);
                g.Children.Add(c);

                var x = v.Boton("\uE711", "Icono", () => v.Olvidar(f));
                x.VerticalAlignment = VerticalAlignment.Top; x.Margin = new Thickness(6, -6, 0, 0);
                x.ToolTip = "Quitar aviso";
                AutomationProperties.SetName(x, "Quitar el aviso de " + f.Titulo);
                Grid.SetColumn(x, 2);
                g.Children.Add(x);
                Child = g;

                if (!sitio) return;
                // Toda la fila abre la sesión, como cualquier notificación
                Cursor = Cursors.Hand;
                MouseEnter += (s, e) => SetResourceReference(BackgroundProperty, "FilaEncima");
                MouseLeave += (s, e) => SetResourceReference(BackgroundProperty, "Fondo");
                MouseLeftButtonUp += (s, e) => v.Ir(f);
            }
        }
    }
}
