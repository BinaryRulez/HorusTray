using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace HorusTray.Core
{
    /// <summary>One icon Windows 11 knows, on screen or not.</summary>
    internal sealed class TrayIcon
    {
        public ulong Id;
        public string Key, Path, Tooltip, Guid;
        public uint Uid;
        public byte[] Snapshot;
        public bool Promoted;

        /// <summary>Where it is on the taskbar. Empty when its program is closed.</summary>
        public Rectangle Bounds;
        public bool Live => !Bounds.IsEmpty;
    }

    /// <summary>
    /// Reads the notification area of Windows 11, without touching it. The icons and their order are in the registry (UIOrderList);
    /// Shell_NotifyIconGetRect, a documented function, tells where each one is on the screen.
    /// </summary>
    internal static class TrayIcons
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NOTIFYICONIDENTIFIER { public int cbSize; public IntPtr hWnd; public uint uID; public Guid guidItem; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER id, out RECT rect);
        [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("psapi.dll")] private static extern bool EnumProcesses([Out] int[] pids, int size, out int needed);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        private const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private static readonly IntPtr HWND_MESSAGE = new IntPtr(-3);

        /// <summary>Every icon in the order of Windows, without looking at the screen.</summary>
        public static List<TrayIcon> Read()
        {
            var icons = new List<TrayIcon>();
            using (var root = Registry.CurrentUser.OpenSubKey(TrayPromoter.Windows11Key))
            {
                if (!(root?.GetValue("UIOrderList") is byte[] list)) return icons;
                for (var i = 0; i + 8 <= list.Length; i += 8)
                {
                    var id = BitConverter.ToUInt64(list, i);
                    using (var k = root.OpenSubKey(id.ToString()))
                    {
                        // Windows writes the values of a new icon one by one: without its path, it is not ready.
                        if (!(k?.GetValue("ExecutablePath") is string path) || path.Length == 0) continue;
                        var icon = new TrayIcon
                        {
                            Id = id,
                            Path = Expand(path),
                            Guid = k.GetValue("IconGuid") as string,
                            Uid = k.GetValue("UID") is int uid ? unchecked((uint)uid) : 0,
                            Tooltip = k.GetValue("InitialTooltip") as string,
                            Snapshot = k.GetValue("IconSnapshot") as byte[],
                            Promoted = k.GetValue("IsPromoted") is int p && p == 1,
                        };
                        icon.Key = OrderPlan.Key(icon.Path, icon.Guid, icon.Uid);
                        icons.Add(icon);
                    }
                }
            }
            return icons;
        }

        /// <summary>Fills in where the icons are on the screen.</summary>
        public static void Locate(List<TrayIcon> icons)
        {
            var wanted = new HashSet<string>(icons.Where(i => i.Guid == null).Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
            var windows = WindowsOf(wanted);
            foreach (var icon in icons)
            {
                icon.Bounds = Rectangle.Empty;
                if (!icon.Promoted) continue; // in the overflow menu: Windows would give the place of its arrow
                if (System.Guid.TryParse(icon.Guid, out var guid)) icon.Bounds = Ask(IntPtr.Zero, 0, guid);
                else if (windows.TryGetValue(icon.Path, out var handles))
                    icon.Bounds = handles.Select(h => Ask(h, icon.Uid, System.Guid.Empty)).FirstOrDefault(r => !r.IsEmpty);
            }

            // Two icons cannot be at the same place: trust neither.
            foreach (var same in icons.Where(i => i.Live).GroupBy(i => i.Bounds.Left).Where(g => g.Count() > 1).ToList())
                foreach (var icon in same) icon.Bounds = Rectangle.Empty;
        }

        /// <summary>The keys of the icons on screen, left to right.</summary>
        public static List<string> LiveKeys(IEnumerable<TrayIcon> icons) =>
            icons.Where(i => i.Live).OrderBy(i => i.Bounds.Left).Select(i => i.Key).Distinct().ToList();

        private static Rectangle Ask(IntPtr window, uint uid, Guid guid)
        {
            var id = new NOTIFYICONIDENTIFIER { cbSize = Marshal.SizeOf(typeof(NOTIFYICONIDENTIFIER)), hWnd = window, uID = uid, guidItem = guid };
            return Shell_NotifyIconGetRect(ref id, out var r) == 0 ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : Rectangle.Empty;
        }

        public static int[] ProcessIds()
        {
            var pids = new int[4096];
            return EnumProcesses(pids, pids.Length * 4, out var bytes) ? pids.Take(bytes / 4).ToArray() : new int[0];
        }

        private static Dictionary<string, List<IntPtr>> WindowsOf(HashSet<string> paths)
        {
            var programs = new Dictionary<int, string>();
            foreach (var pid in ProcessIds())
            {
                var path = PathOf(pid);
                if (path != null && paths.Contains(path)) programs[pid] = path;
            }

            var found = new Dictionary<string, List<IntPtr>>(StringComparer.OrdinalIgnoreCase);
            void Add(IntPtr h)
            {
                GetWindowThreadProcessId(h, out var pid);
                if (!programs.TryGetValue(pid, out var path)) return;
                if (!found.TryGetValue(path, out var list)) found[path] = list = new List<IntPtr>();
                list.Add(h);
            }
            EnumWindows((h, l) => { Add(h); return true; }, IntPtr.Zero);
            // Some programs use a window that only receives messages: EnumWindows does not list those.
            var limit = 5000;
            for (var h = FindWindowEx(HWND_MESSAGE, IntPtr.Zero, null, null); h != IntPtr.Zero && limit-- > 0; h = FindWindowEx(HWND_MESSAGE, h, null, null)) Add(h);
            return found;
        }

        private static string PathOf(int pid)
        {
            var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (process == IntPtr.Zero) return null;
            try
            {
                var size = 1024;
                var name = new StringBuilder(size);
                return QueryFullProcessImageName(process, 0, name, ref size) ? name.ToString() : null;
            }
            finally { CloseHandle(process); }
        }

        /// <summary>"{known folder}\x.exe" to a real path.</summary>
        private static string Expand(string path)
        {
            var end = path.IndexOf('}');
            if (path[0] != '{' || end < 0 || !System.Guid.TryParse(path.Substring(0, end + 1), out var folder)) return path;
            if (SHGetKnownFolderPath(folder, 0, IntPtr.Zero, out var p) != 0) return path;
            try { return Marshal.PtrToStringUni(p) + path.Substring(end + 1); }
            finally { Marshal.FreeCoTaskMem(p); }
        }
    }
}
