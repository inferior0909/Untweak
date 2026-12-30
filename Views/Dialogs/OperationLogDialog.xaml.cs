using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Untweak.Localization;
using Untweak.Models;

namespace Untweak.Views.Dialogs
{
    /// <summary>What the last action did. If anything failed, also why and what to do about it.</summary>
    public partial class OperationLogDialog : Window
    {
        public OperationLogDialog(IReadOnlyList<TweakOperationLog> logs, bool canUndoRest)
        {
            InitializeComponent();
            var done = logs.Where(l => l.Success).ToList();
            var failed = logs.Where(l => !l.Success).ToList();
            static Visibility If(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

            Title = failed.Count > 0 ? Loc.Format("LogFailedTitle", failed.Count) : Loc.Get("LogDialogTitle");
            EmptyText.Visibility = If(logs.Count == 0);
            DoneCard.Visibility = If(logs.Count > 0);
            DoneTitle.Text = Loc.Format("LogDoneFmt", done.Count);
            NothingDoneText.Visibility = If(done.Count == 0);
            DoneList.ItemsSource = done;

            FailedCard.Visibility = NextCard.Visibility = If(failed.Count > 0);
            FailedTitle.Text = Loc.Format("LogFailedFmt", failed.Count);
            FailedList.ItemsSource = failed;
            NextList.ItemsSource = new[] { "LogNextRetry", "LogNextElsewhere", canUndoRest ? "LogNextUndo" : null }
                .OfType<string>().Select(Loc.Get).ToList();
        }
    }
}
