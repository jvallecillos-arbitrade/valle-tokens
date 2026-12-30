using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ValleTokens
{
    // Lo que enseña la ventana
    class Model
    {
        public ServiceState Claude, Codex;
        public TokenTotals Tokens;
        public Dictionary<string, Reinicio> Resets;    // null si no se han pedido
        public bool Busy;
    }

    // Ventana que sale junto al reloj al pulsar el icono. Se dibuja a mano, en píxeles reales del monitor
    // (la app es PerMonitorV2), así que se ve nítida con cualquier escala.
    class Popup : Form
    {
        public const int BaseWidth = 340;
        readonly TrayApp app;
        float s = 1f;
        readonly List<Hit> hits = new List<Hit>();
        int hover = -1;
        bool anchorBottom = true;
        public DateTime LastHidden = DateTime.MinValue;

        public class Hit { public Rectangle R; public Action A; }

        public Popup(TrayApp app)
        {
            this.app = app;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Look.Bg;
            DoubleBuffered = true;
            KeyPreview = true;
            Text = "ValleTokens";
            Size = new Size(BaseWidth, 300);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000;   // CS_DROPSHADOW
                cp.ExStyle |= 0x80;         // WS_EX_TOOLWINDOW: ni barra de tareas ni Alt+Tab
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.RoundCorners(Handle, Look.Border);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            HideNow();
        }

        public void HideNow()
        {
            if (!Visible) return;
            Hide();
            LastHidden = DateTime.Now;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) HideNow();
            else if (e.KeyCode == Keys.F5) app.RefreshNow(true);
        }

        // la coloca encima del reloj del monitor donde está el ratón
        public void ShowNear(Point cursor)
        {
            var scr = Screen.FromPoint(cursor);
            s = Native.DpiAt(cursor) / 96f;
            int w = (int)Math.Round(BaseWidth * s);
            int h = Measure(w);
            var wa = scr.WorkingArea;
            var b = scr.Bounds;
            int m = (int)Math.Round(12 * s);
            int x, y;
            if (wa.Bottom < b.Bottom) { y = wa.Bottom - h - m; anchorBottom = true; }          // barra abajo
            else if (wa.Top > b.Top) { y = wa.Top + m; anchorBottom = false; }                 // barra arriba
            else { y = Math.Min(Math.Max(cursor.Y - h / 2, wa.Top + m), wa.Bottom - h - m); anchorBottom = false; }
            if (wa.Right < b.Right) x = wa.Right - w - m;                                     // barra a la derecha
            else if (wa.Left > b.Left) x = wa.Left + m;                                       // barra a la izquierda
            else x = Math.Min(Math.Max(cursor.X - w / 2, wa.Left + m), wa.Right - w - m);
            Bounds = new Rectangle(x, y, w, h);
            Show();
            Activate();
            Native.SetForegroundWindow(Handle);
        }

        int Measure(int w)
        {
            using (var bmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(bmp))
                return Look.Render(g, app.Model, w, s, null, -1, null, null);
        }

        // los datos han cambiado
        public void Redraw()
        {
            if (!Visible) return;
            int h = Measure(Width);
            if (h != Height)
            {
                int bottom = Bottom;
                Height = h;
                if (anchorBottom) Top = bottom - h;
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            hits.Clear();
            Look.Render(e.Graphics, app.Model, ClientSize.Width, s, hits, hover, () => app.RefreshNow(true), () => app.ShowMenu(this));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = -1;
            for (int i = 0; i < hits.Count; i++) if (hits[i].R.Contains(e.Location)) { h = i; break; }
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            if (h != hover) { hover = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover != -1) { hover = -1; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            foreach (var h in hits)
                if (h.R.Contains(e.Location) && h.A != null) { h.A(); return; }
        }
    }

    // Dibujo de la ventana (también lo usan las pruebas para sacar capturas)
    static class Look
    {
        public static readonly Color Bg = Color.FromArgb(32, 32, 32);
        public static readonly Color Border = Color.FromArgb(64, 64, 64);
        public static readonly Color Fg = Color.FromArgb(242, 242, 242);
        public static readonly Color Dim = Color.FromArgb(158, 158, 158);
        static readonly Color Track = Color.FromArgb(62, 62, 62);
        public static readonly Color Line = Color.FromArgb(52, 52, 52);
        static readonly Color Bar = Color.FromArgb(230, 230, 230);
        public static readonly Color Orange = Color.FromArgb(245, 166, 35);
        public static readonly Color Red = Color.FromArgb(255, 99, 88);
        public static readonly Color HoverBg = Color.FromArgb(58, 58, 58);
        static readonly CultureInfo Es = new CultureInfo("es-ES");

        public static readonly Color Yellow = Color.FromArgb(242, 208, 75);

        // Código de color según lo que QUEDA de un límite: 0 normal, 1 amarillo, 2 naranja, 3 rojo.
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

        public static Color Level(double p)
        {
            switch (LevelOf(p)) { case 3: return Red; case 2: return Orange; case 1: return Yellow; default: return Bar; }
        }

        public static int Render(Graphics g, Model m, int width, float s, List<Popup.Hit> hits, int hover, Action refresh, Action menu)
        {
            Func<float, int> S = v => (int)Math.Round(v * s);
            int P = S(18), x = P, w = width - 2 * P, y = S(16);
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            using (var fTitle = new Font("Segoe UI", 15.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fLabel = new Font("Segoe UI", 14f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var fPct = new Font("Segoe UI", 14f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fSmall = new Font("Segoe UI", 12f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var fLink = new Font("Segoe UI", 12.5f * s, FontStyle.Underline, GraphicsUnit.Pixel))
            using (var fIcon = new Font(Native.IconFont, 14f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                var services = new[] { m.Claude ?? new ServiceState { Name = "Claude" }, m.Codex ?? new ServiceState { Name = "Codex" } };
                for (int si = 0; si < services.Length; si++)
                {
                    var st = services[si];
                    if (si > 0) y = Separator(g, x, w, y, s);
                    int fw = Figuras.Pintar(g, st.Name, x, y + S(1), S(20));
                    TextRenderer.DrawText(g, st.Name, fTitle, new Point(x + (fw > 0 ? fw + S(10) : 0), y), Fg, flags);
                    if (!string.IsNullOrEmpty(st.Plan))
                        TextRenderer.DrawText(g, st.Plan, fSmall, new Rectangle(x, y + Ascent(fTitle) - Ascent(fSmall), w, S(18)), Dim, flags | TextFormatFlags.Right);
                    y += S(32);
                    // el porcentaje va centrado en su línea: lo pequeño que lo acompaña se apoya en su misma base
                    int small = (S(20) - TextRenderer.MeasureText(g, "0", fPct, Size.Empty, flags).Height) / 2 + Ascent(fPct) - Ascent(fSmall);
                    foreach (var l in st.Limits)
                    {
                        // «65 % gastado» a la derecha: el número en grande y la palabra en pequeño
                        var c = Level(l.Percent);
                        int usedW = TextRenderer.MeasureText(g, "gastado", fSmall, Size.Empty, flags).Width;
                        TextRenderer.DrawText(g, "gastado", fSmall, new Rectangle(x, y + small, w, S(20)), Dim, flags | TextFormatFlags.Right);
                        int pctRight = w - usedW - S(5);
                        int pctW = TextRenderer.MeasureText(g, Pct(l.Percent), fPct, Size.Empty, flags).Width;
                        TextRenderer.DrawText(g, Pct(l.Percent), fPct, new Rectangle(x, y, pctRight, S(20)), LevelOf(l.Percent) > 0 ? c : Fg, flags | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                        TextRenderer.DrawText(g, l.Label, fLabel, new Rectangle(x, y, pctRight - pctW - S(8), S(20)), Fg, flags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                        y += S(25);
                        DrawBar(g, new Rectangle(x, y, w, Math.Max(3, S(6))), l.Percent, c);
                        y += S(11);
                        // debajo: cuándo se reinicia a la izquierda y lo que queda a la derecha
                        string left = "Te queda el " + Pct(Math.Max(0, 100 - l.Percent));
                        int leftW = TextRenderer.MeasureText(g, left, fSmall, Size.Empty, flags).Width;
                        TextRenderer.DrawText(g, left, fSmall, new Rectangle(x, y, w, S(18)), Dim, flags | TextFormatFlags.Right);
                        if (l.Resets != null)
                            TextRenderer.DrawText(g, ResetText(l.Resets.Value, true), fSmall, new Rectangle(x, y, w - leftW - S(10), S(18)), Dim, flags | TextFormatFlags.EndEllipsis);
                        y += S(18);
                        y += S(12);
                    }
                    if (!string.IsNullOrEmpty(st.Error))
                    {
                        var sz = TextRenderer.MeasureText(g, st.Error, fSmall, new Size(w, 1000), flags | TextFormatFlags.WordBreak);
                        TextRenderer.DrawText(g, st.Error, fSmall, new Rectangle(x, y, w, sz.Height), Dim, flags | TextFormatFlags.WordBreak);
                        y += sz.Height + S(8);
                        if (st.ActionLabel != null)
                        {
                            y = Button(g, st.ActionLabel, fLabel, x, y, s, hits, hover, st.Action);
                            y += S(12);
                        }
                    }
                    else if (st.Limits.Count == 0)
                    {
                        TextRenderer.DrawText(g, "Consultando…", fSmall, new Point(x, y), Dim, flags);
                        y += S(22);
                    }
                    Reinicio extra;
                    if (m.Resets != null && m.Resets.TryGetValue(st.Name.ToLowerInvariant(), out extra)) y = DrawReset(g, extra, fLabel, fSmall, x, y, w, s) + S(12);
                }

                if (m.Tokens != null && m.Tokens.Any)
                {
                    y = Separator(g, x, w, y, s);
                    TextRenderer.DrawText(g, "Tokens de Claude Code hoy", fLabel, new Rectangle(x, y, w - S(80), S(20)), Fg, flags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, Tokens(m.Tokens.Today), fPct, new Rectangle(x, y, w, S(20)), Fg, flags | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                    y += S(24);
                    TextRenderer.DrawText(g, "Últimos 7 días, en este equipo", fSmall, new Rectangle(x, y, w - S(80), S(18)), Dim, flags | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, Tokens(m.Tokens.Week), fSmall, new Rectangle(x, y, w, S(18)), Dim, flags | TextFormatFlags.Right);
                    y += S(30);
                }

                // pie: cuándo se actualizó, enlaces y botones
                y = Separator(g, x, w, y, s);
                var ages = new List<string>();
                foreach (var st in services)
                {
                    if (st.Updated == DateTime.MinValue) ages.Add(st.Name + ": sin datos");
                    else if (st.Source == "escritorio") ages.Add(st.Name + ": datos de la app de Claude, " + Ago(st.Updated));
                    else ages.Add(st.Name + " actualizado " + Ago(st.Updated));
                }
                // lo normal es que los dos sean de la misma consulta: con decirlo una vez basta
                if (ages[0].Replace(services[0].Name, "") == ages[1].Replace(services[1].Name, "") && services[0].Updated != DateTime.MinValue)
                    ages = new List<string> { "Actualizado " + Ago(services[0].Updated) };
                // botones de actualizar y de menú, a la derecha del pie y centrados con su texto
                int ib = S(36), iy = ages.Count == 1 ? y - S(8) : y, ty = iy + (ib - ages.Count * S(18)) / 2;
                foreach (var t in ages)
                {
                    TextRenderer.DrawText(g, t, fSmall, new Rectangle(x, ty, w - 2 * ib - S(8), S(18)), Dim, flags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    ty += S(18);
                }
                y = iy + ib;
                int edge = S(10);   // el dibujo del botón es más pequeño que su zona: así queda a ras del margen
                var rMenu = new Rectangle(x + w - ib + edge, iy, ib, ib);
                var rRefresh = new Rectangle(rMenu.X - ib, iy, ib, ib);
                IconButton(g, m.Busy ? "" : "", fIcon, rRefresh, hits, hover, refresh);
                IconButton(g, "", fIcon, rMenu, hits, hover, menu);

                y += S(ages.Count == 1 ? 4 : 10);
                int lx = Link(g, "Uso en claude.ai", fLink, x, y, s, hits, hover, Opener(services[0].UsageUrl));
                Link(g, "Uso en ChatGPT", fLink, lx + S(20), y, s, hits, hover, Opener(services[1].UsageUrl));
                y += S(20);
                if (m.Resets != null)
                {
                    y += S(6);
                    Link(g, "Reinicios extra: datos de The Reset Index", fLink, x, y, s, hits, hover, Opener(Reinicios.Web));
                    y += S(20);
                }
                y += S(14);
            }
            return y;
        }

        // reinicio extra: el anunciado, bien visible; el último y lo que quizá venga, en pequeño
        static int DrawReset(Graphics g, Reinicio r, Font fLabel, Font fSmall, int x, int y, int w, float s)
        {
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            Func<string, string, Font, Color, int, int> line = (left, right, f, c, h) =>
            {
                TextRenderer.DrawText(g, left, f, new Point(x, y), c, flags);
                TextRenderer.DrawText(g, right, fSmall, new Rectangle(x, y + Ascent(f) - Ascent(fSmall), w, (int)Math.Round(18 * s)), c, flags | TextFormatFlags.Right);
                return y + (int)Math.Round(h * s);
            };
            if (r.Anunciado) y = line("Reinicio extra", r.Proximo.HasValue ? Before(r.Proximo.Value) : "anunciado, sin hora", fLabel, Fg, 24);
            else if (r.Tarde) y = line("Reinicio extra", "anunciado, aún no ha llegado", fLabel, Fg, 24);
            if (r.Ultimo.HasValue) y = line("Último reinicio extra", Day(r.Ultimo.Value) + (r.UltimoSinHora || (DateTime.Now - r.Ultimo.Value).TotalDays > 7 ? "" : ", " + r.Ultimo.Value.ToString("H:mm", Es)), fSmall, Dim, 18);
            if (r.Supuesto) y = line("Quizá haya otro", (r.Desde.Value <= DateTime.Now ? "hasta el " : "del " + Short(r.Desde.Value) + " al ") + Short(r.Hasta.Value), fSmall, Dim, 18);
            return y;
        }

        static string Short(DateTime t) { return t.Day + " de " + Months[t.Month - 1]; }

        static string Day(DateTime t)
        {
            int days = (int)(t.Date - DateTime.Now.Date).TotalDays;
            return days == 0 ? "hoy" : days == -1 ? "ayer" : days == 1 ? "mañana" : Math.Abs(days) < 7 ? "el " + Days[(int)t.DayOfWeek] : "el " + Short(t);
        }

        // «hoy, antes de las 20:00»: la hora que dan es el límite de lo prometido
        public static string Before(DateTime t) { return Day(t) + ", antes de la" + (t.Hour == 1 ? " " : "s ") + t.ToString("H:mm", Es); }

        static int Ascent(Font f) { return (int)Math.Round(f.Size * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style)); }

        static Action Opener(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            return () => { try { System.Diagnostics.Process.Start(url); } catch (Exception ex) { Log.Error("Abrir " + url, ex); } };
        }

        static int Separator(Graphics g, int x, int w, int y, float s)
        {
            y += (int)Math.Round(4 * s);
            using (var p = new Pen(Line, Math.Max(1f, s))) g.DrawLine(p, x, y, x + w, y);
            return y + (int)Math.Round(16 * s);
        }

        static void DrawBar(Graphics g, Rectangle r, double pct, Color c)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Track)) using (var path = Round(r, r.Height / 2f)) g.FillPath(b, path);
            double f = Math.Max(0, Math.Min(1, pct / 100.0));
            int fw = (int)Math.Round(r.Width * f);
            if (fw > 0)
            {
                fw = Math.Max(fw, r.Height);
                using (var b = new SolidBrush(c)) using (var path = Round(new Rectangle(r.X, r.Y, fw, r.Height), r.Height / 2f)) g.FillPath(b, path);
            }
            g.SmoothingMode = old;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static int Link(Graphics g, string text, Font f, int x, int y, float s, List<Popup.Hit> hits, int hover, Action a)
        {
            var sz = TextRenderer.MeasureText(g, text, f, Size.Empty, TextFormatFlags.NoPadding);
            var r = new Rectangle(x, y, sz.Width, sz.Height);
            bool hot = hits != null && hover == hits.Count;
            TextRenderer.DrawText(g, text, f, r, hot ? Color.White : Color.FromArgb(214, 214, 214), TextFormatFlags.NoPadding);
            // se puede pulsar un poco por fuera de la letra
            if (hits != null) hits.Add(new Popup.Hit { R = Rectangle.Inflate(r, (int)(6 * s), (int)(8 * s)), A = a });
            return x + sz.Width;
        }

        static int Button(Graphics g, string text, Font f, int x, int y, float s, List<Popup.Hit> hits, int hover, Action a)
        {
            var sz = TextRenderer.MeasureText(g, text, f, Size.Empty, TextFormatFlags.NoPadding);
            var r = new Rectangle(x, y, sz.Width + (int)Math.Round(32 * s), (int)Math.Round(40 * s));
            bool hot = hits != null && hover == hits.Count;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(hot ? Color.White : Color.FromArgb(232, 232, 232)))
            using (var p = Round(r, 6 * s)) g.FillPath(b, p);
            g.SmoothingMode = old;
            TextRenderer.DrawText(g, text, f, r, Color.FromArgb(24, 24, 24), TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (hits != null) hits.Add(new Popup.Hit { R = r, A = a });
            return r.Bottom;
        }

        static void IconButton(Graphics g, string glyph, Font f, Rectangle r, List<Popup.Hit> hits, int hover, Action a)
        {
            bool hot = hits != null && hover == hits.Count;
            if (hot)
            {
                var old = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(HoverBg)) using (var p = Round(r, r.Height / 4f)) g.FillPath(b, p);
                g.SmoothingMode = old;
            }
            TextRenderer.DrawText(g, glyph, f, r, hot ? Color.White : Dim, TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (hits != null) hits.Add(new Popup.Hit { R = r, A = a });
        }

        public static string Pct(double p) { return Math.Round(p).ToString("0", Es) + " %"; }

        public static string Tokens(long v)
        {
            if (v >= 1000000000) return (v / 1e9).ToString("0.0#", Es) + " mil M";
            if (v >= 1000000) return (v / 1e6).ToString(v >= 100000000 ? "0" : "0.0", Es) + " M";
            if (v >= 1000) return (v / 1e3).ToString("0", Es) + " k";
            return v.ToString(Es);
        }

        static readonly string[] Days = { "domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado" };
        static readonly string[] Months = { "ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic" };

        // versión corta para la ventana: «Se reinicia en 2 h 32 min (0:16)» o «Se reinicia el jueves, 10:00»
        public static string ResetText(DateTime t, bool compact)
        {
            if (!compact) return ResetText(t);
            var left = t - DateTime.Now;
            if (left.TotalMinutes < 1) return "Se reinicia ahora";
            if (left.TotalHours < 24)
            {
                int h = (int)left.TotalHours, mi = (int)Math.Ceiling(left.TotalMinutes - h * 60);
                if (mi == 60) { h++; mi = 0; }
                return "Se reinicia en " + (h > 0 ? h + " h" + (mi > 0 ? " " + mi + " min" : "") : mi + " min") + " (" + t.ToString("H:mm", Es) + ")";
            }
            int days = (int)(t.Date - DateTime.Now.Date).TotalDays;
            string day = days == 1 ? "mañana" : days < 7 ? "el " + Days[(int)t.DayOfWeek] : "el " + t.Day + " " + Months[t.Month - 1];
            return "Se reinicia " + day + ", " + t.ToString("H:mm", Es);
        }

        public static string ResetText(DateTime t)
        {
            var now = DateTime.Now;
            string hm = t.ToString("H:mm", Es);
            int days = (int)(t.Date - now.Date).TotalDays;
            string day = days <= 0 ? "hoy" : days == 1 ? "mañana" : days < 7 ? "el " + Days[(int)t.DayOfWeek] : "el " + t.Day + " de " + Months[t.Month - 1];
            var left = t - now;
            string rel = "";
            if (left.TotalMinutes < 1) rel = "";
            else if (left.TotalHours < 24)
            {
                int h = (int)left.TotalHours, mi = (int)Math.Ceiling(left.TotalMinutes - h * 60);
                if (mi == 60) { h++; mi = 0; }
                rel = " · en " + (h > 0 ? h + " h" + (mi > 0 ? " " + mi + " min" : "") : mi + " min");
            }
            if (left.TotalMinutes < 1) return "Se reinicia ahora";
            return "Se reinicia " + day + ", " + hm + rel;
        }

        public static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            if (d.TotalMinutes < 1) return "ahora";
            if (d.TotalMinutes < 60) return "hace " + (int)d.TotalMinutes + " min";
            if (t.Date == DateTime.Now.Date) return "a las " + t.ToString("H:mm", Es);
            if (d.TotalDays < 7) return "el " + Days[(int)t.DayOfWeek] + " a las " + t.ToString("H:mm", Es);
            return "el " + t.Day + " de " + Months[t.Month - 1];
        }
    }

    static class Native
    {
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, int flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);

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

        // esquinas redondeadas y borde de Windows 11 (en Windows 10 no hace nada)
        public static void RoundCorners(IntPtr h, Color border)
        {
            try
            {
                int dark = 1; DwmSetWindowAttribute(h, 20, ref dark, 4);
                int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4);
                int c = border.R | border.G << 8 | border.B << 16; DwmSetWindowAttribute(h, 34, ref c, 4);
            }
            catch { }
        }

        // ventanas normales de WinForms (Acerca de): con escala de sistema, que WinForms no sabe de PerMonitorV2
        public static void WithSystemDpi(Action a)
        {
            IntPtr old = IntPtr.Zero;
            try { old = SetThreadDpiAwarenessContext(new IntPtr(-2)); } catch { }
            try { a(); }
            finally { if (old != IntPtr.Zero) try { SetThreadDpiAwarenessContext(old); } catch { } }
        }

        static string iconFont;
        public static string IconFont
        {
            get
            {
                if (iconFont != null) return iconFont;
                iconFont = "Segoe MDL2 Assets";
                using (var fonts = new System.Drawing.Text.InstalledFontCollection())
                    foreach (var f in fonts.Families) if (f.Name == "Segoe Fluent Icons") { iconFont = f.Name; break; }
                return iconFont;
            }
        }
    }
}
