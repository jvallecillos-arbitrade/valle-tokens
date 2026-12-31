using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("ValleTokens")]
[assembly: AssemblyProduct("ValleTokens")]
[assembly: AssemblyDescription("Lo que te queda de Claude y de Codex, junto al reloj")]
[assembly: AssemblyCompany("ValleTokens")]
[assembly: AssemblyCopyright("ValleTokens")]
// sin esto, .NET usa el manejo antiguo de rutas y no admite las de más de 260 caracteres (\\?\)
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyVersion("1.1.1.0")]
[assembly: AssemblyFileVersion("1.1.1.0")]

namespace ValleTokens
{
    static class Program
    {
        public const string MutexName = @"Local\ValleTokens.Instancia";
        public const string ShowEvent = @"Local\ValleTokens.Mostrar";
        public const string QuitEvent = @"Local\ValleTokens.Salir";

        [STAThread]
        static int Main(string[] args)
        {
            // lanzado por Claude o por Codex para preguntar por un permiso: ni instalación, ni icono, ni mensajes
            if (Permisos.EsOrden(args)) return Permisos.Ejecutar(args);

            Log.HookExceptions();
            var a = new HashSet<string>(args.Select(x => x.ToLowerInvariant()));

            string test = Environment.GetEnvironmentVariable("VALLETOKENS_TEST");
            if (!string.IsNullOrEmpty(test)) { Tests.Run(test); return 0; }

            if (a.Contains("/uninstall"))
            {
                if (!Installer.Uninstall())
                {
                    if (File.Exists(Installer.InstalledExe)) Process.Start(Installer.InstalledExe);
                    return 1;
                }
                MessageBox.Show("ValleTokens se ha desinstalado.", "ValleTokens", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            if (a.Contains("/install")) return InstallAndStart();

            // abierto desde fuera de la carpeta de instalación (la descarga): ofrecer instalar o actualizar
            if (!Installer.RunningInstalled && !a.Contains("/portable"))
            {
                string inst = Installer.IsInstalled ? Installer.InstalledVersion : "";
                if (inst == "" || Updater.IsNewer(Log.Version, inst))
                {
                    string q = inst == ""
                        ? "¿Instalar ValleTokens en este equipo?\n\nSe queda junto al reloj, arranca con Windows y se actualiza sola. No necesita permisos de administrador."
                        : "Tienes instalada la " + inst + ". ¿Actualizar a la " + Log.Version + "?";
                    var r = MessageBox.Show(q, "ValleTokens", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (r == DialogResult.Yes) return InstallAndStart();
                }
                else if (File.Exists(Installer.InstalledExe))
                {
                    // ya está instalada esta versión (o una más nueva): abrir esa
                    Process.Start(Installer.InstalledExe);
                    return 0;
                }
            }

            string mode = a.Contains("/novedades") ? "novedades" : a.Contains("/bienvenida") ? "bienvenida" : "";
            bool created;
            using (var m = new Mutex(true, MutexName, out created))
            {
                if (!created)
                {
                    // ya está abierta: que enseñe la ventana (y pueda ponerse delante)
                    try { AllowSetForegroundWindow(-1); } catch { }
                    try { using (var ev = EventWaitHandle.OpenExisting(ShowEvent)) ev.Set(); } catch { }
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp(mode));
                GC.KeepAlive(m);
            }
            return 0;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(int pid);

        static int InstallAndStart()
        {
            try
            {
                string before = Installer.Install();
                string mode = before == "" ? "/bienvenida" : before != Log.Version ? "/novedades" : "";
                Process.Start(Installer.InstalledExe, mode);
                return 0;
            }
            catch (Exception ex)
            {
                Log.Error("Instalar", ex);
                MessageBox.Show("No se pudo instalar ValleTokens:\n\n" + ex.Message, "ValleTokens", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
        }
    }

    // VALLETOKENS_TEST=<carpeta>: consulta de verdad, dibuja la ventana y los iconos en PNG y escribe datos.txt
    static class Tests
    {
        public static void Run(string dir)
        {
            Directory.CreateDirectory(dir);
            var sb = new StringBuilder();
            sb.AppendLine("ValleTokens " + Log.Version + " · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            var sw = Stopwatch.StartNew();
            ServiceState c, x;
            try { c = ClaudeSource.Fetch(); } catch (Exception ex) { c = new ServiceState { Name = "Claude", Error = ex.GetType().Name + ": " + ex.Message }; }
            sb.AppendLine("Claude en " + sw.ElapsedMilliseconds + " ms");
            sw.Restart();
            try { x = CodexSource.Fetch(); } catch (Exception ex) { x = new ServiceState { Name = "Codex", Error = ex.GetType().Name + ": " + ex.Message }; }
            sb.AppendLine("Codex en " + sw.ElapsedMilliseconds + " ms");
            sw.Restart();
            var t = ClaudeTokens.Count();
            sb.AppendLine("Tokens (primera lectura) en " + sw.ElapsedMilliseconds + " ms");
            sw.Restart();
            ClaudeTokens.Count();
            sb.AppendLine("Tokens (con caché) en " + sw.ElapsedMilliseconds + " ms");
            sb.AppendLine("Conversación que crece: " + ClaudeTokens.Probar(Path.Combine(dir, "conversacion.jsonl")));
            sb.AppendLine("Claude Code más nueva: " + (ClaudeSource.FindCli() ?? "(ninguna)"));
            foreach (var st in new[] { c, x }) Describe(sb, st);
            sb.AppendLine("Tokens: hoy " + t.Today + " (" + Look.Tokens(t.Today) + "), 7 días " + t.Week + " (" + Look.Tokens(t.Week) + ")");

            // análisis de respuestas de ejemplo
            var demo = new ServiceState { Name = "Claude" };
            ClaudeSource.Parse(J.Parse("{\"five_hour\":{\"utilization\":26.0,\"resets_at\":\"2026-12-14T22:20:00+00:00\"},\"seven_day\":{\"utilization\":64,\"resets_at\":\"2026-12-20T00:00:00Z\"},\"seven_day_opus\":{\"utilization\":0,\"resets_at\":null},\"seven_day_fable\":{\"utilization\":73,\"resets_at\":\"2026-12-20T00:00:00Z\"},\"seven_day_oauth_apps\":null,\"extra_usage\":{\"is_enabled\":false}}"), demo);
            sb.AppendLine("Ejemplo Claude: " + string.Join(" | ", demo.Limits.Select(l => l.Label + " " + l.Percent + " " + l.Resets)));

            var real = new Model { Claude = c, Codex = x, Tokens = t };
            Tema.Aplicacion();
            foreach (bool claro in new[] { true, false })
            {
                Tema.Poner(claro);
                string t2 = claro ? "" : "-oscuro";
                Foto(real, Pagina.Uso, 1, Path.Combine(dir, "ventana" + t2 + ".png"));
                Foto(real, Pagina.Mas, 1, Path.Combine(dir, "mas" + t2 + ".png"));
                Foto(real, Pagina.Novedades, 1, Path.Combine(dir, "novedades" + t2 + ".png"));
            }
            Tema.Poner(true);
            Foto(real, Pagina.Uso, 1.5, Path.Combine(dir, "ventana-150.png"));

            var now = DateTime.Now;
            var sample = new Model
            {
                Claude = new ServiceState
                {
                    Name = "Claude", Plan = "Plan Max", Updated = now, Source = "api",
                    Limits = new List<Limit>
                    {
                        new Limit { Label = "Sesión de 5 horas", Short = "5h", Percent = 26, Resets = now.AddHours(3).AddMinutes(35) },
                        new Limit { Label = "Semana", Short = "sem", Percent = 64, Resets = now.Date.AddDays(5).AddHours(1) },
                        new Limit { Label = "Fable esta semana", Short = "Fable", Percent = 85, Resets = now.Date.AddDays(5).AddHours(1) },
                    }
                },
                Codex = new ServiceState
                {
                    Name = "Codex", Plan = "Plan Team", Updated = now.AddMinutes(-3), Source = "api",
                    Limits = new List<Limit>
                    {
                        new Limit { Label = "Sesión de 5 horas", Short = "5h", Percent = 93, Resets = now.AddMinutes(48) },
                        new Limit { Label = "Semana", Short = "sem", Percent = 97, Resets = now.Date.AddDays(4).AddHours(10).AddMinutes(23) },
                    }
                },
                Tokens = new TokenTotals { Any = true, Today = 45200000, Week = 310000000 },
                Resets = new Dictionary<string, Reinicio> { { "codex", new Reinicio { App = "codex", Estado = "announced", Proximo = now.Date.AddDays(1).AddHours(1) } } }
            };
            Foto(sample, Pagina.Uso, 1, Path.Combine(dir, "ejemplo.png"));
            sample.Claude = new ServiceState
            {
                Name = "Claude", NeedsLogin = true, ActionLabel = "Iniciar sesión en Claude Code",
                Error = "Para leer tu uso, inicia sesión una vez en Claude Code de terminal con tu cuenta de Claude."
            };
            sample.Tokens = null;
            sample.Codex.Updated = now.AddMinutes(-25);
            Foto(sample, Pagina.Uso, 1.25, Path.Combine(dir, "ejemplo-sin-sesion.png"));

            // iconos junto al reloj, sobre barra oscura y clara; la última pareja, esperando respuesta
            var values = new double[] { -1, 26, 64, 85, 97, 64 };
            var sizes = new[] { 16, 20, 24, 32 };
            using (var bmp = new Bitmap(values.Length * 80 + 10, sizes.Length * 2 * 40 + 10))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(28, 28, 28));
                using (var light = new SolidBrush(Color.FromArgb(238, 238, 238))) g.FillRectangle(light, 0, sizes.Length * 40 + 5, bmp.Width, sizes.Length * 40 + 5);
                for (int k = 0; k < sizes.Length * 2 * values.Length * 2; k++)
                {
                    int vi = k / 2 % values.Length, fila = k / 2 / values.Length;
                    using (var ic = TrayIcon.Bitmap_(k % 2 == 0 ? "claude" : "codex", values[vi], sizes[fila % sizes.Length], fila >= sizes.Length, vi == values.Length - 1))
                        g.DrawImageUnscaled(ic, 10 + k % (2 * values.Length) * 40, 10 + fila * 40);
                }
                bmp.Save(Path.Combine(dir, "iconos.png"), ImageFormat.Png);
            }
            File.WriteAllText(Path.Combine(dir, "datos.txt"), sb.ToString(), new UTF8Encoding(false));
        }

        static void Describe(StringBuilder sb, ServiceState st)
        {
            sb.AppendLine("--- " + st.Name + (st.Plan != null ? " (" + st.Plan + ")" : "") + " origen=" + st.Source + " sesión=" + (st.NeedsLogin ? "falta" : "ok"));
            if (st.Error != null) sb.AppendLine("  aviso: " + st.Error);
            foreach (var l in st.Limits) sb.AppendLine("  " + l.Label + " [" + l.Short + "]: " + l.Percent + " %, " + (l.Resets.HasValue ? Look.ResetText(l.Resets.Value) : "sin hora"));
        }

        static void Foto(Model m, Pagina p, double escala, string archivo) { Guardar(Popup.Foto(m, p, escala), archivo); }

        public static void Guardar(System.Windows.Media.Imaging.BitmapSource b, string archivo)
        {
            var e = new System.Windows.Media.Imaging.PngBitmapEncoder();
            e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b));
            using (var f = File.Create(archivo)) e.Save(f);
        }
    }
}
