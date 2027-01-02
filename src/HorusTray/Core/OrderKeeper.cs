using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using HorusTray.Util;

namespace HorusTray.Core
{
    /// <summary>
    /// Keeps every icon at its place. Windows puts an icon it recognizes back by itself; HorusTray remembers the order, notices when
    /// an icon comes back somewhere else (program updated, moved, started differently) and slides it to its place.
    /// Asleep until Windows changes something in the registry.
    /// </summary>
    internal sealed class OrderKeeper : IDisposable
    {
        private const int CalmMs = 1000;        // mouse and keyboard at rest before borrowing the pointer
        private const int CalmAskedMs = 200;    // same, when the user has just asked for a move
        private const int MaxFailures = 3;
        private const int MaxMovesPerMinute = 30; // whatever happens, the pointer is never borrowed without end

        [DllImport("advapi32.dll")]
        private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle hKey, bool subtree, int filter, SafeWaitHandle hEvent, bool asynchronous);

        private readonly object _gate = new object();
        private readonly List<string> _order;
        private readonly ManualResetEvent _stop = new ManualResetEvent(false);
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private Thread _thread;
        private volatile bool _asked;
        private bool _locked = Settings.LockOrder;

        private ulong[] _seen = new ulong[0];   // the order of Windows at the last look
        private int _failures;
        private DateTime _movedAt, _notBefore;
        private readonly Queue<DateTime> _moves = new Queue<DateTime>();

        public OrderKeeper()
        {
            _order = Settings.IconOrder;
        }

        /// <summary>Windows 11 only: Windows 10 keeps no such list.</summary>
        public static bool Supported
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(TrayPromoter.Windows11Key)) return k != null; }
        }

        /// <summary>The place of something has changed, or an icon was moved. Raised on a background thread.</summary>
        public event Action Changed;

        /// <summary>An icon still has to reach its place: HorusTray waits for the mouse and keyboard to rest.</summary>
        public volatile bool Waiting;

        /// <summary>False: the places are remembered, but nothing is put back by itself.</summary>
        public bool Locked
        {
            get { return _locked; }
            set { Settings.LockOrder = _locked = value; _failures = 0; _wake.Set(); }
        }

        public void Start()
        {
            if (_thread != null || !Supported) return;
            _thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "OrderKeeper" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        public void Dispose()
        {
            _stop.Set();
            _thread?.Join(2000);
        }

        // ------------------------------------------------------------------ for the menu and the window

        /// <summary>The icons in the order to keep, those of closed programs included. Programs that are gone from the disk are left out.</summary>
        public List<TrayIcon> Icons()
        {
            var icons = TrayIcons.Read();
            TrayIcons.Locate(icons);
            lock (_gate)
            {
                if (_order.Count == 0 || icons.Any(i => i.Live && !_order.Contains(i.Key))) Absorb(icons);
                return icons.Where(i => i.Live || File.Exists(i.Path))
                    .GroupBy(i => i.Key).Select(g => g.FirstOrDefault(i => i.Live) ?? g.First())
                    .Where(i => _order.Contains(i.Key)).OrderBy(i => _order.IndexOf(i.Key)).ToList();
            }
        }

        /// <summary>"Capture the order": what is on screen now is the order to keep. Returns the number of icons on screen.</summary>
        public int Capture()
        {
            var icons = TrayIcons.Read();
            TrayIcons.Locate(icons);
            var live = TrayIcons.LiveKeys(icons);
            lock (_gate)
            {
                Absorb(icons);
                OrderPlan.Learn(_order, live);
                Settings.IconOrder = _order;
            }
            Locked = true;
            Changed?.Invoke();
            return live.Count;
        }

        /// <summary>The user has moved an icon in the window.</summary>
        public void Place(string key, string neighbour, bool after)
        {
            lock (_gate)
            {
                OrderPlan.Place(_order, key, neighbour, after);
                Settings.IconOrder = _order;
            }
            _failures = 0;
            _asked = true;
            _wake.Set();
        }

        // ------------------------------------------------------------------ background work
        private void Loop()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(TrayPromoter.Windows11Key))
                using (var changed = new AutoResetEvent(false))
                {
                    var handles = new WaitHandle[] { _stop, changed, _wake };
                    var armed = false;
                    var pids = new HashSet<int>();
                    var looks = 0;
                    while (true)
                    {
                        // Armed before looking: what changes meanwhile still wakes us up.
                        if (!armed) armed = RegNotifyChangeKeyValue(key.Handle, true, 0x1 | 0x4, changed.SafeWaitHandle, true) == 0;

                        var expected = false;
                        try { expected = Look(); }
                        catch (Exception ex) { Log.Error("OrderKeeper", ex); }

                        // Sleep. An icon to move: until the mouse rests. A closed program whose place has changed: until a program starts.
                        while (true)
                        {
                            var woken = WaitHandle.WaitAny(handles, Waiting ? 250 : expected || !armed ? 3000 : Timeout.Infinite);
                            if (woken == 0) return;
                            if (woken == 1)
                            {
                                armed = false;
                                if (_stop.WaitOne(1000)) return; // let Windows finish
                                break;
                            }
                            if (woken == 2 || !armed) break;
                            if (Waiting)
                            {
                                if (DateTime.UtcNow < _notBefore || TrayMouse.Obstacle(_asked ? CalmAskedMs : CalmMs) != null) continue;
                                break;
                            }

                            var now = TrayIcons.ProcessIds();
                            if (now.Any(p => !pids.Contains(p))) looks = 4; // its icon may take some seconds to come
                            pids = new HashSet<int>(now);
                            if (looks > 0) { looks--; _failures = 0; break; }
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Error("OrderKeeper", ex); }
        }

        /// <summary>Learns what is new and puts one icon back if needed.</summary>
        /// <returns>True when the icon of a closed program will have to be moved when it comes back.</returns>
        private bool Look()
        {
            var icons = TrayIcons.Read();
            if (icons.Count == 0) { Waiting = false; return false; }
            TrayIcons.Locate(icons);
            var live = TrayIcons.LiveKeys(icons);
            var ids = icons.Select(i => i.Id).ToArray();
            Tuple<string, string, bool> move;
            var learned = false;

            lock (_gate)
            {
                // The same icons in another order, and it was not us: the user has moved one by hand on the taskbar.
                if (!_seen.SequenceEqual(ids)) _failures = 0;
                if (DateTime.UtcNow - _movedAt > TimeSpan.FromSeconds(3) && _seen.Length == ids.Length && !_seen.SequenceEqual(ids) && new HashSet<ulong>(_seen).SetEquals(ids) && OrderPlan.Learn(_order, live, icons.ElementAtOrDefault(OrderPlan.Moved(_seen, ids))?.Key))
                {
                    learned = true;
                    Settings.IconOrder = _order;
                }
                _seen = ids;
                learned |= Absorb(icons);
                move = OrderPlan.NextMove(_order, live);
            }
            if (learned) Changed?.Invoke();

            if (move != null && (_locked || _asked) && _failures < MaxFailures)
            {
                Waiting = true;
                if (DateTime.UtcNow < _notBefore || TrayMouse.Obstacle(_asked ? CalmAskedMs : CalmMs) != null) return false;
                while (_moves.Count > 0 && DateTime.UtcNow - _moves.Peek() > TimeSpan.FromMinutes(1)) _moves.Dequeue();
                if (_moves.Count >= MaxMovesPerMinute || !(Move(icons, move) is bool done))
                {
                    _notBefore = DateTime.UtcNow.AddSeconds(3); // the taskbar is hidden or covered: later
                    return false;
                }
                _movedAt = DateTime.UtcNow;
                _moves.Enqueue(_movedAt);
                if (!done) _stop.WaitOne(1000); // let a slow taskbar finish
                var after = TrayIcons.Read();
                lock (_gate) _seen = after.Select(i => i.Id).ToArray();
                _failures = done ? 0 : _failures + 1;
                Log.Write((done ? "Moved " : "Could not move ") + move.Item1 + (move.Item3 ? " after " : " before ") + move.Item2);
                Waiting = _failures < MaxFailures;      // look again at once: another icon may have to move
                if (!Waiting) _asked = false;
                Changed?.Invoke();
                return false;
            }

            if (Waiting) { Waiting = false; Changed?.Invoke(); }
            if (move == null) _asked = false;
            lock (_gate)
                return OrderPlan.Misplaced(_order, icons.Where(i => i.Live || File.Exists(i.Path)).Select(i => i.Key).Distinct().ToList()).Count > 0;
        }

        private bool Absorb(List<TrayIcon> icons)
        {
            if (!OrderPlan.AddNew(_order, icons.Select(i => i.Key).Distinct().ToList(), TrayIcons.LiveKeys(icons))) return false;
            Settings.IconOrder = _order;
            return true;
        }

        /// <returns>Null when the taskbar cannot be reached: nothing was done.</returns>
        private static bool? Move(List<TrayIcon> icons, Tuple<string, string, bool> move)
        {
            var icon = icons.First(i => i.Live && i.Key == move.Item1);
            var target = icons.First(i => i.Live && i.Key == move.Item2);
            var inset = Math.Max(2, target.Bounds.Width / 6);
            Point Middle(Rectangle r) => new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
            var to = new Point(move.Item3 ? target.Bounds.Right - inset : target.Bounds.Left + inset, Middle(target.Bounds).Y);

            var pair = new List<TrayIcon> { icon, target };
            return TrayMouse.Drag(Middle(icon.Bounds), to, () =>
            {
                TrayIcons.Locate(pair);
                if (!icon.Live || !target.Live) return false;
                return move.Item3 ? icon.Bounds.Left == target.Bounds.Right : icon.Bounds.Right == target.Bounds.Left;
            });
        }
    }
}
