using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Dic = System.Collections.Generic.Dictionary<string, object>;

namespace ValleTokens
{
    // Reinicios extra: los que OpenAI o Anthropic hacen a todo el mundo fuera de la hora normal de cada uno.
    // Los recoge de lo que publican sus equipos The Reset Index (theresetcompany.ai), que ofrece los datos gratis si se
    // le cita con un enlace. No sabe nada de la cuenta del usuario, y a la petición no se le añade ningún dato suyo.
    class Reinicio
    {
        public string App, Estado, Enlace;       // Estado: announced, overdue, estimate, none
        public DateTime? Proximo, Desde, Hasta;  // Proximo: lo más tarde que lo han prometido. Desde y Hasta: solo una suposición
        public DateTime? Ultimo;
        public bool UltimoSinHora, Guardado;     // Guardado: no se aplica solo, hay que activarlo antes de que caduque
        public string UltimoEnlace;

        public string Nombre { get { return App == "codex" ? "Codex" : "Claude"; } }
        public bool Anunciado { get { return Estado == "announced" && (!Proximo.HasValue || Proximo.Value > DateTime.Now); } }
        public bool Tarde { get { return Estado == "overdue" || Estado == "announced" && !Anunciado; } }
        public bool Supuesto { get { return Estado == "estimate" && Desde.HasValue && Hasta.HasValue && Hasta.Value > DateTime.Now; } }
    }

    static class Reinicios
    {
        public const string Web = "https://theresetcompany.ai", Credito = "Datos de The Reset Index";
        // Para probar con un servidor falso
        static readonly string Datos = Environment.GetEnvironmentVariable("VALLETOKENS_REINICIOS") ?? Web + "/api/v1/resets.json";
        static readonly string[] Apps = { "claude", "codex" };

        static string etag;
        static bool ocupado;
        static DateTime proxima = DateTime.MinValue;

        public static bool Activo { get { return Settings.GetBool("resets", false); } }

        public static void Activar(bool si)
        {
            Settings.SetBool("resets", si);
            Settings.Save();
            etag = null; proxima = DateTime.MinValue;
            if (!si) foreach (var a in Apps) Terminadas.QuitarReinicio(a);
        }

        // Pregunta si ya toca, en otro hilo. «listo» se llama desde ese hilo, y solo si hay datos nuevos.
        public static void Consultar(Action<Dictionary<string, Reinicio>> listo)
        {
            if (!Activo || ocupado || DateTime.UtcNow < proxima) return;
            ocupado = true;
            var th = new Thread(() =>
            {
                int espera = 900;
                try
                {
                    string cuerpo = Pedir(ref espera);
                    if (cuerpo != null) listo(Leer(cuerpo, ref espera));
                }
                catch (Exception ex) { etag = null; Log.Error("Consultar los reinicios extra", ex); }
                // la web dice cada cuánto preguntar; nunca más de una vez por minuto
                proxima = DateTime.UtcNow.AddSeconds(Math.Max(60, Math.Min(3600, espera)));
                ocupado = false;
            });
            th.IsBackground = true;
            th.Start();
        }

        // null si no ha cambiado nada desde la última vez
        static string Pedir(ref int espera)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var r = (HttpWebRequest)WebRequest.Create(Datos);
            r.UserAgent = Http.UserAgent; r.Accept = "application/json"; r.Timeout = r.ReadWriteTimeout = 20000;
            r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (etag != null) r.Headers[HttpRequestHeader.IfNoneMatch] = etag;
            try
            {
                using (var resp = (HttpWebResponse)r.GetResponse())
                using (var s = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string t = s.ReadToEnd();
                    etag = resp.Headers[HttpResponseHeader.ETag];
                    return t;
                }
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp == null) throw;
                using (resp)
                {
                    if (resp.StatusCode == HttpStatusCode.NotModified) { espera = ultimaEspera; return null; }
                    int seg;
                    if (int.TryParse(resp.Headers["Retry-After"], out seg)) espera = seg;
                }
                throw;
            }
        }

        static int ultimaEspera = 900;

        static Dictionary<string, Reinicio> Leer(string json, ref int espera)
        {
            var d = J.Parse(json);
            double? n = J.Num(d, "check_again_after");
            if (n.HasValue) ultimaEspera = espera = (int)Math.Max(0, Math.Min(86400, n.Value));
            var todo = new Dictionary<string, Reinicio>();
            foreach (var app in Apps)
            {
                var a = J.Obj(d, app);
                if (a == null) continue;
                Dic sup = J.Obj(a, "estimate"), ult = J.Obj(a, "last");
                var r = new Reinicio
                {
                    App = app, Estado = J.Str(a, "status"), Proximo = J.Date(a, "next"), Enlace = SoloWeb(J.Str(a, "next_source")),
                    Desde = J.Date(sup, "from"), Hasta = J.Date(sup, "to"), Ultimo = J.Date(ult, "at"),
                    Guardado = J.Str(ult, "type") == "banked", UltimoEnlace = SoloWeb(J.Str(ult, "source"))
                };
                DateTime dia;
                if (!r.Ultimo.HasValue && DateTime.TryParseExact(J.Str(ult, "day"), "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out dia)) { r.Ultimo = dia; r.UltimoSinHora = true; }
                todo[app] = r;
            }
            return todo;
        }

        // Los enlaces vienen de fuera: solo páginas web, nunca otra cosa que Windows pudiera abrir
        public static string SoloWeb(string s)
        {
            Uri u;
            return Uri.TryCreate(s, UriKind.Absolute, out u) && u.Scheme == Uri.UriSchemeHttps ? u.AbsoluteUri : "";
        }

        // Aviso fijo la primera vez que se ve un anuncio o un reinicio. Lo que ya había al activarlo no se avisa.
        // Devuelve true si algún límite acaba de reiniciarse.
        public static bool Avisar(Dictionary<string, Reinicio> todo)
        {
            bool hecho = false, cambia = false;
            foreach (var r in todo.Values)
            {
                string kHecho = "resets." + r.App + ".last", kAnuncio = "resets." + r.App + ".next";
                string antes = Settings.Get(kHecho, null), ahora = r.Ultimo.HasValue ? r.Ultimo.Value.ToString(r.UltimoSinHora ? "yyyy-MM-dd" : "yyyy-MM-ddTHH:mm") : "";
                string anuncio = r.Anunciado ? (r.Proximo.HasValue ? r.Proximo.Value.ToString("yyyy-MM-ddTHH:mm") : "sin hora") + " " + r.Enlace : "";
                bool nuevo = antes != null && ahora != "" && Posterior(ahora, antes) && (DateTime.Now - r.Ultimo.Value).TotalHours < (r.UltimoSinHora ? 48 : 24);
                if (ahora != "" && ahora != antes || antes == null) { Settings.Set(kHecho, ahora); cambia = true; }
                if (nuevo)
                {
                    hecho = true;
                    Terminadas.AvisarReinicio(r.App, r.Guardado ? r.Nombre + " te regala un reinicio" : r.Nombre + " ha reiniciado los límites",
                        (r.Guardado ? "No se aplica solo. Si tu plan lo incluye, actívalo en los ajustes de uso antes de que caduque." : "Es un reinicio extra, para todos. Puede tardar unos minutos en llegarte.") + " " + Credito + ".", r.UltimoEnlace);
                }
                if (anuncio != Settings.Get(kAnuncio, ""))
                {
                    Settings.Set(kAnuncio, anuncio); cambia = true;
                    if (anuncio != "" && !nuevo) Terminadas.AvisarReinicio(r.App, r.Nombre + " va a reiniciar los límites", (r.Proximo.HasValue ? "Lo han anunciado para " + Look.Before(r.Proximo.Value) + "." : "Lo han anunciado, pero no han dicho la hora.") + " " + Credito + ".", r.Enlace);
                }
            }
            if (cambia) Settings.Save();
            return hecho;
        }

        // Si corrigen la hora de uno ya avisado, no es otro reinicio
        static bool Posterior(string ahora, string antes)
        {
            if (antes == "") return true;
            if (ahora.Substring(0, 10) == antes.Substring(0, 10) && (ahora.Length == 10 || antes.Length == 10)) return false;
            return DateTime.Parse(ahora) > DateTime.Parse(antes).AddHours(3);
        }
    }
}
