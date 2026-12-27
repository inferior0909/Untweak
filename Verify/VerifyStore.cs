using System;
using System.Globalization;
using System.IO;
using System.Windows;
using Untweak.Backup;
using Untweak.Localization;
using Untweak.Models;
using Untweak.SystemCheck;
using Untweak.Views;

namespace Untweak.Verify
{
    public static class VerifyStore
    {
        public static string DefaultFilePath =>
            Path.Combine(BackupStore.DefaultDirectory, "verify.json");

        private static VerifyStoreState? _state;

        public static VerifyStoreState Load() => _state ??= JsonFile.LoadOrNew<VerifyStoreState>(DefaultFilePath);

        /// <summary>UI thread only. A failed write is reported; the state itself stays usable until the app closes.</summary>
        public static void Save(VerifyStoreState state)
        {
            _state = state;
            try { JsonFile.SaveAtomic(DefaultFilePath, state); }
            catch (Exception ex)
            {
                UiHelpers.ShowErrorDialog(Application.Current.MainWindow, Loc.Get("VerifySaveFailed"), Loc.Format("VerifySaveFailedBody", ex.Message));
            }
        }

        public static void ClearResults()
        {
            var state = Load();
            state.Before = null;
            state.After = null;
            Save(state);
        }

        public static DateTime GetCurrentBootUtc() =>
            DateTime.UtcNow.AddMilliseconds(-(double)NativeMethods.GetTickCount64());

        public static void MarkRebootPending()
        {
            var state = Load();
            state.PendingRebootBootUtc = GetCurrentBootUtc().ToString("o");
            Save(state);
        }

        public static bool IsRebootStillPending(VerifyStoreState state)
        {
            if (string.IsNullOrWhiteSpace(state.PendingRebootBootUtc))
                return false;

            if (DateTime.TryParse(
                    state.PendingRebootBootUtc!,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out DateTime saved))
            {
                if (Math.Abs((GetCurrentBootUtc() - saved.ToUniversalTime()).TotalSeconds) < 60.0)
                    return true;
            }

            state.PendingRebootBootUtc = null;
            Save(state);
            return false;
        }
    }
}
