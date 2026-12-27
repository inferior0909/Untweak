using System.Windows;
using System.Windows.Interop;
using Untweak.SystemCheck;

namespace Untweak.Services
{
    internal static class WindowChromeService
    {
        /// <summary>Asks for the rounded corners of Windows 11. False on Windows 10, which keeps square ones. The window needs a handle.</summary>
        public static bool RoundCorners(Window window)
        {
            int preference = NativeMethods.DWMWCP_ROUND;
            return NativeMethods.DwmSetWindowAttribute(new WindowInteropHelper(window).Handle,
                NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int)) == 0;
        }
    }
}
