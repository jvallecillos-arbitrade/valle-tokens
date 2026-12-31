using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Dic = System.Collections.Generic.Dictionary<string, object>;

namespace ValleTokens
{
    // Permisos de Claude Code y de Codex en una burbuja fija. Claude y Codex lanzan este mismo exe como hook
    // («/permiso claude», «/permiso codex»): lee la petición por la entrada, enseña la burbuja y contesta por la salida.
    // También el aviso de sesión terminada («/terminada claude», «/terminada codex»): ver Terminadas.cs.
    // Regla de seguridad: nunca decide solo. Si algo falla, sale sin contestar y la aplicación pregunta como siempre.
    static class Permisos
    {
        public const string Orden = "/permiso", OrdenAviso = "/permiso-aviso", OrdenProbar = "/permiso-probar";

        // Solo para las pruebas: otra carpeta de estado y, dentro, unos avisos de Windows de mentira (avisos.db).
        public static readonly string Prueba = Environment.GetEnvironmentVariable("VALLETOKENS_PERMISOS");

        // Fuera de AppData a propósito: las apps de Claude y Codex son MSIX y lo que sus procesos escriben ahí va a una
        // copia aparte, así que el icono del reloj no vería lo que apuntan los hooks.
        public static readonly string Carpeta = !string.IsNullOrEmpty(Prueba) ? Prueba
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".valletokens");

        // Al desactivar algo, las sesiones ya abiertas conservan el hook: con la pausa, se aparta también en ellas.
        public static bool EnPausa(string que) { return File.Exists(Path.Combine(Carpeta, que + "-en-pausa")); }
        public static void Pausar(string que, bool si)
        {
            string f = Path.Combine(Carpeta, que + "-en-pausa");
            Directory.CreateDirectory(Carpeta);   // la primera vez no existe, y sin ella tampoco se puede borrar
            if (!si) { File.Delete(f); return; }
            File.WriteAllText(f, "");
        }

        public static bool EsOrden(string[] args)
        {
            return args.Length > 0 && (args[0].StartsWith(Orden, StringComparison.OrdinalIgnoreCase) || args[0].StartsWith(Terminadas.Orden, StringComparison.OrdinalIgnoreCase));
        }

        public static int Ejecutar(string[] args)
        {
            try
            {
                if (args[0] == OrdenAviso) return Avisos.Mostrar(args);
                if (args[0] == OrdenProbar) return Hook.Probar();
                if (args[0] == Terminadas.OrdenVentana) return Terminadas.Mostrar();
                if (args.Length < 2 || args[1] != "claude" && args[1] != "codex") return 0;
                return args[0] == Terminadas.Orden ? Terminadas.Apuntar(args[1]) : args[0] == Orden ? Hook.Ejecutar(args[1]) : 0;
            }
            catch (Exception e)
            {
                Registro.Anotar(string.Join(" ", args.Take(2)), "", "error", e.GetType().Name + (e.TargetSite == null ? "" : " en " + e.TargetSite.Name));
                return 0;
            }
        }
    }

    // Guarda qué se pidió y qué se contestó. Nunca guarda el comando ni el contenido.
    static class Registro
    {
        static readonly string Ruta = Path.Combine(Permisos.Carpeta, "permisos.txt");

        public static void Anotar(string app, string sesion, string suceso, string detalle)
        {
            string linea = string.Join("\t", DateTime.UtcNow.ToString("o"), app, sesion ?? "", suceso,
                Regex.Replace(detalle ?? "", @"\s+", " ")) + "\r\n";
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    Directory.CreateDirectory(Permisos.Carpeta);
                    if (File.Exists(Ruta) && new FileInfo(Ruta).Length > 300000)
                        File.WriteAllLines(Ruta, File.ReadAllLines(Ruta).Reverse().Take(500).Reverse().ToArray());
                    File.AppendAllText(Ruta, linea, new UTF8Encoding(false));
                    return;
                }
                catch (IOException) { Thread.Sleep(30); }
                catch (UnauthorizedAccessException) { return; }
            }
        }

        // ¿Es este aviso de Windows el de una petición que ya ha tenido su burbuja? Claude avisa a la vez que la abre; Codex,
        // solo cuando se quita sin contestar y pregunta él. Cada burbuja vale por un aviso: el siguiente ya es otra petición.
        static readonly HashSet<string> contadas = new HashSet<string>();
        public static bool HuboBurbuja(string app, string sesion, DateTime momentoUtc)
        {
            try
            {
                if (string.IsNullOrEmpty(sesion) || !File.Exists(Ruta)) return false;
                string suceso = app == "codex" ? "sin contestar" : "abre";
                var suya = File.ReadAllLines(Ruta).Reverse().Take(200).Where(l => !contadas.Contains(l)).Select(l => new { Linea = l, C = l.Split('\t') })
                    .Where(x => x.C.Length >= 4 && x.C[2] == sesion && x.C[3] == suceso)
                    .Select(x => new { x.Linea, Lejos = Math.Abs((DateTime.Parse(x.C[0], null, System.Globalization.DateTimeStyles.RoundtripKind) - momentoUtc).TotalSeconds) })
                    .Where(x => x.Lejos <= 8).OrderBy(x => x.Lejos).FirstOrDefault();
                if (suya == null) return false;
                contadas.Add(suya.Linea);
                return true;
            }
            catch (Exception) { return false; }
        }
    }

    // Lo que J no cubre: listas de objetos y argumentos legibles
    static class Json
    {
        public static object Ver(Dic d, string k) { object v; return d != null && d.TryGetValue(k, out v) ? v : null; }
        // solo textos: una lista o un objeto donde se esperaba un texto da "", y entonces la petición se enseña entera
        public static string Texto(Dic d, string k) { return Ver(d, k) as string ?? ""; }
        public static IEnumerable<Dic> Lista(Dic d, string k)
        {
            var l = Ver(d, k) as IEnumerable;
            return l == null || l is string ? new Dic[0] : l.Cast<object>().OfType<Dic>();
        }

        // La lista completa, o null si no lo es o lleva algo que no se entiende: lo que falte no se vería
        public static List<Dic> Entera(Dic d, string k)
        {
            var l = Ver(d, k) as IEnumerable;
            if (l == null || l is string || l is Dic) return null;
            var todo = l.Cast<object>().Select(x => x as Dic).ToList();
            return todo.Contains(null) ? null : todo;
        }

        // Para comparar: sin depender del orden de los campos ni de los saltos de línea
        public static string Llano(object o)
        {
            var d = o as Dic;
            if (d != null) return "{" + string.Join(",", d.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => J.Serialize(p.Key) + ":" + Llano(p.Value))) + "}";
            var l = o as IEnumerable;
            if (l != null && !(o is string)) return "[" + string.Join(",", l.Cast<object>().Select(Llano)) + "]";
            return J.Serialize(o is string ? ((string)o).Replace("\r\n", "\n").Trim() : o);
        }

        // Lo que pone la burbuja (nombres de los datos, rutas, sus propios avisos) va entre estas dos marcas y se pinta en gris. Lo que
        // viene de fuera no puede llevarlas (Limpio): así, un texto que imite «Copia: …» no se confunde con una copia de verdad.
        public const char Abre = '\uE000', Cierra = '\uE001';
        public static string Rotulo(string s) { return s == "" ? "" : Abre + s + Cierra; }
        public static string Plano(string s) { return s.Replace(Abre.ToString(), "").Replace(Cierra.ToString(), ""); }
        public static object Limpio(object o)
        {
            var d = o as Dic; var l = o as IEnumerable; var t = o as string;
            if (t != null) return t.Replace(Abre.ToString(), "\u27E8U+E000\u27E9").Replace(Cierra.ToString(), "\u27E8U+E001\u27E9");
            if (d != null) { var r = new Dic(); foreach (var p in d) r[(string)Limpio(p.Key)] = Limpio(p.Value); return r; }
            return l != null ? l.Cast<object>().Select(Limpio).ToArray() : o;
        }

        // Argumentos de una herramienta en forma legible: "nombre: valor", una línea por dato; un texto de varias, debajo y con sangría.
        public static string Legible(object o, string sangria = "", Func<string, string> nombre = null)
        {
            var d = o as Dic;
            if (d != null)
            {
                // si dos datos se llamaran igual en español, con su nombre de verdad
                Func<string, string> n = k => nombre == null || d.Keys.Count(x => nombre(x) == nombre(k)) > 1 ? k : nombre(k);
                return string.Join("\n", d.Select(p => sangria + Rotulo(n(p.Key) + ":") + Hijo(p.Value, sangria, nombre)));
            }
            var l = o as IEnumerable;
            if (l != null && !(o is string)) return string.Join("\n", l.Cast<object>().Select(x => sangria + Rotulo("-") + Hijo(x, sangria, nombre)));
            return o is bool ? ((bool)o ? "sí" : "no") : Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture);
        }
        static bool Compuesto(object v) { return v is Dic || (v is IEnumerable && !(v is string)); }
        static string Hijo(object v, string s, Func<string, string> nombre)
        {
            var t = v as string;
            if (t != null && t.Contains("\n")) return "\n" + string.Join("\n", t.TrimEnd('\n').Split('\n').Select(x => s + "  " + x));
            if (!Compuesto(v)) return " " + Legible(v);
            // Una lista de datos sueltos (destinatarios, etiquetas…) cabe en una línea
            var l = v is Dic ? null : ((IEnumerable)v).Cast<object>().ToList();
            return l != null && !l.Any(x => Compuesto(x) || x is string && Regex.IsMatch((string)x, "[,\n]")) ? " " + string.Join(Rotulo(", "), l.Select(x => Legible(x))) : "\n" + Legible(v, s + "  ", nombre);
        }
    }

    class Opcion { public string Etiqueta, Descripcion; }
    class Pregunta { public string Texto; public bool Varias; public List<Opcion> Opciones = new List<Opcion>(); }

    class Peticion
    {
        public string App;              // "claude" | "codex"
        public string Carpeta = "";
        public string Conversacion = "";    // el título de la sesión que pregunta, si lo tiene
        public string Titulo = "";
        public string Descripcion = "";
        public string Detalle = "";
        public bool Monoespaciado = true;
        public bool EsPlan, EsCambio;   // lo que se quita y se pone en un archivo, línea a línea
        public string TextoSi = "Permitir", TextoNo = "Denegar";
        public string TextoAbrir;       // lo que hace la fila de la sesión; null = no se puede abrir
        public bool AbrirCierra;        // en Codex, abrir la app cede la decisión a su propio aviso
        public string Aviso = "";       // lo que no puede pasar desapercibido, en rojo
        public string Nota = "";        // lo demás que se permite con ello
        public string Herramienta;      // su nombre de verdad, si el título lo dice en español
        public string Regla;            // lo que dejaría de preguntar, si se marca la casilla…
        public List<Dic> Reglas;        // …y las reglas que se devuelven, que son justo las que se leen ahí
        public Pregunta Pregunta;       // la que hace Claude, si es una sola
        public bool SoloAviso;          // no se contesta aquí: lleva a la aplicación
        public Func<bool> SigueViva;    // null = hasta que se conteste
        public string Nombre { get { return App == "codex" ? "Codex" : "Claude"; } }
        public const string AumidCodex = "OpenAI.Codex_2p2nqsd0c76g0!App", AumidClaude = "Claude_pzs8sxrjxfjjc!Claude";
        public string Enlace;           // abre la sesión que pregunta; null = la aplicación sin más
        public void Abrir() { Win.Abrir(Enlace, App == "codex" ? AumidCodex : AumidClaude); }

        // Enlaces propios de cada aplicación a una de sus sesiones
        public static string EnlaceA(string app, string sesion)
        {
            if (app == "codex") return Regex.IsMatch(sesion ?? "", "^[0-9a-f-]{36}$") ? "codex://threads/" + sesion : null;
            return Regex.IsMatch(sesion ?? "", "^local_[A-Za-z0-9-]{1,64}$") ? "claude://code/continue?session=" + sesion : null;
        }
    }

    enum Decision { Ninguna, Si, No }

    class Respuesta
    {
        public Decision Decision = Decision.Ninguna;
        public bool Recordar;
        public Dic Contestado = new Dic();
    }

    static class Hook
    {
        public static int Ejecutar(string app)
        {
            string crudo;
            using (var r = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false))) crudo = r.ReadToEnd();
            var d = J.Parse(crudo);
            if (d == null || Json.Texto(d, "hook_event_name") != "PermissionRequest" || Permisos.EnPausa("permisos")) return 0;

            string herramienta = Json.Texto(d, "tool_name");
            string sesion = Json.Texto(d, "session_id");
            if (herramienta == "" || J.Obj(d, "tool_input") == null)     // sin saber qué se pide no hay nada que enseñar
            {
                Registro.Anotar(app, sesion, "sin entender", herramienta);
                return 0;
            }
            if (app == "claude")
            {
                if (!ConAlguien) return 0;
                sesion = Environment.GetEnvironmentVariable("CLAUDE_CODE_HOST_SESSION_ID") ?? sesion;
            }
            else
            {
                // Codex lanza el hook antes de saber si lo resolverá su revisor automático. Si lo hay, no se le frena.
                // Si no se puede saber quién decide, tampoco: pregunta Codex, y su aviso de Windows sale en una burbuja.
                string revisor = RevisorDeCodex(Json.Texto(d, "transcript_path"), Json.Texto(d, "turn_id"));
                if (revisor != "" && revisor != "user")
                {
                    Registro.Anotar(app, sesion, revisor == null ? "revisor sin saber" : "revisor", herramienta);
                    return 0;
                }
            }

            var p = Traductor.Traducir(app, d);
            Registro.Anotar(app, sesion, "abre", herramienta);
            var padres = new Padres();
            // En Codex pregunta antes la burbuja: allí no hay nada que contestar mientras tanto
            var seguimiento = app == "claude" ? new Seguimiento(d) : null;
            p.SigueViva = () => !Permisos.EnPausa("permisos") && padres.Vivos() && (seguimiento == null || !seguimiento.Contestada());
            p.Enlace = Peticion.EnlaceA(app, sesion);
            p.Conversacion = Terminadas.Titulo(app, sesion, Json.Texto(d, "transcript_path"));
            var r2 = Burbuja.Mostrar(p);
            if (Permisos.EnPausa("permisos")) r2.Decision = Decision.Ninguna;      // se han apagado mientras tanto
            Registro.Anotar(app, sesion, r2.Decision == Decision.Si ? "permitido" : r2.Decision == Decision.No ? "denegado" : "sin contestar", herramienta);

            string salida = Salida(app, d, p, r2);
            if (salida != null)
            {
                var bytes = new UTF8Encoding(false).GetBytes(salida);
                using (var o = Console.OpenStandardOutput()) { o.Write(bytes, 0, bytes.Length); o.Flush(); }
            }
            return 0;
        }

        // Tareas de Claude sin nadie delante (claude -p, scripts): que sigan como siempre, sin burbujas.
        public static bool ConAlguien
        {
            get
            {
                string origen = Environment.GetEnvironmentVariable("CLAUDE_CODE_ENTRYPOINT") ?? "";
                return Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ATTENDED") != "0" && !origen.StartsWith("sdk-") && !Lanzada(origen);
            }
        }

        // Cuando una sesión lanza otro Claude, este hereda sus variables, y las versiones anteriores de Claude Code no las
        // corrigen: se haría pasar por ella. Se ve en los programas: el suyo lleva -p, o por encima hay otro Claude Code
        // antes de llegar a la aplicación. Si no se puede saber, es la principal: mejor un aviso de más que ninguno.
        static bool Lanzada(string origen)
        {
            try
            {
                var mapa = Win.PadresDeProcesos();
                var hijo = Process.GetCurrentProcess();
                int id = hijo.Id, suyo;
                int.TryParse(Environment.GetEnvironmentVariable("CLAUDE_PID"), out suyo);
                bool visto = false;
                while (mapa.TryGetValue(id, out id) && id > 4)
                {
                    var p = Process.GetProcessById(id);
                    if (p.StartTime > hijo.StartTime) break;     // el de verdad ya no está y su número lo tiene otro
                    hijo = p;
                    if (id != suyo && !EsClaudeCode(Win.Programa(id))) continue;
                    if (visto && origen == "claude-desktop" || Win.Orden(id).Any(a => a == "-p" || a == "--print")) return true;
                    visto |= id == suyo || suyo == 0;
                }
            }
            catch (Exception) { }
            return false;
        }

        // La aplicación de escritorio también se llama claude.exe, pero no es «Claude Code»
        static bool EsClaudeCode(string programa) { return programa != "" && FileVersionInfo.GetVersionInfo(programa).ProductName == "Claude Code"; }

        static string Salida(string app, Dic d, Peticion p, Respuesta r)
        {
            if (r.Decision == Decision.Ninguna) return null;
            var dec = new Dic();
            string h = Json.Texto(d, "tool_name");
            if (r.Decision == Decision.No)
            {
                dec["behavior"] = "deny";
                dec["message"] = h == "ExitPlanMode"
                    ? "El usuario quiere seguir planificando antes de aprobar el plan."
                    : "El usuario ha denegado este permiso.";
            }
            else
            {
                dec["behavior"] = "allow";
                if (app == "claude")   // Codex rechaza cualquier campo de más
                {
                    var entrada = J.Obj(d, "tool_input") ?? new Dic();
                    if (h == "AskUserQuestion") { var e = new Dic(entrada); e["answers"] = r.Contestado; dec["updatedInput"] = e; }
                    else if (h == "ExitPlanMode") dec["updatedInput"] = entrada;
                    if (r.Recordar && p.Reglas != null) dec["updatedPermissions"] = p.Reglas.ToArray();
                }
            }
            return J.Serialize(new Dic { { "hookSpecificOutput", new Dic { { "hookEventName", "PermissionRequest" }, { "decision", dec } } } });
        }

        // Quién decide en ese turno. Codex puede tardar un momento en apuntarlo; null si no se llega a saber.
        static string RevisorDeCodex(string ruta, string turno)
        {
            var limite = DateTime.UtcNow.AddSeconds(2);
            long leido = -1;
            while (turno != "")
            {
                try
                {
                    if (File.Exists(ruta) && new FileInfo(ruta).Length != leido)
                        using (var f = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var r = new StreamReader(f, Encoding.UTF8))
                        {
                            leido = f.Length;
                            string l;
                            while ((l = r.ReadLine()) != null)
                            {
                                if (l.IndexOf("\"turn_context\"", StringComparison.Ordinal) < 0 || l.IndexOf(turno, StringComparison.Ordinal) < 0) continue;
                                Dic o;
                                try { o = J.Parse(l); } catch (Exception) { continue; }
                                var c = J.Obj(o, "payload");
                                if (Json.Texto(o, "type") == "turn_context" && Json.Texto(c, "turn_id") == turno) return Json.Texto(c, "approvals_reviewer");
                            }
                        }
                }
                catch (Exception) { }
                if (DateTime.UtcNow > limite) break;
                Thread.Sleep(100);
            }
            return null;
        }

        public static int Probar()
        {
            var r = Burbuja.Mostrar(new Peticion
            {
                App = "claude", Carpeta = @"C:\Prueba",
                Titulo = "¿Ejecutar este comando?", Descripcion = "Es una prueba: elijas lo que elijas, no se ejecuta nada",
                Detalle = "echo \"La burbuja funciona\""
            });
            Registro.Anotar("prueba", "", r.Decision.ToString(), "");
            return 0;
        }
    }

    // Los conectores hablan en inglés técnico (send_message): lo más corriente se dice en español y el resto, tal cual.
    static class Palabras
    {
        static readonly Dictionary<string, string> Verbos = Leer("send=enviar|create=crear|add=añadir|delete=borrar|remove=quitar|trash=mandar a la papelera|update=cambiar|edit=cambiar|get=leer|read=leer|fetch=leer|list=ver|search=buscar|find=buscar|share=compartir|copy=copiar|move=mover|upload=subir|download=descargar|publish=publicar|forward=reenviar");
        static readonly Dictionary<string, string> Cosas = Leer("message=un mensaje|messages=mensajes|email=un correo|emails=correos|draft=un borrador|drafts=borradores|thread=una conversación|threads=conversaciones|file=un archivo|files=archivos|folder=una carpeta|folders=carpetas|document=un documento|documents=documentos|page=una página|pages=páginas|event=un evento|events=eventos|label=una etiqueta|labels=etiquetas|comment=un comentario|comments=comentarios|task=una tarea|tasks=tareas|project=un proyecto|projects=proyectos|image=una imagen|attachment=un adjunto");
        static readonly Dictionary<string, string> Datos = Leer("to=Para|cc=Copia|bcc=Copia oculta|subject=Asunto|body=Cuerpo|text=Texto|message=Mensaje|title=Título|content=Contenido|name=Nombre|description=Descripción|query=Búsqueda|url=Web|path=Ruta|date=Fecha");
        static Dictionary<string, string> Leer(string s) { return s.Split('|').Select(x => x.Split('=')).ToDictionary(x => x[0], x => x[1]); }

        public static string Dato(string k) { string v; return Datos.TryGetValue(k, out v) ? v : k; }

        static string[] Trozos(string h) { return Regex.Replace(h, "([a-z])([A-Z])", "$1_$2").ToLowerInvariant().Split('_', '-'); }

        // mcp__servidor__herramienta: «enviar un mensaje con Gmail» o, si no se sabe decir, «usar send_x de Gmail»
        public static string Conector(string h, string servidor)
        {
            var partes = h.Split(new[] { "__" }, 3, StringSplitOptions.None);
            if (servidor == "") servidor = partes.Length > 1 ? partes[1] : "";
            if (Regex.IsMatch(servidor, "^[0-9a-f]{8}-[0-9a-f-]{27}$")) servidor = "un conector";
            if (partes.Length < 3 || partes[2] == "") return "usar " + servidor;
            var x = Trozos(partes[2]);
            string verbo = null, cosa = null;
            if (x.Length == 2) { Verbos.TryGetValue(x[0], out verbo); Cosas.TryGetValue(x[1], out cosa); }
            return verbo == null || cosa == null ? "usar " + partes[2] + " de " + servidor : verbo + " " + cosa + " con " + servidor;
        }
    }

    // Convierte la petición técnica en algo que se entiende de un vistazo.
    static class Traductor
    {
        // Lo que tiene que venir, y en texto, para saber qué se pide. Con «?», puede venir vacío.
        static readonly Dictionary<string, string> Hace = new Dictionary<string, string>
        {
            { "Bash", "command" }, { "PowerShell", "command" }, { "Monitor", "command" }, { "apply_patch", "command" },
            { "Edit", "file_path|old_string?|new_string?" }, { "MultiEdit", "file_path" }, { "Write", "file_path|content?" },
            { "Read", "file_path" }, { "WebFetch", "url" }, { "WebSearch", "query" }, { "ExitPlanMode", "plan" }
        };
        // Lo demás que ya se dice en la burbuja o no cambia lo que se permite. Cualquier otro dato se enseña tal cual.
        static readonly Dictionary<string, string> Dicho = new Dictionary<string, string>
        {
            { "Bash", "description|timeout|run_in_background|dangerouslyDisableSandbox|sandbox_permissions" }, { "PowerShell", "description|timeout|run_in_background|dangerouslyDisableSandbox" },
            { "Monitor", "description|timeout|timeout_ms|persistent|dangerouslyDisableSandbox" }, { "apply_patch", "description|sandbox_permissions" }, { "Edit", "replace_all" }, { "MultiEdit", "edits" },
            { "Write", "" }, { "Read", "offset|limit|pages|allow_large" }, { "WebFetch", "prompt|offset" }, { "WebSearch", "mode" }, { "ExitPlanMode", "planFilePath|allowedPrompts" }
        };

        static bool SeEntiende(string h, Dic e)
        {
            string hace;
            if (!Hace.TryGetValue(h, out hace)) return true;
            foreach (var k in hace.Split('|'))
            {
                var v = Json.Ver(e, k.TrimEnd('?')) as string;
                if (v == null || v.Trim() == "" && !k.EndsWith("?")) return false;
            }
            foreach (var k in Dicho[h].Split('|')) if (!Bien(k, Json.Ver(e, k), e)) return false;
            if (h != "MultiEdit") return true;
            var l = Json.Entera(e, "edits");
            return l != null && l.Count > 0 && l.All(x => Json.Ver(x, "old_string") is string && Json.Ver(x, "new_string") is string &&
                Bien("replace_all", Json.Ver(x, "replace_all"), x) && x.Keys.All(k => k == "old_string" || k == "new_string" || k == "replace_all"));
        }

        // Un sí o no, un número, una lista o un texto donde toca. Si viene otra cosa, lo que diría la burbuja podría no ser verdad.
        static bool Bien(string k, object v, Dic e)
        {
            if (v == null) return true;
            if (k == "edits" || k == "allowedPrompts") return Json.Entera(e, k) != null;
            if (k == "run_in_background" || k == "persistent" || k == "dangerouslyDisableSandbox" || k == "replace_all" || k == "allow_large") return v is bool;
            if (k == "timeout" || k == "timeout_ms" || k == "offset" || k == "limit") return v is int || v is long || v is decimal || v is double;
            return v is string;
        }

        // Los datos que no salen en ningún otro sitio de la burbuja
        static string Resto(string h, Dic e)
        {
            string hace, dicho;
            if (!Hace.TryGetValue(h, out hace) || !Dicho.TryGetValue(h, out dicho)) return "";
            var suyos = hace.Replace("?", "").Split('|');
            var otros = dicho.Split('|');
            var r = new Dic();
            foreach (var p in e) if (p.Value != null && !suyos.Contains(p.Key) && !otros.Contains(p.Key)) r[p.Key] = p.Value;
            return Json.Legible(r);
        }

        // Aquí no se puede decidir: avisa y lleva a la aplicación
        static void SoloAviso(Peticion p, string porque)
        {
            p.Aviso = porque;
            p.SoloAviso = true; p.TextoSi = p.TextoAbrir; p.TextoNo = null; p.Regla = null; p.Reglas = null; p.Pregunta = null;
        }

        public static Peticion Traducir(string app, Dic d)
        {
            d = (Dic)Json.Limpio(d);
            string h = Json.Texto(d, "tool_name");
            var e = J.Obj(d, "tool_input") ?? new Dic();
            var p = new Peticion { App = app, Carpeta = Json.Texto(d, "cwd") };
            string origen = Environment.GetEnvironmentVariable("CLAUDE_CODE_ENTRYPOINT") ?? "";
            if (app == "codex") { p.TextoAbrir = "Decidir en Codex"; p.AbrirCierra = true; }
            else if (origen == "claude-desktop") p.TextoAbrir = "Abrir Claude";

            string archivo = Json.Texto(e, "file_path");
            if (archivo == "") archivo = Json.Texto(e, "notebook_path");
            string nombre = Ultimo(archivo);

            bool entendida = SeEntiende(h, e);
            if (h == "AskUserQuestion") Preguntar(p, e);
            else if (!entendida)
            {
                p.Titulo = p.Nombre + " espera tu respuesta"; p.Detalle = Json.Rotulo(h) + "\n" + Json.Legible(e);
                SoloAviso(p, "No se entiende lo que pide");
            }
            else if (h == "ExitPlanMode")
            {
                p.Titulo = "¿Aprobar este plan?"; p.TextoSi = "Aprobar"; p.TextoNo = "Seguir planificando";
                p.Monoespaciado = false; p.EsPlan = true;
                p.Detalle = Json.Texto(e, "plan");      // tal cual: es lo que se devuelve al aprobar
                var con = Json.Entera(e, "allowedPrompts");
                if (con != null && con.Count > 0) p.Nota = "Al aprobarlo permites también:\n" + string.Join("\n", con.Select(x => Json.Rotulo("-") + " " + (Json.Texto(x, "prompt") != "" && x.Count == 2 && Json.Texto(x, "tool") != "" ? UnaLinea(Json.Texto(x, "prompt")) + " " + Json.Rotulo("(" + Json.Texto(x, "tool") + ")") : "\n" + Json.Legible(x, "  "))));
            }
            else if (h == "Bash" || h == "PowerShell" || h == "Monitor")
            {
                p.Titulo = h == "PowerShell" ? "¿Ejecutar en PowerShell?" : "¿Ejecutar este comando?"; p.Detalle = Json.Texto(e, "command"); Dice(p, Json.Texto(e, "description"));
                if (J.Bool(e, "dangerouslyDisableSandbox")) p.Aviso = "Sin la protección de " + p.Nombre;
                if (J.Bool(e, "run_in_background") || h == "Monitor") p.Nota = "Sigue en segundo plano" + (J.Bool(e, "persistent") ? " hasta que acabe la sesión" : "");
            }
            else if (h == "apply_patch") { Parche(p, Json.Texto(e, "command")); Dice(p, Json.Texto(e, "description")); }
            else if (h == "Edit") { p.Titulo = "¿Editar " + nombre + "?"; p.EsCambio = true; p.Detalle = Json.Rotulo(archivo) + "\n\n" + Cambio(e); }
            else if (h == "MultiEdit") { p.Titulo = "¿Editar " + nombre + "?"; p.EsCambio = true; p.Detalle = Json.Rotulo(archivo) + "\n\n" + string.Join("\n\n", Json.Lista(e, "edits").Select(Cambio)); }
            else if (h == "Write") { p.Titulo = "¿Escribir " + nombre + "?"; p.Detalle = Json.Rotulo(archivo) + "\n\n" + (Json.Texto(e, "content") == "" ? Json.Rotulo("\u27E8archivo vacío\u27E9") : Json.Texto(e, "content")); }
            else if (h == "Read") { p.Titulo = "¿Leer " + nombre + "?"; p.Detalle = archivo; p.Nota = Trozo(e); }
            else if (h == "WebFetch") { p.Titulo = "¿Abrir esta web?"; p.Detalle = Json.Texto(e, "url"); Dice(p, Json.Texto(e, "prompt")); }
            else if (h == "WebSearch") { p.Titulo = "¿Buscar en internet?"; p.Detalle = Json.Texto(e, "query"); }
            else if (h.StartsWith("mcp__"))
            {
                p.Titulo = "¿" + J.Cap(Palabras.Conector(h, Json.Texto(J.Obj(d, "mcp_server"), "name"))) + "?"; p.Herramienta = h;
                p.Detalle = Json.Legible(e, "", Palabras.Dato); p.Monoespaciado = false;
            }
            else { p.Titulo = "¿Usar " + h + "?"; p.Detalle = Json.Legible(e); }

            if (entendida && h != "AskUserQuestion")
            {
                // Codex, fuera de su zona protegida o con más permisos de los normales
                string caja = Json.Texto(e, "sandbox_permissions");
                if (caja != "" && caja != "use_default") p.Aviso = string.Join(". ", new[] { p.Aviso, caja == "require_escalated" ? "Sin la protección de " + p.Nombre : "Con más permisos de los normales (" + caja + ")" }.Where(x => x != ""));
                string resto = Resto(h, e);
                if (resto.Length > 200)
                {
                    p.Detalle += "\n\n" + resto;
                    if (h == "ExitPlanMode") SoloAviso(p, "Trae algo más que el plan");      // junto al plan, parecería parte de él
                }
                else if (resto != "") p.Nota = (p.Nota + "\n" + resto).Trim();
                // Una petición que no se sepa resumir se enseña entera: nunca un «Permitir» a ciegas.
                if (p.Detalle.Trim() == "") p.Detalle = e.Count > 0 ? Json.Legible(e) : h;
                if (app == "claude" && h != "ExitPlanMode") Recordar(p, d);
            }

            // La cabecera no se desplaza: lo largo, a la parte que sí
            if (p.Titulo.Length > 160) { p.Detalle = p.Titulo + "\n\n" + p.Detalle; p.Titulo = Recorte(p.Titulo, 100); }
            // Lo que no cabe entero no se puede permitir desde aquí. Se mira antes de resumir los huecos.
            p.Detalle = Visible(p.Detalle, true);
            if (p.Detalle.Length + p.Nota.Length > MaxDetalle) { p.Detalle = Recorte(p.Detalle, MaxDetalle); p.Nota = Recorte(p.Nota, 1000); SoloAviso(p, "Demasiado largo para verlo entero aquí"); }
            p.Titulo = Visible(p.Titulo); p.Descripcion = Visible(p.Descripcion); p.Detalle = SinHuecos(p.Detalle); p.Aviso = Visible(p.Aviso); p.Nota = SinHuecos(Visible(p.Nota, true));
            return p;
        }

        const int MaxDetalle = 60000;

        // Una pregunta se contesta en la burbuja. Varias no caben bien, a Codex no se le puede dar la respuesta desde aquí, y una
        // que no se entienda entera o traiga algo que aquí no se ve (una muestra de cada opción) tampoco: solo avisa, y se contesta en su ventana.
        static void Preguntar(Peticion p, Dic e)
        {
            var todas = Json.Entera(e, "questions");
            p.Titulo = p.Nombre + " te pregunta";
            string t = todas != null && todas.Count > 0 ? Json.Texto(todas[0], "question").Trim() : "";
            var ops = todas != null && todas.Count == 1 && t != "" && p.App == "claude" ? Json.Entera(todas[0], "options") : null;
            if (ops == null || ops.Count == 0 || ops.Any(o => Json.Texto(o, "label").Trim() == "" || o.Any(x => x.Value != null && (x.Key != "label" && x.Key != "description" || !(x.Value is string)))) ||
                !Bien("replace_all", Json.Ver(todas[0], "multiSelect"), null))
            {
                SoloAviso(p, "");
                p.Descripcion = Recorte(UnaLinea(t), todas != null && todas.Count > 1 ? 160 : 320);
                if (todas != null && todas.Count > 1) p.Descripcion += "\nY " + (todas.Count == 2 ? "otra pregunta" : todas.Count - 1 + " preguntas más");
                return;
            }
            p.Pregunta = new Pregunta { Texto = Json.Texto(todas[0], "question"), Varias = J.Bool(todas[0], "multiSelect") };
            foreach (var o in ops) p.Pregunta.Opciones.Add(new Opcion { Etiqueta = Json.Texto(o, "label"), Descripcion = Json.Texto(o, "description") });
            p.TextoSi = "Responder"; p.TextoNo = null;
            // Lo que se pregunta, de título; lo que lo explica, debajo
            var m = Regex.Match(t, @"^([^¿]*[.:!?»\n])\s*(¿.*)$", RegexOptions.Singleline);
            if (m.Success) { p.Titulo = m.Groups[2].Value; p.Descripcion = m.Groups[1].Value.Trim(); }
            else if (t.Length <= 120) p.Titulo = t;
            else p.Descripcion = t;
            // Las muy largas van en medio, que es lo que se desplaza
            if (p.Titulo.Length > 160 || p.Descripcion.Length > 320 || p.Titulo.Count(x => x == '\n') > 2 || p.Descripcion.Count(x => x == '\n') > 5)
            { p.Titulo = p.Nombre + " te pregunta"; p.Descripcion = ""; p.Detalle = t; p.Monoespaciado = false; }
        }

        public static string Recorte(string s, int max) { s = s.Trim(); return s.Length <= max ? s : s.Substring(0, max).TrimEnd() + "…"; }
        static string UnaLinea(string s) { return Regex.Replace(s, @"\s+", " ").Trim(); }

        // De un archivo, solo una parte
        static string Trozo(Dic e)
        {
            double desde = J.Num(e, "offset") ?? 1, cuantas = J.Num(e, "limit") ?? 0;
            string paginas = UnaLinea(Json.Texto(e, "pages"));
            return paginas != "" ? "Páginas: " + paginas : cuantas > 0 ? "Líneas " + desde + " a " + (desde + cuantas - 1) : desde > 1 ? "Desde la línea " + desde : "";
        }

        // Lo que explica quien pide, entre comillas: que no parezca que lo dice esta aplicación. Lo largo va entero, debajo de lo
        // que se pide, en la parte que se desplaza.
        static void Dice(Peticion p, string s)
        {
            string una = UnaLinea(s);
            if (una == "") return;
            if (una.Length <= 300) p.Descripcion = p.Nombre + ": «" + una + "»";
            else p.Detalle += "\n\n" + Json.Rotulo(p.Nombre + ":") + " «" + (p.EsCambio ? una : s.Trim()) + "»";      // en un cambio, en una línea: las suyas parecerían del archivo
        }

        // Muchas líneas o espacios seguidos podrían dejar el final de un comando fuera de la vista: se dice cuántos son
        static string SinHuecos(string s)
        {
            s = Regex.Replace(s.Replace("\r\n", "\n"), @"\n(?:[^\S\n]*\n){4,}", m => "\n" + Json.Rotulo("\u27E8" + (m.Value.Count(x => x == '\n') - 1).ToString("N0") + " líneas en blanco\u27E9") + "\n");
            return Regex.Replace(s, @"[^\S\n]{40,}", m => " " + Json.Rotulo("\u27E8" + m.Length.ToString("N0") + " espacios\u27E9") + " ");
        }

        // Lo que se quita y lo que se pone. De las líneas que no cambian, solo las dos de al lado.
        static string Cambio(Dic e)
        {
            var a = Json.Texto(e, "old_string").Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            var b = Json.Texto(e, "new_string").Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            int max = Math.Min(a.Count, b.Count), antes = 0, tras = 0;
            while (antes < max && a[antes] == b[antes]) antes++;
            while (tras < max - antes && a[a.Count - 1 - tras] == b[b.Count - 1 - tras]) tras++;
            var r = new List<string>();
            if (J.Bool(e, "replace_all")) r.Add(Json.Rotulo("En todo el archivo:"));
            if (Json.Texto(e, "old_string").Count(x => x == '\r') != Json.Texto(e, "new_string").Count(x => x == '\r')) r.Add(Json.Rotulo("\u27E8cambia los saltos de línea\u27E9"));
            if (antes > 2) r.Add(Iguales(antes - 2));
            r.AddRange(a.Skip(Math.Max(0, antes - 2)).Take(Math.Min(2, antes)).Select(l => "  " + l));
            r.AddRange(a.Skip(antes).Take(a.Count - antes - tras).Select(l => "- " + l));
            r.AddRange(b.Skip(antes).Take(b.Count - antes - tras).Select(l => "+ " + l));
            r.AddRange(a.Skip(a.Count - tras).Take(2).Select(l => "  " + l));
            if (tras > 2) r.Add(Iguales(tras - 2));
            return string.Join("\n", r);
        }
        static string Iguales(int n) { return Json.Rotulo("\u27E8" + (n == 1 ? "1 línea igual" : n.ToString("N0") + " líneas iguales") + "\u27E9"); }

        // Los cambios de Codex, que pueden ser de varios archivos: cuáles crea, edita o borra, en español
        static void Parche(Peticion p, string s)
        {
            p.EsCambio = true; p.Titulo = "¿Aplicar estos cambios?"; p.Detalle = s;
            var archivos = Regex.Matches(s, @"(?m)^\*\*\* (Add|Update|Delete) File: (.+?)\r?$").Cast<Match>().ToList();
            if (archivos.Count == 0) return;
            Func<Match, string> nombre = m => Ultimo(m.Groups[2].Value);
            if (archivos.Count == 1) p.Titulo = "¿" + Verbo(archivos[0].Groups[1].Value) + " " + nombre(archivos[0]) + "?";
            else
            {
                p.Titulo = "¿Cambiar " + archivos.Count + " archivos?";
                var borra = archivos.Where(m => m.Groups[1].Value == "Delete").Select(nombre).ToList();
                if (borra.Count > 0) p.Aviso = "Borra " + (borra.Count <= 3 ? string.Join(", ", borra) : borra.Count + " archivos");
            }
            s = Regex.Replace(s, @"(?m)^\*\*\* (Begin|End) Patch\r?(\n|$)", "");
            s = Regex.Replace(s, @"(?m)^\*\*\* (Add|Update|Delete) File: ", m => "*** " + Verbo(m.Groups[1].Value) + " ");
            p.Detalle = Regex.Replace(s, @"(?m)^\*\*\* Move to: ", "*** Mover a ");
        }
        static string Ultimo(string ruta) { return ruta.Split('/', '\\').Last(); }      // Path.GetFileName falla si la ruta lleva algo raro
        static string Verbo(string v) { return v == "Add" ? "Crear" : v == "Delete" ? "Borrar" : "Editar"; }

        // «No volver a preguntar»: qué se deja de preguntar y dónde, con reglas concretas de «permitir» que propone el propio
        // Claude. Se devuelven solo las que se leen. No se ofrece si alguna es muy amplia o no se sabe decir.
        static void Recordar(Peticion p, Dic d)
        {
            string mia = Json.Texto(d, "tool_name");
            var leidas = new Dictionary<string, string>();      // cada línea que se lee y la regla que es
            var salen = new List<KeyValuePair<string, Dic>>();  // dónde va cada regla
            foreach (var s in Json.Lista(d, "permission_suggestions").Where(s => Json.Texto(s, "type") == "addRules" && Json.Texto(s, "behavior") == "allow"))
            {
                string donde = Json.Texto(s, "destination");
                string alcance = donde == "session" ? "en esta sesión" : donde == "userSettings" ? "en todas tus carpetas" :
                    donde == "localSettings" ? "en esta carpeta" : donde == "projectSettings" ? "en esta carpeta, para todo el equipo" : null;
                var l = Json.Entera(s, "rules");
                if (l == null || alcance == null) return;
                foreach (var r in l)
                {
                    string h = Json.Texto(r, "toolName"), c = Json.Texto(r, "ruleContent"), dice = Que(h, c, mia);
                    if (dice == null || r.Any(k => !(k.Value is string) && k.Value != null || k.Key != "toolName" && k.Key != "ruleContent")) return;
                    var regla = new Dic { { "toolName", h } };
                    if (c != "") regla["ruleContent"] = c;
                    string linea = dice + ", " + alcance, cual = donde + " " + Json.Llano(regla), otra;
                    if (!leidas.TryGetValue(linea, out otra)) { leidas[linea] = cual; salen.Add(new KeyValuePair<string, Dic>(donde, regla)); }
                    else if (otra != cual) return;     // dos distintas que se leerían igual
                }
            }
            // Una línea por regla: juntas en una, no se sabría si son una o dos
            if (salen.Count == 0 || salen.Count > 3 || leidas.Keys.Any(x => x.Length > 120)) return;
            p.Regla = string.Join("\n", leidas.Keys);
            p.Reglas = salen.GroupBy(x => x.Key).Select(g => new Dic { { "type", "addRules" }, { "rules", g.Select(x => x.Value).ToArray() }, { "behavior", "allow" }, { "destination", g.Key } }).ToList();
        }

        // Solo archivos y webs concretos, que se leen por su nombre. En los comandos, las búsquedas y los conectores no se ofrece: lo que
        // hacen depende de sus opciones o de cada proyecto, y en la ventana de Claude siempre se puede.
        // Solo de la herramienta que se está pidiendo: de otra, no se sabría por qué viene. Las de editar valen también para escribir.
        static string Que(string h, string c, string mia)
        {
            if (h != mia && !(h == "Edit" && (mia == "Write" || mia == "MultiEdit" || mia == "NotebookEdit"))) return null;
            // Nada que no se vea tal cual, ni una coma y un espacio: parecería que son dos reglas
            if (c != c.Trim() || Regex.IsMatch(c, @"[\p{C}\p{Zl}\p{Zp}\u27E8\u27E9]|[^\S ]|,\s|\s\s")) return null;
            if (h == "Edit" || h == "Write") return Amplio(c) ? null : (h == "Write" ? "escribir " : "editar ") + c;
            if (h == "Read") return Amplio(c) ? null : "leer " + c;
            var web = Regex.Match(c, @"^domain:((\*\.)?[a-zA-Z0-9-]+(\.[a-zA-Z0-9-]+)+)$");
            return h == "WebFetch" && web.Success ? "abrir " + web.Groups[1].Value : null;
        }

        // Los ajustes y las claves de estos programas: con ellos se podría dar otros permisos
        const string Claves = @"\.(claude|codex|valletokens|ssh|git|aws|gnupg)";

        // Todo el disco, la carpeta del usuario o el proyecto entero, por ejemplo. Un archivo, una carpeta concreta o un tipo de archivo, no.
        static bool Amplio(string c)
        {
            string t = c.Replace('\\', '/');
            var fijos = t.Split('/').TakeWhile(x => !x.Contains("*")).Where(x => x != "" && x != ".").ToList();
            if (fijos.Contains("..") || fijos.Any(x => Regex.IsMatch(x, "^" + Claves, RegexOptions.IgnoreCase))) return true;
            if (!t.Contains("*")) return fijos.Count == 0 || fijos.Count == 1 && Regex.IsMatch(fijos[0], "^(~|[A-Za-z]:)$");
            if (t.StartsWith("~")) return fijos.Count < 2;
            if (t.StartsWith("//") || Regex.IsMatch(t, "^/?[A-Za-z]:")) return fijos.Count < 4;
            return fijos.Count == 0 && !Regex.IsMatch(t, @"\*\.\w+$");
        }

        // Caracteres invisibles que podrían disfrazar un comando: se enseñan en vez de esconderse.
        public static string Visible(string s, bool gris = false)
        {
            return Regex.Replace(s ?? "", "[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F\u00AD\u061C\u115F\u1160\u180E\u200B-\u200F\u202A-\u202E\u2060-\u2069\u3164\uFEFF\uFFA0]|\uDB40[\uDC00-\uDFFF]",
                m => { string x = "\u27E8U+" + char.ConvertToUtf32(m.Value, 0).ToString("X4") + "\u27E9"; return gris ? Json.Rotulo(x) : x; });
        }
    }

    // Si se cierra el programa que preguntaba, la burbuja no debe quedarse huérfana.
    class Padres
    {
        readonly List<Process> cadena = new List<Process>();
        public Padres()
        {
            try
            {
                var mapa = Win.PadresDeProcesos();
                var hijo = Process.GetCurrentProcess();
                for (int i = 0; i < 4; i++)
                {
                    int id;
                    if (!mapa.TryGetValue(hijo.Id, out id) || id <= 4) break;
                    var p = Process.GetProcessById(id);
                    if (p.StartTime > hijo.StartTime) break;
                    cadena.Add(p);
                    if (Regex.IsMatch(p.ProcessName, "^(claude|codex)$", RegexOptions.IgnoreCase)) break;
                    hijo = p;
                }
            }
            catch (Exception) { }
        }
        // La primera ventana de quien lo ha lanzado: la terminal o el editor donde corre la sesión
        public static IntPtr Ventana()
        {
            try
            {
                var mapa = Win.PadresDeProcesos();
                int id = Process.GetCurrentProcess().Id;
                for (int i = 0; i < 12 && mapa.TryGetValue(id, out id) && id > 4; i++)
                {
                    IntPtr h = Process.GetProcessById(id).MainWindowHandle;
                    if (h != IntPtr.Zero) return h;
                }
            }
            catch (Exception) { }
            return IntPtr.Zero;
        }

        public bool Vivos()
        {
            try { return cadena.All(p => !p.HasExited); } catch (Exception) { return true; }
        }
    }
}
