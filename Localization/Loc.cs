using System;
using System.Windows;

namespace Untweak.Localization
{
    public static class Loc
    {
        private const string LightUri = "Themes/Light.xaml";
        private const string DarkUri = "Themes/Dark.xaml";
        private const string ZhUri = "Localization/Strings.zh-CN.xaml";
        private const string EnUri = "Localization/Strings.en-US.xaml";

        private static ResourceDictionary? _themeDict;
        private static ResourceDictionary? _langDict;

        public static string CurrentLanguage { get; private set; } = "zh-CN";
        public static bool IsZh => IsChinese(CurrentLanguage);
        // Any language other than English is shown in Chinese.
        internal static bool IsChinese(string language) => language != "en-US";
        public static bool IsDarkTheme { get; private set; }

        public static event EventHandler? LanguageChanged;

        public static void Initialize(string language = "zh-CN", bool darkTheme = false)
        {
            ApplyTheme(darkTheme);
            ApplyLanguage(language);
        }

        public static void ToggleTheme() => ApplyTheme(!IsDarkTheme);

        public static void ToggleLanguage() =>
            ApplyLanguage(CurrentLanguage == "zh-CN" ? "en-US" : "zh-CN");

        public static void ApplyTheme(bool dark)
        {
            IsDarkTheme = dark;
            Replace(ref _themeDict, dark ? DarkUri : LightUri, first: true);
        }

        public static void ApplyLanguage(string langCode)
        {
            CurrentLanguage = IsChinese(langCode) ? "zh-CN" : "en-US";
            if (Replace(ref _langDict, IsZh ? ZhUri : EnUri, first: false))
                LanguageChanged?.Invoke(null, EventArgs.Empty);
        }

        /// <summary>Returns false when there is no application to change.</summary>
        private static bool Replace(ref ResourceDictionary? current, string uri, bool first)
        {
            var merged = Application.Current?.Resources.MergedDictionaries;
            if (merged == null) return false;

            var next = new ResourceDictionary { Source = new Uri(uri, UriKind.Relative) };
            if (current != null) merged.Remove(current);
            merged.Insert(first ? 0 : merged.Count, next);
            current = next;
            return true;
        }

        public static string Get(string key)
        {
            var app = Application.Current;
            if (app != null && app.TryFindResource(key) is string s)
            {
                return s;
            }
            return key;
        }

        public static string Format(string key, params object[] args)
        {
            var template = Get(key);
            try
            {
                return string.Format(template, args);
            }
            catch
            {
                return template;
            }
        }
    }
}
