using System;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;

namespace ValleTokens
{
    // Cómo se dicen los números, las horas y los días
    static class Look
    {
        static readonly CultureInfo Es = new CultureInfo("es-ES");
        static readonly string[] Days = { "domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado" };
        static readonly string[] Months = { "ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic" };

        // Según lo que QUEDA de un límite: 0 normal, 1 y 2 queda poco (ámbar), 3 casi nada (rojo). Se avisa en cada paso.
        // Los umbrales (en % que queda) se pueden cambiar en config.txt: color.amarillo, color.naranja, color.rojo.
        public static int LevelOf(double used)
        {
            if (used < 0) return 0;
            double left = 100 - used;
            if (left <= Settings.GetInt("color.rojo", 5)) return 3;
            if (left <= Settings.GetInt("color.naranja", 10)) return 2;
            if (left <= Settings.GetInt("color.amarillo", 20)) return 1;
            return 0;
        }

        public static double Left(double used) { return Math.Max(0, 100 - used); }
        public static string Pct(double p) { return Math.Round(p).ToString("0", Es) + " %"; }

        public static string Tokens(long v)
        {
            if (v >= 1000000000) return (v / 1e9).ToString("0.0#", Es) + " mil M";
            if (v >= 1000000) return (v / 1e6).ToString(v >= 100000000 ? "0" : "0.0", Es) + " M";
            if (v >= 1000) return (v / 1e3).ToString("0", Es) + " k";
            return v.ToString(Es);
        }

        static string Short(DateTime t) { return t.Day + " de " + Months[t.Month - 1]; }

        static string Day(DateTime t)
        {
            int days = (int)(t.Date - DateTime.Now.Date).TotalDays;
            return days == 0 ? "hoy" : days == -1 ? "ayer" : days == 1 ? "mañana" : Math.Abs(days) < 7 ? "el " + Days[(int)t.DayOfWeek] : "el " + Short(t);
        }

        // «hoy, antes de las 20:00»: la hora que dan es el límite de lo prometido
        public static string Before(DateTime t) { return Day(t) + ", antes de la" + (t.Hour == 1 ? " " : "s ") + t.ToString("H:mm", Es); }

        // Lo justo para la fila del límite: «13:54», «mañana», «lunes» o «6 ene»
        public static string ResetShort(DateTime t)
        {
            var left = t - DateTime.Now;
            int days = (int)(t.Date - DateTime.Now.Date).TotalDays;
            if (left.TotalMinutes < -2) return "pendiente";     // ya tocaba y no se ha podido volver a preguntar
            if (left.TotalMinutes < 1) return "ahora";
            if (days <= 0 || left.TotalHours < 12) return t.ToString("H:mm", Es);
            return days == 1 ? "mañana" : days < 7 ? Days[(int)t.DayOfWeek] : t.Day + " " + Months[t.Month - 1];
        }

        // Entero, al pasar el ratón: «Se reinicia mañana, 10:00 · en 14 h 5 min»
        public static string ResetText(DateTime t)
        {
            var left = t - DateTime.Now;
            if (left.TotalMinutes < -2) return "Se reiniciaba " + Day(t) + ", " + t.ToString("H:mm", Es) + ". Falta confirmarlo";
            if (left.TotalMinutes < 1) return "Se reinicia ahora";
            string rel = "";
            if (left.TotalHours < 24)
            {
                int h = (int)left.TotalHours, mi = (int)Math.Ceiling(left.TotalMinutes - h * 60);
                if (mi == 60) { h++; mi = 0; }
                rel = " · en " + (h > 0 ? h + " h" + (mi > 0 ? " " + mi + " min" : "") : mi + " min");
            }
            return "Se reinicia " + Day(t) + ", " + t.ToString("H:mm", Es) + rel;
        }

        // «hace 12 min», «las 13:05», «el lunes a las 9:10»: detrás de «Datos de»
        public static string DataAge(DateTime t)
        {
            string a = Ago(t);
            return "Datos " + (a.StartsWith("a las") ? "de " + a.Substring(2) : a.StartsWith("el ") ? "d" + a : "de " + a);
        }

        public static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            if (d.TotalMinutes < 1) return "ahora";
            if (d.TotalMinutes < 60) return "hace " + (int)d.TotalMinutes + " min";
            if (t.Date == DateTime.Now.Date) return "a las " + t.ToString("H:mm", Es);
            if (d.TotalDays < 7) return "el " + Days[(int)t.DayOfWeek] + " a las " + t.ToString("H:mm", Es);
            return "el " + Short(t);
        }
    }

    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, int flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

        public static int DpiAt(Point p)
        {
            try
            {
                var mon = MonitorFromPoint(new POINT { X = p.X, Y = p.Y }, 2);
                uint x, y;
                if (GetDpiForMonitor(mon, 0, out x, out y) == 0 && x > 0) return (int)x;
            }
            catch { }
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) return (int)g.DpiX;
        }
    }
}
