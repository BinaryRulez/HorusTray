using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace HorusTray.Core
{
    /// <summary>
    /// Moves an icon the way a hand does: press, slide, release, and the pointer goes back where it was. Everything is sent in one
    /// call, and Windows guarantees that nothing the user does can slip in between. It takes a few hundredths of a second.
    /// </summary>
    internal static class TrayMouse
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT { public uint type; public MOUSEINPUT mi; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO { public int cbSize; public uint dwTime; }

        [StructLayout(LayoutKind.Sequential)]
        private struct GUITHREADINFO { public int cbSize, flags; public IntPtr active, focus, capture, menuOwner, moveSize, caret; public RECT caretRect; }

        [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] private static extern bool GetClipCursor(out RECT rect);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr pid);
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
        [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

        private const uint MOVE = 0x1, LEFTDOWN = 0x2, LEFTUP = 0x4, RIGHTDOWN = 0x8, RIGHTUP = 0x10, VIRTUALDESK = 0x4000, ABSOLUTE = 0x8000;
        private const int SM_SWAPBUTTON = 23;

        // Mouse buttons, Shift, Ctrl, Alt, Windows keys.
        private static readonly int[] HeldKeys = { 0x01, 0x02, 0x04, 0x05, 0x06, 0x10, 0x11, 0x12, 0x5B, 0x5C };

        /// <summary>Why the mouse cannot be borrowed right now. Null when it can.</summary>
        public static string Obstacle(int idleMilliseconds)
        {
            var last = new LASTINPUTINFO { cbSize = Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (GetLastInputInfo(ref last) && unchecked((uint)Environment.TickCount - last.dwTime) < idleMilliseconds) return "mouse or keyboard in use";
            foreach (var key in HeldKeys) if (GetAsyncKeyState(key) < 0) return "button or key held";

            // 1: session locked, 2: full screen, 3: full screen game, 4: presentation.
            if (SHQueryUserNotificationState(out var state) == 0 && state >= 1 && state <= 4) return "notification state " + state;

            // A game keeps the pointer inside its window.
            var screen = SystemInformation.VirtualScreen;
            if (GetClipCursor(out var clip) && (clip.Right - clip.Left < screen.Width || clip.Bottom - clip.Top < screen.Height)) return "pointer confined";

            // 0x2 window being moved, 0x4, 0x8 and 0x10 menu open.
            var gui = new GUITHREADINFO { cbSize = Marshal.SizeOf(typeof(GUITHREADINFO)) };
            if (GetGUIThreadInfo(0, ref gui) && (gui.flags & 0x1E) != 0) return "menu open";

            var front = GetForegroundWindow();
            if (front == IntPtr.Zero) return null;
            var name = ClassOf(front);
            if (name == "Windows.UI.Core.CoreWindow" || name == "XamlExplorerHostIslandWindow") return "Start menu or panel open";
            if (name != "Progman" && name != "WorkerW" && GetWindowRect(front, out var r))
            {
                var window = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                if (window.Contains(Screen.FromHandle(front).Bounds)) return "full screen window";
            }
            return null;
        }

        /// <summary>Drags from one point of the taskbar to another. Null when something covers the taskbar: nothing is sent then.</summary>
        /// <param name="arrived">Tells when the icon has reached its place.</param>
        public static bool? Drag(Point from, Point to, Func<bool> arrived)
        {
            if (!OnTaskbar(from) || !OnTaskbar(to)) return null;

            var front = GetForegroundWindow();
            var back = Cursor.Position;
            var swapped = GetSystemMetrics(SM_SWAPBUTTON) != 0;
            var inputs = new[]
            {
                At(from, 0),
                At(from, swapped ? RIGHTDOWN : LEFTDOWN),
                At(new Point((from.X + to.X) / 2, to.Y), 0),
                At(to, 0),
                At(to, swapped ? RIGHTUP : LEFTUP),
                At(back, 0),
            };
            if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT))) != inputs.Length) return null;

            var ok = false;
            for (var i = 0; i < 60 && !(ok = arrived()); i++) Thread.Sleep(10);
            GiveFocusBack(front);
            return ok;
        }

        private static INPUT At(Point p, uint button)
        {
            var s = SystemInformation.VirtualScreen;
            return new INPUT
            {
                mi = new MOUSEINPUT
                {
                    dx = (int)(((p.X - s.X) * 65536L + 32768) / s.Width),
                    dy = (int)(((p.Y - s.Y) * 65536L + 32768) / s.Height),
                    dwFlags = button | MOVE | ABSOLUTE | VIRTUALDESK,
                },
            };
        }

        private static bool OnTaskbar(Point p) => ClassOf(GetAncestor(WindowFromPoint(p), 2)) == "Shell_TrayWnd";

        private static string ClassOf(IntPtr hWnd)
        {
            var name = new StringBuilder(128);
            return GetClassName(hWnd, name, name.Capacity) > 0 ? name.ToString() : "";
        }

        /// <summary>The press makes the taskbar the active window: the one the user was typing in gets it back.</summary>
        private static void GiveFocusBack(IntPtr window)
        {
            var now = GetForegroundWindow();
            if (window == IntPtr.Zero || window == now || ClassOf(now) != "Shell_TrayWnd") return;
            var mine = GetCurrentThreadId();
            var theirs = GetWindowThreadProcessId(now, IntPtr.Zero);
            var attached = AttachThreadInput(mine, theirs, true);
            try { SetForegroundWindow(window); }
            finally { if (attached) AttachThreadInput(mine, theirs, false); }
        }
    }
}
