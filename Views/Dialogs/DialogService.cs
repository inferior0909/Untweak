using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Untweak.Localization;
using Untweak.Models;
using Untweak.Services;

namespace Untweak.Views.Dialogs
{
    public sealed class DialogService : IDialogService
    {
        public bool Confirm(string title, string body, string confirmText) => Show(new ConfirmDialog(title, body, confirmText));

        public bool ConfirmRestoreAll(IReadOnlyList<string> toolChanged, IReadOnlyList<string> changedElsewhere,
            IReadOnlyList<TweakOperationLog> unreadable, bool discardsEdits) =>
            Show(new RestoreAllDialog(toolChanged, changedElsewhere, unreadable, discardsEdits));

        public void ShowError(string title, string message) => Show(new ErrorDialog(title, message));

        public void ShowLog(IReadOnlyList<TweakOperationLog> logs, bool canUndoRest) => Show(new OperationLogDialog(logs, canUndoRest));

        public void ShowAbout() => Show(new AboutDialog(this));

        internal void ShowLicense() => Show(new LicenseDialog());

        private static bool Show(Window dialog)
        {
            dialog.Owner = Application.Current.MainWindow;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            dialog.SourceInitialized += (_, __) =>
            {
                if (!WindowChromeService.RoundCorners(dialog)) dialog.BorderThickness = new Thickness(1); // Windows 10
            };
            return dialog.ShowDialog() == true;
        }

        public void OpenUri(string uri)
        {
            try
            {
                var psi = new ProcessStartInfo { FileName = uri, UseShellExecute = true };
                if (File.Exists(uri)) psi.WorkingDirectory = Path.GetDirectoryName(uri) ?? string.Empty;
                Process.Start(psi);
            }
            catch (Exception ex) { ShowError(Loc.Get("OpenFailedTitle"), uri + Environment.NewLine + ex.Message); }
        }
    }
}
