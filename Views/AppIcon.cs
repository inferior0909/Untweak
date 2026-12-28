using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Untweak.Views
{
    internal static class AppIcon
    {
        // Smallest first
        private static readonly BitmapFrame[] Frames = Load();

        /// <summary>The smallest picture in the icon file with at least this many pixels, or else the largest one.</summary>
        internal static ImageSource? GetFrame(int minPixels)
        {
            var frame = Frames.FirstOrDefault(f => f.PixelWidth >= minPixels) ?? Frames.LastOrDefault();
            frame?.Freeze();
            return frame;
        }

        private static BitmapFrame[] Load()
        {
            // System.Drawing.Icon would garble the frames stored as PNG
            using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Icon/Untweak.ico")).Stream;
            var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            return decoder.Frames.OrderBy(f => f.PixelWidth).ToArray();
        }
    }
}
