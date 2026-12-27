using System;
using System.Globalization;
using System.IO;
using Microsoft.Win32;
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

        private static int? TryGetCurrentBootId()
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters");
                return key?.GetValue("BootId") as int?;
            }
            catch { return null; }
        }

        public static void MarkRebootPending(Action<Exception>? onError = null)
        {
            var state = Load();
            state.PendingRebootBootId = TryGetCurrentBootId();
            state.PendingRebootBootUtc = GetCurrentBootUtc().ToString("o");
            Save(state, onError);
        }

        internal static bool IsSameBoot(VerifyStoreState state, int? currentBootId, DateTime currentBootUtc)
        {
            if (state.PendingRebootBootId.HasValue && currentBootId.HasValue)
                return currentBootId.Value == state.PendingRebootBootId.Value;

            return DateTime.TryParse(state.PendingRebootBootUtc, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out DateTime saved) &&
                Math.Abs((currentBootUtc - saved.ToUniversalTime()).TotalSeconds) < 60.0;
        }

        public static bool IsRebootStillPending(VerifyStoreState state)
        {
            if (!state.PendingRebootBootId.HasValue && string.IsNullOrWhiteSpace(state.PendingRebootBootUtc))
                return false;
            if (IsSameBoot(state, TryGetCurrentBootId(), GetCurrentBootUtc()))
                return true;

            state.PendingRebootBootId = null;
            state.PendingRebootBootUtc = null;
            Save(state);
            return false;
        }
    }
}
