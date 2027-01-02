using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using HorusTray.Core;
using HorusTray.Util;

namespace HorusTray.Tray
{
    /// <summary>The window of the left click: a copy of the notification area, where the icons are dragged to their place.</summary>
    internal sealed class OrderWindow : Form
    {
        private readonly OrderKeeper _keeper;
        private readonly IconBar _bar;
        private readonly Label _status;
        private readonly CheckBox _only;
        private readonly Button _capture;
        private List<TrayIcon> _icons = new List<TrayIcon>();
        private bool _loading, _again, _placed;

        public OrderWindow(OrderKeeper keeper, Icon icon, Action capture)
        {
            _keeper = keeper;
            bool IsDark(string name) => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", name, 1) is int light && light == 0;
            var dark = IsDark("AppsUseLightTheme");
            var darkBar = IsDark("SystemUsesLightTheme"); // like the taskbar, for which the icons are drawn
            BackColor = dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
            ForeColor = dark ? Color.White : Color.FromArgb(27, 27, 27);

            Text = L.T("order_title");
            Icon = icon;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            StartPosition = FormStartPosition.Manual;

            _bar = new IconBar(S(44), S(24)) { BackColor = darkBar ? Color.FromArgb(45, 45, 45) : Color.White, ForeColor = darkBar ? Color.White : Color.Black };
            _bar.Moved += (key, neighbour, after) => { _keeper.Place(key, neighbour, after); Reload(); };
            _bar.HoverChanged += ShowStatus;
            _status = new Label { AutoSize = false, AutoEllipsis = true, Text = L.T("order_loading"), TextAlign = ContentAlignment.MiddleLeft };
            _only = new CheckBox { AutoSize = true, Text = L.T("order_only"), Checked = Settings.OnlyPresent };
            _only.CheckedChanged += (s, e) => { Settings.OnlyPresent = _only.Checked; Display(); };
            _capture = new Button { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(S(8), S(2), S(8), S(2)), Text = L.T("capture"), FlatStyle = dark ? FlatStyle.Flat : FlatStyle.System };
            _capture.Click += (s, e) => capture();
            Controls.AddRange(new Control[] { _bar, _status, _only, _capture });
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

            _keeper.Changed += OnKeeperChanged;
            Display();
        }

        private int S(int value) => value * DeviceDpi / 96;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Reload();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _keeper.Changed -= OnKeeperChanged;
            base.Dispose(disposing);
        }

        private void OnKeeperChanged()
        {
            try { if (IsHandleCreated) BeginInvoke(new Action(Reload)); }
            catch (InvalidOperationException) { } // the window has just been closed
        }

        private async void Reload()
        {
            if (_loading) { _again = true; return; }
            _loading = true;
            try
            {
                do
                {
                    _again = false;
                    var icons = await Task.Run(() => _keeper.Icons());
                    if (IsDisposed) return;
                    _icons = icons;
                    Display();
                }
                while (_again);
            }
            catch (Exception ex) { Log.Error("Order window", ex); }
            finally { _loading = false; }
        }

        private void Display()
        {
            _bar.SetIcons(_icons.Where(i => i.Live || !_only.Checked).ToList());
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            var margin = S(12);

            // Wide enough for its texts and for the icons, which wrap when the screen is too narrow.
            var width = Math.Max(_only.PreferredSize.Width + _capture.PreferredSize.Width + S(24), S(380));
            width = Math.Max(width, Math.Min(_bar.WidthFor(_bar.Count), _bar.WidthFor(Math.Max(1, (area.Width * 8 / 10 - 2 * margin) / S(44)))));
            _bar.SetBounds(margin, margin, width, _bar.HeightFor(width));
            _status.SetBounds(margin, _bar.Bottom + S(6), width, S(22));
            var row = _status.Bottom + S(8);
            _only.Location = new Point(margin, row + (_capture.PreferredSize.Height - _only.PreferredSize.Height) / 2);
            _capture.Location = new Point(margin + width - _capture.PreferredSize.Width, row);
            ClientSize = new Size(width + 2 * margin, row + _capture.PreferredSize.Height + margin);

            // Above the notification area, then wherever the user puts it.
            if (!_placed || !area.Contains(Bounds)) Location = new Point(area.Right - Width - margin, area.Bottom - Height - margin);
            _placed |= _icons.Count > 0;
            ShowStatus();
        }

        private void ShowStatus()
        {
            var icon = _bar.Hovered;
            _status.Text = icon != null ? IconBar.NameOf(icon) + (icon.Live ? "" : " " + L.T("order_absent"))
                : _icons.Count == 0 ? L.T("order_loading")
                : _keeper.Waiting ? L.T("order_wait") : L.T("order_help");
        }
    }

    /// <summary>The row of icons. Dragging shows a line where the icon will go.</summary>
    internal sealed class IconBar : Control
    {
        private readonly int _cell, _size;
        private readonly ToolTip _tip = new ToolTip { InitialDelay = 300, ReshowDelay = 50, AutoPopDelay = 20000 };
        private readonly Dictionary<string, Bitmap> _images = new Dictionary<string, Bitmap>();
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>();
        private List<TrayIcon> _icons = new List<TrayIcon>();
        private int _hover = -1, _pressed = -1, _gap = -1;
        private bool _dragging;
        private Point _start, _mouse;

        public IconBar(int cell, int size)
        {
            _cell = cell;
            _size = size;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        /// <summary>This icon, next to that one, after it or before it.</summary>
        public event Action<string, string, bool> Moved;
        public event Action HoverChanged;

        public int Count => _icons.Count;
        public TrayIcon Hovered => _hover >= 0 && _hover < _icons.Count ? _icons[_hover] : null;

        private int Edge => _cell / 8;
        private int PerRow => Math.Max(1, (Width - 2 * Edge) / _cell);
        public int WidthFor(int count) => count * _cell + 2 * Edge;
        public int HeightFor(int width) => Math.Max(1, (int)Math.Ceiling(_icons.Count / (double)Math.Max(1, (width - 2 * Edge) / _cell))) * _cell + 2 * Edge;

        public void SetIcons(List<TrayIcon> icons)
        {
            if (_dragging) return; // not under the hand; the drop reloads
            _icons = icons;
            _pressed = _gap = -1;
            if (_hover >= icons.Count) _hover = -1;
            Invalidate();
        }

        private Rectangle CellAt(int i) => new Rectangle(Edge + i % PerRow * _cell, Edge + i / PerRow * _cell, _cell, _cell);

        private int IndexAt(Point p)
        {
            for (var i = 0; i < _icons.Count; i++) if (CellAt(i).Contains(p)) return i;
            return -1;
        }

        /// <summary>The space between two icons nearest to the pointer: 0 is before the first one.</summary>
        private int GapAt(Point p)
        {
            var rows = (_icons.Count - 1) / PerRow;
            var row = Math.Max(0, Math.Min(rows, (p.Y - Edge) / _cell));
            var column = Math.Max(0, Math.Min(PerRow, (int)Math.Round((p.X - Edge) / (double)_cell)));
            return Math.Min(_icons.Count, row * PerRow + column);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _pressed = IndexAt(e.Location);
            _start = e.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _mouse = e.Location;
            if (_pressed >= 0 && !_dragging && (Math.Abs(e.X - _start.X) >= SystemInformation.DragSize.Width || Math.Abs(e.Y - _start.Y) >= SystemInformation.DragSize.Height))
            {
                _dragging = true;
                _tip.Hide(this);
                Cursor = Cursors.SizeAll;
            }
            if (_dragging)
            {
                _gap = GapAt(e.Location);
                Invalidate();
                return;
            }
            SetHover(IndexAt(e.Location));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_dragging) SetHover(-1);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int from = _pressed, gap = _gap;
            var dropped = _dragging;
            EndDrag();
            if (!dropped || gap == from || gap == from + 1) return;

            var icon = _icons[from];
            var neighbour = gap > 0 ? _icons[gap - 1] : _icons[0];
            _icons.RemoveAt(from);
            _icons.Insert(gap > from ? gap - 1 : gap, icon);
            SetHover(IndexAt(e.Location));
            Moved?.Invoke(icon.Key, neighbour.Key, gap > 0);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_dragging && !Capture && MouseButtons == MouseButtons.None) return; // the normal end: OnMouseUp does it
            if (_dragging && !Capture) EndDrag();
        }

        private void EndDrag()
        {
            _dragging = false;
            _pressed = _gap = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }

        private void SetHover(int index)
        {
            if (_hover == index) return;
            _hover = index;
            _tip.SetToolTip(this, Hovered == null ? null : Describe(Hovered));
            Invalidate();
            HoverChanged?.Invoke();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            for (var i = 0; i < _icons.Count; i++)
            {
                var cell = CellAt(i);
                if (i == (_dragging ? _pressed : _hover))
                    using (var brush = new SolidBrush(Color.FromArgb(28, ForeColor))) g.FillRectangle(brush, Rectangle.Inflate(cell, -2, -2));
                Draw(g, _icons[i], cell, _dragging && i == _pressed ? 0.25f : _icons[i].Live ? 1f : 0.4f);
            }
            if (!_dragging || _gap < 0) return;

            // The line, at the end of a row rather than at the start of the next one when the pointer is there.
            var end = _gap == _icons.Count || (_gap > 0 && _gap % PerRow == 0 && _mouse.X > Width / 2);
            var near = CellAt(end ? _gap - 1 : _gap);
            var x = end ? near.Right : near.Left;
            var w = Math.Max(3, _cell / 14);
            using (var brush = new SolidBrush(SystemColors.Highlight)) g.FillRectangle(brush, x - w / 2, near.Top + 2, w, near.Height - 4);
            Draw(g, _icons[_pressed], new Rectangle(_mouse.X - _cell / 2, _mouse.Y - _cell / 2, _cell, _cell), 0.85f);
        }

        private void Draw(Graphics g, TrayIcon icon, Rectangle cell, float opacity)
        {
            var image = ImageOf(icon);
            var box = new Rectangle(cell.X + (cell.Width - _size) / 2, cell.Y + (cell.Height - _size) / 2, _size, _size);
            using (var attributes = new ImageAttributes())
            {
                attributes.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
                g.DrawImage(image, box, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
            }
        }

        /// <summary>The picture Windows keeps of the icon, else the icon of the program.</summary>
        private Bitmap ImageOf(TrayIcon icon)
        {
            if (_images.TryGetValue(icon.Key, out var image)) return image;
            try { using (var stream = new MemoryStream(icon.Snapshot)) using (var png = Image.FromStream(stream)) image = new Bitmap(png); }
            catch
            {
                try { using (var i = Icon.ExtractAssociatedIcon(icon.Path)) image = i.ToBitmap(); }
                catch { image = SystemIcons.Application.ToBitmap(); }
            }
            MakeVisible(image);
            return _images[icon.Key] = image;
        }

        /// <summary>Windows draws its own icons in white and recolours them for the taskbar: here, white on white would show nothing.</summary>
        private void MakeVisible(Bitmap image)
        {
            var back = BackColor.GetBrightness();
            var seen = false;
            for (var y = 0; y < image.Height; y++)
                for (var x = 0; x < image.Width; x++)
                {
                    var c = image.GetPixel(x, y);
                    if (c.A < 32) continue;
                    if (c.GetSaturation() > 0.1f && c.GetBrightness() < 0.97f || Math.Abs(c.GetBrightness() - back) > 0.3f) return;
                    seen = true;
                }
            if (!seen) return;
            for (var y = 0; y < image.Height; y++)
                for (var x = 0; x < image.Width; x++) image.SetPixel(x, y, Color.FromArgb(image.GetPixel(x, y).A, ForeColor));
        }

        /// <summary>The name of the program, as Windows shows it.</summary>
        public static string NameOf(TrayIcon icon)
        {
            if (Names.TryGetValue(icon.Path, out var name)) return name;
            try { name = FileVersionInfo.GetVersionInfo(icon.Path).FileDescription; }
            catch { name = null; }
            return Names[icon.Path] = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(icon.Path) : name.Trim();
        }

        private static string Describe(TrayIcon icon)
        {
            var lines = new List<string> { NameOf(icon) + (icon.Live ? "" : " " + L.T("order_absent")) };
            if (!string.IsNullOrWhiteSpace(icon.Tooltip) && icon.Tooltip.Trim() != NameOf(icon)) lines.Add(icon.Tooltip.Trim());
            lines.Add(icon.Path);
            return string.Join("\n", lines);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _tip.Dispose();
                foreach (var image in _images.Values) image.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
