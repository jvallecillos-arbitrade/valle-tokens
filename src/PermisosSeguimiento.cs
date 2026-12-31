using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Dic = System.Collections.Generic.Dictionary<string, object>;

namespace ValleTokens
{
    // Claude pregunta a la vez en su ventana y, si se contesta allí, no avisa a la burbuja. Pero lo apunta en la
    // conversación: «call-started» en cuanto se aprueba y «tool_result» cuando acaba o se rechaza. Se mira ahí, solo lo nuevo.
    class Seguimiento
    {
        const int Atras = 2000000;          // al empezar, cuánto se lee hacia atrás para dar con la petición

        class Lectura { public string Ruta; public long Pos, Corte; }
        readonly List<Lectura> lecturas = new List<Lectura>();
        readonly HashSet<string> cerradas = new HashSet<string>();
        readonly string herramienta;
        readonly Dic entrada;
        // El hook no dice qué llamada es la suya: puede ser cualquiera con los mismos datos. Si hay varias, hasta que se
        // contesten todas; si no hay ninguna, la burbuja se queda.
        readonly HashSet<string> exactas = new HashSet<string>(), parecidas = new HashSet<string>();
        bool contestada;

        public Seguimiento(Dic d)
        {
            herramienta = Json.Texto(d, "tool_name");
            entrada = J.Obj(d, "tool_input") ?? new Dic();
            string ruta = Json.Texto(d, "transcript_path"), agente = Json.Texto(d, "agent_id");
            if (ruta == "") return;
            Seguir(ruta);
            if (agente != "") Seguir(Path.Combine(Path.GetDirectoryName(ruta), Path.GetFileNameWithoutExtension(ruta), "subagents", "agent-" + agente + ".jsonl"));
        }

        void Seguir(string ruta)
        {
            long n = File.Exists(ruta) ? new FileInfo(ruta).Length : 0;
            lecturas.Add(new Lectura { Ruta = ruta, Corte = n, Pos = Math.Max(0, n - Atras) });
        }

        public bool Contestada()
        {
            try { foreach (var l in lecturas) Leer(l); }
            catch (Exception) { return false; }     // si no se puede leer, la burbuja se queda
            return contestada;
        }

        void Leer(Lectura l)
        {
            if (!File.Exists(l.Ruta)) return;
            using (var f = new FileStream(l.Ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (f.Length <= l.Pos) return;
                f.Seek(l.Pos, SeekOrigin.Begin);
                var b = new byte[f.Length - l.Pos];
                int n = 0, k;
                while (n < b.Length && (k = f.Read(b, n, b.Length - n)) > 0) n += k;
                int desde = 0;
                for (int i = 0; i < n; i++)
                {
                    if (b[i] != 10) continue;       // solo líneas acabadas
                    Linea(Encoding.UTF8.GetString(b, desde, i - desde), l.Pos + desde >= l.Corte);
                    desde = i + 1;
                    var mias = exactas.Count > 0 ? exactas : parecidas;
                    contestada |= mias.Count > 0 && mias.All(cerradas.Contains);
                }
                l.Pos += desde;
            }
        }

        void Linea(string s, bool nueva)
        {
            bool empieza = s.Contains("\"call-started\"");
            if (!empieza && !s.Contains("\"tool_result\"") && !(s.Contains("\"tool_use\"") && s.Contains(herramienta))) return;
            Dic o;
            try { o = J.Parse(s); } catch (Exception) { return; }
            if (Json.Texto(o, "type") == "call-started") { Cerrar(Json.Texto(o, "toolUseId"), nueva); return; }
            foreach (var x in Json.Lista(J.Obj(o, "message"), "content"))
            {
                string tipo = Json.Texto(x, "type");
                if (tipo == "tool_result") Cerrar(Json.Texto(x, "tool_use_id"), nueva);
                else if (tipo == "tool_use" && Json.Texto(x, "name") == herramienta)
                {
                    var suya = J.Obj(x, "input");
                    if (Json.Llano(suya) == Json.Llano(entrada)) exactas.Add(Json.Texto(x, "id"));
                    else if (Parecida(suya)) parecidas.Add(Json.Texto(x, "id"));
                }
            }
        }

        // Lo cerrado antes de salir la burbuja es de otra petición, quizá igual que esta
        void Cerrar(string id, bool nueva)
        {
            if (nueva) { cerradas.Add(id); return; }
            exactas.Remove(id); parecidas.Remove(id);
        }

        // Claude puede añadir algún dato vacío al preguntar o completar una ruta. En lo demás tienen que ser iguales.
        bool Parecida(Dic suya)
        {
            if (herramienta == "ExitPlanMode" || herramienta == "AskUserQuestion") return true;     // solo puede haber una a la vez
            if (suya == null) return false;
            var comunes = suya.Keys.Where(entrada.ContainsKey).ToList();
            return comunes.Count > 0 && suya.Concat(entrada).All(p => comunes.Contains(p.Key) || Vacio(p.Value)) && comunes.All(k => Json.Llano(suya[k]) == Json.Llano(entrada[k]) || k.EndsWith("_path") && MismaRuta(suya[k] as string, entrada[k] as string));
        }
        static bool Vacio(object v) { return v == null || v is bool && !(bool)v || v is IEnumerable && !((IEnumerable)v).Cast<object>().Any(); }
        static bool MismaRuta(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            a = a.Replace('\\', '/'); b = b.Replace('\\', '/');
            return a.EndsWith("/" + b, StringComparison.OrdinalIgnoreCase) || b.EndsWith("/" + a, StringComparison.OrdinalIgnoreCase) || a.Equals(b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
