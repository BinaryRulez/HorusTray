using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using HorusTray.Core;
using HorusTray.Setup;
using HorusTray.Util;

namespace HorusTray.Tray
{
    /// <summary>The notification-area application: Eye of Horus icon, right-click menu, icon promoter.</summary>
    internal sealed class TrayApp : ApplicationContext
    {
        [DllImport("psapi.dll")]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        private readonly SynchronizationContext _ui;
        private readonly TrayPromoter _promoter = new TrayPromoter();
        private readonly NotifyIcon _icon;
        private readonly Icon _iconImage;
        private readonly ContextMenuStrip _menu = new ContextMenuStrip();
        private readonly EventWaitHandle _exitEvent;
        private readonly RegisteredWaitHandle _exitWait;

        private ToolStripMenuItem _version, _update, _language, _langAuto, _langEn, _langFr, _about, _quit;
        private bool _checking, _exiting;

        public TrayApp(bool firstRun, bool updated)
        {
            _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

            // The actual job: every icon visible, now and whenever a new one appears.
            TrayPromoter.SetWindows10ShowAll(true);
            _promoter.Start();

            _iconImage = HorusIcon.Load();
            _icon = new NotifyIcon { Icon = _iconImage, Visible = false };
            BuildMenu();
            ApplyTexts();
            _icon.ContextMenuStrip = _menu;
            _icon.Visible = true;

            // Signal from the installer: exit before an update, without touching autostart.
            _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Instance.ExitEventName);
            _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitEvent, (s, t) => _ui.Post(_ => Shutdown(false), null), null, Timeout.Infinite, true);

            if (firstRun) _icon.ShowBalloonTip(8000, L.T("installed_title"), L.T("installed_text"), ToolTipIcon.Info);
            else if (updated) _icon.ShowBalloonTip(6000, L.T("updated_title"), L.T("updated_text", AppInfo.VersionText), ToolTipIcon.Info);

            // Give back the start-up memory once everything is in place: the app then idles at a few MB.
            var trim = new System.Windows.Forms.Timer { Interval = 4000 };
            trim.Tick += (s, e) =>
            {
                trim.Dispose();
                GC.Collect();
                EmptyWorkingSet(Process.GetCurrentProcess().Handle);
            };
            trim.Start();
        }

        // ------------------------------------------------------------------ menu
        private void BuildMenu()
        {
            _version = new ToolStripMenuItem { Enabled = false };
            _update = new ToolStripMenuItem(null, null, (s, e) => CheckForUpdate());
            _langAuto = new ToolStripMenuItem(null, null, (s, e) => SetLanguage("auto"));
            _langEn = new ToolStripMenuItem(null, null, (s, e) => SetLanguage("en"));
            _langFr = new ToolStripMenuItem(null, null, (s, e) => SetLanguage("fr"));
            _language = new ToolStripMenuItem();
            _language.DropDownItems.AddRange(new ToolStripItem[] { _langAuto, new ToolStripSeparator(), _langEn, _langFr });
            _about = new ToolStripMenuItem(null, null, (s, e) => OpenUrl(AppInfo.RepoUrl));
            _quit = new ToolStripMenuItem(null, null, (s, e) => Shutdown(true));
            _quit.Font = new Font(_menu.Font, FontStyle.Bold);

            _menu.Items.AddRange(new ToolStripItem[]
            {
                _version, new ToolStripSeparator(),
                _update, _language, _about, new ToolStripSeparator(),
                _quit,
            });
        }

        private void ApplyTexts()
        {
            _icon.Text = L.T("tooltip");
            _version.Text = L.T("version", AppInfo.VersionText);
            _update.Text = L.T("check_updates");
            _language.Text = L.T("language");
            _langAuto.Text = L.T("lang_auto");
            _langEn.Text = L.T("lang_en");
            _langFr.Text = L.T("lang_fr");
            _about.Text = L.T("about");
            _quit.Text = L.T("quit");

            var setting = Settings.Language;
            _langAuto.Checked = setting != "en" && setting != "fr";
            _langEn.Checked = setting == "en";
            _langFr.Checked = setting == "fr";
        }

        private void SetLanguage(string lang)
        {
            Settings.Language = lang;
            L.Apply(lang);
            ApplyTexts();
        }

        private static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error("Open " + url, ex); }
        }

        // ------------------------------------------------------------------ updates
        private void CheckForUpdate()
        {
            if (_checking) return;
            _checking = true;
            _update.Enabled = false;
            Task.Run(() =>
            {
                try
                {
                    var r = Updater.GetLatest();
                    _ui.Post(_ => OnLatest(r, null), null);
                }
                catch (Exception ex)
                {
                    Log.Error("Update check", ex);
                    _ui.Post(_ => OnLatest(null, ex), null);
                }
            });
        }

        private void OnLatest(Updater.ReleaseInfo r, Exception error)
        {
            _checking = false;
            _update.Enabled = true;
            if (error != null)
            {
                MessageBox.Show(L.T("update_check_failed", error.Message), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!Updater.IsNewer(r))
            {
                MessageBox.Show(L.T("update_none", AppInfo.VersionText), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var text = L.T("update_available_text", r.Version.ToString(3), AppInfo.VersionText);
            if (MessageBox.Show(text, L.T("update_available_title"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            _update.Enabled = false;
            Task.Run(() =>
            {
                try { Updater.DownloadAndInstall(r); } // the new version's installer then asks us to exit
                catch (Exception ex)
                {
                    Log.Error("Update", ex);
                    _ui.Post(_ =>
                    {
                        _update.Enabled = true;
                        MessageBox.Show(L.T("update_failed", ex.Message), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }, null);
                }
            });
        }

        // ------------------------------------------------------------------ exit
        /// <param name="userQuit">
        /// true: "Quit" from the menu: no autostart any more, Windows back to its default behaviour.
        /// false: stopped by the installer for an update: everything stays as it is.
        /// </param>
        private void Shutdown(bool userQuit)
        {
            if (_exiting) return;
            _exiting = true;
            if (userQuit)
            {
                Installer.SetAutostart(false);
                TrayPromoter.SetWindows10ShowAll(false);
            }
            _promoter.Stop();
            _icon.Visible = false;
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _exitWait?.Unregister(null);
                _exitEvent?.Dispose();
                _promoter.Dispose();
                _icon.Dispose();
                _iconImage.Dispose();
                _menu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
