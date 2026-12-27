using System;
using System.Windows;
using System.Windows.Controls;

namespace Untweak.Views.Controls
{
    /// <summary>
    /// Two children: a title, and its tags and buttons at the right edge. With <see cref="CanStack"/> the second one moves below
    /// the title when the title would otherwise not fit on one line. Decided on every layout, so it follows any change of size or text.
    /// </summary>
    public sealed class TitlePanel : Panel
    {
        private const double TitleMinHeight = 44; // As tall as a button, so the title stays in place when one appears
        private const double Gap = 8; // Also the left margin of each tag and button

        public static readonly DependencyProperty CanStackProperty = DependencyProperty.Register(
            nameof(CanStack), typeof(bool), typeof(TitlePanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

        private bool _stacked;

        public bool CanStack { get => (bool)GetValue(CanStackProperty); set => SetValue(CanStackProperty, value); }

        private UIElement Title => InternalChildren[0];
        private UIElement Actions => InternalChildren[1];
        private double TitleHeight => Math.Max(TitleMinHeight, Title.DesiredSize.Height);

        protected override Size MeasureOverride(Size available)
        {
            var unlimited = new Size(double.PositiveInfinity, double.PositiveInfinity);
            Actions.Measure(unlimited);
            Size actions = Actions.DesiredSize;
            Title.Measure(unlimited);
            double oneLine = Title.DesiredSize.Height;

            Title.Measure(new Size(Math.Max(0, available.Width - actions.Width), double.PositiveInfinity));
            _stacked = CanStack && actions.Height > 0 && Title.DesiredSize.Height > oneLine;
            if (!_stacked) return new Size(Title.DesiredSize.Width + actions.Width, Math.Max(TitleHeight, actions.Height));

            Title.Measure(new Size(available.Width, double.PositiveInfinity));
            return new Size(Math.Max(Title.DesiredSize.Width, actions.Width - Gap), TitleHeight + Gap + actions.Height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            Size actions = Actions.DesiredSize;
            if (_stacked)
            {
                Title.Arrange(new Rect(0, 0, final.Width, TitleHeight));
                Actions.Arrange(new Rect(-Gap, TitleHeight + Gap, actions.Width, actions.Height));
            }
            else
            {
                double titleWidth = Math.Max(0, final.Width - actions.Width);
                Title.Arrange(new Rect(0, 0, titleWidth, final.Height));
                Actions.Arrange(new Rect(titleWidth, 0, actions.Width, final.Height));
            }
            return final;
        }
    }
}
