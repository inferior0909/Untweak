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
        public static readonly DependencyProperty CanStackProperty = DependencyProperty.Register(
            nameof(CanStack), typeof(bool), typeof(TitlePanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

        private bool _stacked;

        public bool CanStack { get => (bool)GetValue(CanStackProperty); set => SetValue(CanStackProperty, value); }

        public double MinTitleHeight { get; set; } = 44; // As tall as a button, so the title stays in place when one appears
        public double StackGap { get; set; } = 8;
        public double ActionsOffset { get; set; } = 8; // The left margin of the second child, taken back when it is below the title

        private UIElement Title => InternalChildren[0];
        private UIElement Actions => InternalChildren[1];
        private double TitleHeight => Math.Max(MinTitleHeight, Title.DesiredSize.Height);

        protected override Size MeasureOverride(Size available)
        {
            var unlimited = new Size(double.PositiveInfinity, double.PositiveInfinity);
            Actions.Measure(unlimited);
            Size actions = Actions.DesiredSize;
            Title.Measure(unlimited);
            double oneLine = Title.DesiredSize.Height;

            Title.Measure(new Size(Math.Max(0, available.Width - actions.Width), double.PositiveInfinity));
            // With no width left at all, text counts as unlimited and stays on one line
            _stacked = CanStack && actions.Height > 0 && (Title.DesiredSize.Height > oneLine || actions.Width >= available.Width);
            if (!_stacked) return new Size(Title.DesiredSize.Width + actions.Width, Math.Max(TitleHeight, actions.Height));

            Title.Measure(new Size(available.Width, double.PositiveInfinity));
            Actions.Measure(new Size(Math.Max(0, available.Width + ActionsOffset), double.PositiveInfinity));
            actions = Actions.DesiredSize;
            return new Size(Math.Max(Title.DesiredSize.Width, actions.Width - ActionsOffset), TitleHeight + StackGap + actions.Height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            Size actions = Actions.DesiredSize;
            if (_stacked)
            {
                Title.Arrange(new Rect(0, 0, final.Width, TitleHeight));
                Actions.Arrange(new Rect(-ActionsOffset, TitleHeight + StackGap, actions.Width, actions.Height));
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
