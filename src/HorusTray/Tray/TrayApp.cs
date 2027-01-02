using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using BinaryRulez;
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
        private readonly OrderKeeper _keeper = new OrderKeeper();
        private readonly NotifyIcon _icon;
        private readonly UpdateMenu _updates;
        private readonly Icon _iconImage;
        private readonly ContextMenuStrip _menu = new ContextMenuStrip();
        private readonly EventWaitHandle _exitEvent;
        private readonly RegisteredWaitHandle _exitWait;

        private ToolStripMenuItem _version, _arrange, _capture, _lock, _language, _langAuto, _langEn, _langFr, _about, _quit;
        private OrderWindow _window;
        private bool _exiting;

        public TrayApp(bool firstRun, bool updated)
        {
            _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

            // The actual job: every icon visible, now and whenever a new one appears.
            TrayPromoter.SetWindows10ShowAll(true);
            _promoter.Start();
            _keeper.Start();

            _iconImage = HorusIcon.Load();
            _icon = new NotifyIcon { Icon = _iconImage, Visible = false };
            _updates = new UpdateMenu(_icon, AppInfo.Name, AppInfo.Version, FindUpdate, () => L.Lang == "fr") { LogError = Log.Error };
            BuildMenu();
            ApplyTexts();
            _icon.ContextMenuStrip = _menu;
            _icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ToggleWindow(); };
            _icon.Visible = true;

            // Signal from the installer: exit before an update, without touching autostart.
            _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Instance.ExitEventName);
            _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitEvent, (s, t) => _ui.Post(_ => Shutdown(false), null), null, Timeout.Infinite, true);

            if (firstRun) _updates.Notify(L.T("installed_title"), L.T("installed_text"));
            else if (updated) _updates.Notify(L.T("updated_title"), L.T("updated_text", AppInfo.VersionText));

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
            _arrange = new ToolStripMenuItem(null, null, (s, e) => ShowWindow());
            _capture = new ToolStripMenuItem(null, null, (s, e) => Capture());
            _lock = new ToolStripMenuItem(null, null, (s, e) => _keeper.Locked = !_keeper.Locked);
            _menu.Opening += (s, e) => _lock.Checked = _keeper.Locked;
            _arrange.Enabled = _capture.Enabled = _lock.Enabled = OrderKeeper.Supported;
            _langAuto = new ToolStripMenuItem(null, null, (s, e) => SetLanguage("auto"));
            _langEn = new ToolStripMenuItem(null, null, (s, e) => SetLanguage("en"));
            _langFr = new ToolStripMenuItem(null, null, (s, e) => SetLanguage("fr"));
            _language = new ToolStripMenuItem();
            _language.DropDownItems.AddRange(new ToolStripItem[] { _langAuto, new ToolStripSeparator(), _langEn, _langFr });
            _about = new ToolStripMenuItem(null, null, (s, e) => OpenUrl(AppInfo.RepoUrl));
            _quit = new ToolStripMenuItem(null, null, (s, e) => Shutdown(true));
            _quit.Font = new Font(_menu.Font, FontStyle.Bold);

            _menu.Items.AddRange(new ToolStripItem[] { _version, new ToolStripSeparator(), _arrange, _capture, _lock, new ToolStripSeparator() });
            _updates.AddTo(_menu.Items);
            _menu.Items.AddRange(new ToolStripItem[] { _language, _about, new ToolStripSeparator(), _quit });
        }

        private void ApplyTexts()
        {
            _icon.Text = L.T("tooltip");
            _version.Text = L.T("version", AppInfo.VersionText);
            _arrange.Text = L.T("arrange");
            _capture.Text = L.T("capture");
            _lock.Text = L.T("lock");
            _updates.RefreshTexts();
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

        // ------------------------------------------------------------------ order of the icons
        private void ToggleWindow()
        {
            if (_window != null) _window.Close();
            else if (!OrderKeeper.Supported) _updates.Notify(AppInfo.Name, L.T("windows11_only"));
            else ShowWindow();
        }

        private void ShowWindow()
        {
            if (_window == null)
            {
                _window = new OrderWindow(_keeper, _iconImage, Capture);
                _window.FormClosed += (s, e) => { _window.Dispose(); _window = null; };
                _window.Show();
            }
            _window.Activate();
        }

        private void Capture()
        {
            try { _updates.Notify(L.T("captured_title"), L.T("captured_text", _keeper.Capture())); }
            catch (Exception ex) { Log.Error("Capture", ex); }
        }

        private void SetLanguage(string lang)
        {
            Settings.Language = lang;
            L.Apply(lang);
            ApplyTexts();
            _window?.Close();
        }

        private static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error("Open " + url, ex); }
        }

        // ------------------------------------------------------------------ updates
        private static AppUpdate FindUpdate()
        {
            var r = Updater.GetLatest();
            // The new version's installer then asks us to exit.
            return Updater.IsNewer(r) ? new AppUpdate(r.Version, () => Updater.DownloadAndInstall(r)) : null;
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
                _window?.Dispose();
                _keeper.Dispose();
                _promoter.Dispose();
                _icon.Dispose();
                _updates.Dispose();
                _iconImage.Dispose();
                _menu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
