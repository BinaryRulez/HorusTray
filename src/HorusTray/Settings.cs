using System;
using System.Collections.Generic;
using System.Linq;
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

        /// <summary>The order to keep, left to right (see OrderPlan).</summary>
        public static List<string> IconOrder
        {
            get { return (Read("IconOrder") as string[] ?? new string[0]).Where(k => k.Contains("|")).ToList(); }
            set { Write("IconOrder", value.ToArray(), RegistryValueKind.MultiString); }
        }

        /// <summary>Puts the icons back at their place by itself.</summary>
        public static bool LockOrder
        {
            get { return !(Read("LockOrder") is int v) || v != 0; }
            set { Write("LockOrder", value ? 1 : 0, RegistryValueKind.DWord); }
        }

        /// <summary>The window shows only the icons that are on the taskbar.</summary>
        public static bool OnlyPresent
        {
            get { return Read("OnlyPresent") is int v && v != 0; }
            set { Write("OnlyPresent", value ? 1 : 0, RegistryValueKind.DWord); }
        }

        private static object Read(string name)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(AppInfo.SettingsKey)) return k?.GetValue(name);
            }
            catch { return null; }
        }

        private static void Write(string name, object value, RegistryValueKind kind)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(AppInfo.SettingsKey)) k.SetValue(name, value, kind);
            }
            catch (Exception ex) { Log.Error("Settings", ex); }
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
