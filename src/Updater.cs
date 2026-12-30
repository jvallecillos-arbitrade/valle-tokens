using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;
using System.Web.Script.Serialization;

namespace ValleTokens
{
    // Busca versiones nuevas en las «releases» de GitHub (repositorio público) y las descarga e instala.
    // Solo pregunta cuál es la última versión: no manda nada del equipo.
    static class Updater
    {
        public const string Repo = "jvallecillos-arbitrade/valle-tokens";
        public const string Web = "https://github.com/" + Repo + "/releases";
        const string ApiUrl = "https://api.github.com/repos/" + Repo + "/releases/latest";
        const string AssetName = "ValleTokens.exe";

        public class Info
        {
            public string Version, Title, Notes, ExeUrl, PageUrl;
            public long Size;
        }

        public static bool Auto { get { return Settings.GetBool("update.auto", true); } }

        public static bool Due
        {
            get
            {
                if (!Auto) return false;
                long t;
                if (!long.TryParse(Settings.Get("update.lastCheck", ""), out t)) return true;
                return DateTime.UtcNow - new DateTime(t, DateTimeKind.Utc) > TimeSpan.FromHours(20);
            }
        }

        static HttpWebRequest Request(string url)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "ValleTokens/" + Log.Version;
            r.Timeout = 15000;
            r.ReadWriteTimeout = 30000;
            return r;
        }

        public static Info Latest()
        {
            var r = Request(ApiUrl);
            r.Accept = "application/vnd.github+json";
            string json;
            using (var resp = (HttpWebResponse)r.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream()))
                json = sr.ReadToEnd();
            return Parse(json);
        }

        internal static Info Parse(string json)
        {
            var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            var info = new Info
            {
                Version = J.Str(d, "tag_name").TrimStart('v', 'V'),
                Title = J.Str(d, "name"),
                Notes = J.Str(d, "body"),
                PageUrl = J.Str(d, "html_url")
            };
            object assets;
            if (d.TryGetValue("assets", out assets) && assets is IEnumerable)
                foreach (var o in (IEnumerable)assets)
                {
                    var a = o as Dictionary<string, object>;
                    if (a == null || !string.Equals(J.Str(a, "name"), AssetName, StringComparison.OrdinalIgnoreCase)) continue;
                    info.ExeUrl = J.Str(a, "browser_download_url");
                    double? size = J.Num(a, "size");
                    if (size != null) info.Size = (long)size.Value;
                }
            if (info.Version == "") throw new InvalidDataException("GitHub no ha dicho cuál es la última versión.");
            return info;
        }

        public static bool IsNewer(string a, string b)
        {
            try { return new Version(a) > new Version(b); } catch { return false; }
        }

        public static Info Check()
        {
            var i = Latest();
            Log.Info("Última versión publicada: " + i.Version + " (esta: " + Log.Version + ").");
            return IsNewer(i.Version, Log.Version) && !string.IsNullOrEmpty(i.ExeUrl) ? i : null;
        }

        public static string Download(Info info, Action<int> progress)
        {
            var uri = new Uri(info.ExeUrl);
            if (uri.Scheme != "https" || !(uri.Host == "github.com" || uri.Host.EndsWith(".githubusercontent.com")))
                throw new InvalidDataException("La descarga no viene de GitHub: " + uri.Host);
            string dir = Path.Combine(Path.GetTempPath(), "ValleTokens actualización");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "ValleTokens-" + info.Version + ".exe");
            string part = file + ".parcial";
            var r = Request(info.ExeUrl);
            using (var resp = (HttpWebResponse)r.GetResponse())
            using (var src = resp.GetResponseStream())
            using (var dst = File.Create(part))
            {
                long total = resp.ContentLength > 0 ? resp.ContentLength : info.Size, done = 0;
                var buf = new byte[65536];
                int n, last = -1;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n);
                    done += n;
                    int pct = total > 0 ? (int)(done * 100 / total) : 0;
                    if (pct != last && progress != null) { last = pct; progress(pct); }
                }
            }
            var fi = new FileInfo(part);
            if (fi.Length < 30 * 1024) throw new InvalidDataException("El archivo descargado es demasiado pequeño.");
            using (var fs = File.OpenRead(part))
                if (fs.ReadByte() != 'M' || fs.ReadByte() != 'Z') throw new InvalidDataException("El archivo descargado no es un programa.");
            var v = FileVersionInfo.GetVersionInfo(part);
            string got = v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart;
            if (v.ProductName != Installer.AppName || got != info.Version)
                throw new InvalidDataException("El archivo descargado no es ValleTokens " + info.Version + " (es «" + v.ProductName + " " + got + "»).");
            if (File.Exists(file)) File.Delete(file);
            File.Move(part, file);
            Log.Info("Descargada la " + info.Version + " en " + file + ".");
            return file;
        }

        public static void RunInstaller(string exe)
        {
            Log.Info("Se lanza la instalación de " + exe + ".");
            Process.Start(exe, "/install /novedades");
        }

        public static void CheckAsync(System.Windows.Forms.Control ui, Action<Info, Exception> done)
        {
            var t = new Thread(() =>
            {
                Info i = null; Exception err = null;
                try { i = Check(); }
                catch (Exception ex) { err = ex; Log.Warn("No se pudo buscar actualizaciones: " + ex.Message); }
                try { ui.BeginInvoke(new Action(() => done(i, err))); } catch { }
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
