using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ValleTokens
{
    // El icono junto al reloj, la consulta periódica y los avisos
    class TrayApp : ApplicationContext
    {
        public readonly Model Model = new Model();
        readonly NotifyIcon icon;
        readonly Popup popup;
        readonly System.Windows.Forms.Timer timer;
        readonly ContextMenu menu;
        MenuItem miAutostart, miAlerts, miPermissions, miFinished, miResets;
        Icon currentIcon;
        DateTime lastRun = DateTime.MinValue, credsSeen = DateTime.MinValue;
        Updater.Info pendingUpdate;
        bool balloonIsUpdate;

        public TrayApp(string mode)
        {
            popup = new Popup(this);
            var h = popup.Handle; // crea la ventana para poder usar BeginInvoke desde otros hilos

            menu = BuildMenu();
            icon = new NotifyIcon();
            icon.Text = "ValleTokens";
            SetIcon(-1);
            icon.ContextMenu = menu;
            icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Toggle(); };
            icon.BalloonTipClicked += (s, e) => OnBalloonClick();
            icon.Visible = true;

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 30000;
            timer.Tick += (s, e) => Tick();
            timer.Start();

            Listen(Program.ShowEvent, () => ShowPopup());
            Listen(Program.QuitEvent, () => Quit());
            SystemEvents.PowerModeChanged += (s, e) => { if (e.Mode == PowerModes.Resume) popup.BeginInvoke(new Action(() => RefreshNow(false))); };

            RefreshNow(false);
            CheckResets();
            Avisos.Vigilar();

            if (mode == "novedades")
                Balloon("Actualizado a la " + Log.Version, Changelog.All[0].Title + ". Pulsa el icono para ver tu uso.", false);
            else if (mode == "bienvenida")
                Balloon("ValleTokens está junto al reloj", "El número del icono es lo que llevas gastado de tu límite más alto. Púlsalo para ver el detalle.", false);

            // que Windows 11 enseñe el icono en la barra y no lo esconda en la flecha (solo la primera vez)
            Later(4000, TrayPromote.Run);
            Later(60000, TrayPromote.Run);
            // las actualizaciones se buscan desde Tick (la primera, a los 30 s)
            Installer.CleanAside();
            Log.Info("Arranca ValleTokens " + Log.Version + (mode != "" ? " (" + mode + ")" : "") + ".");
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
                    try { popup.BeginInvoke(a); } catch { }
                }, null, -1, false);
            }
            catch (Exception ex) { Log.Error("Escuchar " + name, ex); }
        }

        ContextMenu BuildMenu()
        {
            var m = new ContextMenu();
            var show = new MenuItem("Mostrar el uso", (s, e) => ShowPopup());
            show.DefaultItem = true;
            m.MenuItems.Add(show);
            m.MenuItems.Add("Actualizar ahora", (s, e) => RefreshNow(true));
            m.MenuItems.Add("Uso en claude.ai", (s, e) => Open("https://claude.ai/settings/usage"));
            m.MenuItems.Add("Uso de Codex en ChatGPT", (s, e) => Open("https://chatgpt.com/codex/settings/usage"));
            m.MenuItems.Add("-");
            miPermissions = new MenuItem("Pedirme los permisos en una burbuja", (s, e) => ToggleBubbles(!Conexion.ConPermisos, Conexion.ConTerminadas));
            miFinished = new MenuItem("Avisarme cuando termine una sesión", (s, e) => ToggleBubbles(Conexion.ConPermisos, !Conexion.ConTerminadas));
            miAlerts = new MenuItem("Avisarme cuando un límite cambie de color", (s, e) =>
            {
                Settings.SetBool("alerts", !Settings.GetBool("alerts", true));
                Settings.Save();
            });
            m.MenuItems.Add(miPermissions);
            miResets = new MenuItem("Avisarme de los reinicios extra", (s, e) =>
            {
                Reinicios.Activar(!Reinicios.Activo);
                Model.Resets = null;
                popup.Redraw();
                CheckResets();
            });
            m.MenuItems.Add(miFinished);
            m.MenuItems.Add(miResets);
            m.MenuItems.Add(miAlerts);
            m.MenuItems.Add("Probar las burbujas", (s, e) =>
            {
                Terminadas.Probar();
                System.Diagnostics.Process.Start(Conexion.Exe, Permisos.OrdenProbar);
            });
            m.MenuItems.Add("-");
            var miUsed = new MenuItem("Lo gastado (sube hasta 100)", (s, e) => SetIconMode(false));
            var miLeft = new MenuItem("Lo que te queda (baja hasta 0)", (s, e) => SetIconMode(true));
            miUsed.RadioCheck = miLeft.RadioCheck = true;
            m.MenuItems.Add(new MenuItem("Número del icono", new[] { miUsed, miLeft }));
            miAutostart = new MenuItem("Arrancar con Windows", (s, e) =>
            {
                bool on = !Installer.Autostart;
                Installer.SetAutostart(on);
                Settings.SetBool("autostart", on);
                Settings.Save();
            });
            m.MenuItems.Add(miAutostart);
            m.MenuItems.Add("Iniciar sesión en Claude Code…", (s, e) => ClaudeSource.StartLogin());
            m.MenuItems.Add("-");
            m.MenuItems.Add("Buscar actualizaciones", (s, e) => CheckUpdates(true));
            m.MenuItems.Add("Acerca de ValleTokens y novedades…", (s, e) => AboutForm.ShowAbout(this));
            m.MenuItems.Add("Salir", (s, e) => Quit());
            m.Popup += (s, e) =>
            {
                miPermissions.Checked = Conexion.ConPermisos;
                miFinished.Checked = Conexion.ConTerminadas;
                miResets.Checked = Reinicios.Activo;
                miAlerts.Checked = Settings.GetBool("alerts", true);
                miLeft.Checked = IconShowsLeft;
                miUsed.Checked = !IconShowsLeft;
                miAutostart.Checked = Installer.Autostart;
                miAutostart.Enabled = Installer.IsInstalled;
            };
            return m;
        }

        void ToggleBubbles(bool permissions, bool finished)
        {
            try
            {
                if (Conexion.Poner(permissions, finished))
                    Balloon("Falta un paso en Codex", "En sus ajustes, abre Hooks y pulsa Confiar en los de ValleTokens. Hasta entonces, Codex sigue como siempre.", false);
            }
            catch (Exception ex)
            {
                Log.Error("Activar o desactivar las burbujas", ex);
                Balloon("No se han podido cambiar los ajustes", ex.Message, false);
            }
        }

        public void ShowMenu(Control c)
        {
            var p = c.PointToClient(Cursor.Position);
            menu.Show(c, p);
        }

        static void Open(string url)
        {
            try { System.Diagnostics.Process.Start(url); } catch (Exception ex) { Log.Error("Abrir " + url, ex); }
        }

        void Toggle()
        {
            if (popup.Visible) { popup.HideNow(); return; }
            // al pulsar el icono con la ventana abierta, primero se cierra sola (pierde el foco): no reabrir
            if ((DateTime.Now - popup.LastHidden).TotalMilliseconds < 400) return;
            ShowPopup();
        }

        public void ShowPopup()
        {
            popup.ShowNear(Cursor.Position);
            if ((DateTime.Now - lastRun).TotalSeconds > 60) RefreshNow(false);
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
            if (due) RefreshNow(false);
            else if (popup.Visible) popup.Redraw(); // los «hace N min» y las cuentas atrás
            if (Updater.Due) CheckUpdates(false);
            CheckResets();
        }

        void CheckResets()
        {
            Reinicios.Consultar(todo =>
            {
                try
                {
                    popup.BeginInvoke(new Action(() =>
                    {
                        if (!Reinicios.Activo) return;
                        Model.Resets = todo;
                        popup.Redraw();
                        if (Reinicios.Avisar(todo)) RefreshNow(false);
                    }));
                }
                catch { }
            });
        }

        public void RefreshNow(bool manual)
        {
            if (Model.Busy) return;
            Model.Busy = true;
            lastRun = DateTime.Now;
            popup.Redraw();
            var th = new Thread(() =>
            {
                var c = Safe("Claude", ClaudeSource.Fetch);
                var x = Safe("Codex", CodexSource.Fetch);
                TokenTotals t = null;
                try { t = ClaudeTokens.Count(); } catch (Exception ex) { Log.Error("Contar los tokens de Claude Code", ex); }
                try { popup.BeginInvoke(new Action(() => Apply(c, x, t))); } catch { }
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
                return new ServiceState { Name = name, Error = "No se ha podido consultar (" + ex.Message + "). Se reintentará." };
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

        void Apply(ServiceState c, ServiceState x, TokenTotals t)
        {
            Model.Claude = Merge(c, Model.Claude);
            Model.Codex = Merge(x, Model.Codex);
            if (t != null) Model.Tokens = t;
            Model.Busy = false;
            double max = Math.Max(Model.Claude.Max, Model.Codex.Max);
            SetIcon(max);
            icon.Text = Tip();
            popup.Redraw();
            Alerts();
        }

        static bool IconShowsLeft { get { return Settings.Get("icon.show", "gastado") == "queda"; } }

        void SetIconMode(bool left)
        {
            Settings.Set("icon.show", left ? "queda" : "gastado");
            Settings.Save();
            SetIcon(Model.Claude == null || Model.Codex == null ? -1 : Math.Max(Model.Claude.Max, Model.Codex.Max));
            icon.Text = Tip();
        }

        void SetIcon(double max)
        {
            var old = currentIcon;
            currentIcon = TrayIcon.Draw(max, SystemInformation.SmallIconSize.Width, IconShowsLeft);
            icon.Icon = currentIcon;
            if (old != null) old.Dispose();
        }

        // texto al pasar el ratón (Windows corta a 63 caracteres)
        string Tip()
        {
            bool left = IconShowsLeft;
            var parts = new List<string>();
            foreach (var st in new[] { Model.Claude, Model.Codex })
            {
                if (st == null || st.Limits.Count == 0) continue;
                parts.Add(st.Name + " " + string.Join(" · ", st.Limits.Select(l => l.Short + " " + Math.Round(left ? Math.Max(0, 100 - l.Percent) : l.Percent) + "%")));
            }
            string t = parts.Count == 0 ? "ValleTokens" : (left ? "Te queda:" : "Gastado:") + "\n" + string.Join("\n", parts);
            return t.Length > 63 ? t.Substring(0, 62) + "…" : t;
        }

        // un globo cuando un límite pasa a amarillo, naranja o rojo (una vez por color y ventana)
        void Alerts()
        {
            if (!Settings.GetBool("alerts", true)) return;
            var sent = new List<string>(Settings.Get("alerts.sent", "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
            string title = null, text = null;
            double worst = 0;
            foreach (var st in new[] { Model.Claude, Model.Codex })
            {
                if (st == null || st.Source != "api") continue;
                foreach (var l in st.Limits)
                {
                    // un aviso cada vez que el límite cambia de color (amarillo, naranja, rojo)
                    int th = Look.LevelOf(l.Percent);
                    if (th == 0) continue;
                    string key = st.Name + "/" + l.Short + "/" + (l.Resets.HasValue ? l.Resets.Value.ToString("yyyyMMddHH") : "") + "/" + th;
                    if (sent.Contains(key)) continue;
                    sent.Add(key);
                    if (l.Percent > worst)
                    {
                        worst = l.Percent;
                        title = st.Name + ": te queda el " + Look.Pct(Math.Max(0, 100 - l.Percent)) + " de " + (l.Label == "Semana" ? "la semana" : l.Label.Substring(0, 1).ToLowerInvariant() + l.Label.Substring(1));
                        text = l.Resets.HasValue ? Look.ResetText(l.Resets.Value) + "." : "Pulsa para ver el detalle.";
                    }
                }
            }
            if (title == null) return;
            if (sent.Count > 40) sent = sent.Skip(sent.Count - 40).ToList();
            Settings.Set("alerts.sent", string.Join("|", sent));
            Settings.Save();
            Balloon(title, text, false);
        }

        void Balloon(string title, string text, bool update)
        {
            balloonIsUpdate = update;
            icon.ShowBalloonTip(10000, title, text, ToolTipIcon.None);
        }

        void OnBalloonClick()
        {
            if (balloonIsUpdate && pendingUpdate != null) InstallUpdate(pendingUpdate);
            else ShowPopup();
        }

        // ---------------------------------------------------------- actualizaciones

        public void CheckUpdates(bool manual)
        {
            if (!manual && !Updater.Auto) return;
            Settings.Set("update.lastCheck", DateTime.UtcNow.Ticks.ToString());
            Settings.Save();
            Updater.CheckAsync(popup, (info, err) =>
            {
                if (info != null)
                {
                    pendingUpdate = info;
                    Balloon("ValleTokens " + info.Version + " disponible", "Pulsa aquí para actualizar.", true);
                }
                else if (manual)
                    Balloon(err != null ? "No se pudo buscar actualizaciones" : "ValleTokens está al día", err != null ? err.Message : "Tienes la última versión (" + Log.Version + ").", false);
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
                    popup.BeginInvoke(new Action(() => Updater.RunInstaller(exe)));
                }
                catch (Exception ex)
                {
                    Log.Error("Descargar la actualización", ex);
                    try { popup.BeginInvoke(new Action(() => Balloon("No se pudo actualizar", ex.Message, false))); } catch { }
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        public void Quit()
        {
            Log.Info("Se cierra ValleTokens.");
            icon.Visible = false;
            icon.Dispose();
            ExitThread();
        }
    }

    // El icono junto al reloj: el porcentaje más alto, sobre verde, naranja o rojo
    static class TrayIcon
    {
        // pct = lo gastado del límite más alto; si left, el número es lo que queda (el color sigue a lo gastado)
        public static Icon Draw(double pct, int size, bool left)
        {
            using (var bmp = Bitmap_(pct, size, left))
            {
                IntPtr h = bmp.GetHicon();
                var ic = (Icon)Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return ic;
            }
        }

        public static Bitmap Bitmap_(double pct, int size) { return Bitmap_(pct, size, false); }

        public static Bitmap Bitmap_(double pct, int size, bool left)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                int lv = Look.LevelOf(pct);
                Color bg = pct < 0 ? Color.FromArgb(110, 110, 110) : lv == 3 ? Color.FromArgb(214, 52, 44) : lv == 2 ? Color.FromArgb(232, 120, 0) : lv == 1 ? Color.FromArgb(236, 196, 40) : Color.FromArgb(38, 130, 72);
                Brush fg = lv == 1 ? Brushes.Black : Brushes.White; // sobre amarillo, el blanco no se lee
                using (var b = new SolidBrush(bg))
                using (var path = Look.Round(new RectangleF(0, 0, size, size), size * 0.24f))
                    g.FillPath(b, path);
                string t = pct < 0 ? "–" : left ? ((int)Math.Round(Math.Max(0, 100 - pct))).ToString() : pct >= 99.5 ? "!" : ((int)Math.Round(pct)).ToString();
                if (t == "100") t = "99";
                float em = size * (t.Length >= 2 ? 0.66f : 0.8f);
                using (var gp = new GraphicsPath())
                using (var ff = new FontFamily("Segoe UI"))
                {
                    gp.AddString(t, ff, (int)FontStyle.Bold, em, Point.Empty, StringFormat.GenericTypographic);
                    var bb = gp.GetBounds();
                    float maxW = size * 0.86f;
                    float k = bb.Width > maxW ? maxW / bb.Width : 1f;
                    using (var mx = new Matrix())
                    {
                        mx.Translate(size / 2f, size / 2f);
                        mx.Scale(k, k);
                        mx.Translate(-(bb.X + bb.Width / 2f), -(bb.Y + bb.Height / 2f));
                        gp.Transform(mx);
                    }
                    g.FillPath(fg, gp);
                }
            }
            return bmp;
        }
    }

    // Windows 11 esconde los iconos nuevos en la flecha. Si el usuario no ha decidido nada sobre el nuestro
    // (no existe IsPromoted), se pone a la vista una vez.
    static class TrayPromote
    {
        public static void Run()
        {
            try
            {
                string exe = Application.ExecutablePath;
                if (Settings.Get("tray.promoted", "") == exe) return;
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
                            Settings.Set("tray.promoted", exe);
                            Settings.Save();
                            return;
                        }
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
