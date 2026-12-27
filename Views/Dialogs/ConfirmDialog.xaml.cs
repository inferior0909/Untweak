using System.Windows;

namespace Untweak.Views.Dialogs
{
    public partial class ConfirmDialog : Window
    {
        public ConfirmDialog(string title, string body, string confirmText)
        {
            InitializeComponent();
            Title = title;
            BodyText.Text = body;
            ConfirmButton.Content = confirmText;
        }

        private void ConfirmButton_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
