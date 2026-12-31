using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml;

namespace ValleTokens
{
    // Recoge los permisos que no pasan por un hook y no se pueden contestar desde fuera (en Codex, los de acceso a una carpeta
    // o los del navegador: ni su propio aviso de Windows lleva botones). Lee, sin escribir, las
    // notificaciones que Claude y Codex ya han mandado a Windows, y ninguna otra, y las deja fijas en una burbuja.
    class Aviso { public long Orden; public string App, Sesion, Titulo, Texto; public DateTime Llegada; }

    static class Avisos
    {
        public static void Vigilar()
        {
            var h = new Thread(() =>
            {
                long ultimo = -1;       // -1: apagado, no se lee ninguna
                var pendientes = new List<Aviso>();
                while (true)
                {
                    Thread.Sleep(1000);
                    try
                    {
                        Terminadas.Repasar();
                        if (!Conexion.Mirar("permisos").Puesto) { ultimo = -1; pendientes.Clear(); continue; }
                        if (ultimo < 0) ultimo = Notificaciones.Ultima();       // desde ahora: lo de antes no interesa
                        if (ultimo < 0) continue;
                        pendientes.AddRange(Notificaciones.Nuevas(ref ultimo));
                        // dos segundos de margen: si el mismo permiso ya tiene su burbuja con botones, el aviso sobra
                        foreach (var a in pendientes.Where(x => (DateTime.UtcNow - x.Llegada).TotalSeconds > 2).ToArray())
                        {
                            pendientes.Remove(a);
                            if (Registro.HuboBurbuja(a.App, a.Sesion, a.Llegada)) continue;
                            Process.Start(Conexion.Exe, string.Join(" ", Permisos.OrdenAviso, a.App, a.Orden, B64(a.Titulo), B64(a.Texto), B64(a.Sesion)));
                        }
                    }
                    catch (Exception x) { Log.Error("Mirar los avisos de Windows", x); }
                }
            });
            h.IsBackground = true;
            h.Start();
        }

        static string B64(string s) { return "x" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? "")); }
        static string DeB64(string s) { return Encoding.UTF8.GetString(Convert.FromBase64String(s.Substring(1))); }

        public static int Mostrar(string[] a)
        {
            long orden = long.Parse(a[2]);
            int ausencias = 0;
            var p = new Peticion
            {
                App = a[1], Titulo = (a[1] == "codex" ? "Codex" : "Claude") + " espera tu respuesta",
                Descripcion = Traductor.Visible(Traductor.Recorte(string.Join("\n", (DeB64(a[3]) + "\n" + DeB64(a[4])).Split('\n').Select(x => x.Trim()).Where(x => x != "").Take(5)), 320)),
                TextoSi = a[1] == "codex" ? "Decidir en Codex" : "Abrir Claude", TextoNo = null,
                Nota = a[1] == "codex" ? "Solo se puede contestar en Codex" : "",
                Enlace = a.Length > 5 ? Peticion.EnlaceA(a[1], DeB64(a[5])) : null
            };
            // Cuando la aplicación retira su propio aviso es que ya está contestado.
            p.SigueViva = () => { if (Permisos.EnPausa("permisos")) return false; ausencias = Notificaciones.Existe(orden) ? 0 : ausencias + 1; return ausencias < 2; };
            Registro.Anotar(p.App, "", "aviso", "");
            if (Burbuja.Mostrar(p).Decision == Decision.Si) p.Abrir();
            return 0;
        }
    }

    static class Notificaciones
    {
        static readonly string Ruta = !string.IsNullOrEmpty(Permisos.Prueba) ? Path.Combine(Permisos.Prueba, "avisos.db")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");
        const string Apps = "(h.PrimaryId LIKE 'Claude\\_%!Claude' ESCAPE '\\' OR h.PrimaryId LIKE 'OpenAI.Codex\\_%!App' ESCAPE '\\')";

        public static long Ultima()
        {
            long m = -1;        // -1: no se ha podido leer
            Sqlite.Consultar(Ruta, "SELECT COALESCE(MAX(\"Order\"),0) FROM Notification", f => m = f.Entero(0));
            return m;
        }

        public static bool Existe(long orden)
        {
            bool hay = false;
            // Si la base no se deja leer, se supone que sigue: mejor una burbuja de más que una menos.
            if (!Sqlite.Consultar(Ruta, "SELECT 1 FROM Notification WHERE \"Order\"=" + orden, f => hay = true)) return true;
            return hay;
        }

        public static List<Aviso> Nuevas(ref long ultimo)
        {
            var l = new List<Aviso>();
            long max = ultimo;
            Sqlite.Consultar(Ruta, "SELECT n.\"Order\", h.PrimaryId, n.ArrivalTime, n.Payload FROM Notification n JOIN NotificationHandler h ON h.RecordId=n.HandlerId " +
                "WHERE n.Type='toast' AND n.\"Order\">" + ultimo + " AND " + Apps + " ORDER BY n.\"Order\"", f =>
            {
                max = Math.Max(max, f.Entero(0));
                var a = Interpretar(f.Texto(1).StartsWith("Claude") ? "claude" : "codex", f.Bytes(3));
                if (a == null) return;
                a.Orden = f.Entero(0);
                a.Llegada = DateTime.FromFileTimeUtc(f.Entero(2));
                l.Add(a);
            });
            ultimo = max;
            return l;
        }

        // Solo interesan los avisos que esperan respuesta; los de «tarea terminada» se ignoran.
        static Aviso Interpretar(string app, byte[] xml)
        {
            try
            {
                var x = new XmlDocument { XmlResolver = null };
                x.LoadXml(Encoding.UTF8.GetString(xml).Trim('\uFEFF', '\0', ' ', '\r', '\n'));
                var raiz = x.DocumentElement;
                bool espera = app == "claude"
                    ? x.SelectNodes("//@arguments|//@launch").Cast<XmlNode>().Any(n => n.Value.Contains("tag=permission-"))
                    : raiz.GetAttribute("scenario") == "reminder";
                if (!espera) return null;
                var t = x.SelectNodes("//binding/text").Cast<XmlNode>().Select(n => n.InnerText).ToArray();
                var cab = x.SelectSingleNode("//header/@id");
                string sesion = cab != null && cab.Value.StartsWith("session-") ? cab.Value.Substring(8) : "";
                return new Aviso { App = app, Sesion = sesion, Titulo = t.Length > 0 ? t[0] : "", Texto = string.Join("\n", t.Skip(1)) };
            }
            catch (XmlException) { return null; }
        }
    }

    class Fila
    {
        readonly IntPtr s;
        public Fila(IntPtr s) { this.s = s; }
        public long Entero(int i) { return Sqlite.sqlite3_column_int64(s, i); }
        public byte[] Bytes(int i)
        {
            IntPtr p = Sqlite.sqlite3_column_blob(s, i);
            var b = new byte[Sqlite.sqlite3_column_bytes(s, i)];
            if (p != IntPtr.Zero) Marshal.Copy(p, b, 0, b.Length);
            return b;
        }
        public string Texto(int i) { return Encoding.UTF8.GetString(Bytes(i)); }
    }

    // SQLite viene de serie en Windows (winsqlite3.dll).
    static class Sqlite
    {
        const string D = "winsqlite3.dll";
        [DllImport(D)] static extern int sqlite3_open_v2(byte[] f, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(D)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(D)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int n, out IntPtr st, IntPtr cola);
        [DllImport(D)] static extern int sqlite3_step(IntPtr st);
        [DllImport(D)] static extern int sqlite3_finalize(IntPtr st);
        [DllImport(D)] static extern int sqlite3_close(IntPtr db);
        [DllImport(D)] public static extern long sqlite3_column_int64(IntPtr st, int i);
        [DllImport(D)] public static extern IntPtr sqlite3_column_blob(IntPtr st, int i);
        [DllImport(D)] public static extern int sqlite3_column_bytes(IntPtr st, int i);

        public static bool Consultar(string ruta, string sql, Action<Fila> cada)
        {
            IntPtr db, st = IntPtr.Zero;
            try
            {
                if (sqlite3_open_v2(Encoding.UTF8.GetBytes(ruta + "\0"), out db, 1, IntPtr.Zero) != 0) { sqlite3_close(db); return false; }
            }
            catch (DllNotFoundException) { return false; }
            try
            {
                sqlite3_busy_timeout(db, 500);
                if (sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes(sql + "\0"), -1, out st, IntPtr.Zero) != 0) return false;
                int rc;
                while ((rc = sqlite3_step(st)) == 100) cada(new Fila(st));
                return rc == 101;
            }
            finally { if (st != IntPtr.Zero) sqlite3_finalize(st); sqlite3_close(db); }
        }
    }
}
