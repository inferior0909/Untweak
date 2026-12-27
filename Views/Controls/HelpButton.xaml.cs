using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Untweak.ViewModels;

namespace Untweak.Views.Controls
{
    /// <summary>
    /// The round "?" and its bubble. Hovering or keyboard focus shows the bubble, a click pins it. It closes on Esc, on a click
    /// elsewhere, on scrolling, when the window moves or loses focus, and when its text changes.
    /// </summary>
    public partial class HelpButton : UserControl
    {
        public static readonly DependencyProperty HelpProperty = DependencyProperty.Register(
            nameof(Help), typeof(HelpContent), typeof(HelpButton), new PropertyMetadata(null, (d, _) => ((HelpButton)d).Close()));
        public static readonly DependencyProperty AlignTargetProperty = DependencyProperty.Register(
            nameof(AlignTarget), typeof(FrameworkElement), typeof(HelpButton));
        public static readonly DependencyProperty OnPageProperty = DependencyProperty.Register(
            nameof(OnPage), typeof(bool), typeof(HelpButton));

        private static HelpButton? _open;

        private readonly DispatcherTimer _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        private Window? _window;
        private bool _pinned;

        public HelpContent? Help { get => (HelpContent?)GetValue(HelpProperty); set => SetValue(HelpProperty, value); }

        /// <summary>The bubble starts at the left edge of this element and is never wider than it.</summary>
        public FrameworkElement? AlignTarget { get => (FrameworkElement?)GetValue(AlignTargetProperty); set => SetValue(AlignTargetProperty, value); }

        /// <summary>True on the page background, false on a card.</summary>
        public bool OnPage { get => (bool)GetValue(OnPageProperty); set => SetValue(OnPageProperty, value); }

        public double MaxBubbleWidth { get; set; } = 404;

        public HelpButton()
        {
            InitializeComponent();
            Bubble.CustomPopupPlacementCallback = PlaceBubble;
            _hoverTimer.Tick += (_, __) =>
            {
                _hoverTimer.Stop();
                if (Trigger.IsMouseOver) Open(pin: false);
            };
            IsVisibleChanged += (_, __) => { if (!IsVisible) Close(); };
        }

        private void Open(bool pin)
        {
            if (Help == null) return;
            if (_open != this)
            {
                _open?.Close();
                var target = AlignTarget ?? this;
                double width = target.ActualWidth > 120 ? Math.Min(MaxBubbleWidth, target.ActualWidth) : MaxBubbleWidth;
                double middle = Trigger.TranslatePoint(new Point(Trigger.ActualWidth / 2, 0), target).X;
                BubbleBody.Width = width;
                Arrow.Margin = new Thickness(Math.Max(12, Math.Min(middle - 8, width - 28)), 0, 0, 0);
                Bubble.PlacementTarget = target;
                Bubble.IsOpen = true;
                Trigger.Tag = "open";
                _open = this;
                WatchWindow(Window.GetWindow(this));
            }
            _pinned = pin;
            BubbleRoot.IsHitTestVisible = pin; // Otherwise the bubble itself would end the hover
        }

        private void Close()
        {
            _hoverTimer.Stop();
            if (_open != this) return;
            _open = null;
            _pinned = false;
            Trigger.Tag = null;
            Bubble.IsOpen = false;
            WatchWindow(null);
        }

        private CustomPopupPlacement[] PlaceBubble(Size popupSize, Size targetSize, Point offset)
        {
            var target = (FrameworkElement)Bubble.PlacementTarget;
            double dpiScale = target.ActualWidth > 0 ? targetSize.Width / target.ActualWidth : 1; // The result is in screen pixels
            double bottom = Trigger.TranslatePoint(new Point(0, Trigger.ActualHeight), target).Y;
            return new[] { new CustomPopupPlacement(new Point(-BubbleRoot.Margin.Left * dpiScale, bottom * dpiScale), PopupPrimaryAxis.Horizontal) };
        }

        private void WatchWindow(Window? window)
        {
            if (_window != null)
            {
                _window.PreviewMouseDown -= Window_PreviewMouseDown;
                _window.PreviewKeyDown -= Window_PreviewKeyDown;
                _window.PreviewMouseWheel -= Window_PreviewMouseWheel;
                _window.SizeChanged -= Window_SizeChanged;
                _window.LocationChanged -= Window_Changed;
                _window.Deactivated -= Window_Changed;
            }
            _window = window;
            if (window == null) return;
            window.PreviewMouseDown += Window_PreviewMouseDown;
            window.PreviewKeyDown += Window_PreviewKeyDown;
            window.PreviewMouseWheel += Window_PreviewMouseWheel;
            window.SizeChanged += Window_SizeChanged;
            window.LocationChanged += Window_Changed;
            window.Deactivated += Window_Changed;
        }

        private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!Trigger.IsMouseOver && !BubbleRoot.IsMouseOver) Close();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            Close();
            e.Handled = true;
        }

        private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e) => Close();
        private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => Close();
        private void Window_Changed(object? sender, EventArgs e) => Close();

        private void Trigger_Click(object sender, RoutedEventArgs e)
        {
            _hoverTimer.Stop();
            if (_open == this && _pinned) Close();
            else Open(pin: true);
        }

        private void Trigger_MouseEnter(object sender, MouseEventArgs e)
        {
            if (_open != this) _hoverTimer.Start();
        }

        private void Trigger_MouseLeave(object sender, MouseEventArgs e)
        {
            if (!_pinned) Close();
        }

        private void Trigger_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (_open != this) Open(pin: false);
        }

        private void Trigger_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (!_pinned) Close();
        }
    }
}
