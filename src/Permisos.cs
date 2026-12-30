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
                Registro.Anotar(string.Join(" ", args.Take(2)), "", "error", e.GetType().Name + ": " + e.Message);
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

        // ¿Se abrió ya una burbuja con botones para esta sesión alrededor de ese momento?
        public static bool HuboBurbuja(string sesion, DateTime momentoUtc)
        {
            try
            {
                if (string.IsNullOrEmpty(sesion) || !File.Exists(Ruta)) return false;
                return File.ReadAllLines(Ruta).Reverse().Take(200).Select(l => l.Split('\t')).Any(c =>
                    c.Length >= 4 && c[2] == sesion && c[3] == "abre" &&
                    Math.Abs((DateTime.Parse(c[0], null, System.Globalization.DateTimeStyles.RoundtripKind) - momentoUtc).TotalSeconds) <= 8);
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

        // Argumentos de una herramienta en forma legible: "nombre: valor", una línea por dato.
        public static string Legible(object o, string sangria = "", Func<string, string> nombre = null)
        {
            var d = o as Dic;
            if (d != null) return string.Join("\n", d.Select(p => sangria + (nombre == null ? p.Key : nombre(p.Key)) + ": " + Hijo(p.Value, sangria, nombre)));
            var l = o as IEnumerable;
            if (l != null && !(o is string)) return string.Join("\n", l.Cast<object>().Select(x => sangria + "- " + Hijo(x, sangria, nombre)));
            return Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture);
        }
        static bool Compuesto(object v) { return v is Dic || (v is IEnumerable && !(v is string)); }
        static string Hijo(object v, string s, Func<string, string> nombre)
        {
            if (!Compuesto(v)) return Legible(v);
            // Una lista de datos sueltos (destinatarios, etiquetas…) cabe en una línea
            var l = v is Dic ? null : ((IEnumerable)v).Cast<object>().ToList();
            return l != null && !l.Any(Compuesto) ? string.Join(", ", l.Select(x => Legible(x))) : "\n" + Legible(v, s + "  ", nombre);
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
        public bool EsCambio;           // lo que se quita y se pone en un archivo, línea a línea
        public string TextoSi = "Permitir", TextoNo = "Denegar";
        public string TextoAbrir;       // lo que hace la fila de la sesión; null = no se puede abrir
        public bool AbrirCierra;        // en Codex, abrir la app cede la decisión a su propio aviso
        public string Aviso = "";       // lo que no puede pasar desapercibido, en rojo
        public string Regla;            // lo que dejaría de preguntar, si se marca la casilla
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
                string revisor = RevisorDeCodex(Json.Texto(d, "transcript_path"), Json.Texto(d, "turn_id"));
                if (revisor != "" && revisor != "user")
                {
                    Registro.Anotar(app, sesion, "revisor", herramienta);
                    return 0;
                }
            }

            var p = Traductor.Traducir(app, d);
            Registro.Anotar(app, sesion, "abre", herramienta);
            var padres = new Padres();
            // En Codex pregunta antes la burbuja: allí no hay nada que contestar mientras tanto
            var seguimiento = app == "claude" ? new Seguimiento(d) : null;
            p.SigueViva = () => padres.Vivos() && (seguimiento == null || !seguimiento.Contestada());
            p.Enlace = Peticion.EnlaceA(app, sesion);
            p.Conversacion = Terminadas.Titulo(app, sesion, Json.Texto(d, "transcript_path"));
            var r2 = Burbuja.Mostrar(p);
            Registro.Anotar(app, sesion, r2.Decision == Decision.Si ? "permitido" : r2.Decision == Decision.No ? "denegado" : "sin contestar", herramienta);

            string salida = Salida(app, d, r2);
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
                return Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ATTENDED") != "0" && !origen.StartsWith("sdk-");
            }
        }

        static string Salida(string app, Dic d, Respuesta r)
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
                    if (r.Recordar) dec["updatedPermissions"] = Traductor.ReglasOfrecidas(d).ToArray();
                }
            }
            return J.Serialize(new Dic { { "hookSpecificOutput", new Dic { { "hookEventName", "PermissionRequest" }, { "decision", dec } } } });
        }

        static string RevisorDeCodex(string ruta, string turno)
        {
            string ultimo = "";
            try
            {
                if (!File.Exists(ruta)) return "";
                using (var f = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(f, Encoding.UTF8))
                {
                    string l;
                    while ((l = r.ReadLine()) != null)
                    {
                        if (l.IndexOf("\"turn_context\"", StringComparison.Ordinal) < 0) continue;
                        Dic o;
                        try { o = J.Parse(l); } catch (Exception) { continue; }
                        if (Json.Texto(o, "type") != "turn_context") continue;
                        var c = J.Obj(o, "payload");
                        ultimo = Json.Texto(c, "approvals_reviewer");
                        if (Json.Texto(c, "turn_id") == turno) return ultimo;
                    }
                }
            }
            catch (Exception) { }
            return ultimo;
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
        static readonly Dictionary<string, string> Datos = Leer("to=Para|cc=Copia|bcc=Copia oculta|subject=Asunto|body=Texto|text=Texto|message=Mensaje|title=Título|content=Contenido|name=Nombre|description=Descripción|query=Búsqueda|url=Web|path=Ruta|date=Fecha");
        static Dictionary<string, string> Leer(string s) { return s.Split('|').Select(x => x.Split('=')).ToDictionary(x => x[0], x => x[1]); }

        public static string Dato(string k) { string v; return Datos.TryGetValue(k, out v) ? v : k; }

        // mcp__servidor__herramienta: «enviar un mensaje con Gmail» o, si no se sabe decir, «usar send_x de Gmail»
        public static string Conector(string h, string servidor)
        {
            var partes = h.Split(new[] { "__" }, 3, StringSplitOptions.None);
            if (servidor == "") servidor = partes.Length > 1 ? partes[1] : "";
            if (Regex.IsMatch(servidor, "^[0-9a-f]{8}-[0-9a-f-]{27}$")) servidor = "un conector";
            if (partes.Length < 3 || partes[2] == "") return "usar " + servidor;
            var x = Regex.Replace(partes[2], "([a-z])([A-Z])", "$1_$2").ToLowerInvariant().Split('_', '-');
            string verbo = null, cosa = null;
            if (x.Length == 2) { Verbos.TryGetValue(x[0], out verbo); Cosas.TryGetValue(x[1], out cosa); }
            return verbo == null || cosa == null ? "usar " + partes[2] + " de " + servidor : verbo + " " + cosa + " con " + servidor;
        }
    }

    // Convierte la petición técnica en algo que se entiende de un vistazo.
    static class Traductor
    {
        public static Peticion Traducir(string app, Dic d)
        {
            string h = Json.Texto(d, "tool_name");
            var e = J.Obj(d, "tool_input") ?? new Dic();
            var p = new Peticion { App = app, Carpeta = Json.Texto(d, "cwd") };
            string origen = Environment.GetEnvironmentVariable("CLAUDE_CODE_ENTRYPOINT") ?? "";
            if (app == "codex") { p.TextoAbrir = "Decidir en Codex"; p.AbrirCierra = true; }
            else if (origen == "claude-desktop") p.TextoAbrir = "Abrir Claude";

            string archivo = Json.Texto(e, "file_path");
            if (archivo == "") archivo = Json.Texto(e, "notebook_path");
            string nombre = archivo == "" ? "" : Path.GetFileName(archivo.Replace('/', '\\'));

            if (h == "AskUserQuestion")
            {
                // Una se contesta en la burbuja. Varias no caben bien: solo avisa, y se contestan en Claude.
                var todas = Json.Lista(e, "questions").ToList();
                p.Titulo = p.Nombre + " te pregunta"; p.Descripcion = "";
                var ops = todas.Count == 1 ? Json.Lista(todas[0], "options").ToList() : new List<Dic>();
                if (ops.Count > 0 && ops.All(o => Json.Texto(o, "label").Trim() != ""))
                {
                    p.Pregunta = new Pregunta { Texto = Json.Texto(todas[0], "question"), Varias = J.Bool(todas[0], "multiSelect") };
                    foreach (var o in ops)
                        p.Pregunta.Opciones.Add(new Opcion { Etiqueta = Json.Texto(o, "label"), Descripcion = Json.Texto(o, "description") });
                    p.TextoSi = "Responder"; p.TextoNo = null;
                    // Lo que se pregunta, de título; lo que lo explica, debajo
                    string t = p.Pregunta.Texto.Trim();
                    var m = Regex.Match(t, @"^([^¿]*[.:!?»\n])\s*(¿.*)$", RegexOptions.Singleline);
                    if (m.Success) { p.Titulo = m.Groups[2].Value; p.Descripcion = m.Groups[1].Value; }
                    else if (t.Length <= 120) p.Titulo = t;
                    else p.Descripcion = t;
                    // Las muy largas van en medio, que es lo que se desplaza
                    if (p.Titulo.Length > 160 || p.Descripcion.Length > 320) { p.Titulo = p.Nombre + " te pregunta"; p.Descripcion = ""; p.Detalle = t; p.Monoespaciado = false; }
                }
                else
                {
                    p.SoloAviso = true; p.TextoSi = p.TextoAbrir; p.TextoNo = null;
                    if (todas.Count > 0) p.Descripcion = Recorte(Json.Texto(todas[0], "question"), 160);
                    if (todas.Count > 1) p.Descripcion += "\nY " + (todas.Count == 2 ? "otra pregunta" : todas.Count - 1 + " preguntas más");
                }
            }
            else if (h == "ExitPlanMode")
            {
                p.Titulo = "¿Aprobar este plan?"; p.TextoSi = "Aprobar"; p.TextoNo = "Seguir planificando";
                p.Monoespaciado = false;
                p.Detalle = Regex.Replace(Json.Texto(e, "plan"), @"(?m)^#{1,6}[ \t]+|\*\*(?=\S)|(?<=\S)\*\*|`", "");
            }
            else if (h == "Bash" || h == "PowerShell" || h == "Monitor")
            {
                p.Titulo = "¿Ejecutar este comando?"; p.Detalle = Json.Texto(e, "command"); p.Descripcion = Dice(p, Json.Texto(e, "description"));
                if (J.Bool(e, "dangerouslyDisableSandbox")) p.Aviso = "Sin la protección de " + p.Nombre;
            }
            else if (h == "apply_patch") Parche(p, Json.Texto(e, "command"));
            else if (h == "Edit") { p.Titulo = "¿Editar " + nombre + "?"; p.EsCambio = true; p.Detalle = archivo + "\n\n" + Cambio(e); }
            else if (h == "MultiEdit") { p.Titulo = "¿Editar " + nombre + "?"; p.EsCambio = true; p.Detalle = archivo + "\n\n" + string.Join("\n\n", Json.Lista(e, "edits").Select(Cambio)); }
            else if (h == "Write") { p.Titulo = "¿Escribir " + nombre + "?"; p.Detalle = archivo + "\n\n" + Json.Texto(e, "content"); }
            else if (h == "Read") { p.Titulo = "¿Leer " + nombre + "?"; p.Detalle = archivo; }
            else if (h == "WebFetch") { p.Titulo = "¿Abrir esta web?"; p.Detalle = Json.Texto(e, "url"); p.Descripcion = Dice(p, Json.Texto(e, "prompt")); }
            else if (h == "WebSearch") { p.Titulo = "¿Buscar en internet?"; p.Detalle = Json.Texto(e, "query"); }
            else if (h.StartsWith("mcp__"))
            {
                p.Titulo = "¿" + J.Cap(Palabras.Conector(h, Json.Texto(J.Obj(d, "mcp_server"), "name"))) + "?";
                p.Detalle = Json.Legible(e, "", Palabras.Dato); p.Monoespaciado = false;
            }
            else { p.Titulo = "¿Usar " + h + "?"; p.Detalle = Json.Legible(e); }

            // Una petición que no se sepa resumir se enseña entera: nunca un «Permitir» a ciegas.
            if (h != "AskUserQuestion" && p.Detalle.Trim() == "") p.Detalle = e.Count > 0 ? Json.Legible(e) : h;

            if (app == "claude" && h != "AskUserQuestion" && h != "ExitPlanMode") p.Regla = TextoRegla(ReglasOfrecidas(d), Json.Texto(J.Obj(d, "mcp_server"), "name"));
            p.Titulo = Visible(p.Titulo); p.Descripcion = Visible(p.Descripcion); p.Detalle = SinHuecos(Visible(p.Detalle)); p.Aviso = Visible(p.Aviso);
            // Lo que no cabe entero no se puede permitir desde aquí
            if (p.Detalle.Length > MaxDetalle)
            {
                p.Detalle = p.Detalle.Substring(0, MaxDetalle);
                p.Aviso = "Demasiado largo para verlo entero aquí";
                p.SoloAviso = true; p.TextoSi = p.TextoAbrir; p.TextoNo = null; p.Regla = null; p.Pregunta = null;
            }
            return p;
        }

        const int MaxDetalle = 60000;

        static string Recorte(string s, int max) { s = s.Trim(); return s.Length <= max ? s : s.Substring(0, max).TrimEnd() + "…"; }

        // Lo que explica quien pide, entre comillas: que no parezca que lo dice esta aplicación
        static string Dice(Peticion p, string s) { return s.Trim() == "" ? "" : p.Nombre + ": «" + Recorte(s, 300) + "»"; }

        // Muchas líneas o espacios seguidos podrían dejar el final de un comando fuera de la vista: se dice cuántos son
        static string SinHuecos(string s)
        {
            s = Regex.Replace(s.Replace("\r\n", "\n"), @"\n(?:[^\S\n]*\n){4,}", m => "\n\u27E8" + (m.Value.Count(x => x == '\n') - 1).ToString("N0") + " líneas en blanco\u27E9\n");
            return Regex.Replace(s, @"[^\S\n]{40,}", m => " \u27E8" + m.Length.ToString("N0") + " espacios\u27E9 ");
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
            if (J.Bool(e, "replace_all")) r.Add("En todo el archivo:");
            if (antes > 2) r.Add(Iguales(antes - 2));
            r.AddRange(a.Skip(Math.Max(0, antes - 2)).Take(Math.Min(2, antes)).Select(l => "  " + l));
            r.AddRange(a.Skip(antes).Take(a.Count - antes - tras).Select(l => "- " + l));
            r.AddRange(b.Skip(antes).Take(b.Count - antes - tras).Select(l => "+ " + l));
            r.AddRange(a.Skip(a.Count - tras).Take(2).Select(l => "  " + l));
            if (tras > 2) r.Add(Iguales(tras - 2));
            return string.Join("\n", r);
        }
        static string Iguales(int n) { return "\u27E8" + (n == 1 ? "1 línea igual" : n.ToString("N0") + " líneas iguales") + "\u27E9"; }

        // Los cambios de Codex, que pueden ser de varios archivos: cuáles crea, edita o borra, en español
        static void Parche(Peticion p, string s)
        {
            p.EsCambio = true; p.Titulo = "¿Aplicar estos cambios?"; p.Detalle = s;
            var archivos = Regex.Matches(s, @"(?m)^\*\*\* (Add|Update|Delete) File: (.+?)\r?$").Cast<Match>().ToList();
            if (archivos.Count == 0) return;
            Func<Match, string> nombre = m => Path.GetFileName(m.Groups[2].Value.Replace('/', '\\'));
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
        static string Verbo(string v) { return v == "Add" ? "Crear" : v == "Delete" ? "Borrar" : "Editar"; }

        // Solo reglas concretas de «permitir» que propone el propio Claude. Nunca cambios de modo ni de carpetas.
        public static List<Dic> ReglasOfrecidas(Dic d)
        {
            return Json.Lista(d, "permission_suggestions").Where(s => Json.Texto(s, "type") == "addRules" &&
                Json.Texto(s, "behavior") == "allow" && Json.Lista(s, "rules").Any()).ToList();
        }

        // Qué se deja de preguntar y dónde. null = no se ofrece: es algo demasiado amplio o que borra, o no cabe contarlo.
        static string TextoRegla(List<Dic> sugerencias, string servidor)
        {
            var lineas = new List<string>();
            foreach (var donde in sugerencias.GroupBy(s => Json.Texto(s, "destination")))
            {
                string alcance = donde.Key == "session" ? "en esta sesión" : donde.Key == "userSettings" ? "en todas tus carpetas" :
                    donde.Key == "localSettings" || donde.Key == "projectSettings" ? "en esta carpeta" : null;
                var que = donde.SelectMany(s => Json.Lista(s, "rules")).Select(r => Que(Json.Texto(r, "toolName"), Json.Texto(r, "ruleContent"), servidor)).Distinct().ToList();
                if (alcance == null || que.Contains(null)) return null;
                lineas.Add(string.Join(", ", que) + ", " + alcance);
            }
            string t = Visible(string.Join("\n", lineas));
            return lineas.Count == 0 || lineas.Count > 2 || t.Length > 140 ? null : t;
        }

        static string Que(string h, string c, string servidor)
        {
            c = Regex.Replace(c.Trim(), @":\*$", " *");
            bool todo = Regex.IsMatch(c, @"^[\s*/]*$");
            if (c.Contains("\n")) return null;
            if (h == "Bash" || h == "PowerShell" || h == "Monitor")
                return todo || Regex.IsMatch(c, @"(^|[^\w-])(rm|rmdir|rd|del|erase|ri|unlink|shred|remove-item)($|[^\w-])", RegexOptions.IgnoreCase) ? null : c;
            if (h == "Edit" || h == "Write" || h == "MultiEdit" || h == "NotebookEdit") return todo ? null : (h == "Write" ? "escribir " : "editar ") + c;
            if (h == "Read") return todo ? null : "leer " + c;
            if (h == "WebSearch") return "buscar en internet";
            if (h == "WebFetch") return todo ? "abrir cualquier web" : "abrir " + Regex.Replace(c, "^domain:", "");
            if (h.StartsWith("mcp__")) return Palabras.Conector(h, servidor) + (todo ? "" : " " + c);
            return h == "" ? null : "usar " + h + (todo ? "" : " " + c);
        }

        // Caracteres invisibles que podrían disfrazar un comando: se enseñan en vez de esconderse.
        public static string Visible(string s)
        {
            return Regex.Replace(s ?? "", "[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F\u00AD\u061C\u200B-\u200F\u202A-\u202E\u2060-\u2069\uFEFF]",
                m => "\u27E8U+" + ((int)m.Value[0]).ToString("X4") + "\u27E9");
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
