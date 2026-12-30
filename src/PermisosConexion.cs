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
    // Solo toca sus entradas: lo demás queda igual, y antes de cada cambio se guarda una copia al lado.
    static class Conexion
    {
        const string Permiso = "PermissionRequest", Fin = "Stop", FinConError = "StopFailure";   // el último, solo en Claude
        const int UnDia = 86400;    // lo que Claude y Codex esperan la respuesta antes de preguntar ellos

        public static string Exe { get { return System.Windows.Forms.Application.ExecutablePath; } }
        static string AjustesClaude { get { return Path.Combine(ClaudeSource.ConfigDir, "settings.json"); } }
        static string AjustesCodex { get { return Path.Combine(CodexSource.Dir, "hooks.json"); } }

        static Dic HookClaude(string orden, int espera)
        {
            return new Dic { { "type", "command" }, { "command", Exe }, { "args", new object[] { orden, "claude" } }, { "timeout", espera } };
        }

        static Dic HookCodex(string orden, int espera)
        {
            // Codex en Windows pasa la orden por PowerShell: una ruta con espacios entre comillas dobles no se ejecuta
            string exe = Regex.IsMatch(Exe, @"^[\w:\\.\-]+$") ? Exe : "& '" + Exe.Replace("'", "''") + "'";
            return new Dic { { "type", "command" }, { "command", exe + " " + orden + " codex" }, { "timeout", espera } };
        }

        public static bool ConPermisos { get { return Puesto("permisos", Permiso, Permisos.Orden, UnDia); } }
        public static bool ConTerminadas { get { return Puesto("terminadas", Fin, Terminadas.Orden, 10); } }

        static bool Puesto(string que, string evento, string orden, int espera)
        {
            try { return !Permisos.EnPausa(que) && (Tiene(AjustesClaude, evento, HookClaude(orden, espera)) || Tiene(AjustesCodex, evento, HookCodex(orden, espera))); }
            catch (Exception ex) { Log.Error("Mirar los hooks", ex); return false; }
        }

        // Deja puestos los que se piden y quita los demás. Devuelve si Codex tiene uno nuevo: hay que confiar en él en sus ajustes.
        public static bool Poner(bool permisos, bool terminadas)
        {
            bool claude = Directory.Exists(ClaudeSource.ConfigDir), codex = Directory.Exists(CodexSource.Dir);
            if ((permisos || terminadas) && !claude && !codex) throw new InvalidOperationException("No se ha encontrado ni Claude Code ni Codex en este equipo.");
            // al quitar, primero la pausa: aunque luego falle algo, deja de salir
            if (!permisos) Permisos.Pausar("permisos", true);
            if (!terminadas) Permisos.Pausar("terminadas", true);
            if (claude) Cambiar(AjustesClaude, new Dic {
                { Permiso, permisos ? HookClaude(Permisos.Orden, UnDia) : null },
                { Fin, terminadas ? HookClaude(Terminadas.Orden, 10) : null },
                { FinConError, terminadas ? HookClaude(Terminadas.Orden, 10) : null } });
            bool nuevo = codex && (permisos && !Tiene(AjustesCodex, Permiso, HookCodex(Permisos.Orden, UnDia)) ||
                terminadas && !Tiene(AjustesCodex, Fin, HookCodex(Terminadas.Orden, 10)));
            if (codex) Cambiar(AjustesCodex, new Dic {
                { Permiso, permisos ? HookCodex(Permisos.Orden, UnDia) : null },
                { Fin, terminadas ? HookCodex(Terminadas.Orden, 10) : null } });
            if (permisos) Permisos.Pausar("permisos", false);
            if (terminadas) Permisos.Pausar("terminadas", false);
            Log.Info("Burbujas: permisos " + (permisos ? "sí" : "no") + ", sesiones terminadas " + (terminadas ? "sí" : "no") + ".");
            return nuevo;
        }

        static bool EsMio(Dic hook)
        {
            return Json.Texto(hook, "command").IndexOf("ValleTokens.exe", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool Tiene(string ruta, string evento, Dic hook)
        {
            if (!File.Exists(ruta)) return false;
            string buscado = J.Serialize(hook);
            return Json.Lista(J.Obj(J.Parse(File.ReadAllText(ruta)), "hooks"), evento)
                .SelectMany(g => Json.Lista(g, "hooks")).Any(h => J.Serialize(h) == buscado);
        }

        // De cada evento, el hook que debe quedar; null para quitarlo. Si el archivo no se entiende, salta la excepción y no se toca.
        static bool Cambiar(string ruta, Dic eventos)
        {
            string antes = File.Exists(ruta) ? File.ReadAllText(ruta) : "";
            if (antes.Trim() == "" && eventos.Values.All(h => h == null)) return false;
            var d = antes.Trim() == "" ? new Dic() : J.Parse(antes);
            if (d == null || d.ContainsKey("hooks") && J.Obj(d, "hooks") == null)
                throw new InvalidDataException(ruta + " no tiene el formato esperado.");
            string igual = J.Serialize(d);

            var hooks = J.Obj(d, "hooks") ?? new Dic();
            foreach (var e in eventos) CambiarEvento(ruta, hooks, e.Key, (Dic)e.Value);
            if (hooks.Count > 0) d["hooks"] = hooks; else d.Remove("hooks");
            string esperado = J.Serialize(d);
            if (esperado == igual) return false;

            string salto = antes == "" || antes.Contains("\r\n") ? "\r\n" : "\n";
            var s = new StringBuilder();
            Escribir(s, d, "\n");
            string texto = s.Append("\n").ToString().Replace("\n", salto);
            if (J.Serialize(J.Parse(texto)) != esperado) throw new InvalidDataException("No se ha podido escribir bien " + ruta + ".");

            string nuevo = ruta + ".nuevo";
            File.WriteAllText(nuevo, texto, new UTF8Encoding(false));
            if (File.Exists(ruta)) File.Replace(nuevo, ruta, ruta + ".antes-de-valletokens");
            else File.Move(nuevo, ruta);
            Log.Info("Cambiado " + ruta + ".");
            return true;
        }

        static void CambiarEvento(string ruta, Dic hooks, string evento, Dic hook)
        {
            object lista;
            var grupos = new List<object>();
            if (hooks.TryGetValue(evento, out lista))
            {
                if (!(lista is IList)) throw new InvalidDataException(ruta + " no tiene el formato esperado.");
                grupos.AddRange(((IList)lista).Cast<object>());
            }

            bool puesto = hook == null, tocado = false;
            foreach (var g in grupos.OfType<Dic>().ToArray())
            {
                var suyos = Json.Lista(g, "hooks").ToArray();
                if (!suyos.Any(EsMio)) continue;
                tocado = true;
                var quedan = new List<object>();
                foreach (var h in suyos)
                {
                    if (!EsMio(h)) { quedan.Add(h); continue; }
                    if (puesto) continue;
                    quedan.Add(hook);   // en su mismo sitio: Codex recuerda la confianza por la posición
                    puesto = true;
                }
                if (quedan.Count == 0) grupos.Remove(g);
                else g["hooks"] = quedan.ToArray();
            }
            if (!puesto) { grupos.Add(new Dic { { "hooks", new object[] { hook } } }); tocado = true; }
            if (!tocado) return;
            if (grupos.Count > 0) hooks[evento] = grupos.ToArray(); else hooks.Remove(evento);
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
