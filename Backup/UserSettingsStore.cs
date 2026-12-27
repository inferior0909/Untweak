using System;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using Untweak.Tweaks.Windows;
using Microsoft.Win32;

namespace Untweak.Backup
{
    [DataContract]
    public sealed class UserSettings
    {
        [DataMember] public string? Language { get; set; }
        [DataMember] public bool? DarkTheme { get; set; }
    }

    public static class UserSettingsStore
    {
        public static string DefaultFilePath =>
            Path.Combine(BackupStore.DefaultDirectory, "settings.json");

        public static UserSettings Load() => JsonFile.LoadOrNew<UserSettings>(DefaultFilePath);

        public static void Save(UserSettings settings)
        {
            try { JsonFile.SaveAtomic(DefaultFilePath, settings); }
            catch { }
        }

        public static string ResolveInitialLanguage()
        {
            var s = Load();
            if (string.Equals(s.Language, "zh-CN", StringComparison.OrdinalIgnoreCase))
                return "zh-CN";
            if (string.Equals(s.Language, "en-US", StringComparison.OrdinalIgnoreCase))
                return "en-US";

            return CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                ? "zh-CN"
                : "en-US";
        }

        public static bool ResolveInitialDarkTheme()
        {
            var s = Load();
            if (s.DarkTheme.HasValue)
                return s.DarkTheme.Value;

            int? appsUseLight = RegistryHelper.ReadDword(
                RegistryHive.CurrentUser,
                WindowsTweaks.PersonalizeKey,
                "AppsUseLightTheme");
            return appsUseLight == 0;
        }

        public static void SaveLanguage(string lang) => Update(s => s.Language = lang);

        public static void SaveDarkTheme(bool dark) => Update(s => s.DarkTheme = dark);

        private static void Update(Action<UserSettings> change)
        {
            var s = Load();
            change(s);
            Save(s);
        }
    }
}
