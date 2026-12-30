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
        readonly string herramienta, entrada;
        string exacta, parecida;            // el identificador de la petición; el hook no lo dice

        public Seguimiento(Dic d)
        {
            herramienta = Json.Texto(d, "tool_name");
            entrada = Llano(Json.Ver(d, "tool_input"));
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
            string mia = exacta ?? parecida;
            return mia != null && cerradas.Contains(mia);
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
                    if (Llano(Json.Ver(x, "input")) == entrada) exacta = Json.Texto(x, "id"); else parecida = Json.Texto(x, "id");
                }
            }
        }

        // Lo cerrado antes de salir la burbuja es de otra petición, quizá igual que esta
        void Cerrar(string id, bool nueva)
        {
            if (nueva) { cerradas.Add(id); return; }
            if (exacta == id) exacta = null;
            if (parecida == id) parecida = null;
        }

        // Sin depender del orden de los campos
        static string Llano(object o)
        {
            var d = o as Dic;
            if (d != null) return "{" + string.Join(",", d.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + ":" + Llano(p.Value))) + "}";
            var l = o as IEnumerable;
            if (l != null && !(o is string)) return "[" + string.Join(",", l.Cast<object>().Select(Llano)) + "]";
            return J.Serialize(new Dic { { "v", o } });
        }
    }
}
