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
    // Pone y quita el hook «PermissionRequest» en los ajustes de Claude Code (settings.json) y de Codex (hooks.json).
    // Solo toca la entrada de ValleTokens: lo demás queda igual, y antes de cada cambio se guarda una copia al lado.
    static class Conexion
    {
        const string Evento = "PermissionRequest";
        const int UnDia = 86400;    // lo que Claude y Codex esperan la respuesta antes de preguntar ellos

        public static string Exe { get { return System.Windows.Forms.Application.ExecutablePath; } }
        static string AjustesClaude { get { return Path.Combine(ClaudeSource.ConfigDir, "settings.json"); } }
        static string AjustesCodex { get { return Path.Combine(CodexSource.Dir, "hooks.json"); } }

        static Dic HookClaude
        {
            get { return new Dic { { "type", "command" }, { "command", Exe }, { "args", new object[] { Permisos.Orden, "claude" } }, { "timeout", UnDia } }; }
        }

        static Dic HookCodex
        {
            get
            {
                // Codex en Windows pasa la orden por PowerShell: una ruta con espacios entre comillas dobles no se ejecuta
                string exe = Regex.IsMatch(Exe, @"^[\w:\\.\-]+$") ? Exe : "& '" + Exe.Replace("'", "''") + "'";
                return new Dic { { "type", "command" }, { "command", exe + " " + Permisos.Orden + " codex" }, { "timeout", UnDia } };
            }
        }

        public static bool Activa
        {
            get
            {
                try { return !Permisos.EnPausa && (Tiene(AjustesClaude, HookClaude) || Tiene(AjustesCodex, HookCodex)); }
                catch (Exception ex) { Log.Error("Mirar los hooks de permisos", ex); return false; }
            }
        }

        // Devuelve si ha cambiado el hook de Codex: entonces hay que confiar en él desde los ajustes de Codex.
        public static bool Conectar()
        {
            bool claude = Directory.Exists(ClaudeSource.ConfigDir), codex = Directory.Exists(CodexSource.Dir);
            if (!claude && !codex) throw new InvalidOperationException("No se ha encontrado ni Claude Code ni Codex en este equipo.");
            if (claude) Cambiar(AjustesClaude, HookClaude);
            bool cambiado = codex && Cambiar(AjustesCodex, HookCodex);
            Permisos.EnPausa = false;
            Log.Info("Burbuja de permisos activada.");
            return cambiado;
        }

        public static void Desconectar()
        {
            Permisos.EnPausa = true;
            Cambiar(AjustesClaude, null);
            Cambiar(AjustesCodex, null);
            Log.Info("Burbuja de permisos desactivada.");
        }

        static bool EsMio(Dic hook)
        {
            return Json.Texto(hook, "command").IndexOf("ValleTokens.exe", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool Tiene(string ruta, Dic hook)
        {
            if (!File.Exists(ruta)) return false;
            string buscado = J.Serialize(hook);
            return Json.Lista(J.Obj(J.Parse(File.ReadAllText(ruta)), "hooks"), Evento)
                .SelectMany(g => Json.Lista(g, "hooks")).Any(h => J.Serialize(h) == buscado);
        }

        // hook = null para quitarlo. Si el archivo no se entiende, salta la excepción y no se toca.
        static bool Cambiar(string ruta, Dic hook)
        {
            string antes = File.Exists(ruta) ? File.ReadAllText(ruta) : "";
            if (antes.Trim() == "" && hook == null) return false;
            var d = antes.Trim() == "" ? new Dic() : J.Parse(antes);
            if (d == null || d.ContainsKey("hooks") && J.Obj(d, "hooks") == null)
                throw new InvalidDataException(ruta + " no tiene el formato esperado.");
            string igual = J.Serialize(d);

            var hooks = J.Obj(d, "hooks") ?? new Dic();
            object lista;
            var grupos = new List<object>();
            if (hooks.TryGetValue(Evento, out lista))
            {
                if (!(lista is IList)) throw new InvalidDataException(ruta + " no tiene el formato esperado.");
                grupos.AddRange(((IList)lista).Cast<object>());
            }

            bool puesto = hook == null;
            foreach (var g in grupos.OfType<Dic>().ToArray())
            {
                var suyos = Json.Lista(g, "hooks").ToArray();
                if (!suyos.Any(EsMio)) continue;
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
            if (!puesto) grupos.Add(new Dic { { "hooks", new object[] { hook } } });

            if (grupos.Count > 0) hooks[Evento] = grupos.ToArray(); else hooks.Remove(Evento);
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
