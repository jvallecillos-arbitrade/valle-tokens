using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ValleTokens
{
    // Registro en %APPDATA%\ValleTokens\registro.txt. Nunca se apuntan tokens ni respuestas completas.
    static class Log
    {
        public static readonly string Version = typeof(Log).Assembly.GetName().Version.ToString(3);
        static readonly object gate = new object();
        static readonly int pid = Process.GetCurrentProcess().Id;

        public static string DataDir
        {
            get
            {
                if (!string.IsNullOrEmpty(Permisos.Prueba)) return Path.Combine(Permisos.Prueba, "datos");
                string d = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrEmpty(d)) d = Environment.GetEnvironmentVariable("APPDATA");
                if (string.IsNullOrEmpty(d)) d = Path.Combine(Environment.GetEnvironmentVariable("USERPROFILE") ?? "", @"AppData\Roaming");
                return Path.Combine(d, "ValleTokens");
            }
        }

        public static string File_ { get { return Path.Combine(DataDir, "registro.txt"); } }

        public static void Info(string m) { Write("INFO ", m); }
        public static void Warn(string m) { Write("AVISO", m); }
        public static void Error(string what, Exception ex) { Write("ERROR", what + ": " + ex.GetType().Name + ": " + ex.Message); }

        static void Write(string level, string m)
        {
            try
            {
                lock (gate)
                {
                    Directory.CreateDirectory(DataDir);
                    string f = File_;
                    var fi = new FileInfo(f);
                    if (fi.Exists && fi.Length > 512 * 1024)
                    {
                        string old = Path.Combine(DataDir, "registro.anterior.txt");
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(f, old);
                    }
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + pid + "] " + level + " " + m + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }

        public static void HookExceptions()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Error("Excepción no controlada", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                var ex = e.ExceptionObject as Exception;
                if (ex != null) Error("Excepción no controlada (cierre)", ex);
            };
        }
    }

    // Preferencias en %APPDATA%\ValleTokens\config.txt (clave=valor). Solo las toca el proceso de la app.
    static class Settings
    {
        static Dictionary<string, string> values;
        static string Path_ { get { return Path.Combine(Log.DataDir, "config.txt"); } }

        static void Load()
        {
            if (values != null) return;
            values = new Dictionary<string, string>();
            try
            {
                if (!File.Exists(Path_)) return;
                foreach (var line in File.ReadAllLines(Path_, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) values[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
            }
            catch (Exception ex) { Log.Error("Leer config.txt", ex); }
        }

        public static string Get(string k, string def)
        {
            Load();
            string v;
            return values.TryGetValue(k, out v) ? v : def;
        }

        public static void Set(string k, string v) { Load(); values[k] = v ?? ""; }
        public static bool GetBool(string k, bool def) { string v = Get(k, null); return v == null ? def : v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); }
        public static void SetBool(string k, bool v) { Set(k, v ? "1" : "0"); }

        public static int GetInt(string k, int def)
        {
            int v;
            return int.TryParse(Get(k, ""), out v) ? v : def;
        }

        // Cambia un sí o no y lo guarda. Si no se puede guardar, se queda como estaba y devuelve false.
        public static bool Cambiar(string k, bool v)
        {
            string antes = Get(k, null);
            SetBool(k, v);
            if (Save()) return true;
            if (antes == null) values.Remove(k); else values[k] = antes;
            return false;
        }

        public static bool Save()
        {
            Load();
            try
            {
                Directory.CreateDirectory(Log.DataDir);
                var sb = new StringBuilder();
                foreach (var kv in values) sb.Append(kv.Key).Append('=').Append(kv.Value).Append("\r\n");
                string tmp = Path_ + ".nuevo";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(Path_)) File.Replace(tmp, Path_, null);
                else File.Move(tmp, Path_);
                return true;
            }
            catch (Exception ex) { Log.Error("Guardar config.txt", ex); return false; }
        }
    }
}
