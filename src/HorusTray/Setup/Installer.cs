using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using HorusTray.Core;
using HorusTray.Util;

namespace HorusTray.Setup
{
    /// <summary>
    /// Per-user installation (no admin rights): copies the exe to %LOCALAPPDATA%\Programs\HorusTray and registers
    /// autostart (HKCU Run), an "Installed apps" entry (HKCU Uninstall) and a Start menu shortcut.
    /// </summary>
    internal static class Installer
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppInfo.Name;

        public static string ShortcutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppInfo.Name + ".lnk");

        // ------------------------------------------------------------------ install / update
        public static int Install(bool quiet, bool launch)
        {
            try
            {
                var previous = InstalledVersion();
                var src = AppInfo.ExePath;
                var dest = AppInfo.InstalledExe;
                Directory.CreateDirectory(AppInfo.InstallDir);

                Instance.StopRunning(TimeSpan.FromSeconds(10));
                RemoveLegacyScript();
                if (!string.Equals(src, Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase)) CopyWithRetry(src, dest);
                TryDelete(dest + ".old");

                SetAutostart(true);
                RegisterUninstallEntry();
                CreateShortcut();

                if (launch)
                {
                    var arg = previous == null ? "--first-run" : "--updated";
                    Process.Start(new ProcessStartInfo(dest, arg) { UseShellExecute = false, WorkingDirectory = AppInfo.InstallDir });
                }
                return 0;
            }
            catch (Exception ex)
            {
                Log.Error("Install", ex);
                if (!quiet) MessageBox.Show(L.T("install_failed", ex.Message), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static void CopyWithRetry(string src, string dest)
        {
            for (var i = 0; i < 20; i++)
            {
                try { File.Copy(src, dest, true); return; }
                catch (IOException) { Thread.Sleep(250); }
                catch (UnauthorizedAccessException) { Thread.Sleep(250); }
            }
            // Still locked: a running exe can be renamed but not overwritten.
            TryDelete(dest + ".old");
            File.Move(dest, dest + ".old");
            File.Copy(src, dest, true);
        }

        public static Version InstalledVersion()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                    return k?.GetValue("DisplayVersion") is string v && Version.TryParse(v, out var ver) ? ver : null;
            }
            catch { return null; }
        }

        // ------------------------------------------------------------------ autostart
        public static void SetAutostart(bool enabled)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (enabled) k.SetValue(AppInfo.Name, "\"" + AppInfo.InstalledExe + "\" --autostart");
                    else if (k.GetValue(AppInfo.Name) != null) k.DeleteValue(AppInfo.Name, false);
                }
            }
            catch (Exception ex) { Log.Error("Autostart", ex); }
        }

        // ------------------------------------------------------------------ "Installed apps" entry
        private static void RegisterUninstallEntry()
        {
            var exe = AppInfo.InstalledExe;
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", AppInfo.Name);
                k.SetValue("DisplayVersion", AppInfo.VersionText);
                k.SetValue("Publisher", AppInfo.Publisher);
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("InstallLocation", AppInfo.InstallDir);
                k.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + exe + "\" --uninstall --quiet");
                k.SetValue("URLInfoAbout", AppInfo.RepoUrl);
                k.SetValue("HelpLink", AppInfo.RepoUrl + "#readme");
                k.SetValue("URLUpdateInfo", AppInfo.RepoUrl + "/releases");
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                try { k.SetValue("EstimatedSize", (int)Math.Max(1, new FileInfo(exe).Length / 1024), RegistryValueKind.DWord); } catch { }
            }
        }

        // ------------------------------------------------------------------ Start menu shortcut (WScript.Shell, late bound)
        private static void CreateShortcut()
        {
            object shell = null, link = null;
            try
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                shell = Activator.CreateInstance(t);
                link = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { ShortcutPath });
                var lt = link.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { AppInfo.InstalledExe });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { AppInfo.InstallDir });
                lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, link, new object[] { AppInfo.InstalledExe + ",0" });
                lt.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { "HorusTray - keeps every notification area icon visible" });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            }
            catch (Exception ex) { Log.Error("Shortcut", ex); }
            finally
            {
                if (link != null && Marshal.IsComObject(link)) Marshal.ReleaseComObject(link);
                if (shell != null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
            }
        }

        // ------------------------------------------------------------------ uninstall
        public static int Uninstall(bool quiet)
        {
            if (!quiet && MessageBox.Show(L.T("uninstall_confirm"), L.T("uninstall_title"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK)
                return 2;
            try
            {
                Instance.StopRunning(TimeSpan.FromSeconds(10));
                SetAutostart(false);
                TrayPromoter.SetWindows10ShowAll(false);
                try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch (Exception ex) { Log.Error("Uninstall key", ex); }
                Settings.DeleteAll();
                TryDelete(ShortcutPath);
                RemoveInstallDir();
                if (!quiet) MessageBox.Show(L.T("uninstall_done"), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            catch (Exception ex)
            {
                Log.Error("Uninstall", ex);
                if (!quiet) MessageBox.Show(ex.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static void RemoveInstallDir()
        {
            var dir = AppInfo.InstallDir;
            if (!Directory.Exists(dir)) return;
            if (AppInfo.IsRunningInstalled)
            {
                // A running exe cannot delete itself: cmd removes the folder a few seconds after we exit.
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 4 > nul & rmdir /s /q \"" + dir + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetTempPath(),
                });
            }
            else
            {
                TryDeleteDir(dir);
            }
        }

        // ------------------------------------------------------------------ migration from the original PowerShell script ("OeilHorus")
        private static void RemoveLegacyScript()
        {
            try
            {
                Instance.KillByPath("OeilHorus.exe", null);
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (k?.GetValue("OeilHorus") != null) k.DeleteValue("OeilHorus", false);
                TryDeleteDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OeilHorus"));
            }
            catch (Exception ex) { Log.Error("Legacy cleanup", ex); }
        }

        // ------------------------------------------------------------------ helpers
        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception ex) { Log.Error("Delete " + path, ex); }
        }

        private static void TryDeleteDir(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (Exception ex) { Log.Error("Delete " + path, ex); }
        }
    }
}
