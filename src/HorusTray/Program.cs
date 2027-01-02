using System;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using HorusTray.Core;
using HorusTray.Setup;
using HorusTray.Tray;
using HorusTray.Util;

namespace HorusTray
{
    /// <summary>
    /// Entry point.
    ///   (no argument)   from anywhere but the install folder: install / update, then start
    ///                   from the install folder: run in the notification area
    ///   --install       install or update, then start the installed copy (--no-launch to skip, --quiet: no dialogs)
    ///   --uninstall     remove HorusTray (--quiet: no dialogs)
    ///   --selftest      internal checks, exit code 0 when everything is fine (CI)
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            var a = args.Select(x => x.Trim().ToLowerInvariant()).ToArray();
            bool Has(string flag) => a.Contains(flag);
            var quiet = Has("--quiet");

            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            L.Apply(Settings.Language);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                if (Has("--selftest")) return SelfTest();
                if (Has("--uninstall")) return Installer.Uninstall(quiet);
                if (Has("--install") || !AppInfo.IsRunningInstalled) return Installer.Install(quiet, !Has("--no-launch"));
                return RunTray(Has("--first-run"), Has("--updated"), Has("--autostart"));
            }
            catch (Exception ex)
            {
                Log.Error("Fatal", ex);
                if (!quiet) MessageBox.Show(ex.ToString(), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static int RunTray(bool firstRun, bool updated, bool autostart)
        {
            using (var mutex = new Mutex(true, Instance.MutexName, out var createdNew))
            {
                if (!createdNew) return 0; // already running

                // Starting HorusTray by hand (Start menu) after a "Quit" turns autostart back on.
                if (!autostart) Installer.SetAutostart(true);

                Application.ThreadException += (s, e) => Log.Error("UI", e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("Unhandled: " + e.ExceptionObject);
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                using (var app = new TrayApp(firstRun, updated))
                    Application.Run(app);
                mutex.ReleaseMutex();
            }
            return 0;
        }

        /// <summary>Checks run by CI on a Windows runner, against a scratch registry key.</summary>
        private static int SelfTest()
        {
            var errors = 0;
            void Check(bool ok, string what)
            {
                Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
                if (ok) return;
                errors++;
                Log.Write("SELFTEST FAILED: " + what);
            }

            Check(L.TablesMatch(), "EN/FR string tables have the same keys");
            Check(AppInfo.Version.Major >= 1, "assembly version is set from version.txt");
            using (var icon = HorusIcon.Load(new Size(16, 16))) Check(icon.Width == 16, "16 px tray icon is embedded");
            using (var icon = HorusIcon.Load(new Size(32, 32))) Check(icon.Width == 32, "32 px tray icon is embedded");

            OrderTests.Run(Check);

            // The icon promoter, on a scratch copy of the Windows 11 key layout.
            var testKey = @"Software\" + AppInfo.Publisher + @"\" + AppInfo.Name + "-selftest";
            Registry.CurrentUser.DeleteSubKeyTree(testKey, false);
            try
            {
                using (var root = Registry.CurrentUser.CreateSubKey(testKey))
                {
                    using (var k = root.CreateSubKey("1111")) k.SetValue("IsPromoted", 0, RegistryValueKind.DWord);
                    using (var k = root.CreateSubKey("2222")) k.SetValue("ExecutablePath", @"C:\x.exe");
                    using (var k = root.CreateSubKey("3333")) k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                }
                using (var promoter = new TrayPromoter(testKey))
                {
                    promoter.Start();
                    Check(WaitFor(() => IsPromoted(testKey, "1111") && IsPromoted(testKey, "2222")), "hidden icons are promoted at start");
                    Check(IsPromoted(testKey, "3333"), "visible icons stay visible");

                    // A new icon appears, then the user (or Windows) hides an existing one.
                    using (var root = Registry.CurrentUser.OpenSubKey(testKey, true))
                    using (var k = root.CreateSubKey("4444")) k.SetValue("IsPromoted", 0, RegistryValueKind.DWord);
                    Check(WaitFor(() => IsPromoted(testKey, "4444")), "a new icon is promoted as soon as it appears");
                    using (var k = Registry.CurrentUser.OpenSubKey(testKey + @"\1111", true)) k.SetValue("IsPromoted", 0, RegistryValueKind.DWord);
                    Check(WaitFor(() => IsPromoted(testKey, "1111")), "an icon hidden again is promoted again");
                    Check(promoter.Promoted == 4, "exactly 4 values written, found " + promoter.Promoted);
                }
            }
            finally
            {
                Registry.CurrentUser.DeleteSubKeyTree(testKey, false);
            }

            Console.WriteLine(errors == 0 ? "All self-tests passed." : errors + " self-test(s) failed.");
            return errors == 0 ? 0 : 4;
        }

        private static bool IsPromoted(string keyPath, string sub)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(keyPath + @"\" + sub))
                return k?.GetValue("IsPromoted") is int v && v == 1;
        }

        private static bool WaitFor(Func<bool> condition)
        {
            for (var i = 0; i < 50; i++)
            {
                if (condition()) return true;
                Thread.Sleep(100);
            }
            return condition();
        }
    }
}
