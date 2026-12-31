using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ValleTokens
{
    // Instala solo para el usuario actual, sin administrador, en %LOCALAPPDATA%\Programs\ValleTokens
    static class Installer
    {
        public const string AppName = "ValleTokens";
        const string ExeName = "ValleTokens.exe";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ValleTokens";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string InstallDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\ValleTokens"); } }
        public static string InstalledExe { get { return Path.Combine(InstallDir, ExeName); } }
        static string StartMenuLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk"); } }

        public static bool IsInstalled
        {
            get
            {
                if (!File.Exists(InstalledExe)) return false;
                using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey)) return k != null;
            }
        }

        public static bool RunningInstalled
        {
            get { return string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase); }
        }

        // versión del exe instalado ("" si no hay)
        public static string InstalledVersion
        {
            get
            {
                try
                {
                    if (!File.Exists(InstalledExe)) return "";
                    var v = FileVersionInfo.GetVersionInfo(InstalledExe);
                    return v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart;
                }
                catch { return ""; }
            }
        }

        // devuelve la versión que había antes ("" si no había)
        public static string Install()
        {
            string before = IsInstalled ? InstalledVersion : "";
            Log.Info("Instalando en " + InstallDir + (before != "" ? " (había la " + before + ")" : "") + ".");
            Directory.CreateDirectory(InstallDir);
            StopRunning();
            if (!RunningInstalled) CopyExe(Application.ExecutablePath, InstalledExe);
            string exe = InstalledExe;
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("DisplayVersion", Application.ProductVersion);
                k.SetValue("Publisher", AppName);
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + exe + "\" /uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            }
            CreateShortcut(StartMenuLink, exe);
            SetAutostart(Settings.GetBool("autostart", true));
            Log.Info("Instalación terminada.");
            return before;
        }

        // false si no se ha podido y se deja como estaba
        public static bool Uninstall()
        {
            Log.Info("Desinstalando.");
            StopRunning();
            // Lo primero, que Claude y Codex dejen de llamar a un programa que ya no va a estar
            List<string> mal;
            while ((mal = Conexion.Quitar()).Count > 0)
            {
                var r = MessageBox.Show(string.Join("\n", mal) + "\n\nSi se desinstala así, seguirán llamando a un programa que ya no está.\n\nAnular: no desinstalar.\nReintentar: volver a probar.\nOmitir: desinstalar de todas formas.",
                    "ValleTokens", MessageBoxButtons.AbortRetryIgnore, MessageBoxIcon.Warning);
                if (r == DialogResult.Abort) { Log.Info("Desinstalación anulada."); return false; }
                if (r == DialogResult.Ignore) break;
            }
            // Las burbujas abiertas se cierran solas al quitarlas, sin contestar. Hasta entonces, el programa está en uso.
            for (int i = 0; i < 60 && Win.Burbujas().Count > 0; i++) Thread.Sleep(100);
            Terminadas.Vaciar();
            SetAutostart(false);
            try { File.Delete(StartMenuLink); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            DeleteFolderLater(InstallDir);
            return true;
        }

        public static bool Autostart
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(AppName) != null;
            }
        }

        public static bool SetAutostart(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(AppName, "\"" + InstalledExe + "\"");
                    else k.DeleteValue(AppName, false);
                }
                Log.Info("Arrancar con Windows: " + (on ? "sí" : "no") + ".");
                return true;
            }
            catch (Exception ex) { Log.Error("Cambiar el arranque con Windows", ex); return false; }
        }

        // cierra el ValleTokens que esté en marcha (para poder sustituir el exe)
        public static void StopRunning()
        {
            try
            {
                using (var ev = EventWaitHandle.OpenExisting(Program.QuitEvent)) ev.Set();
            }
            catch (WaitHandleCannotBeOpenedException) { return; }
            catch (Exception ex) { Log.Error("Avisar al ValleTokens abierto", ex); return; }
            for (int i = 0; i < 60; i++)
            {
                Mutex m;
                if (!Mutex.TryOpenExisting(Program.MutexName, out m)) return;
                m.Dispose();
                Thread.Sleep(100);
            }
            Log.Warn("El ValleTokens abierto no se ha cerrado a tiempo.");
        }

        // si el instalado está en uso, Windows no deja sobrescribirlo pero sí cambiarle el nombre
        static void CopyExe(string src, string dst)
        {
            try { File.Copy(src, dst, true); return; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            string aside = dst + ".anterior-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            File.Move(dst, aside);
            File.Copy(src, dst, true);
            Log.Info("El exe instalado estaba en uso: se apartó como " + Path.GetFileName(aside) + ".");
        }

        public static void CleanAside()
        {
            try
            {
                if (!Directory.Exists(InstallDir)) return;
                foreach (var f in Directory.GetFiles(InstallDir, ExeName + ".anterior-*"))
                    try { File.Delete(f); } catch { }
            }
            catch { }
        }

        static void DeleteFolderLater(string dir)
        {
            try
            {
                // Lo intenta durante medio minuto, por si algo tarda en cerrarse
                var psi = new ProcessStartInfo("cmd.exe", "/c for /l %i in (1,1,15) do if exist \"" + dir + "\" (ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + dir + "\")");
                psi.WorkingDirectory = Path.GetTempPath();      // desde dentro de la carpeta no se podría borrar
                psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch (Exception ex) { Log.Error("Borrar la carpeta " + dir, ex); }
        }

        static void CreateShortcut(string lnk, string target)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(target) });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "Lo que te queda de Claude y de Codex" });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                Marshal.FinalReleaseComObject(sc);
                Marshal.FinalReleaseComObject(shell);
            }
            catch (Exception ex) { Log.Error("Crear el acceso directo " + lnk, ex); }
        }
    }
}
