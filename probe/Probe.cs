using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing; using System.IO; using System.Linq;
using System.Runtime.InteropServices; using System.Threading; using System.Windows.Automation; using System.Windows.Forms; using Microsoft.Win32;
static class P {
  [DllImport("user32.dll")] static extern IntPtr FindWindow(string c, string t);
  [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] i, int cb);
  [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public int dx, dy; public uint data, flags, time; public IntPtr extra; public long pad; }
  const string Key = @"Control Panel\NotifyIconSettings";
  static INPUT M(int x, int y, uint f) { var s = SystemInformation.VirtualScreen; return new INPUT { type = 0, dx = (int)(((x - s.X) * 65536L + 32768) / s.Width), dy = (int)(((y - s.Y) * 65536L + 32768) / s.Height), flags = f | 0x8000 | 0x4000 | 1 }; }
  // INPUT layout: on x64 the union is aligned to 8, so use explicit marshalling
  [StructLayout(LayoutKind.Explicit, Size = 40)] struct I64 { [FieldOffset(0)] public uint type; [FieldOffset(8)] public int dx; [FieldOffset(12)] public int dy; [FieldOffset(16)] public uint data; [FieldOffset(20)] public uint flags; }
  [DllImport("user32.dll", EntryPoint = "SendInput", SetLastError = true)] static extern uint Send64(uint n, I64[] i, int cb);
  static void Send(params INPUT[] a) { var r = Send64((uint)a.Length, a.Select(i => new I64 { type = 0, dx = i.dx, dy = i.dy, flags = i.flags }).ToArray(), 40); if (r != a.Length) Console.WriteLine("SendInput " + r + " err " + Marshal.GetLastWin32Error()); }
  static void Shot(string n) { try { var b = Screen.PrimaryScreen.Bounds; using (var bmp = new Bitmap(b.Width, b.Height)) { using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(0, 0, 0, 0, b.Size); bmp.Save("shots/" + n + ".png"); } } catch (Exception e) { Console.WriteLine("shot " + e.Message); } }
  static string Order() { using (var k = Registry.CurrentUser.OpenSubKey(Key)) { var v = k?.GetValue("UIOrderList") as byte[]; if (v == null) return "none(" + (k?.GetValue("UIOrderList")?.GetType().Name ?? "null") + ")"; return string.Join(" ", Enumerable.Range(0, v.Length / 8).Select(i => { var id = BitConverter.ToUInt64(v, i * 8).ToString(); using (var s = k.OpenSubKey(id)) return s == null ? "?" + id : Path.GetFileNameWithoutExtension((s.GetValue("ExecutablePath") as string ?? "-")); })); } }
  static AutomationElement tray;
  static List<KeyValuePair<string, System.Windows.Rect>> Icons() {
    var l = new List<KeyValuePair<string, System.Windows.Rect>>();
    foreach (AutomationElement e in tray.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "NotifyItemIcon"))) try { l.Add(new KeyValuePair<string, System.Windows.Rect>(e.Current.Name, e.Current.BoundingRectangle)); } catch { }
    return l.OrderBy(x => x.Value.X).ToList(); }
  static string Seq() => string.Join("", Icons().Select(i => i.Key.StartsWith("ico") ? i.Key.Substring(3, 1) : "(" + i.Key.Split('\n')[0] + ")"));
  static void Promote() { using (var k = Registry.CurrentUser.OpenSubKey(Key, true)) if (k != null) foreach (var n in k.GetSubKeyNames()) using (var s = k.OpenSubKey(n, true)) s.SetValue("IsPromoted", 1, RegistryValueKind.DWord); }
  static Process Launch(char c) { var f = Path.GetFullPath("ico" + c + ".exe"); if (!File.Exists(f)) File.Copy(Process.GetCurrentProcess().MainModule.FileName, f); return Process.Start(new ProcessStartInfo(f, "--icon " + c) { UseShellExecute = false }); }
  static bool Drag(string tag, char from, char to, int hold, int stepMs, int steps, int settle, bool batch) {
    var ic = Icons(); var a = ic.FirstOrDefault(i => i.Key.StartsWith("ico" + from)); var b = ic.FirstOrDefault(i => i.Key.StartsWith("ico" + to)); if (a.Key == null || b.Key == null) { Console.WriteLine("missing"); return false; }
    var before = Seq(); var ord = Order(); var old = Cursor.Position; var sw = Stopwatch.StartNew();
    int x0 = (int)(a.Value.X + a.Value.Width / 2), y = (int)(a.Value.Y + a.Value.Height / 2), x1 = (int)(a.Value.X < b.Value.X ? b.Value.Right - 4 : b.Value.X + 4);
    if (batch) { var l = new List<INPUT> { M(x0, y, 0), M(x0, y, 2) }; for (int i = 1; i <= steps; i++) l.Add(M(x0 + (x1 - x0) * i / steps, y, 0)); l.Add(M(x1, y, 4)); l.Add(M(old.X, old.Y, 0)); Send(l.ToArray()); }
    else { Send(M(x0, y, 0)); if (hold > 0) Thread.Sleep(hold); Send(M(x0, y, 2)); if (hold > 0) Thread.Sleep(hold); for (int i = 1; i <= steps; i++) { Send(M(x0 + (x1 - x0) * i / steps, y, 0)); if (stepMs > 0) Thread.Sleep(stepMs); if (tag == "slow" && i == steps) Shot("slow-mid"); } if (settle > 0) Thread.Sleep(settle); Send(M(x1, y, 4)); Send(M(old.X, old.Y, 0)); }
    var t = sw.Elapsed.TotalMilliseconds; Thread.Sleep(1500); var after = Seq(); var ok = after != before;
    Console.WriteLine($"{(ok ? "MOVED " : "nothing")} {tag} hold={hold} step={stepMs}x{steps} settle={settle} batch={batch}: {t:0.0} ms  {before} -> {after}  regChanged={ord != Order()} cursorBack={Cursor.Position == old}"); return ok; }
  [STAThread] static int Main(string[] a) {
    SetProcessDPIAware();
    if (a.Length > 1 && a[0] == "--icon") { var c = a[1][0]; var bmp = new Bitmap(16, 16); using (var g = Graphics.FromImage(bmp)) { g.Clear(new[] { Color.Red, Color.Green, Color.Blue, Color.Orange, Color.Purple, Color.Teal }[(c - 'A') % 6]); g.DrawString("" + c, new Font("Arial", 9, FontStyle.Bold), Brushes.White, 0, 0); } var n = new NotifyIcon { Icon = Icon.FromHandle(bmp.GetHicon()), Text = "ico" + c + " test", Visible = true }; Application.Run(); return 0; }
    Directory.CreateDirectory("shots"); Console.WriteLine(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName", "") + " " + Environment.OSVersion + " screen " + Screen.PrimaryScreen.Bounds + " explorers=" + Process.GetProcessesByName("explorer").Length + " session=" + Process.GetCurrentProcess().SessionId);
    if (Process.GetProcessesByName("explorer").Length == 0) { Process.Start("explorer.exe"); Thread.Sleep(10000); }
    var h = FindWindow("Shell_TrayWnd", null); Console.WriteLine("tray hwnd " + h); Shot("start"); if (h == IntPtr.Zero) return 0;
    var ps = new Dictionary<char, Process>(); foreach (var c in "ABCDE") { ps[c] = Launch(c); Thread.Sleep(800); } Thread.Sleep(2000); Promote(); Thread.Sleep(3000); Shot("icons");
    tray = AutomationElement.FromHandle(h); var n2 = 0; foreach (AutomationElement e in tray.FindAll(TreeScope.Descendants, Condition.TrueCondition)) { if (n2++ > 80) break; Console.WriteLine($"  [{e.Current.AutomationId}] {e.Current.ClassName} '{e.Current.Name.Replace("\n", "|")}' {e.Current.BoundingRectangle} rid={string.Join(".", e.GetRuntimeId())}"); }
    Console.WriteLine("seq " + Seq() + "  reg " + Order()); using (var k = Registry.CurrentUser.OpenSubKey(Key)) if (k != null) foreach (var s in k.GetSubKeyNames()) using (var q = k.OpenSubKey(s)) Console.WriteLine("  " + s + ": " + string.Join(", ", q.GetValueNames().Where(v => v != "IconSnapshot").Select(v => v + "=" + q.GetValue(v))));
    Drag("slow", 'A', 'D', 100, 30, 10, 300, false); Shot("after-slow");
    for (int r = 0; r < 2; r++) {
      Drag("fast", 'B', 'E', 20, 15, 5, 50, false); Drag("fast", 'E', 'C', 10, 10, 4, 20, false); Drag("fast", 'B', 'D', 5, 8, 3, 10, false); Drag("fast", 'A', 'C', 1, 1, 5, 30, false); Drag("fast", 'A', 'C', 1, 1, 3, 1, false); Drag("fast", 'D', 'B', 0, 0, 5, 0, false); Drag("batch", 'B', 'E', 0, 0, 5, 0, true); }
    Console.WriteLine("before quit " + Seq() + " reg " + Order()); var q3 = Icons().Select(i => i.Key).Where(s => s.StartsWith("ico")).Skip(1).First()[3]; ps[q3].Kill(); Thread.Sleep(1500); { var i = Icons().FirstOrDefault(z => z.Key.StartsWith("ico" + q3)); if (i.Key != null) SetCursorPos((int)i.Value.X + 8, (int)i.Value.Y + 10); Thread.Sleep(1500); }
    Console.WriteLine("quit " + q3 + ": " + Seq() + " reg " + Order()); ps[q3] = Launch(q3); Thread.Sleep(3000); Console.WriteLine("back: " + Seq() + " reg " + Order()); ps['F'] = Launch('F'); Thread.Sleep(2500); Promote(); Thread.Sleep(2000); Console.WriteLine("new F: " + Seq() + " reg " + Order()); Shot("end");
    foreach (var p in ps.Values) try { p.Kill(); } catch { } return 0; } }
