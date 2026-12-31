using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ValleTokens
{
    // Un icono del reloj: Claude o Codex, con una barra de lo que le queda en su límite más apurado
    class Icono
    {
        public readonly NotifyIcon Bandeja = new NotifyIcon();
        readonly string app, nombre;
        Icon puesto;
        string pintado = "";

        public Icono(string app, ContextMenu menu, Action pulsar)
        {
            this.app = app; nombre = app == "codex" ? "Codex" : "Claude";
            Bandeja.ContextMenu = menu;
            Bandeja.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) pulsar(); };
        }

        public void Pintar(ServiceState st, bool claro, bool espera)
        {
            double usado = st == null ? -1 : st.Max;
            int lado = SystemInformation.SmallIconSize.Width;
            string clave = Math.Round(usado) + "|" + claro + "|" + espera + "|" + lado;
            if (clave != pintado)
            {
                pintado = clave;
                var antes = puesto;
                Bandeja.Icon = puesto = TrayIcon.Draw(app, usado, lado, claro, espera);
                if (antes != null) antes.Dispose();
            }
            string t = nombre + (espera ? " te espera" : st == null || st.Limits.Count == 0 ? "" : ": te queda");
            if (st != null) foreach (var l in st.Limits) t += "\n" + (l.Short == "5h" ? "Sesión" : l.Short == "sem" ? "Semana" : l.Short) + " " + Look.Pct(Look.Left(l.Percent));
            Bandeja.Text = t.Length > 63 ? t.Substring(0, 62) + "…" : t;      // Windows no admite más
        }
    }

    // Los iconos junto al reloj, la consulta periódica y los avisos
    class TrayApp : ApplicationContext
    {
        public readonly Model Model = new Model();
        public readonly Control Hilo = new Control();   // para volver al hilo principal desde los demás
        readonly Icono claude, codex;
        readonly Popup popup;
        readonly System.Windows.Forms.Timer timer, vigia;
        DateTime lastRun = DateTime.MinValue, credsSeen = DateTime.MinValue;
        Updater.Info pendingUpdate;
        bool balloonIsUpdate;

        public TrayApp(string mode)
        {
            var h = Hilo.Handle;
            Tema.Aplicacion();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.UnhandledException += (s, e) => { Log.Error("Excepción no controlada en la ventana", e.Exception); e.Handled = true; };
            popup = new Popup(this, Model);

            var menu = BuildMenu();
            claude = new Icono("claude", menu, Toggle);
            codex = new Icono("codex", menu, Toggle);
            PintarIconos();
            foreach (var i in new[] { claude, codex }) i.Bandeja.BalloonTipClicked += (s, e) => OnBalloonClick();
            bool hayCodex = Directory.Exists(CodexSource.Dir);
            claude.Bandeja.Visible = Directory.Exists(ClaudeSource.ConfigDir) || !hayCodex;
            codex.Bandeja.Visible = hayCodex;

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 30000;
            timer.Tick += (s, e) => Tick();
            timer.Start();
            // cada segundo: el punto rojo del que espera respuesta y si la barra ha pasado a clara u oscura
            vigia = new System.Windows.Forms.Timer();
            vigia.Interval = 1000;
            vigia.Tick += (s, e) => PintarIconos();
            vigia.Start();

            Listen(Program.ShowEvent, () => ShowPopup(Pagina.Uso));
            Listen(Program.QuitEvent, () => Quit());
            SystemEvents.PowerModeChanged += (s, e) => { if (e.Mode == PowerModes.Resume) Hilo.BeginInvoke(new Action(RefreshNow)); };

            RefreshNow();
            CheckResets(true);
            Avisos.Vigilar();
            // Las burbujas se pudieron activar desde la copia descargada, antes de instalar
            if (Installer.RunningInstalled && Conexion.PonerAlDia()) FaltaConfiar();

            if (mode == "novedades")
                Balloon("Actualizado a la " + Log.Version, Changelog.All[0].Title + ". Pulsa el icono para ver tu uso.", false);
            else if (mode == "bienvenida")
                Balloon("ValleTokens está junto al reloj", "Un icono por programa: el bichito es Claude. La barra de debajo es lo que te queda. Pulsa cualquiera para ver el detalle.", false);

            Later(1500, popup.Preparar);
            // que Windows 11 enseñe los iconos en la barra y no los esconda en la flecha (solo la primera vez)
            Later(4000, TrayPromote.Run);
            Later(60000, TrayPromote.Run);
            // las actualizaciones se buscan desde Tick (la primera, a los 30 s)
            Installer.CleanAside();
            Log.Info("Arranca ValleTokens " + Log.Version + (mode != "" ? " (" + mode + ")" : "") + ".");
        }

        void PintarIconos()
        {
            int esperan = Win.Esperando();
            bool claro = Tema.BarraEnClaro;
            claude.Pintar(Model.Claude, claro, (esperan & 1) != 0);
            codex.Pintar(Model.Codex, claro, (esperan & 2) != 0);
        }

        void Later(int ms, Action a)
        {
            var t = new System.Windows.Forms.Timer();
            t.Interval = ms;
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); a(); };
            t.Start();
        }

        void Listen(string name, Action a)
        {
            try
            {
                var ev = new EventWaitHandle(false, EventResetMode.AutoReset, name);
                ThreadPool.RegisterWaitForSingleObject(ev, (st, to) =>
                {
                    try { Hilo.BeginInvoke(a); } catch { }
                }, null, -1, false);
            }
            catch (Exception ex) { Log.Error("Escuchar " + name, ex); }
        }

        // Lo demás está en la ventana, en «Más»
        ContextMenu BuildMenu()
        {
            var m = new ContextMenu();
            m.MenuItems.Add(new MenuItem("Abrir", (s, e) => ShowPopup(Pagina.Uso)) { DefaultItem = true });
            m.MenuItems.Add("Más", (s, e) => ShowPopup(Pagina.Mas));
            m.MenuItems.Add("Salir", (s, e) => { Terminadas.Vaciar(); Quit(); });
            return m;
        }

        public void Probar()
        {
            Terminadas.Probar();
            System.Diagnostics.Process.Start(Conexion.Exe, Permisos.OrdenProbar);
        }

        public bool ToggleResets(bool on)
        {
            if (!Reinicios.Activar(on)) return false;
            Model.Resets = null;
            CheckResets(true);
            return true;
        }

        public void ToggleBubbles(string que, bool si)
        {
            try { if (Conexion.Poner(que, si)) FaltaConfiar(); }
            catch (Exception ex)
            {
                Log.Error("Activar o desactivar las burbujas", ex);
                Balloon("No se han podido cambiar los ajustes", ex.Message, false);
            }
        }

        void FaltaConfiar() { Balloon("Falta un paso en Codex", "En sus ajustes, abre Hooks y pulsa Confiar en los de ValleTokens. Hasta entonces, Codex sigue como siempre.", false, "codex"); }

        public void NoGuardado() { Balloon("No se ha podido guardar el cambio", "Se queda como estaba. Vuelve a intentarlo.", false); }

        void Toggle()
        {
            if (popup.IsVisible) { popup.HideNow(); return; }
            // al pulsar el icono con la ventana abierta, primero se cierra sola (pierde el foco): no reabrir
            if ((DateTime.Now - popup.LastHidden).TotalMilliseconds < 400) return;
            ShowPopup(Pagina.Uso);
        }

        public void ShowPopup(Pagina p)
        {
            popup.ShowNear(Cursor.Position, p);
            if ((DateTime.Now - lastRun).TotalSeconds > 60) RefreshNow();
        }

        void Tick()
        {
            int minutes = Math.Max(2, Settings.GetInt("refresh.minutes", 5));
            bool due = (DateTime.Now - lastRun).TotalMinutes >= minutes;
            // esperando a que se inicie sesión en Claude Code: mirar el archivo cada medio minuto
            if (!due && Model.Claude != null && Model.Claude.NeedsLogin)
            {
                try
                {
                    var t = File.GetLastWriteTime(ClaudeSource.CredentialsFile);
                    if (t != credsSeen && credsSeen != DateTime.MinValue) due = true;
                    credsSeen = t;
                }
                catch { }
            }
            if (due || SeHaReiniciado()) RefreshNow();
            else popup.Redraw(); // las horas cambian solas
            if (Updater.Due) CheckUpdates();
            CheckResets(false);
        }

        // Algún límite se ha reiniciado desde la última consulta: lo que se enseña ya no vale
        bool SeHaReiniciado()
        {
            return new[] { Model.Claude, Model.Codex }.Where(x => x != null).SelectMany(x => x.Limits)
                .Any(l => l.Resets.HasValue && l.Resets.Value.AddSeconds(20) < DateTime.Now && l.Resets.Value.AddSeconds(20) > lastRun);
        }

        void CheckResets(bool faltan)
        {
            Reinicios.Consultar(faltan, todo =>
            {
                try
                {
                    Hilo.BeginInvoke(new Action(() =>
                    {
                        if (!Reinicios.Activo) return;
                        Model.Resets = todo;
                        popup.Redraw();
                        if (Reinicios.Avisar(todo)) RefreshNow();
                    }));
                }
                catch { }
            });
        }

        public void RefreshNow()
        {
            if (Model.Busy) return;
            Model.Busy = true;
            lastRun = DateTime.Now;
            var th = new Thread(() =>
            {
                var c = Safe("Claude", ClaudeSource.Fetch);
                var x = Safe("Codex", CodexSource.Fetch);
                // los límites, en cuanto se saben: la primera cuenta de tokens puede tardar
                try { Hilo.BeginInvoke(new Action(() => Apply(c, x))); } catch { }
                TokenTotals t = null;
                try { t = ClaudeTokens.Count(); } catch (Exception ex) { Log.Error("Contar los tokens de Claude Code", ex); }
                try { Hilo.BeginInvoke(new Action(() => { if (t != null) Model.Tokens = t; Model.Busy = false; popup.Redraw(); })); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        static ServiceState Safe(string name, Func<ServiceState> f)
        {
            try { return f(); }
            catch (Exception ex)
            {
                Log.Error("Consultar " + name, ex);
                return new ServiceState { Name = name, Error = "No se ha podido consultar. Se reintentará." };
            }
        }

        // si una consulta falla, se siguen enseñando los últimos datos buenos
        static ServiceState Merge(ServiceState now, ServiceState before)
        {
            if (before != null && now.Limits.Count == 0 && !now.NeedsLogin && before.Limits.Count > 0)
            {
                now.Limits = before.Limits;
                now.Updated = before.Updated;
                now.Source = before.Source;
                if (now.Plan == null) now.Plan = before.Plan;
            }
            if (now.UsageUrl == null && before != null) now.UsageUrl = before.UsageUrl;
            return now;
        }

        void Apply(ServiceState c, ServiceState x)
        {
            Model.Claude = Merge(c, Model.Claude);
            Model.Codex = Merge(x, Model.Codex);
            PintarIconos();
            popup.Redraw();
            Alerts();
        }

        // un globo cuando a un límite le queda poco: al 20, al 10 y al 5 % (una vez por paso y ventana)
        void Alerts()
        {
            if (!Settings.GetBool("alerts", true)) return;
            var sent = new List<string>(Settings.Get("alerts.sent", "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
            bool hay = false;
            foreach (var st in new[] { Model.Claude, Model.Codex })
            {
                if (st == null || st.Source != "api") continue;
                var poco = new List<Limit>();
                foreach (var l in st.Limits)
                {
                    int th = Look.LevelOf(l.Percent);
                    if (th == 0) continue;
                    string key = st.Name + "/" + l.Short + "/" + (l.Resets.HasValue ? l.Resets.Value.ToString("yyyyMMddHH") : "") + "/" + th;
                    if (sent.Contains(key)) continue;
                    sent.Add(key);
                    poco.Add(l);
                }
                if (poco.Count == 0) continue;
                hay = true;
                // Uno por programa, desde su icono y con todos los límites a los que les queda poco
                if (poco.Count == 1)
                    Balloon(st.Name + ": te queda el " + Look.Pct(Look.Left(poco[0].Percent)) + " de " + DeQue(poco[0]), poco[0].Resets.HasValue ? Look.ResetText(poco[0].Resets.Value) + "." : "Pulsa para ver el detalle.", false, st.Name.ToLowerInvariant());
                else
                    Balloon(st.Name + ": te queda poco", string.Join("\n", poco.Select(l => J.Cap(Regex.Replace(DeQue(l), "^la ", "")) + ": " + Look.Pct(Look.Left(l.Percent)))), false, st.Name.ToLowerInvariant());
            }
            if (!hay) return;
            if (sent.Count > 40) sent = sent.Skip(sent.Count - 40).ToList();
            Settings.Set("alerts.sent", string.Join("|", sent));
            Settings.Save();
        }

        static string DeQue(Limit l) { return l.Short == "5h" ? "la sesión" : l.Short == "sem" ? "la semana" : l.Label; }

        // app: de qué icono sale; si da igual, del primero que esté a la vista
        void Balloon(string title, string text, bool update, string app = null)
        {
            balloonIsUpdate = update;
            var de = app == "codex" ? codex : claude;
            (de.Bandeja.Visible ? de : de == codex ? claude : codex).Bandeja.ShowBalloonTip(10000, title, text, ToolTipIcon.None);
        }

        void OnBalloonClick()
        {
            if (balloonIsUpdate && pendingUpdate != null) InstallUpdate(pendingUpdate);
            else ShowPopup(Pagina.Uso);
        }

        // ---------------------------------------------------------- actualizaciones

        // La búsqueda a mano está en «Novedades»
        void CheckUpdates()
        {
            Settings.Set("update.lastCheck", DateTime.UtcNow.Ticks.ToString());
            Settings.Save();
            Updater.CheckAsync(Hilo, (info, err) =>
            {
                if (info == null || info.Version == Settings.Get("update.skip", "")) return;
                pendingUpdate = info;
                Balloon("ValleTokens " + info.Version + " disponible", "Pulsa aquí para actualizar.", true);
            });
        }

        public void InstallUpdate(Updater.Info info)
        {
            Balloon("Descargando ValleTokens " + info.Version + "…", "Se instalará sola en unos segundos.", false);
            var th = new Thread(() =>
            {
                try
                {
                    string exe = Updater.Download(info, null);
                    Hilo.BeginInvoke(new Action(() => Updater.RunInstaller(exe)));
                }
                catch (Exception ex)
                {
                    Log.Error("Descargar la actualización", ex);
                    try { Hilo.BeginInvoke(new Action(() => Balloon("No se pudo actualizar", ex.Message, false))); } catch { }
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        public void Quit()
        {
            Log.Info("Se cierra ValleTokens.");
            foreach (var i in new[] { claude, codex }) { i.Bandeja.Visible = false; i.Bandeja.Dispose(); }
            ExitThread();
        }
    }

    // El dibujo del icono: la figura entera y, debajo, una barra con lo que queda. Todo sobre un cuadro de 16.
    static class TrayIcon
    {
        // Se pasa por el formato .ico: con GetHicon, Windows oscurece lo que es medio transparente
        public static Icon Draw(string app, double usado, int lado, bool claro, bool espera)
        {
            using (var bmp = Bitmap_(app, usado, lado, claro, espera))
            using (var m = new MemoryStream())
            {
                int mascara = (lado + 31) / 32 * 4 * lado, datos = lado * lado * 4;
                var w = new BinaryWriter(m);
                foreach (short v in new short[] { 0, 1, 1 }) w.Write(v);
                w.Write((byte)lado); w.Write((byte)lado); w.Write((short)0); w.Write((short)1); w.Write((short)32); w.Write(40 + datos + mascara); w.Write(22);
                w.Write(40); w.Write(lado); w.Write(lado * 2); w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(datos + mascara);
                for (int i = 0; i < 4; i++) w.Write(0);
                for (int y = lado - 1; y >= 0; y--) for (int x = 0; x < lado; x++) w.Write(bmp.GetPixel(x, y).ToArgb());
                w.Write(new byte[mascara]);
                m.Position = 0;
                return new Icon(m, lado, lado);
            }
        }

        // usado: lo gastado del límite más alto, -1 si no se sabe; claro: la barra de tareas es clara; espera: con punto rojo
        public static Bitmap Bitmap_(string app, double usado, int lado, bool claro, bool espera)
        {
            float u = lado / 16f;
            var tinta = claro ? Color.FromArgb(18, 19, 22) : Color.FromArgb(244, 244, 242);
            var bmp = new Bitmap(lado, lado, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                if (app == "claude") Figuras.PintarBichito(g, u, espera ? 3 : 2);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                if (app != "claude") Figuras.PintarCodex(g, new RectangleF(1.5f * u, 0, 13 * u, 13 * u), tinta);
                float y = (float)Math.Round(14 * u), alto = lado - y, ancho = 14 * u;
                int n = Look.LevelOf(usado);
                var c = n == 3 ? Color.FromArgb(229, 72, 77) : n > 0 ? claro ? Color.FromArgb(208, 122, 0) : Color.FromArgb(240, 169, 59) : tinta;
                using (var b = new SolidBrush(Color.FromArgb(n > 0 ? 110 : claro ? 64 : 80, c))) using (var p = Redondo(new RectangleF(u, y, ancho, alto))) g.FillPath(b, p);
                if (usado >= 0 && usado < 100)
                    using (var b = new SolidBrush(c)) using (var p = Redondo(new RectangleF(u, y, Math.Max(alto, ancho * (float)Look.Left(usado) / 100), alto))) g.FillPath(b, p);
            }
            if (!espera) return bmp;
            // el punto, separado de la figura por un borde transparente
            float cx = 13.2f * u, cy = 2.8f * u, r = 2.7f * u;
            for (int py = 0; py < lado; py++)
                for (int px = 0; px < lado; px++)
                {
                    double d = Math.Sqrt((px + 0.5 - cx) * (px + 0.5 - cx) + (py + 0.5 - cy) * (py + 0.5 - cy)) - r - 0.7 * u + 0.5;
                    if (d >= 1) continue;
                    var c = bmp.GetPixel(px, py);
                    bmp.SetPixel(px, py, Color.FromArgb((int)(c.A * Math.Max(0, d)), c));
                }
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (var b = new SolidBrush(Color.FromArgb(229, 72, 77))) g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
            }
            return bmp;
        }

        static GraphicsPath Redondo(RectangleF r)
        {
            var p = new GraphicsPath();
            float d = Math.Min(r.Width, r.Height);
            p.AddArc(r.X, r.Y, d, d, 90, 180);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 180);
            p.CloseFigure();
            return p;
        }
    }

    // Windows 11 esconde los iconos nuevos en la flecha. Si el usuario no ha decidido nada sobre los nuestros
    // (no existe IsPromoted), se ponen a la vista una vez. Windows los apunta por separado, un poco después de salir.
    static class TrayPromote
    {
        public static void Run()
        {
            try
            {
                string exe = Application.ExecutablePath;
                if (Settings.Get("tray.promoted2", "") == exe) return;
                int vistos = 0;
                using (var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"))
                {
                    if (root == null) return;
                    foreach (var name in root.GetSubKeyNames())
                        using (var k = root.OpenSubKey(name, true))
                        {
                            if (k == null) continue;
                            string path = k.GetValue("ExecutablePath") as string;
                            if (path == null || !Matches(path, exe)) continue;
                            if (k.GetValue("IsPromoted") == null)
                            {
                                k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                                Log.Info("Icono puesto a la vista en la barra de tareas.");
                            }
                            vistos++;
                        }
                    if (vistos < 2) return;
                    Settings.Set("tray.promoted2", exe);
                    Settings.Save();
                }
            }
            catch (Exception ex) { Log.Error("Poner el icono a la vista", ex); }
        }

        // Windows guarda la ruta a veces con la carpeta conocida como GUID ({F1B32785-…}\Programs\…)
        static bool Matches(string stored, string exe)
        {
            if (string.Equals(stored, exe, StringComparison.OrdinalIgnoreCase)) return true;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string expanded = stored.Replace("{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}", local);
            return string.Equals(expanded, exe, StringComparison.OrdinalIgnoreCase);
        }
    }
}
