using System;
using System.Reflection;
using System.Windows;

namespace Untweak.Views.Dialogs
{
    public partial class AboutDialog : Window
    {
        internal const string ProjectHomeUrl = "https://github.com/inferior0909/Untweak";
        internal const string IssuesUrl = ProjectHomeUrl + "/issues";
        internal const string SponsorUrl = ProjectHomeUrl + "#支持项目";

        private readonly DialogService _dialogs;

        internal static string AboutVersion => "v" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        public AboutDialog(DialogService dialogs)
        {
            InitializeComponent();
            _dialogs = dialogs;
            Logo.Source = AppIcon.GetFrame(128);
            VersionText.Text = AboutVersion;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            const double gap = 20;
            var screen = MainWindow.WorkAreaOf(this, out _);
            MaxHeight = Math.Max(320, screen.Height - 2 * gap);
            // WPF centered it at its full height, which can put the close button above the top of a small screen
            Top = Math.Max(Top, screen.Top + gap);
        }

        private void ProjectHome_Click(object sender, RoutedEventArgs e) => _dialogs.OpenUri(ProjectHomeUrl);

        private void ReportIssue_Click(object sender, RoutedEventArgs e) => _dialogs.OpenUri(IssuesUrl);

        private void Sponsor_Click(object sender, RoutedEventArgs e) => _dialogs.OpenUri(SponsorUrl);

        private void License_Click(object sender, RoutedEventArgs e) => _dialogs.ShowLicense();
    }
}
