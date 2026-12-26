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

        public static VerifyStoreState Load() => JsonFile.LoadOrNew<VerifyStoreState>(DefaultFilePath);

        public static void Save(VerifyStoreState state) => JsonFile.SaveAtomic(DefaultFilePath, state);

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

        public static bool IsRebootStillPending()
        {
            var state = Load();
            if (string.IsNullOrWhiteSpace(state.PendingRebootBootUtc))
                return false;

            if (DateTime.TryParse(
                    state.PendingRebootBootUtc!,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out DateTime saved))
            {
                DateTime savedUtc = saved.Kind == DateTimeKind.Utc ? saved : saved.ToUniversalTime();
                if (Math.Abs((GetCurrentBootUtc() - savedUtc).TotalSeconds) < 60.0)
                    return true;
            }

            state.PendingRebootBootUtc = null;
            Save(state);
            return false;
        }
    }
}
