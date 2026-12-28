using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Untweak.Services;
using Untweak.SystemCheck;
using Untweak.ViewModels;
using Untweak.Views.Dialogs;

namespace Untweak.Views
{
    public partial class MainWindow : Window
    {
        // Below the width the standard layout is drawn for, its pictures would cover the text
        private const double CompactWidth = 1100;

        private readonly MainViewModel _vm = new MainViewModel(new DialogService());

        public MainWindow()
        {
            InitializeComponent();
            Icon = AppIcon.GetFrame(32);
            UpdateLogoFrame(VisualTreeHelper.GetDpi(this));
            DataContext = _vm;
            _ = new FocusKeeper(this, _vm); // Kept alive by the events it listens to
            double layoutWidth = MinWidth, layoutHeight = MinHeight;

            var zoom = new ScaleTransform();
            WindowContent.LayoutTransform = zoom;
            SizeChanged += (_, __) =>
            {
                // Only a small screen allows less than the layout needs. Shrinking everything beats cutting it off.
                zoom.ScaleX = zoom.ScaleY = Math.Min(1, Math.Min(ActualWidth / layoutWidth, ActualHeight / layoutHeight));
                _vm.IsCompactLayout = ActualWidth / zoom.ScaleX < CompactWidth;
            };
            StateChanged += MainWindow_StateChanged;
            Closing += (_, e) => e.Cancel = !_vm.CanClose();
            Loaded += async (_, __) => await _vm.RefreshStateAsync();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            WindowChromeService.RoundCorners(this);
            _vm.VerifyPage.Flow.WindowHandle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_vm.VerifyPage.Flow.WindowHandle)?.AddHook(WndProc);
            FitToScreen(_vm.VerifyPage.Flow.WindowHandle);
            UpdateLogoFrame(VisualTreeHelper.GetDpi(this));
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            UpdateLogoFrame(newDpi);
        }

        /// <summary>Enlarging a small picture on a scaled screen would blur the logo. Pictures under 32 px have narrower borders, which would break its left alignment.</summary>
        private void UpdateLogoFrame(DpiScale dpi) => Logo.Source = AppIcon.GetFrame(Math.Max(32, (int)Math.Ceiling(Logo.Width * dpi.DpiScaleX)));

        /// <summary>The part of the window's screen that the taskbar leaves free. That screen can be another size and scaling than the main one.</summary>
        internal static Rect WorkAreaOf(Window window, out double scale)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            IntPtr monitor = MonitorFromWindow(new WindowInteropHelper(window).Handle, MONITOR_DEFAULTTONEAREST);
            uint dpi = 0;
            bool known = GetMonitorInfoW(monitor, ref info) && GetDpiForMonitor(monitor, 0, out dpi, out _) == 0 && dpi > 0;
            scale = known ? dpi / 96.0 : VisualTreeHelper.GetDpi(window).DpiScaleX;
            return !known ? SystemParameters.WorkArea : new Rect(info.WorkLeft / scale, info.WorkTop / scale,
                (info.WorkRight - info.WorkLeft) / scale, (info.WorkBottom - info.WorkTop) / scale);
        }

        /// <summary>On a small or strongly scaled screen, the full size would push the title buttons off the top.</summary>
        private void FitToScreen(IntPtr handle)
        {
            var screen = WorkAreaOf(this, out double scale); // By now the window is on the screen with the mouse
            MinWidth = Math.Min(MinWidth, screen.Width);
            MinHeight = Math.Min(MinHeight, screen.Height);
            Width = Math.Min(Width, screen.Width);
            Height = Math.Min(Height, screen.Height);
            // Again, because WPF centers it before the size is limited, and with the scaling of the main screen
            SetWindowPos(handle, IntPtr.Zero, (int)Math.Round((screen.X + (screen.Width - Width) / 2) * scale),
                (int)Math.Round((screen.Y + (screen.Height - Height) / 2) * scale), 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY)
            {
                _ = _vm.VerifyPage.Flow.HandleHotkeyAsync(); // Reports its own errors
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void MainWindow_StateChanged(object? sender, EventArgs e)
        {
            // A maximized window reaches past the screen edges by its frame: the resize border plus 4 of padding
            var frame = SystemParameters.WindowResizeBorderThickness;
            WindowOuterBorder.Padding = WindowState == WindowState.Maximized
                ? new Thickness(frame.Left + 4, frame.Top + 4, frame.Right + 4, frame.Bottom + 4)
                : new Thickness(0);
        }

        private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void BtnMaximize_Click(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const uint SWP_NOSIZE = 1, SWP_NOZORDER = 4, SWP_NOACTIVATE = 16;

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
