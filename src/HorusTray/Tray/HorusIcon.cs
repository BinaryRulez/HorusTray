using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace HorusTray.Tray
{
    /// <summary>The Eye of Horus icon, embedded in the exe (drawn by tools/make-icon.py).</summary>
    internal static class HorusIcon
    {
        /// <summary>Loads the frame that best fits the notification area at the current DPI.</summary>
        public static Icon Load() => Load(SystemInformation.SmallIconSize);

        public static Icon Load(Size size)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("HorusTray.app.ico"))
                return new Icon(s, size);
        }
    }
}
