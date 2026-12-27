using System;
using System.Globalization;
using System.IO;
using Untweak.Backup;
using Untweak.Models;
using Untweak.SystemCheck;

namespace Untweak.Verify
{
    public static class VerifyStore
    {
        public static string DefaultFilePath =>
            Path.Combine(BackupStore.DefaultDirectory, "verify.json");

        private static VerifyStoreState? _state;

        public static VerifyStoreState Load() => _state ??= JsonFile.LoadOrNew<VerifyStoreState>(DefaultFilePath);

        /// <summary>UI thread only. A failed write goes to <paramref name="onError"/>; the state itself stays usable until the app closes.</summary>
        public static void Save(VerifyStoreState state, Action<Exception>? onError = null)
        {
            _state = state;
            try { JsonFile.SaveAtomic(DefaultFilePath, state); }
            catch (Exception ex) { onError?.Invoke(ex); }
        }

        public static void ClearResults(Action<Exception>? onError = null)
        {
            var state = Load();
            state.Before = null;
            state.After = null;
            state.AfterOutdated = false;
            Save(state, onError);
        }

        public static DateTime GetCurrentBootUtc() =>
            DateTime.UtcNow.AddMilliseconds(-(double)NativeMethods.GetTickCount64());

        public static void MarkRebootPending(Action<Exception>? onError = null)
        {
            var state = Load();
            state.PendingRebootBootUtc = GetCurrentBootUtc().ToString("o");
            Save(state, onError);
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
