using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Untweak.Localization;
using Untweak.Models;

namespace Untweak.Views.Dialogs
{
    /// <summary>Asks before restoring the initial settings, with a list of what that changes.</summary>
    public partial class RestoreAllDialog : Window
    {
        public RestoreAllDialog(IReadOnlyList<string> toolChanged, IReadOnlyList<string> changedElsewhere,
            IReadOnlyList<TweakOperationLog> unreadable, bool discardsEdits)
        {
            InitializeComponent();
            EditsNote.Visibility = discardsEdits ? Visibility.Visible : Visibility.Collapsed;
            Groups.ItemsSource = new[]
            {
                Group("RestoreGroupToolFmt", toolChanged),
                Group("RestoreGroupElsewhereFmt", changedElsewhere),
                Group("RestoreGroupUnreadableFmt", unreadable.Select(e => $"{e.TweakId}: {e.Message}").ToList())
            }.Where(group => group.Value.Count > 0).ToList();
        }

        private static KeyValuePair<string, IReadOnlyList<string>> Group(string titleKey, IReadOnlyList<string> lines) =>
            new KeyValuePair<string, IReadOnlyList<string>>(Loc.Format(titleKey, lines.Count), lines);

        private void RestoreButton_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
