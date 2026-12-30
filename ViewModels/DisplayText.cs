using System;
using System.Collections.Generic;
using System.Linq;
using Untweak.Localization;
using Untweak.Models;
using Untweak.Tweaks.Gpu;
using Untweak.Verify;

namespace Untweak.ViewModels
{
    public sealed class HelpContent
    {
        public string HeaderLine { get; set; } = string.Empty;
        public bool IsHeaderBold { get; set; }
        public List<string> BodyLines { get; set; } = new List<string>();
        public string FullText => string.Join(Environment.NewLine, BodyLines.Prepend(HeaderLine)); // For screen readers
    }

    /// <summary>Turns setting values and help keys into the text on screen.</summary>
    public static class DisplayText
    {
        public static readonly int[] ClassicMouseSpeedNotches = { 1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20 };

        /// <summary>Counts from 1. A speed between two notches, as other apps can set, ends in .5 so that it never looks like a notch.</summary>
        public static double SpeedToNotchIndex(int speed)
        {
            int i = Array.BinarySearch(ClassicMouseSpeedNotches, speed);
            return i >= 0 ? i + 1 : ~i + 0.5; // ~i is the array index of the next faster notch
        }

        /// <param name="index">In SystemProfile.Displays, where the main display comes first.</param>
        public static string DisplayName(int index) => index == 0 ? Loc.Get("DisplayMain") : Loc.Format("DisplaySecondaryFmt", index);

        /// <summary>The displays a frame rate limit is made for, such as "Main 240 Hz". Null with a single display.</summary>
        internal static string? DisplaysForCap(SystemProfile profile, string cap)
        {
            var matches = profile.Displays.Select((d, i) => (d.MaxHz, Name: DisplayName(i))).Where(d => GpuTweaks.Cap(d.MaxHz) == cap).ToList();
            if (!profile.HasSeveralDisplays || matches.Count == 0) return null;
            string names = string.Join(Loc.Get("DisplaySeparator"), matches.Select(d => d.Name));
            string gap = char.IsDigit(names[names.Length - 1]) ? "\u2003" : " "; // Keeps the two numbers apart
            return $"{names}{gap}{matches[0].MaxHz} Hz";
        }

        /// <summary>The game and display of a test, such as "cs2.exe · 2560×1440 @ 240Hz". Without what was not recorded; null if that is everything.</summary>
        internal static string? RunConditions(VerifyRunMetrics? run)
        {
            if (run == null) return null;
            string text = string.Join(" · ", new[] { run.ProcessName, PresentMonService.DisplaySummary(run) }.Where(part => !string.IsNullOrWhiteSpace(part)));
            return text.Length > 0 ? text : null;
        }

        public static string FormatTweakOptionLabel(TweakDescriptor t, string value)
        {
            if (value == "mixed")
                return t.MixedDetail.Length > 0 ? Loc.Format("OptMixedOnFmt", t.MixedDetail) : Loc.Get("OptMixed");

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
                    double notch = SpeedToNotchIndex(spd);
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

            // Not one of the options: picking a mode is what turns GPU scaling on
            if (t.Id == GpuTweaks.IdAmdScaling && string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
                return Loc.Get("OptAmdGpuScalingOff");

            // The system can be set to something the page does not offer, such as the Power saver plan
            var opt = t.Options.FirstOrDefault(o => string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase));
            return opt == null ? Loc.Get("OptOther") : opt.LiteralLabel ?? Loc.Get(opt.LabelKey);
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

            bool hasRec = recLabel.Length > 0;
            bool sameValue = string.Equals(t.RecommendedValue, t.DefaultValue, StringComparison.OrdinalIgnoreCase);
            bool showDef = defLabel.Length > 0 && !(hasRec ? sameValue : t.IsLocked);
            hc.HeaderLine = (hasRec, showDef) switch
            {
                (true, true) => Loc.Format("HelpFmtRecAndDef", recLabel, defPrefix, defLabel),
                (true, false) => Loc.Format("HelpFmtRecOnly", recLabel),
                (false, true) => Loc.Format("HelpFmtPrefAndDef", defPrefix, defLabel),
                (false, false) => Loc.Get(t.IsLocked ? "TagLocked" : "HelpFmtPrefOnly")
            };

            hc.BodyLines = SplitParagraphs(Loc.Get(t.HelpKey));
            if (t.IsLocked && !string.IsNullOrEmpty(t.LockReasonKey))
                hc.BodyLines.Add(Loc.Get(t.LockReasonKey!));

            return hc;
        }

        public static List<string> SplitParagraphs(string? raw) =>
            (raw ?? string.Empty).Split('\n').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();

        /// <summary>Help text whose first line becomes the header (not bold) and the rest the body.</summary>
        public static HelpContent ParagraphHelp(string key)
        {
            var lines = SplitParagraphs(Loc.Get(key));
            return new HelpContent { HeaderLine = lines.FirstOrDefault() ?? string.Empty, BodyLines = lines.Skip(1).ToList() };
        }
    }
}
