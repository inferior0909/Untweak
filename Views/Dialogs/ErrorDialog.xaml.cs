using System.Windows;

namespace Untweak.Views.Dialogs
{
    public partial class ErrorDialog : Window
    {
        public ErrorDialog(string title, string message)
        {
            InitializeComponent();
            Title = title;
            BodyText.Text = message;
        }
    }
}
