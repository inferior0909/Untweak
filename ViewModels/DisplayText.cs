using System;
using System.Collections.Generic;
using System.Linq;
using Untweak.Localization;
using Untweak.Models;

namespace Untweak.ViewModels
{
    public sealed class HelpContent
    {
        public string HeaderLine { get; set; } = string.Empty;
        public bool IsHeaderBold { get; set; }
        public List<string> BodyLines { get; set; } = new List<string>();
    }

    /// <summary>Turns setting values and help keys into the text on screen.</summary>
    public static class DisplayText
    {
        public static readonly int[] ClassicMouseSpeedNotches = { 1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20 };

        public static int SpeedToNotchIndex(int speed)
        {
            int bestIdx = 5;
            int bestDiff = int.MaxValue;
            for (int i = 0; i < ClassicMouseSpeedNotches.Length; i++)
            {
                int d = Math.Abs(ClassicMouseSpeedNotches[i] - speed);
                if (d < bestDiff) { bestDiff = d; bestIdx = i; }
            }
            return bestIdx;
        }

        public static string FormatTweakOptionLabel(TweakDescriptor t, string value)
        {
            if (t.ControlKind == TweakControlKind.Toggle)
            {
                if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                    return Loc.Get("OptOn");
                if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
                    return Loc.Get("OptOffShort");
                return string.Empty;
            }

            if (t.ControlKind == TweakControlKind.Slider)
            {
                if (int.TryParse(value, out int spd))
                {
                    int notch = SpeedToNotchIndex(spd) + 1;
                    return Loc.Format("LabelMouseNotchFmt", notch);
                }
                return string.Empty;
            }

            if (t.ControlKind == TweakControlKind.FpsCap)
            {
                if (string.IsNullOrEmpty(value)) return string.Empty;
                if (value == "0") return Loc.Get("OptOffShort");
                return $"{value} {Loc.Get("LabelFpsUnit")}";
            }

            if (string.IsNullOrEmpty(value)) return string.Empty;
            var opt = t.Options.FirstOrDefault(o => string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase));
            if (opt != null)
                return opt.LiteralLabel ?? Loc.Get(opt.LabelKey);

            return value;
        }

        public static string FormatTweakListValue(TweakDescriptor t)
        {
            if (t.IsLocked && string.IsNullOrEmpty(t.SelectedValue))
                return Loc.Get("TagLocked");
            return FormatTweakOptionLabel(t, t.SelectedValue);
        }

        public static HelpContent FormatTweakHelp(TweakDescriptor t)
        {
            var hc = new HelpContent { IsHeaderBold = true };
            string defPrefix = Loc.Get(t.Scope == TweakScope.Windows ? "HelpDefPrefixSys" : "HelpDefPrefixDrv");
            string recLabel = !string.IsNullOrEmpty(t.RecommendedValue)
                ? FormatTweakOptionLabel(t, t.RecommendedValue)
                : string.Empty;

            string defLabel = !string.IsNullOrEmpty(t.DefaultDisplayKey)
                ? Loc.Get(t.DefaultDisplayKey!)
                : (!string.IsNullOrEmpty(t.DefaultValue) ? FormatTweakOptionLabel(t, t.DefaultValue) : string.Empty);

            bool sameRecAndDef = !string.IsNullOrEmpty(recLabel) && !string.IsNullOrEmpty(defLabel)
                && string.Equals(t.RecommendedValue, t.DefaultValue, StringComparison.OrdinalIgnoreCase);

            if (!string.IsNullOrEmpty(recLabel))
            {
                if (string.IsNullOrEmpty(defLabel) || sameRecAndDef)
                    hc.HeaderLine = Loc.Format("HelpFmtRecOnly", recLabel);
                else
                    hc.HeaderLine = Loc.Format("HelpFmtRecAndDef", recLabel, defPrefix, defLabel);
            }
            else
            {
                if (string.IsNullOrEmpty(defLabel))
                    hc.HeaderLine = Loc.Get("HelpFmtPrefOnly");
                else
                    hc.HeaderLine = Loc.Format("HelpFmtPrefAndDef", defPrefix, defLabel);
            }

            string rawBody = Loc.Get(t.HelpKey);
            foreach (var line in SplitParagraphs(rawBody))
                hc.BodyLines.Add(line);

            if (t.IsLocked && !string.IsNullOrEmpty(t.LockReasonKey))
                hc.BodyLines.Add(Loc.Get(t.LockReasonKey!));

            return hc;
        }

        public static List<string> SplitParagraphs(string? raw)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(raw)) return result;
            var parts = raw!.Replace("\r\n", "\n").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var p in parts)
            {
                var trimmed = p.Trim();
                if (trimmed.Length > 0) result.Add(trimmed);
            }
            return result;
        }

        /// <summary>Help text whose first line becomes the header (not bold) and the rest the body.</summary>
        public static HelpContent ParagraphHelp(string key)
        {
            var lines = SplitParagraphs(Loc.Get(key));
            return new HelpContent { HeaderLine = lines.FirstOrDefault() ?? string.Empty, BodyLines = lines.Skip(1).ToList() };
        }
    }
}
