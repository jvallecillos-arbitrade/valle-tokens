using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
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
        public bool Reinicio, Anuncio;  // Anuncio: el reinicio está por llegar
        public bool Escritorio, Fallo;
        public long Ventana;            // la de la terminal o el editor, si no es la aplicación de escritorio
        public DateTime Cuando;         // UTC
        public DateTime Desde;          // UTC: antes no se enseña, porque Claude espera algo que ha dejado en marcha
        public string Sigue = "";       // qué es
        public string Nombre { get { return App == "codex" ? "Codex" : "Claude"; } }
        public string Clave { get { return Archivo + Cuando.Ticks + "/" + Ventana; } }
    }

    static class Terminadas
    {
        public const string Orden = "/terminada", OrdenVentana = "/terminadas";
        const string DePrueba = "prueba";      // la de «Probar los avisos»: sale aunque estén apagados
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
            if (Json.Texto(d, "agent_id") != "" || !HayIcono) return 0;

            var f = new Fin
            {
                App = app, Sesion = Json.Texto(d, "session_id"), Transcripcion = Json.Texto(d, "transcript_path"),
                Texto = Resumen(Json.Texto(d, "last_assistant_message")), Fallo = suceso == "StopFailure", Cuando = DateTime.UtcNow
            };
            if (app == "claude")
            {
                if (!Hook.ConAlguien || EnMarcha(d, DeAgentes).Any()) return 0;
                string local = Environment.GetEnvironmentVariable("CLAUDE_CODE_HOST_SESSION_ID");
                f.Escritorio = Environment.GetEnvironmentVariable("CLAUDE_CODE_ENTRYPOINT") == "claude-desktop" && !string.IsNullOrEmpty(local);
                if (f.Escritorio) f.Sesion = local;
                Esperar(f, EnMarcha(d, DeTerminal).Where(t => !EsServidor(t)).ToList());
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
            Registro.Anotar(app, f.Sesion, f.Fallo ? "parada" : f.Desde > DateTime.UtcNow ? "a la espera" : "terminada", "");
            return 0;
        }

        // Sin el icono en marcha nadie lo enseñaría ni lo borraría luego: no se guarda nada
        static bool HayIcono
        {
            get
            {
                Mutex m;
                try { if (!Mutex.TryOpenExisting(Program.MutexName, out m)) return false; m.Dispose(); }
                catch (UnauthorizedAccessException) { }     // está, aunque no se deje abrir
                return true;
            }
        }

        // Claude para también cuando deja algo en marcha; al acabar eso sigue solo, y entonces ya avisará. Si son sus agentes,
        // no se avisa. Si es algo lanzado en una terminal (otro Claude, unas pruebas), se espera, pero no para siempre: puede
        // ser un servidor, que no acaba nunca. Los que se reconocen no cuentan.
        const string DeAgentes = "^(subagent|workflow|teammate)$", DeTerminal = "^(shell|monitor|MCP task)$";
        static readonly TimeSpan Espera = TimeSpan.FromMinutes(30);

        static IEnumerable<Dic> EnMarcha(Dic d, string tipos)
        {
            return Json.Lista(d, "background_tasks").Where(t => Regex.IsMatch(Json.Texto(t, "type"), tipos) &&
                !Regex.IsMatch(Json.Texto(t, "status"), "^(completed|failed|killed|stopped)$"));
        }

        static bool EsServidor(Dic t)
        {
            string orden = Json.Texto(t, "command");
            // Otro Claude o Codex al que se le encarga algo acaba, aunque en el encargo se hable de servidores
            if (Regex.IsMatch(orden, @"\b(claude|codex)(\.exe|\.cmd)?[""']?\s+(.*\s)?(-p|--print|exec)\b", RegexOptions.IgnoreCase | RegexOptions.Singleline)) return false;
            return Regex.IsMatch(orden, @"\bhttp\.server\b|\bhttp-server\b|\blive-server\b|\bhttpd\b|\bnginx\b|\bnodemon\b|\buvicorn\b|\bgunicorn\b|\bngrok\b|" +
                @"\bflask\s+run\b|\bphp\s+-S\b|\bmanage\.py\s+runserver\b|\b(next|astro|nuxt)\s+dev\b|\bvite(\s+(dev|serve|preview))?\s*($|[&;|>-])|\bdotnet\s+watch\b|" +
                @"\b(npm|pnpm|yarn|bun)\s+(run\s+)?(dev|start|serve|preview|watch)(?![\w:-])|\bdocker[\s-]compose\s+up\b(?!.*\s-d\b)|\bemulator(\.exe)?[""']?\s+@|\s-avd\s|" +
                @"\btail\s+([^|;&]*\s)?-\w*f\b|\s--watch\b|\b(server|servidor)[\w-]*\.(py|js|mjs|ts|ps1|cmd|bat|sh|exe)\b", RegexOptions.IgnoreCase);
        }

        // Si Claude acaba con una pregunta, o se ha parado por un error, hace falta ir ya
        static void Esperar(Fin f, List<Dic> tareas)
        {
            DateTime ultima = UltimaEnEmpezar(f.Sesion, tareas.Select(t => Json.Texto(t, "id")).ToList());
            if (tareas.Count == 0 || f.Fallo) return;
            string que = Regex.Replace(Traductor.Visible(Json.Texto(tareas[0], "description")), @"\s+", " ").Trim();
            if (que.Length > 45) que = que.Substring(0, 45).TrimEnd() + "…";
            f.Sigue = (que == "" ? "algo que ha lanzado" : "«" + que + "»") + (tareas.Count > 1 ? " y " + (tareas.Count - 1) + " más" : "");
            if (!f.Texto.EndsWith("?")) f.Desde = ultima + Espera;
        }

        // La espera cuenta desde que se vio cada cosa por primera vez; si no, con un servidor sin reconocer volvería a
        // empezar en cada respuesta. Se guardan solo sus números, hasta que acaban.
        static DateTime UltimaEnEmpezar(string sesion, List<string> tareas)
        {
            DateTime ahora = DateTime.UtcNow, ultima = DateTime.MinValue;
            try
            {
                string ruta = Path.Combine(Carpeta, Regex.Replace(sesion, @"[^\w-]", "") + ".fondo");
                if (tareas.Count == 0) { if (File.Exists(ruta)) File.Delete(ruta); return ahora; }
                var antes = new Dictionary<string, DateTime>();
                if (File.Exists(ruta))
                    foreach (var l in File.ReadAllLines(ruta))
                    {
                        long t; int p = l.IndexOf(' ');
                        if (p > 0 && long.TryParse(l.Substring(0, p), out t) && t > 0 && t <= ahora.Ticks) antes[l.Substring(p + 1)] = new DateTime(t, DateTimeKind.Utc);
                    }
                var lineas = new List<string>();
                foreach (var id in tareas)
                {
                    DateTime t;
                    if (!antes.TryGetValue(id, out t)) t = ahora;
                    if (t > ultima) ultima = t;
                    lineas.Add(t.Ticks + " " + id);
                }
                Directory.CreateDirectory(Carpeta);
                File.WriteAllLines(ruta, lineas);
                return ultima;
            }
            catch (Exception) { return ahora; }
        }

        static void Guardar(Fin f)
        {
            Directory.CreateDirectory(Carpeta);
            string ruta = Path.Combine(Carpeta, Regex.Replace(f.App + "-" + f.Sesion, @"[^\w-]", "") + ".json");
            string texto = J.Serialize(new Dic
            {
                { "app", f.App }, { "sesion", f.Sesion }, { "titulo", f.Titulo }, { "texto", f.Texto }, { "transcripcion", f.Transcripcion },
                { "escritorio", f.Escritorio }, { "fallo", f.Fallo }, { "ventana", f.Ventana.ToString() }, { "cuando", f.Cuando.ToString("o") },
                { "reinicio", f.Reinicio }, { "anuncio", f.Anuncio }, { "web", f.Web },
                { "desde", f.Desde == DateTime.MinValue ? "" : f.Desde.ToString("o") }, { "sigue", f.Sigue }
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
                string porque = vieja ? "caducada" : f.Reinicio || f.Sesion == DePrueba ? "" : Permisos.EnPausa("terminadas") ? "en pausa" :
                    EnSuPunto(f) && LaEstaViendo(f) ? "vista" : Retomada(f) ? "retomada" : "";
                if (porque == "") { if (f.Desde <= DateTime.UtcNow) l.Add(f); continue; }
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
                long ventana = long.Parse(Json.Texto(d, "ventana"));
                string desde = Json.Texto(d, "desde");
                return new Fin
                {
                    App = Json.Texto(d, "app"), Sesion = Json.Texto(d, "sesion"), Titulo = Json.Texto(d, "titulo"), Texto = Json.Texto(d, "texto"),
                    Transcripcion = Json.Texto(d, "transcripcion"), Escritorio = J.Bool(d, "escritorio"), Fallo = J.Bool(d, "fallo"),
                    Reinicio = J.Bool(d, "reinicio"), Anuncio = J.Bool(d, "anuncio"), Web = Reinicios.SoloWeb(Json.Texto(d, "web")),
                    Ventana = Win.Existe(new IntPtr(ventana)) ? ventana : 0, Archivo = ruta,
                    Sigue = Json.Texto(d, "sigue"), Desde = desde == "" ? DateTime.MinValue : DateTime.Parse(desde, null, System.Globalization.DateTimeStyles.RoundtripKind),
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
            // La aplicación de Claude pone en su ventana el título de la sesión que enseña: «Ventas - Claude»
            if (f.App == "claude") return programa.EndsWith(@"\claude.exe", StringComparison.OrdinalIgnoreCase) && f.Titulo != "" && Regex.IsMatch(titulo, "^" + Regex.Escape(f.Titulo) + " [-–—] Claude$");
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
                    bool abierta = false, hay = false, sinLeer = false;
                    bool bien = Sqlite.Consultar(ruta, "SELECT key, value FROM settings WHERE key IN ('desktop-last-route-v1','electron-thread-read-state-v1')", f =>
                    {
                        string valor = f.Texto(1);
                        if (f.Texto(0) == "electron-thread-read-state-v1") { hay = true; sinLeer |= valor.Contains(sesion); }
                        else abierta |= Regex.IsMatch(valor, "(^|\"route\":)\"[^\"]*" + Regex.Escape(sesion));
                    });
                    return bien && abierta && hay && !sinLeer;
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
        // Lo que se le haya pedido en esos primeros segundos, por la hora de cada línea
        static bool SigueTras(Fin f, long largo)
        {
            using (var s = Abrir(f.Transcripcion))
            {
                s.Seek(Math.Max(0, largo - 262144), SeekOrigin.Begin);
                foreach (var x in Lineas(s).Where(x => x.Contains(f.App == "codex" ? "\"task_started\"" : "\"type\":\"user\"")))
                {
                    DateTime t;
                    var m = Regex.Match(x, "\"timestamp\":\"([^\"]+)\"");
                    if (m.Success && DateTime.TryParse(m.Groups[1].Value, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out t) && t > f.Cuando) return true;
                }
            }
            return false;
        }

        static bool Retomada(Fin f)
        {
            try
            {
                if ((DateTime.UtcNow - f.Cuando).TotalSeconds < 4 || !File.Exists(f.Transcripcion)) return false;
                long largo = new FileInfo(f.Transcripcion).Length, desde;
                if (!finales.TryGetValue(f.Clave, out desde)) { finales[f.Clave] = largo; return SigueTras(f, largo); }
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
        public static void AvisarReinicio(string app, string titulo, string texto, string web, bool anuncio)
        {
            Guardar(new Fin { App = app, Sesion = "reinicio", Titulo = titulo, Texto = texto, Transcripcion = "", Cuando = DateTime.UtcNow, Reinicio = true, Anuncio = anuncio, Web = web ?? "" });
        }

        public static void QuitarReinicio(string app, bool soloAnuncio)
        {
            try
            {
                string ruta = Path.Combine(Carpeta, app + "-reinicio.json");
                if (!File.Exists(ruta)) return;
                var f = Leer(ruta);
                if (f != null && (!soloAnuncio || f.Anuncio)) File.Delete(ruta);
            }
            catch (Exception) { }
        }

        // Al salir del icono o desinstalar: no queda ningún título ni respuesta guardados
        public static void Vaciar()
        {
            try { if (Directory.Exists(Carpeta)) foreach (var f in Directory.GetFiles(Carpeta)) File.Delete(f); }
            catch (Exception ex) { Log.Error("Quitar los avisos guardados", ex); }
        }

        public static void Probar()
        {
            Guardar(new Fin { App = "claude", Sesion = DePrueba, Titulo = "Sesión de prueba", Texto = "Aquí verás cómo empieza su respuesta o lo que te pregunta.", Transcripcion = "", Cuando = DateTime.UtcNow });
        }
    }

    class VentanaTerminadas : Flotante
    {
        double Marco { get { return 2 * Lista.Margen + todo.Children.Cast<UIElement>().Skip(1).Sum(x => x.DesiredSize.Height); } }      // lo que ocupa la tarjeta sin las filas
        readonly Func<List<Fin>> leer;
        readonly Grupo grupo = new Grupo();
        readonly Dictionary<string, FrameworkElement> filas = new Dictionary<string, FrameworkElement>();
        readonly ScrollViewer marco;
        readonly StackPanel todo = new StackPanel();
        const double Tope = 260;    // unas cuatro filas; el resto, a un clic
        bool desplegado;
        List<Fin> ahora = new List<Fin>();
        string pintado = "";

        public static void Abrir(List<Fin> l, Func<List<Fin>> leer)
        {
            var app = Aplicacion();
            app.Run(new VentanaTerminadas(l, leer));
        }

        // Para las pruebas: la tarjeta, sin abrir la ventana
        public static FrameworkElement Muestra(List<Fin> l) { var v = new VentanaTerminadas(l, () => l); var x = (FrameworkElement)v.Content; v.Content = null; return x; }

        // Siempre debajo de los permisos, que son los que bloquean
        VentanaTerminadas(List<Fin> l, Func<List<Fin>> leer) : base("Avisos de ValleTokens", long.MaxValue, null)
        {
            this.leer = leer;
            marco = new ScrollViewer { Content = grupo, MaxHeight = Tope };
            Lista.BarraAlMargen(marco, grupo);
            todo.Children.Add(marco);
            var sigue = new Sigue(marco, x => { int n = Math.Max(1, (int)Math.Round(x / marco.ExtentHeight * filas.Count)); return n == 1 ? "1 aviso más" : n + " avisos más"; }, () =>
            {
                if (desplegado) return false;
                NoTocar();
                return desplegado = true;
            });
            sigue.Cerrar();
            todo.Children.Add(sigue);
            Content = Lista.Tarjeta(todo);
            Pintar(l);
        }

        protected override void CadaSegundo() { Pintar(leer()); }

        protected override double AltoMinimo { get { return Marco + Math.Min(60, grupo.DesiredSize.Height); } }
        protected override double AltoEntera { get { return Math.Max(AltoMinimo, Marco + (desplegado ? grupo.DesiredSize.Height : Math.Min(Tope, grupo.DesiredSize.Height))); } }
        protected override void Ajustar(Sitio s) { marco.MaxHeight = Math.Max(50, desplegado ? s.Alto - Marco : Math.Min(Tope, s.Alto - Marco)); }

        void Pintar(List<Fin> l)
        {
            if (l.Count == 0) { Close(); return; }
            string clave = string.Join("|", l.Select(f => f.Clave));
            if (clave == pintado) return;
            if (pintado != "") NoTocar();
            pintado = clave; ahora = l;
            // Las que siguen conservan su fila, para no reiniciar el gesto de su figura
            foreach (var k in filas.Keys.Except(l.Select(f => f.Clave)).ToList()) filas.Remove(k);
            foreach (var f in l) if (!filas.ContainsKey(f.Clave)) filas[f.Clave] = Fila(f);
            grupo.Poner(l.Select(f => (UIElement)filas[f.Clave]));
            if (todo.Children.Count > 2) todo.Children.RemoveAt(2);
            if (l.Count == 1) return;
            var quitar = Lista.Orden("Quitar todos", false, () => Olvidar(ahora));
            quitar.Margin = new Thickness(0, 8, 0, 0);
            todo.Children.Add(quitar);
        }

        void Ir(Fin f)
        {
            if (!Quieta) return;
            bool va = f.Web != "" ? Win.Abrir(f.Web, null) : f.Escritorio ? Win.Abrir(Peticion.EnlaceA(f.App, f.Sesion), f.App == "codex" ? Peticion.AumidCodex : Peticion.AumidClaude)
                : f.Ventana != 0 && Win.TraerDelante(new IntPtr(f.Ventana));
            if (!va) return;        // no se ha podido abrir: el aviso se queda
            Olvidar(new List<Fin> { f });
        }

        void Olvidar(List<Fin> l)
        {
            if (!Quieta) return;
            foreach (var f in l) Terminadas.Quitar(f);
            Pintar(leer());
        }

        // Toda la fila lleva a la sesión, como cualquier notificación
        FrameworkElement Fila(Fin f)
        {
            bool sitio = f.Escritorio || f.Ventana != 0 || f.Web != "";
            string dice = f.Reinicio ? f.Texto : f.Fallo ? (f.Texto == "" ? "Se ha parado por un error." : "Se ha parado. " + f.Texto) :
                f.Sigue == "" ? ("Ha terminado. " + f.Texto).Trim() : f.Texto.EndsWith("?") ? f.Texto + " Sigue en marcha " + f.Sigue + "." : ("Sigue en marcha " + f.Sigue + ". " + f.Texto).Trim();
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var figura = Figuras.Crear(f.App, 1.5, 20, Gesto.Termina, "Tinta");
            figura.HorizontalAlignment = HorizontalAlignment.Left; figura.VerticalAlignment = VerticalAlignment.Center;
            if (f.App == "codex") figura.Margin = new Thickness(2, 0, 0, 0);
            g.Children.Add(figura);
            var t = Lista.Pequeno(dice);
            t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxHeight = t.LineHeight * (f.Reinicio ? 5 : 3);
            var textos = Lista.Pila(Lista.Texto(f.Titulo, Lista.Letra_, "Tinta", FontWeights.SemiBold), t);
            Grid.SetColumn(textos, 1);
            g.Children.Add(textos);
            FrameworkElement x;
            var margen = new Thickness(12, 9, sitio ? 58 : 40, 9);
            if (sitio)
            {
                x = Lista.Ir((f.Reinicio ? "Ver el anuncio: " : "Abrir en " + f.Nombre + ": ") + f.Titulo + ". " + dice, g, () => Ir(f));
                ((Button)x).Padding = margen;
            }
            else x = new Border { Padding = margen, Child = g };
            // Desde cuándo está ahí, al pasar el ratón
            x.ToolTip = "";
            x.ToolTipOpening += (s, e) => x.ToolTip = J.Cap(Look.Ago(f.Cuando.ToLocalTime()));
            // Igual que en los permisos: a la derecha, la flecha si lleva a algún sitio y la × para quitarla sin entrar
            var derecha = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            if (sitio) { var fl = f.Web != "" ? Lista.Salida() : Lista.Flecha(); fl.IsHitTestVisible = false; derecha.Children.Add(fl); }
            derecha.Children.Add(Lista.Aspa(() => Olvidar(new List<Fin> { f })));
            var todo = new Grid();
            todo.Children.Add(x); todo.Children.Add(derecha);
            return todo;
        }
    }
}
