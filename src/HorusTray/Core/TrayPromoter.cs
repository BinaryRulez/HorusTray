using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using HorusTray.Util;

namespace HorusTray.Core
{
    /// <summary>
    /// Keeps every notification area icon visible.
    ///
    /// Windows 11: each icon has a subkey of HKCU\Control Panel\NotifyIconSettings whose IsPromoted value
    /// says whether it shows on the taskbar (1) or in the overflow menu. A background thread sleeps until
    /// Windows reports a change under that key (no polling), then sets IsPromoted = 1 on every icon that
    /// is new or hidden.
    ///
    /// Windows 10: EnableAutoTray = 0 under HKCU\...\Explorer is the "Always show all icons" switch.
    /// </summary>
    internal sealed class TrayPromoter : IDisposable
    {
        public const string Windows11Key = @"Control Panel\NotifyIconSettings";
        private const string ExplorerKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer";

        private const int REG_NOTIFY_CHANGE_NAME = 0x1;
        private const int REG_NOTIFY_CHANGE_LAST_SET = 0x4;

        [DllImport("advapi32.dll")]
        private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle hKey, bool bWatchSubtree, int dwNotifyFilter, SafeWaitHandle hEvent, bool fAsynchronous);

        private readonly string _keyPath;
        private readonly ManualResetEvent _stop = new ManualResetEvent(false);
        private Thread _thread;

        /// <summary>Number of IsPromoted values written since the start (diagnostics and tests).</summary>
        public int Promoted;

        public TrayPromoter(string keyPath = Windows11Key)
        {
            _keyPath = keyPath;
        }

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(WatchLoop) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "TrayPromoter" };
            _thread.Start();
        }

        public void Stop()
        {
            _stop.Set();
            _thread?.Join(2000);
            _thread = null;
        }

        public void Dispose()
        {
            Stop();
            _stop.Dispose();
        }

        private void WatchLoop()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(_keyPath, true))
                {
                    if (key == null) return; // not Windows 11: the Windows 10 switch does the job
                    using (var changed = new AutoResetEvent(false))
                    {
                        var handles = new WaitHandle[] { changed, _stop };
                        while (true)
                        {
                            // Arm the notification first, then scan: a change made during the scan still wakes us up.
                            var armed = RegNotifyChangeKeyValue(key.Handle, true, REG_NOTIFY_CHANGE_NAME | REG_NOTIFY_CHANGE_LAST_SET, changed.SafeWaitHandle, true);
                            PromoteAll(key);

                            if (armed != 0)
                            {
                                // Fallback that should never be needed: rescan every 5 seconds.
                                if (_stop.WaitOne(5000)) return;
                                continue;
                            }
                            if (WaitHandle.WaitAny(handles) == 1) return;
                            if (_stop.WaitOne(300)) return; // let Windows finish writing the new icon's values
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("TrayPromoter", ex);
            }
        }

        /// <summary>Sets IsPromoted = 1 on every icon subkey that does not have it.</summary>
        public void PromoteAll(RegistryKey key)
        {
            string[] names;
            try { names = key.GetSubKeyNames(); }
            catch { return; }

            foreach (var name in names)
            {
                try
                {
                    using (var sub = key.OpenSubKey(name, true))
                    {
                        if (sub == null) continue;
                        if (!(sub.GetValue("IsPromoted") is int v) || v != 1)
                        {
                            sub.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                            Interlocked.Increment(ref Promoted);
                        }
                    }
                }
                catch
                {
                    // An icon key can disappear while we scan it: ignore.
                }
            }
        }

        /// <summary>Windows 10 "Always show all icons" (true), or back to the Windows default (false).</summary>
        public static void SetWindows10ShowAll(bool showAll)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(ExplorerKey))
                {
                    if (showAll) k.SetValue("EnableAutoTray", 0, RegistryValueKind.DWord);
                    else if (k.GetValue("EnableAutoTray") != null) k.DeleteValue("EnableAutoTray", false);
                }
            }
            catch (Exception ex) { Log.Error("EnableAutoTray", ex); }
        }
    }
}
