using System.Reflection;
using System.Windows;
using Untweak.Localization;

namespace Untweak.Views.Dialogs
{
    public partial class AboutDialog : Window
    {
        internal const string ProjectHomeUrl = "https://github.com/inferior0909/Untweak";
        internal const string IssuesUrl = ProjectHomeUrl + "/issues";
        internal const string SponsorUrl = ""; // While empty, the button says that sponsoring is not set up yet

        private readonly DialogService _dialogs;

        internal static string AboutVersion => "v" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        public AboutDialog(DialogService dialogs)
        {
            InitializeComponent();
            _dialogs = dialogs;
            Logo.Source = AppIcon.GetFrame(128);
            VersionText.Text = AboutVersion;
        }

        private void ProjectHome_Click(object sender, RoutedEventArgs e) => _dialogs.OpenUri(ProjectHomeUrl);

        private void ReportIssue_Click(object sender, RoutedEventArgs e) => _dialogs.OpenUri(IssuesUrl);

        private void Sponsor_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(SponsorUrl)) _dialogs.ShowError(Loc.Get("SponsorPendingTitle"), Loc.Get("SponsorPendingBody"));
            else _dialogs.OpenUri(SponsorUrl);
        }

        private void License_Click(object sender, RoutedEventArgs e) => _dialogs.ShowLicense();
    }
}
