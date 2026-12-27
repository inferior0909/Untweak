using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Untweak.ViewModels;
using Untweak.Views.Controls;

namespace Untweak.Views
{
    /// <summary>
    /// When the control with the keyboard focus is disabled, hidden or replaced, WPF moves the focus to the window itself and
    /// Tab starts over at the first control. This puts it back on that control, or on the nearest one that can be used.
    /// </summary>
    internal sealed class FocusKeeper
    {
        internal const string CaptionButtonsName = "CaptionButtons";

        private readonly Window _window;
        private readonly MainViewModel _vm;
        private List<DependencyObject> _lastFocus = new List<DependencyObject>();
        private bool _enterHeld;

        public FocusKeeper(Window window, MainViewModel vm)
        {
            _window = window;
            _vm = vm;
            window.GotKeyboardFocus += (_, e) =>
            {
                if (e.NewFocus == window) RestoreLater();
                else if (e.NewFocus is Visual control) _lastFocus = PathOf(control);
            };
            window.Activated += (_, __) => RestoreLater();
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.IsIdle)) RestoreLater();
            };
            // Enter clicks again while it is held down. It must not go on to click the button the focus was moved to.
            window.PreviewKeyDown += (_, e) =>
            {
                if (_enterHeld && e.Key == Key.Enter && e.IsRepeat) e.Handled = true;
                else _enterHeld = false;
            };
        }

        // After the bindings, the commands and the layout have caught up
        private void RestoreLater() => _window.Dispatcher.BeginInvoke(new Action(Restore), DispatcherPriority.Input);

        private void Restore()
        {
            if (_vm.IsBusy || !_window.IsActive) return; // Tried again when it is idle or active
            if (Keyboard.FocusedElement is { } focused && focused != _window) return; // Not lost, or already moved by the user
            if (FindUsable(_lastFocus) is not { } target) return;
            _enterHeld = Keyboard.IsKeyDown(Key.Enter);
            target.Focus();
        }

        /// <summary>The control and everything around it, from the inside out. Noted in advance: a replaced control has lost its parents.</summary>
        internal static List<DependencyObject> PathOf(DependencyObject control)
        {
            var path = new List<DependencyObject>();
            for (DependencyObject? d = control; d != null; d = VisualTreeHelper.GetParent(d)) path.Add(d);
            return path;
        }

        /// <summary>The control itself if possible, otherwise the closest one: what follows it first, then what precedes it, then further out.</summary>
        internal static UIElement? FindUsable(List<DependencyObject> path)
        {
            if (path.FirstOrDefault() is UIElement self && IsUsable(self)) return self;
            for (int i = 1; i < path.Count; i++)
            {
                var children = Children(path[i]).ToList();
                int lost = children.IndexOf(path[i - 1]); // -1 if it was replaced: then all children, from the first
                var nearest = children.Skip(lost + 1).Concat(children.Take(lost).Reverse());
                if (nearest.Select(FirstUsable).FirstOrDefault(found => found != null) is { } target) return target;
            }
            return null;
        }

        private static UIElement? FirstUsable(DependencyObject d)
        {
            if (d is UIElement { IsVisible: false } or UIElement { IsEnabled: false }) return null;
            if (d is HelpButton or FrameworkElement { Name: CaptionButtonsName }) return null; // The first opens its bubble on focus
            if (d is ListBox list) return list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as UIElement;
            if (d is UIElement element && IsUsable(element)) return element;
            return Children(d).Select(FirstUsable).FirstOrDefault(found => found != null);
        }

        private static bool IsUsable(UIElement element) =>
            element.IsVisible && element.IsEnabled && element.Focusable && KeyboardNavigation.GetIsTabStop(element);

        private static IEnumerable<DependencyObject> Children(DependencyObject parent) =>
            Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => VisualTreeHelper.GetChild(parent, i));
    }
}
