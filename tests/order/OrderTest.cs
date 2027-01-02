using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

// OrderTest.exe <HorusTray.exe already installed and running>. With "--icon A": a small program that only shows an icon.
internal static class OrderTest
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string c, string t);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, IntPtr extra);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    private static readonly Dictionary<char, Process> Running = new Dictionary<char, Process>();
    private static int _errors;

    private static List<KeyValuePair<string, System.Windows.Rect>> Icons()
    {
        var found = new List<KeyValuePair<string, System.Windows.Rect>>();
        var tray = AutomationElement.FromHandle(FindWindow("Shell_TrayWnd", null));
        foreach (AutomationElement e in tray.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "NotifyItemIcon")))
            try { found.Add(new KeyValuePair<string, System.Windows.Rect>(e.Current.Name, e.Current.BoundingRectangle)); } catch { }
        return found.OrderBy(i => i.Value.X).ToList();
    }

    private static string Order() => string.Concat(Icons().Where(i => i.Key.StartsWith("icon ")).Select(i => i.Key[5]));

    private static void Expect(string order, string what, int seconds = 12)
    {
        var clock = Stopwatch.StartNew();
        string now;
        while ((now = Order()) != order && clock.Elapsed.TotalSeconds < seconds) Thread.Sleep(100);
        var took = clock.Elapsed.TotalSeconds;
        if (now == order) { Thread.Sleep(2500); now = Order(); } // and it stays there
        Console.WriteLine($"{(now == order ? "ok   " : "FAIL ")} {what}: {now}, expected {order} ({took:0.0} s)");
        if (now != order) _errors++;
    }

    private static void Start(char c, string folder)
    {
        var exe = Path.GetFullPath(Path.Combine(folder, "icon" + c + ".exe"));
        Directory.CreateDirectory(Path.GetDirectoryName(exe));
        if (!File.Exists(exe)) File.Copy(Process.GetCurrentProcess().MainModule.FileName, exe);
        Running[c] = Process.Start(new ProcessStartInfo(exe, "--icon " + c) { UseShellExecute = false });
        Thread.Sleep(700);
    }

    private static void Stop(char c)
    {
        Running[c].Kill();
        Thread.Sleep(500);
        var ghost = Icons().FirstOrDefault(i => i.Key.StartsWith("icon " + c));
        if (ghost.Key != null) Cursor.Position = new Point((int)ghost.Value.X + 10, (int)ghost.Value.Y + 20); // Windows then sees that the program is gone
        Thread.Sleep(700);
        Cursor.Position = new Point(300, 300);
    }

    private static void Hand(Point from, Point to)
    {
        // Real pointer moves: the taskbar ignores a pointer that only jumps.
        void Go(int x, int y) => mouse_event(0x8001, x * 65536 / 1024 + 32, y * 65536 / 768 + 42, 0, IntPtr.Zero);
        Go(from.X, from.Y); Thread.Sleep(150);
        mouse_event(2, 0, 0, 0, IntPtr.Zero); Thread.Sleep(150);
        for (var i = 1; i <= 8; i++) { Go(from.X + (to.X - from.X) * i / 8, from.Y + (to.Y - from.Y) * i / 8); Thread.Sleep(30); }
        Thread.Sleep(150);
        mouse_event(4, 0, 0, 0, IntPtr.Zero); Thread.Sleep(100);
        Go(300, 300);
    }

    private static Point On(char c, double part)
    {
        var r = Icons().First(i => i.Key.StartsWith("icon " + c)).Value;
        return new Point((int)(r.X + r.Width * part), (int)(r.Y + r.Height / 2));
    }

    private static void Picture(string name, Rectangle r)
    {
        using (var b = new Bitmap(r.Width, r.Height))
        using (var m = new MemoryStream())
        {
            using (var g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
            b.Save(m, System.Drawing.Imaging.ImageFormat.Png);
            var text = Convert.ToBase64String(m.ToArray());
            for (var i = 0; i < text.Length; i += 4000) Console.WriteLine("PICTURE " + name + " " + text.Substring(i, Math.Min(4000, text.Length - i)));
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        SetProcessDPIAware();
        if (args[0] == "--icon") return ShowIcon(args[1][0]);

        foreach (var c in "ABDE") Start(c, "apps");
        Start('C', @"apps\app-1.0.0");
        Thread.Sleep(4000);
        Expect("CEDBA", "five programs started");

        var user = new Form { Text = "the window of the user", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(50, 50, 300, 200) };
        user.Show(); user.Activate(); Application.DoEvents();

        Stop('D'); Expect("CEBA", "D stopped");
        Start('D', "apps"); Expect("CEDBA", "D is back at its place");

        Hand(On('C', 0.5), On('B', 0.8)); Expect("EDBCA", "C moved by hand: learned");

        // The updated program is another icon for Windows, which shows it first. HorusTray has to slide it back.
        user.Activate(); Application.DoEvents(); Thread.Sleep(200);
        var front = GetForegroundWindow();
        Stop('C');
        Start('C', @"apps\app-2.0.0"); Expect("EDBCA", "C updated: put back at its place");
        Check(GetForegroundWindow() == front, "the window of the user is still the active one");
        Check(Cursor.Position == new Point(300, 300), "the pointer is back: " + Cursor.Position);

        Start('F', "apps"); Expect("FEDBCA", "F is new: stays where it appears");
        Stop('F'); Stop('E');
        Start('E', "apps"); Start('F', "apps"); Expect("FEDBCA", "E and F back in another order");

        // The window: left click on the eye.
        var eye = Icons().First(i => i.Key.StartsWith("HorusTray")).Value;
        Cursor.Position = new Point((int)(eye.X + eye.Width / 2), (int)(eye.Y + eye.Height / 2)); Thread.Sleep(200);
        mouse_event(2, 0, 0, 0, IntPtr.Zero); mouse_event(4, 0, 0, 0, IntPtr.Zero);
        Cursor.Position = new Point(300, 300);
        IntPtr window = IntPtr.Zero;
        for (var i = 0; i < 50 && window == IntPtr.Zero; i++) { Thread.Sleep(100); window = FindWindow(null, args[0]); }
        Check(window != IntPtr.Zero, "left click opens the window");
        if (window != IntPtr.Zero)
        {
            Thread.Sleep(2000);
            var w = AutomationElement.FromHandle(window);
            var b = w.Current.BoundingRectangle;
            var bar = w.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().Select(x => x.Current.BoundingRectangle).Where(r => r.Height > 50 && r.Width > 100).OrderBy(r => r.Y).First();
            // Left to right: our icons are in the same order as on the taskbar, where everything else is further right.
            Point Cell(int i, double part) => new Point((int)(bar.X + 5 + 44 * (i + part)), (int)bar.Y + 27);
            var all = Icons().Select(i => i.Key).ToList();
            int At(char c) => all.FindIndex(k => k.StartsWith("icon " + c));
            var area = Rectangle.FromLTRB((int)b.X, (int)b.Y, 1024, 768);

            Cursor.Position = Cell(At('D'), 0.5); Thread.Sleep(1200);
            Picture("hover", area);
            Hand(Cell(At('A'), 0.5), Cell(At('E'), 0.05)); Expect("FAEDBC", "A moved in the window");

            Stop('B'); Thread.Sleep(500);
            Hand(On('D', 0.5), On('F', 0.2)); Expect("DFAEC", "D moved by hand while B is closed");
            Picture("end", area);
            Start('B', "apps"); Expect("DFAEBC", "B is back at its place");
        }

        foreach (var p in Running.Values) try { p.Kill(); } catch { }
        Console.WriteLine(_errors == 0 ? "All order tests passed." : _errors + " order test(s) failed.");
        return _errors == 0 ? 0 : 1;
    }

    private static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
        if (!ok) _errors++;
    }

    private static int ShowIcon(char c)
    {
        var image = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(image))
        {
            g.Clear(new[] { Color.Firebrick, Color.Green, Color.RoyalBlue, Color.DarkOrange, Color.Purple, Color.Teal }[(c - 'A') % 6]);
            g.DrawString(c.ToString(), new Font("Arial", 9, FontStyle.Bold), Brushes.White, 0, 0);
        }
        using (new NotifyIcon { Icon = Icon.FromHandle(image.GetHicon()), Text = "icon " + c, Visible = true }) Application.Run();
        return 0;
    }
}
