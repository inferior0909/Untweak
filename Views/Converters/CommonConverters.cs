using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Untweak.Views.Converters
{
    /// <summary>Visible for true and for anything that is not null or an empty string.</summary>
    public sealed class ShowConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object parameter, CultureInfo culture) =>
            value is null or false or "" ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>Collapsed for true, otherwise visible.</summary>
    public sealed class HideConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object parameter, CultureInfo culture) =>
            value is true ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>Ties an enum to one of its values: a radio button is checked, or a page visible, while it has that value.</summary>
    public sealed class MatchConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object parameter, CultureInfo culture)
        {
            bool match = value?.ToString() == (string)parameter;
            return targetType == typeof(Visibility) ? (match ? Visibility.Visible : Visibility.Collapsed) : (object)match;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is true ? Enum.Parse(targetType, (string)parameter) : Binding.DoNothing;
    }
}
