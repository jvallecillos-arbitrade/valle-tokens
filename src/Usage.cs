using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ValleTokens
{
    // Un límite: «Sesión de 5 horas: 26 %, se reinicia a las 23:20»
    class Limit
    {
        public string Label, Short;
        public double Percent;
        public DateTime? Resets;
    }

    // Lo que se sabe de un servicio (Claude o Codex)
    class ServiceState
    {
        public string Name, Plan, UsageUrl;
        public List<Limit> Limits = new List<Limit>();
        public DateTime Updated = DateTime.MinValue;   // cuándo son los datos que se ven
        public string Error;                            // por qué no hay datos (o no son de ahora)
        public string ActionLabel;                      // botón para arreglarlo
        public Action Action;
        public bool NeedsLogin;
        public string Source;                           // de dónde salen (para el registro)

        public double Max
        {
            get
            {
                double m = -1;
                foreach (var l in Limits) if (l.Percent > m) m = l.Percent;
                return m;
            }
        }
    }

    static class J
    {
        public static Dictionary<string, object> Parse(string json)
        {
            var s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            try { return s.DeserializeObject(json) as Dictionary<string, object>; }
            catch (Exception ex)
            {
                // El mensaje de Windows lleva dentro el texto entero, que puede ser una orden, unos ajustes o una sesión, y
                // los errores acaban en el registro: solo se dice en qué posición falla
                var m = Regex.Match(ex.Message, @"^[^{\[""]{0,200}?\((\d{1,9})\):");
                throw new FormatException("no se entiende el JSON" + (m.Success ? " (posición " + m.Groups[1].Value + ")" : ""));
            }
        }

        public static string Serialize(object o)
        {
            var s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            return s.Serialize(o);
        }

        public static Dictionary<string, object> Obj(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null;
        }

        public static string Str(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
        }

        public static double? Num(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null || v is string && (string)v == "") return null;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }
            catch { return null; }
        }

        public static bool Bool(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v is bool && (bool)v;
        }

        // fecha ISO 8601 o segundos Unix, en hora local
        public static DateTime? Date(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return null;
            var s = v as string;
            if (s != null)
            {
                DateTimeOffset t;
                if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out t)) return t.LocalDateTime;
                return null;
            }
            double? n = Num(d, k);
            if (n == null || n.Value <= 0) return null;
            return Unix(n.Value);
        }

        public static DateTime Unix(double seconds)
        {
            if (seconds > 1e11) seconds /= 1000; // milisegundos
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds).ToLocalTime();
        }

        public static string Cap(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return char.ToUpper(s[0], CultureInfo.InvariantCulture) + s.Substring(1);
        }
    }

    static class Http
    {
        public static readonly string UserAgent = "ValleTokens/" + Log.Version;

        public static string Send(string method, string url, IDictionary<string, string> headers, string body, out int status)
        {
            // .NET Framework 4 no activa TLS 1.2 por defecto
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.Method = method;
            r.UserAgent = UserAgent;
            r.Accept = "application/json";
            r.Timeout = 20000;
            r.ReadWriteTimeout = 20000;
            r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (headers != null)
                foreach (var h in headers)
                {
                    if (h.Key == "User-Agent") r.UserAgent = h.Value;
                    else r.Headers[h.Key] = h.Value;
                }
            if (body != null)
            {
                var b = Encoding.UTF8.GetBytes(body);
                r.ContentType = "application/json";
                r.ContentLength = b.Length;
                using (var s = r.GetRequestStream()) s.Write(b, 0, b.Length);
            }
            try
            {
                using (var resp = (HttpWebResponse)r.GetResponse())
                {
                    status = (int)resp.StatusCode;
                    return Read(resp);
                }
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp == null) throw;
                using (resp)
                {
                    status = (int)resp.StatusCode;
                    RetryAfter = resp.Headers["Retry-After"];
                    return Read(resp);
                }
            }
        }

        [ThreadStatic] public static string RetryAfter;

        static string Read(HttpWebResponse resp)
        {
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
        }
    }

    // ---------------------------------------------------------------- Claude

    // Claude: la sesión de Claude Code de terminal (%USERPROFILE%\.claude\.credentials.json) y el mismo
    // punto de consulta que usa Claude Code para /usage. No es una API documentada.
    static class ClaudeSource
    {
        const string UsageUrl = "https://api.anthropic.com/api/oauth/usage";
        const string ClientId = "9d1c250a-e61b-44d9-88ed-5944d1962f5e"; // el de Claude Code
        static readonly string[] TokenUrls = { "https://platform.claude.com/v1/oauth/token", "https://console.anthropic.com/v1/oauth/token" };

        static string Home { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }

        public static string ConfigDir
        {
            get
            {
                string d = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
                return !string.IsNullOrEmpty(d) ? d : Path.Combine(Home, ".claude");
            }
        }

        public static string CredentialsFile { get { return Path.Combine(ConfigDir, ".credentials.json"); } }

        // si Claude responde 429, se espera antes de volver a preguntar
        static DateTime backoffUntil = DateTime.MinValue;
        static int backoffMinutes;

        public static ServiceState Fetch()
        {
            var st = new ServiceState { Name = "Claude", UsageUrl = "https://claude.ai/settings/usage" };
            string file = CredentialsFile;
            Dictionary<string, object> o = null;
            try
            {
                if (File.Exists(file)) o = J.Obj(J.Parse(File.ReadAllText(file)), "claudeAiOauth");
            }
            catch (Exception ex) { Log.Error("Leer la sesión de Claude Code", ex); }

            if (o == null || J.Str(o, "accessToken") == "")
            {
                NotConnected(st, false);
                return st;
            }
            st.Plan = PlanName(J.Str(o, "subscriptionType"));

            if (DateTime.Now < backoffUntil)
            {
                st.Error = "Claude pide esperar un poco entre consultas. Se reintentará a las " + backoffUntil.ToString("H:mm") + ".";
                return st;
            }

            if (Expired(o) && !Refresh(file, ref o))
            {
                NotConnected(st, true);
                return st;
            }
            int status;
            string body = Get(J.Str(o, "accessToken"), out status);
            if (status == 401 && Refresh(file, ref o)) body = Get(J.Str(o, "accessToken"), out status);

            if (status == 200)
            {
                backoffMinutes = 0;
                Parse(J.Parse(body), st);
                st.Updated = DateTime.Now;
                st.Source = "api";
                return st;
            }
            Log.Warn("Uso de Claude: HTTP " + status);
            if (status == 401) { NotConnected(st, true); return st; }
            if (status == 403)
            {
                st.Error = "Esta sesión de Claude Code no deja leer el uso. Vuelve a iniciar sesión con tu cuenta de Claude (no con una clave de API ni un token largo).";
                SetLoginAction(st);
                return st;
            }
            if (status == 429)
            {
                backoffMinutes = Math.Min(30, backoffMinutes == 0 ? 5 : backoffMinutes * 2);
                int ra;
                if (int.TryParse(Http.RetryAfter, out ra) && ra / 60 > backoffMinutes) backoffMinutes = Math.Min(60, ra / 60 + 1);
                backoffUntil = DateTime.Now.AddMinutes(backoffMinutes);
                st.Error = "Claude pide esperar un poco entre consultas. Se reintentará a las " + backoffUntil.ToString("H:mm") + ".";
                return st;
            }
            st.Error = "Claude no responde bien ahora mismo. Se reintentará.";
            return st;
        }

        static string Get(string token, out int status)
        {
            var h = new Dictionary<string, string>();
            h["Authorization"] = "Bearer " + token;
            h["anthropic-beta"] = "oauth-2025-04-20";
            return Http.Send("GET", UsageUrl, h, null, out status);
        }

        static bool Expired(Dictionary<string, object> o)
        {
            double? exp = J.Num(o, "expiresAt");
            return exp != null && exp.Value > 0 && J.Unix(exp.Value) < DateTime.Now.AddMinutes(1);
        }

        // Renueva el acceso con el token de renovación, como hace Claude Code, y lo deja escrito en el mismo
        // archivo para que Claude Code siga funcionando (el token de renovación solo vale una vez).
        static bool Refresh(string file, ref Dictionary<string, object> o)
        {
            // quizá Claude Code ya lo ha renovado
            try
            {
                var fresh = J.Obj(J.Parse(File.ReadAllText(file)), "claudeAiOauth");
                if (fresh != null && J.Str(fresh, "accessToken") != J.Str(o, "accessToken") && !Expired(fresh)) { o = fresh; return true; }
            }
            catch { }

            string rt = J.Str(o, "refreshToken");
            if (rt == "") return false;
            var req = new Dictionary<string, object>();
            req["grant_type"] = "refresh_token";
            req["refresh_token"] = rt;
            req["client_id"] = ClientId;
            object scopes;
            if (o.TryGetValue("scopes", out scopes) && scopes is IEnumerable && !(scopes is string))
                req["scope"] = string.Join(" ", ((IEnumerable)scopes).Cast<object>().Select(x => Convert.ToString(x)));
            string body = J.Serialize(req);
            foreach (string url in TokenUrls)
            {
                int status;
                string resp;
                try { resp = Http.Send("POST", url, null, body, out status); }
                catch (Exception ex) { Log.Warn("Renovar la sesión de Claude (" + new Uri(url).Host + "): " + ex.Message); continue; }
                if (status != 200)
                {
                    Log.Warn("Renovar la sesión de Claude (" + new Uri(url).Host + "): HTTP " + status);
                    continue;
                }
                var d = J.Parse(resp);
                string at = J.Str(d, "access_token");
                if (at == "") continue;
                string nrt = J.Str(d, "refresh_token");
                if (nrt == "") nrt = rt;
                double expiresIn = J.Num(d, "expires_in") ?? 3600;
                long expiresAt = (long)((DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds + expiresIn * 1000);
                var queda = Save(file, rt, J.Str(o, "accessToken"), at, nrt, expiresAt);
                if (queda == null) return false;
                o = queda;
                return J.Str(o, "accessToken") != "" && !Expired(o);
            }
            return false;
        }

        // Guarda lo renovado, si la sesión del archivo sigue siendo la que lo pidió: entretanto se puede haber entrado con otra
        // cuenta o salido. Devuelve la que queda en el archivo; null si no se ha podido guardar.
        static Dictionary<string, object> Save(string file, string antes, string accesoAntes, string at, string rt, long expiresAt)
        {
            for (int i = 0; ; i++)
            {
                try
                {
                    byte[] leido = Archivo.Leer(file);
                    var root = J.Parse(new StreamReader(new MemoryStream(leido), Encoding.UTF8).ReadToEnd());
                    var o = J.Obj(root, "claudeAiOauth");
                    // con la misma sesión, también puede haberla renovado otro y que su acceso dure más
                    if (o == null || J.Str(o, "refreshToken") != antes ||
                        rt == antes && J.Str(o, "accessToken") != accesoAntes && (J.Num(o, "expiresAt") ?? 0) >= expiresAt)
                    {
                        Log.Info("La sesión de Claude ha cambiado mientras se renovaba: se deja la nueva.");
                        return o ?? new Dictionary<string, object>();
                    }
                    o["accessToken"] = at;
                    o["refreshToken"] = rt;
                    o["expiresAt"] = expiresAt;
                    // si otro la ha cambiado en ese instante, queda la suya y se vuelve a mirar
                    if (!Archivo.Cambiar(file, leido, new UTF8Encoding(false).GetBytes(J.Serialize(root)))) { if (i < 10) continue; return null; }
                    Log.Info("Sesión de Claude renovada.");
                    return o;
                }
                catch (Exception ex)
                {
                    // En uso un momento: el acceso anterior ya no vale, así que merece la pena insistir
                    if ((ex is IOException && !(ex is FileNotFoundException) || ex is FormatException) && i < 10) { System.Threading.Thread.Sleep(200); continue; }
                    Log.Error("Guardar la sesión renovada de Claude Code", ex);
                    return null;
                }
            }
        }

        static void NotConnected(ServiceState st, bool expired)
        {
            st.NeedsLogin = true;
            st.Error = expired
                ? "La sesión de Claude Code ha caducado. Inicia sesión otra vez y ValleTokens volverá a leer tu uso."
                : FindCli() != null
                    ? "Para leer tu uso, inicia sesión una vez en Claude Code de terminal con tu cuenta de Claude."
                    : "Para leer tu uso hace falta Claude Code de terminal con la sesión iniciada.";
            SetLoginAction(st);
            DesktopHistory.Fill(st);
        }

        static void SetLoginAction(ServiceState st)
        {
            if (FindCli() != null) { st.ActionLabel = "Iniciar sesión en Claude Code"; st.Action = StartLogin; }
            else { st.ActionLabel = "Cómo instalar Claude Code"; st.Action = () => Open("https://docs.claude.com/en/docs/claude-code/setup"); }
        }

        static void Open(string url)
        {
            try { Win.Lanzar(new ProcessStartInfo(url)); } catch (Exception ex) { Log.Error("Abrir " + url, ex); }
        }

        // abre una consola con «claude auth login»; la sesión se guarda en .credentials.json
        public static void StartLogin()
        {
            string cli = FindCli();
            if (cli == null) { Open("https://docs.claude.com/en/docs/claude-code/setup"); return; }
            try
            {
                string args = "/k title Iniciar sesion en Claude Code & echo. & echo  Elige tu cuenta de Claude (suscripcion) y sigue los pasos del navegador. & echo  Cuando termine, cierra esta ventana. & echo. & \"" + cli + "\" auth login";
                var psi = new ProcessStartInfo("cmd.exe", args);
                psi.UseShellExecute = true;
                Win.Lanzar(psi);
                Log.Info("Se abre el inicio de sesión de Claude Code con " + cli + ".");
            }
            catch (Exception ex) { Log.Error("Abrir el inicio de sesión de Claude Code", ex); }
        }

        // la Claude Code más nueva del equipo: la de la app de escritorio, la de ~/.local/bin o la del PATH
        public static string FindCli()
        {
            var found = new List<string>();
            try
            {
                string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Claude-Data");
                if (Directory.Exists(data))
                    foreach (var d in Directory.GetDirectories(data))
                    {
                        string cc = Path.Combine(d, "claude-code");
                        if (Directory.Exists(cc))
                            found.AddRange(Directory.GetFiles(cc, "claude.exe", SearchOption.AllDirectories));
                    }
            }
            catch { }
            string local = Path.Combine(Home, @".local\bin\claude.exe");
            if (File.Exists(local)) found.Add(local);
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    if (dir.Trim() == "") continue;
                    string p = Path.Combine(dir.Trim(), "claude.exe");
                    if (File.Exists(p)) found.Add(p);
                }
                catch { }
            }
            string best = null;
            Version bestV = null;
            foreach (var f in found)
            {
                Version v;
                try { var vi = FileVersionInfo.GetVersionInfo(f); v = new Version(vi.FileMajorPart, vi.FileMinorPart, vi.FileBuildPart); }
                catch { v = new Version(0, 0); }
                if (best == null || v > bestV) { best = f; bestV = v; }
            }
            return best;
        }

        static string PlanName(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            return "Plan " + J.Cap(s.Replace("_", " "));
        }

        // five_hour, seven_day, seven_day_opus, seven_day_<modelo>…, extra_usage
        internal static void Parse(Dictionary<string, object> d, ServiceState st)
        {
            var list = new List<KeyValuePair<int, Limit>>();
            if (d == null) return;
            foreach (var kv in d)
            {
                var o = kv.Value as Dictionary<string, object>;
                if (o == null) continue;
                if (kv.Key == "extra_usage")
                {
                    double? eu = J.Num(o, "utilization");
                    if (J.Bool(o, "is_enabled") && eu != null)
                        list.Add(new KeyValuePair<int, Limit>(90, new Limit { Label = "Uso extra este mes", Short = "extra", Percent = eu.Value }));
                    continue;
                }
                double? u = J.Num(o, "utilization");
                if (u == null) continue;
                int order;
                string label, shortLabel;
                if (!Label(kv.Key, out label, out shortLabel, out order)) continue;
                // los límites de un modelo concreto solo se enseñan si se han usado
                if (order >= 20 && u.Value <= 0) continue;
                list.Add(new KeyValuePair<int, Limit>(order, new Limit { Label = label, Short = shortLabel, Percent = u.Value, Resets = J.Date(o, "resets_at") }));
            }
            st.Limits = list.OrderBy(x => x.Key).Select(x => x.Value).ToList();
        }

        static bool Label(string key, out string label, out string shortLabel, out int order)
        {
            label = shortLabel = null;
            order = 50;
            if (key == "five_hour") { label = "Sesión de 5 horas"; shortLabel = "5h"; order = 0; return true; }
            if (key == "seven_day") { label = "Semana"; shortLabel = "sem"; order = 10; return true; }
            if (key.StartsWith("seven_day_"))
            {
                string m = key.Substring(10);
                if (m == "oauth_apps") return false;
                string name = J.Cap(m.Replace('_', ' '));
                label = name + " esta semana";
                shortLabel = name;
                order = 20;
                return true;
            }
            if (key.StartsWith("five_hour_"))
            {
                string name = J.Cap(key.Substring(10).Replace('_', ' '));
                label = name + " (5 horas)";
                shortLabel = name + " 5h";
                order = 5;
                return true;
            }
            return false;
        }
    }

    // La app de escritorio de Claude apunta de vez en cuando el uso del plan en plan-usage-history.json.
    // No trae la hora de reinicio y puede tener horas o días, así que solo sirve de respaldo.
    static class DesktopHistory
    {
        public static void Fill(ServiceState st)
        {
            try
            {
                string best = null;
                DateTime bestT = DateTime.MinValue;
                foreach (var f in Candidates())
                {
                    var t = File.GetLastWriteTime(f);
                    if (t > bestT) { best = f; bestT = t; }
                }
                if (best == null) return;
                var d = J.Parse(File.ReadAllText(best));
                object samples;
                if (d == null || !d.TryGetValue("samples", out samples) || !(samples is IEnumerable)) return;
                Dictionary<string, object> last = null;
                double lastT = 0;
                foreach (var s in (IEnumerable)samples)
                {
                    var o = s as Dictionary<string, object>;
                    double t = J.Num(o, "t") ?? 0;
                    if (o != null && t > lastT) { last = o; lastT = t; }
                }
                if (last == null) return;
                var when = J.Unix(lastT);
                var u = J.Obj(last, "u");
                var age = DateTime.Now - when;
                double? fh = J.Num(u, "fh"), sd = J.Num(u, "sd");
                if (fh != null && age < TimeSpan.FromHours(5)) st.Limits.Add(new Limit { Label = "Sesión de 5 horas", Short = "5h", Percent = fh.Value });
                if (sd != null && age < TimeSpan.FromDays(3)) st.Limits.Add(new Limit { Label = "Semana", Short = "sem", Percent = sd.Value });
                if (st.Limits.Count > 0)
                {
                    st.Updated = when;
                    st.Source = "escritorio";
                }
            }
            catch (Exception ex) { Log.Error("Leer el historial de la app de Claude", ex); }
        }

        static IEnumerable<string> Candidates()
        {
            var list = new List<string>();
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string data = Path.Combine(local, "Claude-Data");
            try
            {
                if (Directory.Exists(data))
                    foreach (var d in Directory.GetDirectories(data))
                    {
                        string f = Path.Combine(d, "plan-usage-history.json");
                        if (File.Exists(f)) list.Add(f);
                    }
            }
            catch { }
            string roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Claude\plan-usage-history.json");
            if (File.Exists(roaming)) list.Add(roaming);
            return list;
        }
    }

    // ---------------------------------------------------------------- Codex

    // Codex: la sesión de la app o la CLI de Codex (%USERPROFILE%\.codex\auth.json) y el punto de consulta de
    // uso del servidor de ChatGPT que usa Codex. No es una API documentada. Codex renueva su sesión solo.
    static class CodexSource
    {
        const string UsageUrl = "https://chatgpt.com/backend-api/wham/usage";

        public static string Dir
        {
            get
            {
                string d = Environment.GetEnvironmentVariable("CODEX_HOME");
                return !string.IsNullOrEmpty(d) ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            }
        }

        public static ServiceState Fetch()
        {
            var st = new ServiceState { Name = "Codex", UsageUrl = "https://chatgpt.com/codex/settings/usage" };
            string file = Path.Combine(Dir, "auth.json");
            Dictionary<string, object> tokens = null;
            try
            {
                if (File.Exists(file)) tokens = J.Obj(J.Parse(File.ReadAllText(file)), "tokens");
            }
            catch (Exception ex) { Log.Error("Leer la sesión de Codex", ex); }
            if (tokens == null || J.Str(tokens, "access_token") == "")
            {
                st.NeedsLogin = true;
                st.Error = "Inicia sesión en Codex con tu cuenta de ChatGPT y ValleTokens podrá leer tu uso.";
                return st;
            }
            var h = new Dictionary<string, string>();
            h["Authorization"] = "Bearer " + J.Str(tokens, "access_token");
            string account = J.Str(tokens, "account_id");
            if (account != "") h["ChatGPT-Account-Id"] = account;
            int status;
            string body = Http.Send("GET", UsageUrl, h, null, out status);
            if (status == 200)
            {
                Parse(J.Parse(body), st);
                st.Updated = DateTime.Now;
                st.Source = "api";
                return st;
            }
            Log.Warn("Uso de Codex: HTTP " + status);
            if (status == 401 || status == 403)
            {
                st.NeedsLogin = true;
                st.Error = "La sesión ha caducado. Al abrirlo se renueva sola.";
                st.ActionLabel = "Abrir Codex"; st.Action = () => Win.Abrir(null, Peticion.AumidCodex);
                return st;
            }
            st.Error = "ChatGPT no responde bien ahora mismo. Se reintentará.";
            return st;
        }

        internal static void Parse(Dictionary<string, object> d, ServiceState st)
        {
            string plan = J.Str(d, "plan_type");
            if (plan != "") st.Plan = "Plan " + J.Cap(plan);
            var rl = J.Obj(d, "rate_limit");
            Add(st, J.Obj(rl, "primary_window"), null);
            Add(st, J.Obj(rl, "secondary_window"), null);
            object extra;
            if (d != null && d.TryGetValue("additional_rate_limits", out extra) && extra is IEnumerable && !(extra is string))
                foreach (var x in (IEnumerable)extra)
                {
                    var o = x as Dictionary<string, object>;
                    if (o == null) continue;
                    string name = J.Str(o, "limit_name");
                    if (name == "") name = J.Str(o, "metered_feature");
                    var r = J.Obj(o, "rate_limit");
                    Add(st, J.Obj(r, "primary_window"), name);
                    Add(st, J.Obj(r, "secondary_window"), name);
                }
            st.Limits = st.Limits.OrderBy(l => l.Short == "5h" ? 0 : l.Short == "sem" ? 1 : 2).ToList();
        }

        static void Add(ServiceState st, Dictionary<string, object> w, string name)
        {
            if (w == null) return;
            double? p = J.Num(w, "used_percent");
            if (p == null) return;
            double secs = J.Num(w, "limit_window_seconds") ?? 0;
            string label, shortLabel;
            if (Math.Abs(secs - 18000) < 60) { label = "Sesión de 5 horas"; shortLabel = "5h"; }
            else if (Math.Abs(secs - 604800) < 60) { label = "Semana"; shortLabel = "sem"; }
            else if (secs >= 86400) { label = "Ventana de " + Math.Round(secs / 86400) + " días"; shortLabel = Math.Round(secs / 86400) + "d"; }
            else if (secs > 0) { label = "Ventana de " + Math.Round(secs / 3600) + " horas"; shortLabel = Math.Round(secs / 3600) + "h"; }
            else { label = "Límite"; shortLabel = "lím"; }
            if (!string.IsNullOrEmpty(name))
            {
                string n = J.Cap(name.Replace('_', ' ').Replace('-', ' '));
                label = n + ": " + label.Substring(0, 1).ToLowerInvariant() + label.Substring(1);
                shortLabel = n + " " + shortLabel;
            }
            DateTime? resets = J.Date(w, "reset_at");
            double? after = J.Num(w, "reset_after_seconds");
            if (resets == null && after != null) resets = DateTime.Now.AddSeconds(after.Value);
            st.Limits.Add(new Limit { Label = label, Short = shortLabel, Percent = p.Value, Resets = resets });
        }
    }

    // ---------------------------------------------------------------- tokens de Claude Code en este equipo

    class TokenTotals
    {
        public long Today, Week;
        public bool Any;
    }

    // Suma el «usage» de las respuestas guardadas en %USERPROFILE%\.claude\projects\**\*.jsonl (como ccusage).
    // Cuenta entrada, salida, escritura y lectura de caché. De los archivos que han cambiado, solo lee lo que se ha
    // añadido: una conversación larga puede ocupar varios GB.
    static class ClaudeTokens
    {
        class Entry { public string Key; public DateTime Time; public long Tokens; }
        class FileData
        {
            public long Len; public DateTime Mtime;
            public List<Entry> Entries = new List<Entry>();     // las de las líneas acabadas, hasta Pos
            public Entry Ultima;                                // la de la última línea, si aún no acaba en salto: se vuelve a leer
            public long Pos;
            public byte[] Cola;                                 // lo que hay justo antes de Pos, para saber si el archivo es el mismo
        }

        static readonly Dictionary<string, FileData> cache = new Dictionary<string, FileData>(StringComparer.OrdinalIgnoreCase);
        static readonly Regex rxId = new Regex("\"id\":\"(msg_[^\"]+)\"", RegexOptions.Compiled);
        static readonly Regex rxReq = new Regex("\"requestId\":\"([^\"]+)\"", RegexOptions.Compiled);
        static readonly Regex rxTs = new Regex("\"timestamp\":\"([^\"]+)\"", RegexOptions.Compiled);
        static readonly string[] fields = { "input_tokens", "output_tokens", "cache_creation_input_tokens", "cache_read_input_tokens" };
        static readonly Regex[] rxFields = fields.Select(f => new Regex("\"" + f + "\":(\\d+)", RegexOptions.Compiled)).ToArray();

        public static TokenTotals Count()
        {
            var t = new TokenTotals();
            string root = Path.Combine(ClaudeSource.ConfigDir, "projects");
            if (!Directory.Exists(root)) return t;
            var now = DateTime.Now;
            var from = now.Date.AddDays(-6);
            var seen = new HashSet<string>();
            var alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Files(root))
            {
                FileInfo fi;
                try { fi = new FileInfo(f); if (fi.LastWriteTime < from) continue; }
                catch { continue; }
                alive.Add(f);
                FileData fd;
                if (!cache.TryGetValue(f, out fd) || fd.Len != fi.Length || fd.Mtime != fi.LastWriteTimeUtc)
                {
                    var nuevo = Read(f, fd);
                    if (nuevo != null)
                    {
                        nuevo.Len = fi.Length;
                        nuevo.Mtime = fi.LastWriteTimeUtc;
                        cache[f] = fd = nuevo;
                    }
                    else if (fd == null) continue;      // si ahora no se puede leer, vale lo que ya se sabía
                }
                foreach (var e in fd.Ultima == null ? fd.Entries : fd.Entries.Concat(new[] { fd.Ultima }))
                {
                    if (e.Time < from || !seen.Add(e.Key)) continue;
                    t.Any = true;
                    t.Week += e.Tokens;
                    if (e.Time.Date == now.Date) t.Today += e.Tokens;
                }
            }
            foreach (var k in cache.Keys.Where(k => !alive.Contains(k)).ToList()) cache.Remove(k);
            return t;
        }

        // todos los .jsonl, sin pararse en carpetas que desaparecen o con rutas demasiado largas
        static IEnumerable<string> Files(string root)
        {
            var stack = new Stack<string>();
            // con \\?\ delante, .NET 4.6.2+ admite rutas de más de 260 caracteres (las de los espacios de la app de Claude)
            stack.Push(root.StartsWith(@"\\") ? root : @"\\?\" + root);
            while (stack.Count > 0)
            {
                string d = stack.Pop();
                string[] files = null, dirs = null;
                try { files = Directory.GetFiles(d, "*.jsonl"); dirs = Directory.GetDirectories(d); }
                catch { }
                if (files != null) foreach (var f in files) yield return f;
                if (dirs != null) foreach (var s in dirs) stack.Push(s);
            }
        }

        // antes: lo que se leyó la última vez, o null. Si el archivo solo ha crecido, se sigue desde ahí; si no, desde el principio.
        static FileData Read(string f, FileData antes)
        {
            try
            {
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var fd = new FileData();
                    if (antes != null && antes.Pos > 0 && fs.Length >= antes.Pos && AntesDe(fs, antes.Pos).SequenceEqual(antes.Cola))
                    {
                        fd.Pos = antes.Pos;
                        fd.Entries.AddRange(antes.Entries);
                    }
                    fs.Position = fd.Pos;
                    var b = new byte[1 << 20];
                    int n = 0, k;
                    while ((k = fs.Read(b, n, b.Length - n)) > 0)
                    {
                        int mirar = n, desde = 0, fin;
                        n += k;
                        while ((fin = Array.IndexOf(b, (byte)'\n', mirar, n - mirar)) >= 0)
                        {
                            var e = Linea(b, desde, fin - desde);
                            if (e != null) fd.Entries.Add(e);
                            desde = mirar = fin + 1;
                        }
                        fd.Pos += desde;
                        n -= desde;
                        if (desde > 0) Buffer.BlockCopy(b, desde, b, 0, n);
                        else if (n == b.Length) Array.Resize(ref b, b.Length * 2);      // una línea muy larga
                    }
                    fd.Ultima = Linea(b, 0, n);
                    fd.Cola = AntesDe(fs, fd.Pos);
                    return fd;
                }
            }
            catch (Exception ex) { Log.Error("Leer " + Path.GetFileName(f), ex); return null; }
        }

        static byte[] AntesDe(FileStream fs, long pos)
        {
            var b = new byte[Math.Min(512, pos)];
            fs.Position = pos - b.Length;
            int n = 0, k;
            while (n < b.Length && (k = fs.Read(b, n, b.Length - n)) > 0) n += k;
            return b;
        }

        // Casi todo lo que ocupan son resultados de herramientas: se descartan sin convertirlos en texto (Boyer-Moore-Horspool)
        static readonly byte[] asistente = Encoding.ASCII.GetBytes("\"type\":\"assistant\"");
        static readonly int[] saltos = Saltos(asistente);
        static int[] Saltos(byte[] p)
        {
            var s = Enumerable.Repeat(p.Length, 256).ToArray();
            for (int i = 0; i < p.Length - 1; i++) s[p[i]] = p.Length - 1 - i;
            return s;
        }
        static bool EsRespuesta(byte[] b, int desde, int n)
        {
            var p = asistente;
            int u = p.Length - 1;
            for (int i = desde + u, fin = desde + n; i < fin; i += saltos[b[i]])
            {
                int j = 0;
                while (j <= u && b[i - j] == p[u - j]) j++;
                if (j > u) return true;
            }
            return false;
        }

        static Entry Linea(byte[] b, int desde, int n)
        {
            if (!EsRespuesta(b, desde, n)) return null;
            string line = Encoding.UTF8.GetString(b, desde, n);
            int ui = line.IndexOf("\"usage\":{", StringComparison.Ordinal);
            if (ui < 0) return null;
            // los totales van al principio del bloque «usage» (luego vienen detalles e «iterations»)
            string u = line.Substring(ui, Math.Min(1500, line.Length - ui));
            long sum = 0;
            foreach (var rx in rxFields)
            {
                var m = rx.Match(u);
                if (m.Success) sum += long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            }
            if (sum <= 0) return null;
            var mi = rxId.Match(line);
            var mt = rxTs.Match(line);
            if (!mi.Success || !mt.Success) return null;
            DateTime time;
            if (!DateTime.TryParse(mt.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out time)) return null;
            var mr = rxReq.Match(line);
            return new Entry { Key = mi.Groups[1].Value + ":" + (mr.Success ? mr.Groups[1].Value : ""), Time = time.ToLocalTime(), Tokens = sum };
        }

        // Para las pruebas: una conversación inventada que crece a trozos (cortados por cualquier sitio), se acorta y se reescribe.
        // Leerla por partes tiene que dar lo mismo que leerla entera, y lo mismo que se ha escrito.
        public static string Probar(string archivo)
        {
            var r = new Random(7);
            int lecturas = 0, mal = 0;
            Func<FileData, string> suma = d => string.Join("|", (d.Ultima == null ? d.Entries : d.Entries.Concat(new[] { d.Ultima })).Select(e => e.Key + " " + e.Time.Ticks + " " + e.Tokens));
            for (int v = 0; v < 40; v++)
            {
                var todo = new MemoryStream();
                long escrito = 0;
                for (int i = r.Next(3, 50); i > 0; i--)
                {
                    int clase = r.Next(6), a = r.Next(1, 9999), b = r.Next(999999);
                    string relleno = new string('ñ', clase > 3 && r.Next(8) == 0 ? 1200000 : r.Next(3000));
                    if (clase < 3) escrito += a + b;
                    var l = Encoding.UTF8.GetBytes((clase == 3 ? "" : clase > 3 ? "{\"type\":\"user\",\"x\":\"" + relleno + "\"}" :
                        "{\"type\":\"assistant\",\"message\":{\"id\":\"msg_" + i + "\",\"content\":\"" + relleno + "\",\"usage\":{\"input_tokens\":" + a + ",\"cache_read_input_tokens\":" + b +
                        ",\"iterations\":[{\"input_tokens\":5}]}},\"requestId\":\"req_1\",\"timestamp\":\"2026-12-30T10:30:00.123Z\"}") + (r.Next(5) == 0 ? "\r\n" : "\n"));
                    todo.Write(l, 0, l.Length);
                }
                var t = todo.ToArray();
                int fin = r.Next(2) == 0 ? t.Length : t.Length - 1;     // la última línea, a veces sin salto
                File.WriteAllBytes(archivo, new byte[0]);
                FileData d = null;
                for (int pos = 0; pos < fin; )
                {
                    int k = Math.Min(fin - pos, r.Next(1, r.Next(3) == 0 ? 40 : Math.Max(2, t.Length / 4)));
                    using (var f = new FileStream(archivo, FileMode.Append)) f.Write(t, pos, k);
                    pos += k;
                    d = Read(archivo, d);
                    lecturas++;
                    if (suma(d) != suma(Read(archivo, null))) mal++;
                }
                if (d.Entries.Sum(e => e.Tokens) + (d.Ultima == null ? 0 : d.Ultima.Tokens) != escrito) mal++;
                foreach (var otro in new[] { t.Take(t.Length / 2), Encoding.UTF8.GetBytes("{}\n").Concat(t) })
                {
                    File.WriteAllBytes(archivo, otro.ToArray());
                    d = Read(archivo, d);
                    lecturas++;
                    if (suma(d) != suma(Read(archivo, null))) mal++;
                }
            }
            File.Delete(archivo);
            return lecturas + " lecturas por partes, " + (mal == 0 ? "todas bien" : mal + " MAL");
        }
    }
}
