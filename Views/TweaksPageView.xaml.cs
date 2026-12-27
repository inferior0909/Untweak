using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Untweak.Views
{
    public partial class TweaksPageView : UserControl
    {
        public TweaksPageView()
        {
            InitializeComponent();
        }

        private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var list = (ListBox)sender;
            if (list.SelectedItem == null) return;
            // After the layout: the page may only just have become visible, and the card may still show a scroll bar the previous item needed
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
                DetailScroll.InvalidateMeasure();
            }), DispatcherPriority.Loaded);

            if (!SystemParameters.ClientAreaAnimation) return;
            var duration = TimeSpan.FromMilliseconds(150);
            DetailBody.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration));
            DetailBody.RenderTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, duration));
        }

        private void FpsBox_PreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = !IsDigits(e.Text);

        private void FpsBox_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (!IsDigits(e.DataObject.GetData(typeof(string)) as string)) e.CancelCommand();
        }

        private static bool IsDigits(string? text) => !string.IsNullOrEmpty(text) && text!.All(c => c is >= '0' and <= '9');
    }
}
