using System;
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
            DataContext = _vm;
            _ = new FocusKeeper(this, _vm); // Kept alive by the events it listens to
            // On a small or strongly scaled screen, centering the full size would push the title buttons off the top
            var screen = SystemParameters.WorkArea;
            double layoutWidth = MinWidth, layoutHeight = MinHeight;
            MinWidth = Math.Min(MinWidth, screen.Width);
            MinHeight = Math.Min(MinHeight, screen.Height);
            Width = Math.Min(Width, screen.Width);
            Height = Math.Min(Height, screen.Height);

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
    }
}
