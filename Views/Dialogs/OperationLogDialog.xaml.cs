using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Untweak.Localization;
using Untweak.Models;

namespace Untweak.Views.Dialogs
{
    public partial class OperationLogDialog : Window
    {
        public OperationLogDialog(IReadOnlyList<TweakOperationLog> logs)
        {
            InitializeComponent();
            LogText.Text = logs.Count == 0
                ? Loc.Get("NoLogYet")
                : string.Join(Environment.NewLine, logs.Select(l => $"[{(l.Success ? "OK" : "ERR")}] {l.TweakId}: {l.Message}"));
        }
    }
}
