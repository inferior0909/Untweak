using System.Windows.Controls;
using System.Windows.Input;

namespace Untweak.Views
{
    public partial class SystemCheckView : UserControl
    {
        public SystemCheckView()
        {
            InitializeComponent();
        }

        // A list that cannot move further would still swallow the wheel, instead of leaving it to the column around it
        private void Displays_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            var list = (ScrollViewer)sender;
            if (e.Delta > 0 ? list.VerticalOffset > 0 : list.VerticalOffset < list.ScrollableHeight) return;
            e.Handled = true;
            SideScroll.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
        }
    }
}
