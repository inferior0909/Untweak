using System.IO;
using System.Reflection;
using System.Windows;

namespace Untweak.Views.Dialogs
{
    public partial class LicenseDialog : Window
    {
        public LicenseDialog()
        {
            InitializeComponent();
            // The PresentMon license does not name the program it belongs to
            LicenseText.Text = "===== Untweak (GPL-3.0-only) =====\n\n" + Read("Untweak.LICENSE").Trim() +
                "\n\n\n===== Intel PresentMon v2.6.1 (MIT) =====\n\n" + Read("Untweak.Assets.PresentMon-LICENSE.txt").Trim();
        }

        private static string Read(string resourceName)
        {
            using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)!);
            return reader.ReadToEnd();
        }
    }
}
