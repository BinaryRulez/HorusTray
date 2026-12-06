using System;
using Microsoft.Win32;
using HorusTray.Util;

namespace HorusTray
{
    /// <summary>User settings, stored in HKCU\Software\BinaryRulez\HorusTray.</summary>
    internal static class Settings
    {
        /// <summary>"auto" (follow Windows), "en" or "fr".</summary>
        public static string Language
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(AppInfo.SettingsKey))
                        return k?.GetValue("Language") as string ?? "auto";
                }
                catch { return "auto"; }
            }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(AppInfo.SettingsKey))
                        k.SetValue("Language", value ?? "auto");
                }
                catch (Exception ex) { Log.Error("Settings", ex); }
            }
        }

        /// <summary>Removes every setting (uninstall).</summary>
        public static void DeleteAll()
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(AppInfo.SettingsKey, false);
                using (var publisher = Registry.CurrentUser.OpenSubKey(@"Software\" + AppInfo.Publisher, true))
                {
                    if (publisher != null && publisher.SubKeyCount == 0 && publisher.ValueCount == 0)
                        Registry.CurrentUser.DeleteSubKey(@"Software\" + AppInfo.Publisher, false);
                }
            }
            catch (Exception ex) { Log.Error("Settings delete", ex); }
        }
    }
}
