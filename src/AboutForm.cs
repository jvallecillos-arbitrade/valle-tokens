using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace ValleTokens
{
    // Novedades de cada versión. Cada versión nueva lleva su entrada ARRIBA y sube AssemblyVersion en Program.cs.
    static class Changelog
    {
        public class Entry
        {
            public string Version, Date, Title;
            public string[] Items;
        }

        public static readonly Entry[] All =
        {
            new Entry
            {
                Version = "1.1.0", Date = "30 de diciembre de 2026", Title = "Los permisos y los avisos de fin, en una burbuja fija",
                Items = new[]
                {
                    "Cuando Claude Code o Codex necesitan tu permiso, sale una burbuja a la derecha que se queda hasta que respondes: Permitir, Denegar o abrir la aplicación.",
                    "También sirve para contestar las preguntas de Claude y aprobar sus planes.",
                    "Nunca decide sola: si algo falla, la aplicación pregunta en su ventana, como siempre.",
                    "Cuando una sesión de Claude Code o de Codex termina, sale un aviso con su título y cómo acaba su respuesta. Se queda hasta que entras en ella, y con un clic te lleva allí.",
                    "El bichito de Claude y el icono de Codex, animados, para saber de un vistazo quién te llama. Si Windows tiene las animaciones quitadas, se quedan quietos.",
                    "Avisa cuando Claude o Codex anuncian o hacen un reinicio extra de los límites para todos, y lo enseña en la ventana del uso. Los datos son de The Reset Index (theresetcompany.ai).",
                    "Las tres cosas vienen desactivadas. Se activan con el clic derecho en el icono. En Codex hay que confiar en las dos primeras una vez, en sus ajustes, en Hooks.",
                    "La ventana del uso, más limpia: iconos de Claude y de Codex, una sola línea para la hora de los datos y enlaces y botones más fáciles de pulsar.",
                }
            },
            new Entry
            {
                Version = "1.0.1", Date = "14 de diciembre de 2026", Title = "Código de color y más claro lo que queda",
                Items = new[]
                {
                    "Código de color según lo que te queda de cada límite: amarillo con el 20 % o menos, naranja con el 10 % y rojo con el 5 %. Se ve en las barras, en el porcentaje y en el icono.",
                    "Avisa cada vez que un límite cambia de color.",
                    "Cada límite dice «gastado» junto al porcentaje y, debajo, cuánto te queda.",
                    "La hora de reinicio, más corta: «Se reinicia en 2 h 32 min (0:16)».",
                    "Con el clic derecho en el icono puedes elegir si su número es lo gastado (sube hasta 100) o lo que te queda (baja hasta 0).",
                    "Al pasar el ratón por el icono, el desglose dice si es lo gastado o lo que queda.",
                }
            },
            new Entry
            {
                Version = "1.0.0", Date = "14 de diciembre de 2026", Title = "Primera versión",
                Items = new[]
                {
                    "Icono junto al reloj con el porcentaje más alto que llevas gastado, en verde, naranja o rojo.",
                    "Al pulsarlo: los límites de 5 horas y semanales de Claude (y los de cada modelo) y de Codex, con la hora a la que se reinician.",
                    "Tokens de Claude Code gastados hoy y en los últimos 7 días en este equipo.",
                    "Avisa al pasar del 80 % y del 95 % de un límite.",
                    "Se actualiza sola desde GitHub.",
                }
            },
        };
    }

    class AboutForm : Form
    {
        static AboutForm open;
        readonly TrayApp app;
        readonly Label status;
        readonly Button check;
        Updater.Info found;

        public static void ShowAbout(TrayApp app)
        {
            if (open != null && !open.IsDisposed) { open.Activate(); return; }
            Native.WithSystemDpi(() =>
            {
                open = new AboutForm(app);
                open.ShowDialog();
                open.Dispose();
                open = null;
            });
        }

        AboutForm(TrayApp app)
        {
            this.app = app;
            Text = "Acerca de ValleTokens";
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 430);
            BackColor = Color.FromArgb(32, 32, 32);
            ForeColor = Color.FromArgb(240, 240, 240);
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            var title = new Label { Text = "ValleTokens " + Log.Version, Font = new Font("Segoe UI", 15f, FontStyle.Bold), AutoSize = true, Location = new Point(20, 16) };
            string inst = Installer.InstalledVersion;
            var sub = new Label
            {
                Text = "Lo que te queda de Claude y de Codex, junto al reloj.\r\n" +
                       (Installer.RunningInstalled || inst == Log.Version ? "Instalada en " + Installer.InstallDir : inst != "" ? "Tienes instalada la " + inst + " y esta es la " + Log.Version : "Sin instalar (se está usando desde " + Application.StartupPath + ")"),
                AutoSize = false, Location = new Point(22, 54), Size = new Size(480, 40), ForeColor = Color.FromArgb(170, 170, 170)
            };
            var notes = new TextBox
            {
                Multiline = true, ReadOnly = true, TabStop = false, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(44, 44, 44), ForeColor = Color.FromArgb(235, 235, 235),
                Location = new Point(22, 100), Size = new Size(476, 250), Text = Notes()
            };
            status = new Label { AutoSize = false, Location = new Point(22, 362), Size = new Size(300, 44), ForeColor = Color.FromArgb(170, 170, 170), TextAlign = ContentAlignment.MiddleLeft };
            check = MakeButton("Buscar actualizaciones", new Point(330, 370), 168);
            check.Click += (s, e) => OnCheck();
            var close = MakeButton("Cerrar", new Point(330, 370), 0);
            close.Visible = false;
            CancelButton = close;
            close.Click += (s, e) => Close();
            Controls.AddRange(new Control[] { title, sub, notes, status, check, close });
        }

        static Button MakeButton(string text, Point p, int w)
        {
            var b = new Button
            {
                Text = text, Location = p, Size = new Size(Math.Max(w, 80), 32), FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(58, 58, 58), ForeColor = Color.White
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(80, 80, 80);
            return b;
        }

        static string Notes()
        {
            var sb = new StringBuilder();
            foreach (var e in Changelog.All)
            {
                sb.Append(e.Version).Append(": ").Append(e.Title).Append(" (").Append(e.Date).Append(")\r\n");
                foreach (var i in e.Items) sb.Append("  • ").Append(i).Append("\r\n");
                sb.Append("\r\n");
            }
            sb.Append("Los datos salen de las sesiones de Claude Code y de Codex de este equipo y se piden solo a Anthropic y a OpenAI. ")
              .Append("Esos puntos de consulta no están documentados y pueden cambiar.\r\n\r\n")
              .Append("Registro: ").Append(Log.File_);
            return sb.ToString();
        }

        void OnCheck()
        {
            if (found != null)
            {
                app.InstallUpdate(found);
                Close();
                return;
            }
            check.Enabled = false;
            status.Text = "Buscando…";
            Updater.CheckAsync(this, (info, err) =>
            {
                if (IsDisposed) return;
                check.Enabled = true;
                if (err != null) status.Text = "No se pudo buscar: " + err.Message;
                else if (info == null) status.Text = "Tienes la última versión.";
                else
                {
                    found = info;
                    status.Text = "Hay una versión nueva: la " + info.Version + ".";
                    check.Text = "Instalar la " + info.Version;
                }
            });
        }
    }
}
