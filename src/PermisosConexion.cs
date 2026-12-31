using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Dic = System.Collections.Generic.Dictionary<string, object>;

namespace ValleTokens
{
    // Pone y quita los hooks de ValleTokens en los ajustes de Claude Code (settings.json) y de Codex (hooks.json).
    // Solo toca sus entradas: lo demás queda igual, también lo que no se entiende.
    static class Conexion
    {
        const string Permiso = "PermissionRequest", Fin = "Stop", FinConError = "StopFailure";   // el último, solo en Claude
        const int UnDia = 86400;    // lo que Claude y Codex esperan la respuesta antes de preguntar ellos

        public const string DePermisos = "permisos", DeTerminadas = "terminadas";       // las dos cosas que se ponen, por separado

        // Instalado, siempre escrito igual: si cambiara una mayúscula, Codex volvería a pedir confianza
        public static string Exe { get { return Installer.RunningInstalled ? Installer.InstalledExe : System.Windows.Forms.Application.ExecutablePath; } }

        static List<string> Apps { get { return new[] { "claude", "codex" }.Where(a => Directory.Exists(a == "codex" ? CodexSource.Dir : ClaudeSource.ConfigDir)).ToList(); } }
        static string Nombre(string app) { return app == "codex" ? "Codex" : "Claude"; }
        static string Ajustes(string app) { return app == "codex" ? Path.Combine(CodexSource.Dir, "hooks.json") : Path.Combine(ClaudeSource.ConfigDir, "settings.json"); }
        static string[] Eventos(string app, string que) { return que == DePermisos ? new[] { Permiso } : app == "codex" ? new[] { Fin } : new[] { Fin, FinConError }; }

        static Dic Gancho(string app, string que)
        {
            string orden = que == DePermisos ? Permisos.Orden : Terminadas.Orden;
            int espera = que == DePermisos ? UnDia : 10;
            if (app == "claude") return new Dic { { "type", "command" }, { "command", Exe }, { "args", new object[] { orden, "claude" } }, { "timeout", espera } };
            // Codex en Windows pasa la orden por PowerShell: una ruta con espacios entre comillas dobles no se ejecuta
            string exe = Regex.IsMatch(Exe, @"^[\w:\\.\-]+$") ? Exe : "& '" + Exe.Replace("'", "''") + "'";
            return new Dic { { "type", "command" }, { "command", exe + " " + orden + " codex" }, { "timeout", espera } };
        }

        // Es nuestro si lo que ejecuta es ValleTokens con una de sus dos órdenes, en la carpeta que sea. Que lo nombre no basta.
        static bool EsMio(object hook)
        {
            var h = hook as Dic;
            string orden = Json.Texto(h, "command");
            var args = Json.Ver(h, "args") as IList;
            const string Ordenes = "^/(permiso|terminada) (claude|codex)$";
            if (args != null) return Regex.IsMatch(orden, @"^([a-z]:)?[^:""']*\\ValleTokens\.exe$", RegexOptions.IgnoreCase) && Regex.IsMatch(string.Join(" ", args.Cast<object>()), Ordenes);
            var m = Regex.Match(orden, @"^(?:[\w:\\.\-]*\\ValleTokens\.exe|(?:& )?'(?:[^']|'')*\\ValleTokens\.exe'|(?:& )?""[^""]*\\ValleTokens\.exe"") (.+)$", RegexOptions.IgnoreCase);
            return m.Success && Regex.IsMatch(m.Groups[1].Value, Ordenes);
        }

        // ---------- cómo está ----------

        // Nota: lo que el interruptor no dice por sí solo, si está en una aplicación y en la otra no o no se ha podido mirar
        public class Estado { public bool Puesto; public string Nota; }

        static readonly Dictionary<string, KeyValuePair<string, Estado>> mirado = new Dictionary<string, KeyValuePair<string, Estado>>();

        // Se pregunta cada segundo: solo se vuelve a leer si ha cambiado algún archivo
        public static Estado Mirar(string que)
        {
            var apps = Apps;
            bool pausa = Permisos.EnPausa(que);
            string clave = pausa + string.Join("|", apps.Select(a => a + File.GetLastWriteTimeUtc(Ajustes(a)).Ticks));
            string conFallo = clave + "|" + DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute;      // si no se pudo leer, se reintenta al minuto
            lock (mirado)
            {
                KeyValuePair<string, Estado> antes;
                if (mirado.TryGetValue(que, out antes) && (antes.Key == clave || antes.Key == conFallo)) return antes.Value;
                var con = new List<string>(); var sin = new List<string>(); var mal = new List<string>();
                foreach (var a in apps)
                {
                    try { (Tiene(a, que) ? con : sin).Add(Nombre(a)); }
                    catch (Exception ex) { mal.Add(Nombre(a)); Log.Error("Mirar los ajustes de " + Nombre(a), ex); }
                }
                var e = new Estado { Puesto = !pausa && con.Count > 0 };
                if (mal.Count > 0) e.Nota = "No se pueden leer los ajustes de " + string.Join(" ni los de ", mal);
                else if (e.Puesto && sin.Count > 0) e.Nota = "Solo en " + con[0];
                mirado[que] = new KeyValuePair<string, Estado>(mal.Count > 0 ? conFallo : clave, e);
                return e;
            }
        }

        static bool Tiene(string app, string que)
        {
            string ruta = Ajustes(app), buscado = Json.Llano(Gancho(app, que));
            if (!File.Exists(ruta)) return false;
            string texto = File.ReadAllText(ruta);
            if (texto.Trim() == "") return false;
            var hooks = J.Obj(J.Parse(texto), "hooks");
            return Eventos(app, que).All(e => Json.Lista(hooks, e).SelectMany(g => Json.Lista(g, "hooks")).Any(h => Json.Llano(h) == buscado));
        }

        static bool TieneAlguno(string app, string que)
        {
            string ruta = Ajustes(app);
            if (!File.Exists(ruta)) return false;
            string texto = File.ReadAllText(ruta);
            if (texto.Trim() == "") return false;
            var hooks = J.Obj(J.Parse(texto), "hooks");
            return Eventos(app, que).Any(e => Json.Lista(hooks, e).SelectMany(g => Json.Lista(g, "hooks")).Any(EsMio));
        }

        // ---------- cambiarlo ----------

        // Pone o quita una de las dos cosas, sin tocar la otra. Devuelve si Codex tiene un hook nuevo: hay que confiar en él en sus ajustes.
        public static bool Poner(string que, bool si)
        {
            var apps = Apps;
            if (si && apps.Count == 0) throw new InvalidOperationException("No se ha encontrado ni Claude Code ni Codex en este equipo.");
            // al quitar, primero la pausa: aunque luego falle algo, deja de salir
            if (!si) Permisos.Pausar(que, true);
            // al poner, primero se comprueba que se puede en todas: o en las dos o en ninguna
            else foreach (var a in apps) Comprobar(a, que);
            bool nuevo = si && apps.Contains("codex") && !Tiene("codex", que);
            var mal = new List<string>();
            foreach (var a in apps)
            {
                try { Cambiar(a, que, si); }
                catch (Exception ex) { Log.Error("Cambiar los ajustes de " + Nombre(a), ex); mal.Add(Motivo(a, ex)); }
            }
            if (mal.Count > 0) throw new InvalidOperationException(string.Join(" ", mal));
            if (si) Permisos.Pausar(que, false);
            Log.Info("Burbujas: " + que + " " + (si ? "sí" : "no") + ".");
            return nuevo;
        }

        // Si otro programa lo tiene cogido un momento, se espera un poco
        static void Comprobar(string app, string que)
        {
            for (int i = 0; ; i++)
            {
                try { Preparar(app, que, true); return; }
                catch (Exception ex)
                {
                    if (!(ex is IOException) || i == 4) { Log.Error("Comprobar los ajustes de " + Nombre(app), ex); throw new InvalidOperationException(Motivo(app, ex)); }
                }
                System.Threading.Thread.Sleep(150);
            }
        }

        static string Motivo(string app, Exception ex)
        {
            return ex is InvalidDataException ? ex.Message : "No se han podido guardar los ajustes de " + Nombre(app) + ".";
        }

        // Al desinstalar: cada aplicación por su lado. Devuelve lo que no se haya podido quitar.
        public static List<string> Quitar()
        {
            var mal = new List<string>();
            foreach (var que in new[] { DePermisos, DeTerminadas })
            {
                try { Poner(que, false); }
                catch (Exception ex) { mal.Add(ex is InvalidOperationException ? ex.Message : "No se han podido cambiar los ajustes."); }
            }
            return mal.Distinct().ToList();
        }

        // Si los hooks llaman a otra copia del programa (la descargada, antes de instalar), se pasan a esta. Devuelve si Codex tiene uno nuevo.
        public static bool PonerAlDia()
        {
            bool nuevo = false;
            foreach (var a in Apps)
                foreach (var que in new[] { DePermisos, DeTerminadas })
                {
                    try
                    {
                        if (!TieneAlguno(a, que)) continue;
                        bool si = !Permisos.EnPausa(que);
                        if (si && Tiene(a, que)) continue;
                        Cambiar(a, que, si);
                        nuevo |= si && a == "codex";
                    }
                    catch (Exception ex) { Log.Error("Poner al día los ajustes de " + Nombre(a), ex); }
                }
            return nuevo;
        }

        class Cambio { public string Ruta, Antes, Texto; public bool Habia, ConCopia; }

        // Si otro programa lo cambia mientras tanto, se vuelve a empezar con lo suyo
        static void Cambiar(string app, string que, bool si)
        {
            for (int i = 0; ; i++)
            {
                try
                {
                    var c = Preparar(app, que, si);
                    if (c == null) return;
                    if (Guardar(c)) { Log.Info("Cambiado " + c.Ruta + "."); return; }
                    if (i == 4) throw new IOException(c.Ruta + " está cambiando todo el rato.");
                }
                catch (IOException) { if (i == 4) throw; }
                System.Threading.Thread.Sleep(150);
            }
        }

        // Lo que habría que escribir; null si ya está bien. Si el archivo no se entiende, salta la excepción y no se toca.
        static Cambio Preparar(string app, string que, bool si)
        {
            string ruta = Ajustes(app);
            var raro = new InvalidDataException("Los ajustes de " + Nombre(app) + " (" + Path.GetFileName(ruta) + ") no se entienden y no se han tocado.");
            var c = new Cambio { Ruta = ruta, Habia = File.Exists(ruta) };
            c.Antes = c.Habia ? File.ReadAllText(ruta) : "";
            bool vacio = c.Antes.Trim() == "";
            if (vacio && !si) return null;
            Dic d;
            try { d = vacio ? new Dic() : J.Parse(c.Antes); } catch (FormatException) { throw raro; }
            // De dos claves iguales, el lector solo guarda la última: se perdería la otra
            if (d == null || d.ContainsKey("hooks") && J.Obj(d, "hooks") == null || !vacio && ClavesEscritas(c.Antes) != Claves(d)) throw raro;
            string igual = J.Serialize(d);

            var hooks = J.Obj(d, "hooks") ?? new Dic();
            c.ConCopia = !hooks.Values.OfType<IList>().SelectMany(l => l.OfType<Dic>()).SelectMany(g => Json.Lista(g, "hooks")).Any(EsMio);
            foreach (var e in Eventos(app, que)) if (!CambiarEvento(hooks, e, si ? Gancho(app, que) : null)) throw raro;
            if (hooks.Count > 0) d["hooks"] = hooks; else d.Remove("hooks");
            string esperado = J.Serialize(d);
            if (esperado == igual) return null;

            string salto = c.Antes == "" || c.Antes.Contains("\r\n") ? "\r\n" : "\n";
            var s = new StringBuilder();
            Escribir(s, d, "\n");
            c.Texto = s.Append("\n").ToString().Replace("\n", salto);
            if (J.Serialize(J.Parse(c.Texto)) != esperado) throw raro;
            return c;
        }

        static int ClavesEscritas(string json) { return Regex.Matches(json, @"""(?:[^""\\]|\\.)*""(\s*:)?", RegexOptions.Singleline).Cast<Match>().Count(m => m.Groups[1].Success); }
        static int Claves(object o)
        {
            var d = o as Dic; var l = o as IEnumerable;
            return d != null ? d.Count + d.Values.Sum(v => Claves(v)) : l != null && !(o is string) ? l.Cast<object>().Sum(v => Claves(v)) : 0;
        }

        // false si entretanto lo ha cambiado otro. La copia de al lado es siempre la de antes de estar ValleTokens.
        static bool Guardar(Cambio c)
        {
            string nuevo = c.Ruta + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".nuevo";
            File.WriteAllText(nuevo, c.Texto, new UTF8Encoding(false));
            try
            {
                if (!c.Habia)
                {
                    try { File.Move(nuevo, c.Ruta); return true; }
                    catch (IOException) { if (File.Exists(c.Ruta)) return false; throw; }
                }
                // Mientras se compara y se sustituye, nadie más puede escribir en él
                using (var f = new FileStream(c.Ruta, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var r = new StreamReader(f, Encoding.UTF8))
                {
                    if (r.ReadToEnd() != c.Antes) return false;
                    File.Replace(nuevo, c.Ruta, c.ConCopia ? c.Ruta + ".antes-de-valletokens" : null);
                    return true;
                }
            }
            finally { if (File.Exists(nuevo)) File.Delete(nuevo); }
        }

        // hook: el que debe quedar, o null para quitarlo. false si el evento no tiene la forma esperada.
        static bool CambiarEvento(Dic hooks, string evento, Dic hook)
        {
            object lista;
            var grupos = new List<object>();
            if (hooks.TryGetValue(evento, out lista))
            {
                if (!(lista is IList)) return false;
                grupos.AddRange(((IList)lista).Cast<object>());
            }

            bool puesto = hook == null, tocado = false;
            foreach (var g in grupos.OfType<Dic>().ToArray())
            {
                var suyos = Json.Ver(g, "hooks") as IList;
                if (suyos == null || !suyos.Cast<object>().Any(EsMio)) continue;
                tocado = true;
                var quedan = new List<object>();
                foreach (var h in suyos)
                {
                    if (!EsMio(h)) { quedan.Add(h); continue; }
                    if (puesto) continue;
                    quedan.Add(Json.Llano(h) == Json.Llano(hook) ? h : hook);   // en su mismo sitio: Codex recuerda la confianza por la posición
                    puesto = true;
                }
                if (quedan.Count == 0) grupos.Remove(g);
                else g["hooks"] = quedan.ToArray();
            }
            if (!puesto) { grupos.Add(new Dic { { "hooks", new object[] { hook } } }); tocado = true; }
            if (!tocado) return true;
            if (grupos.Count > 0) hooks[evento] = grupos.ToArray(); else hooks.Remove(evento);
            return true;
        }

        // JSON con sangría de dos espacios, como lo escriben Claude Code y Codex (JavaScriptSerializer lo deja en una línea)
        static void Escribir(StringBuilder s, object o, string salto)
        {
            var d = o as Dic;
            var l = o as IEnumerable;
            string dentro = salto + "  ";
            if (o == null) s.Append("null");
            else if (o is bool) s.Append((bool)o ? "true" : "false");
            else if (o is string) Cadena(s, (string)o);
            else if (d != null)
            {
                int i = 0;
                s.Append("{");
                foreach (var p in d)
                {
                    s.Append(i++ > 0 ? "," : "").Append(dentro);
                    Cadena(s, p.Key);
                    s.Append(": ");
                    Escribir(s, p.Value, dentro);
                }
                s.Append(i > 0 ? salto : "").Append("}");
            }
            else if (l != null)
            {
                int i = 0;
                s.Append("[");
                foreach (var x in l)
                {
                    s.Append(i++ > 0 ? "," : "").Append(dentro);
                    Escribir(s, x, dentro);
                }
                s.Append(i > 0 ? salto : "").Append("]");
            }
            else if (o is double) s.Append(((double)o).ToString("R", CultureInfo.InvariantCulture));
            else if (o is int || o is long || o is decimal) s.Append(Convert.ToString(o, CultureInfo.InvariantCulture));
            else throw new InvalidDataException("Valor inesperado en los ajustes: " + o.GetType().Name);
        }

        static void Cadena(StringBuilder s, string t)
        {
            s.Append('"');
            foreach (char c in t)
            {
                if (c == '"' || c == '\\') s.Append('\\').Append(c);
                else if (c == '\n') s.Append("\\n");
                else if (c == '\r') s.Append("\\r");
                else if (c == '\t') s.Append("\\t");
                else if (c < ' ' || c == '\u2028' || c == '\u2029') s.Append("\\u").Append(((int)c).ToString("x4"));
                else s.Append(c);
            }
            s.Append('"');
        }
    }
}
