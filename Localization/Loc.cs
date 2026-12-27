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
        public static event EventHandler? ThemeChanged;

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
            var app = Application.Current;
            if (app == null) return;

            var uri = new Uri(dark ? DarkUri : LightUri, UriKind.Relative);
            var next = new ResourceDictionary { Source = uri };
            if (_themeDict != null)
            {
                app.Resources.MergedDictionaries.Remove(_themeDict);
            }
            app.Resources.MergedDictionaries.Insert(0, next);
            _themeDict = next;
            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }

        public static void ApplyLanguage(string langCode)
        {
            CurrentLanguage = IsChinese(langCode) ? "zh-CN" : "en-US";
            var app = Application.Current;
            if (app == null) return;

            var uri = new Uri(IsZh ? ZhUri : EnUri, UriKind.Relative);
            var next = new ResourceDictionary { Source = uri };
            if (_langDict != null)
            {
                app.Resources.MergedDictionaries.Remove(_langDict);
            }
            app.Resources.MergedDictionaries.Add(next);
            _langDict = next;
            LanguageChanged?.Invoke(null, EventArgs.Empty);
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
