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
  [StructLayout(LayoutKind.Sequential)] struct NID { public int cb; public IntPtr hWnd; public uint uID; public Guid guid; }
  [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
  [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref NID id, out RECT r);
  delegate bool EP(IntPtr h, IntPtr l); [DllImport("user32.dll")] static extern bool EnumWindows(EP p, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p); [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint f);
  static Bitmap Strip() { var b = new Bitmap(412, 48); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(612, 720, 0, 0, b.Size); return b; }
  static string Hash(Bitmap b) { var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb); var x = new byte[d.Stride * 48]; Marshal.Copy(d.Scan0, x, 0, x.Length); b.UnlockBits(d); return BitConverter.ToString(System.Security.Cryptography.MD5.Create().ComputeHash(x), 0, 4); }
  static void Emit(string n, Bitmap b) { var m = new MemoryStream(); b.Save(m, System.Drawing.Imaging.ImageFormat.Png); Console.WriteLine("IMG " + n + " " + Convert.ToBase64String(m.ToArray())); }
  [STAThread] static int Main(string[] a) {
    SetProcessDPIAware();
    if (a.Length > 1 && a[0] == "--icon") { var c = a[1][0]; var bmp = new Bitmap(16, 16); using (var g = Graphics.FromImage(bmp)) { g.Clear(new[] { Color.Red, Color.Green, Color.Blue, Color.Orange, Color.Purple, Color.Teal }[(c - 'A') % 6]); g.DrawString("" + c, new Font("Arial", 9, FontStyle.Bold), Brushes.White, 0, 0); } var n = new NotifyIcon { Icon = Icon.FromHandle(bmp.GetHicon()), Text = "ico" + c + " test", Visible = true }; n.MouseClick += (s, e) => File.AppendAllText("clicks.txt", c + " " + e.Button + "\n"); Application.Run(); return 0; }
    var h = FindWindow("Shell_TrayWnd", null); var ps = new Dictionary<char, Process>(); foreach (var c in "ABCDE") { ps[c] = Launch(c); Thread.Sleep(500); } Thread.Sleep(1500); Promote(); Thread.Sleep(2500); tray = AutomationElement.FromHandle(h);
    foreach (var i in Icons()) Console.WriteLine("uia " + i.Key + " " + i.Value);
    var wins = new List<KeyValuePair<int, IntPtr>>(); EnumWindows((w, l) => { GetWindowThreadProcessId(w, out var pid); wins.Add(new KeyValuePair<int, IntPtr>(pid, w)); return true; }, IntPtr.Zero); for (var w = FindWindowEx(new IntPtr(-3), IntPtr.Zero, null, null); w != IntPtr.Zero; w = FindWindowEx(new IntPtr(-3), w, null, null)) { GetWindowThreadProcessId(w, out var pid); wins.Add(new KeyValuePair<int, IntPtr>(pid, w)); }
    var sw = Stopwatch.StartNew(); int calls = 0;
    using (var k = Registry.CurrentUser.OpenSubKey(Key)) foreach (var s in k.GetSubKeyNames()) using (var q = k.OpenSubKey(s)) { var path = q.GetValue("ExecutablePath") as string ?? ""; var g = q.GetValue("IconGuid"); var snap = q.GetValue("IconSnapshot") as byte[]; var res = "";
      if (g != null) { var n = new NID { guid = new Guid(g.ToString()) }; n.cb = Marshal.SizeOf(n); var hr = Shell_NotifyIconGetRect(ref n, out var r); res = $"guid hr={hr:x} {r.L},{r.T},{r.R},{r.B}"; }
      var exe = Path.GetFileNameWithoutExtension(path); var pids = new HashSet<int>(Process.GetProcessesByName(exe).Select(p => p.Id)); foreach (var w in wins.Where(w => pids.Contains(w.Key))) { var n = new NID { hWnd = w.Value, uID = unchecked((uint)Convert.ToInt64(q.GetValue("UID") ?? 0)) }; n.cb = Marshal.SizeOf(n); calls++; var hr = Shell_NotifyIconGetRect(ref n, out var r); if (hr == 0) res += $" hwnd {r.L},{r.T},{r.R},{r.B}"; }
      Console.WriteLine("rect " + exe + ": " + res + " UIDtype=" + q.GetValue("UID")?.GetType().Name + " snap=" + (snap == null ? "none" : snap.Length + " " + BitConverter.ToString(snap, 0, 8))); }
    Console.WriteLine($"{calls} calls, {wins.Count} windows, {sw.ElapsedMilliseconds} ms");
    var form = new Form { Text = "user window", Width = 300, Height = 200 }; form.Show(); form.Activate(); Application.DoEvents(); Thread.Sleep(500);
    var rnd = new Random(5); int fail = 0, wrong = 0, focus = 0; var times = new List<double>();
    for (int t = 0; t < 24; t++) { Application.DoEvents(); var ic = Icons(); int f = rnd.Next(5), to = rnd.Next(5); if (f == to) continue; bool after = rnd.Next(2) == 0; var exp = ic.Select(x => x.Key).ToList(); var m = exp[f]; var tk = exp[to]; exp.RemoveAt(f); exp.Insert(exp.IndexOf(tk) + (after ? 1 : 0), m);
      int x0 = (int)ic[f].Value.X + 16, y = (int)ic[f].Value.Y + 24, x1 = after ? (int)ic[to].Value.Right - 5 : (int)ic[to].Value.X + 5; var old = new Point(300 + t, 300); Cursor.Position = old; form.Activate(); Application.DoEvents(); Thread.Sleep(150); var fg = GetForegroundWindow();
      var hb = Hash(Strip()); var frames = new List<KeyValuePair<double, string>>(); var bmps = new Dictionary<string, Bitmap>(); var st = Stopwatch.StartNew(); var th = new Thread(() => { while (st.ElapsedMilliseconds < 700) { var b = Strip(); var hh = Hash(b); frames.Add(new KeyValuePair<double, string>(st.Elapsed.TotalMilliseconds, hh)); if (!bmps.ContainsKey(hh)) bmps[hh] = b; else b.Dispose(); } }); th.Start(); Thread.Sleep(20);
      int steps = t % 3 + 1; var l = new List<INPUT> { M(x0, y, 0), M(x0, y, 2) }; for (int i = 1; i <= steps; i++) l.Add(M(x0 + (x1 - x0) * i / steps, y, 0)); l.Add(M(x1, y, 4)); l.Add(M(old.X, old.Y, 0)); var t0 = st.Elapsed.TotalMilliseconds; Send(l.ToArray()); var t1 = st.Elapsed.TotalMilliseconds - t0; times.Add(t1);
      var pos = Cursor.Position; th.Join(); Thread.Sleep(300); var now = Icons().Select(x => x.Key).ToList(); bool moved = !now.SequenceEqual(ic.Select(x => x.Key)), ok = now.SequenceEqual(exp); if (!ok) { if (moved || exp.SequenceEqual(ic.Select(x => x.Key))) wrong++; else fail++; } var fg2 = GetForegroundWindow(); if (fg != fg2) focus++;
      var last = frames.Last().Value; var tr = frames.Where(x => x.Value != hb && x.Value != last).ToList();
      Console.WriteLine($"{(ok ? "OK   " : moved ? "WRONG" : "NONE ")} f={f} to={to} after={after} steps={steps} send={t1:0.0}ms cursorBack={pos == old}/{Cursor.Position == old} focusKept={fg == fg2} frames={frames.Count} transient={(tr.Count == 0 ? "0" : $"{tr.First().Key - t0:0}..{tr.Last().Key - t0:0} ms n={tr.Count}")} {string.Concat(ic.Take(5).Select(x => x.Key[3]))}->{string.Concat(now.Take(5).Select(x => x.Length > 3 ? x[3] : '?'))}");
      if (t == 3 || t == 4) foreach (var z in tr.Select(x => x.Value).Distinct().Take(3)) Emit("t" + t, bmps[z]); }
    Console.WriteLine($"fail={fail} wrong={wrong} focusLost={focus} avg={times.Average():0.0}"); foreach (var d in Directory.GetFiles(".", "clicks.txt")) Console.WriteLine("CLICKS " + File.ReadAllText(d));
    foreach (var p in ps.Values) try { p.Kill(); } catch { } return 0; } }
