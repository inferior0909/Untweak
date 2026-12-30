using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Untweak.Backup;
using Untweak.Localization;
using Untweak.Models;
using Untweak.Services;
using Untweak.Tweaks.Gpu;
using Untweak.Tweaks.Windows;
using Untweak.Views;
using Untweak.Views.Controls;
using Untweak.Views.Dialogs;

namespace Untweak.ViewModels
{
    /// <summary>The part of --self-check that covers the pages. Uses made-up data: no window, no system change, no user file.</summary>
    internal static class ViewModelChecks
    {
        private sealed class SilentDialogs : IDialogService
        {
            public string? LastError { get; private set; }
            public string? LastUri { get; private set; }
            public IReadOnlyList<TweakOperationLog> LastLogs { get; private set; } = Array.Empty<TweakOperationLog>();
            public bool CanUndoRest { get; private set; }
            public string? RestoreQuestion { get; private set; }
            public int ConfirmCount { get; private set; }
            public int AboutCount { get; private set; }
            public bool Confirm(string title, string body, string confirmText) => ++ConfirmCount < 0; // Always answers No
            public bool ConfirmRestoreAll(IReadOnlyList<string> toolChanged, IReadOnlyList<string> changedElsewhere,
                IReadOnlyList<TweakOperationLog> unreadable, bool discardsEdits)
            {
                RestoreQuestion = $"{string.Join(",", toolChanged)}|{string.Join(",", changedElsewhere)}|{string.Join(",", unreadable.Select(e => e.TweakId))}|{discardsEdits}";
                return ++ConfirmCount < 0;
            }
            public void ShowError(string title, string message) => LastError = message;
            public void ShowLog(IReadOnlyList<TweakOperationLog> logs, bool canUndoRest) => (LastLogs, CanUndoRest) = (logs, canUndoRest);
            public void ShowAbout() => AboutCount++;
            public void OpenUri(string uri) => LastUri = uri;
        }

        /// <summary>Reports one condition of a check. The detail is only shown if it fails.</summary>
        private delegate void Part(bool ok, string name, string? detail = null);

        public static void Run(Action<string, bool, string> check)
        {
            var dialogs = new SilentDialogs();
            new MainViewModel(dialogs).ShowAboutCommand.Execute(null);
            string version = AboutDialog.AboutVersion, sponsor = AboutDialog.SponsorUrl;
            check("Window.About", dialogs.AboutCount == 1 && Regex.IsMatch(version, @"^v\d+\.\d+\.\d+$") &&
                sponsor == "https://github.com/inferior0909/Untweak#支持项目", $"opened={dialogs.AboutCount} version={version} sponsor={sponsor}");

            string detail;
            check("Window.LayoutAndFocus", Passes(out detail, NavLabelFits, FocusTarget), detail);
            check("CheckPage.OverviewAndLayout", Passes(out detail, FirstCheck, OrderAndPaging, PendingTileFits, StatusRowLayout, HvciConfigured,
                SeveralDisplays, SeveralDisplaysVrr), detail);
            check("TweaksPage.EditsAndControls", Passes(out detail, EditsCountedAndKept, RecommendedAndDiscard, CustomFpsLimits,
                MouseSpeedBetweenNotches, OnlyTogglesSideBySide, DndLinkText), detail);
            check("GpuPage.ModesAndAmd", Passes(out detail, MixedValues, GpuKinds, AmdCleanupOff, AmdScalingOff), detail);
            check("VerifyPage.StepsAndOutdated", Passes(out detail, Steps, OutdatedResults, Verdicts, TestConditions), detail);
            check("VerifyPage.ErrorsAndCancel", Passes(out detail, CancelWhileStarting, TestFailure, RestoreDuringTest), detail);
            check("Pages.MessagesAndRecovery", Passes(out detail, Messages, KeptFailures, FailuresShown, RestorePreview, Feedback, ReadFailure), detail);
        }

        /// <summary>Runs the groups of one check. The detail lists every failed part as Group.part[detail].</summary>
        private static bool Passes(out string detail, params Action<Part>[] groups)
        {
            int count = 0;
            var bad = new List<string>();
            foreach (var group in groups)
                group((ok, name, shown) =>
                {
                    count++;
                    if (!ok) bad.Add($"{group.Method.Name}.{name}" + (shown == null ? "" : $"[{shown}]"));
                });
            detail = bad.Count == 0 ? $"parts={count}" : string.Join(" ", bad);
            return bad.Count == 0;
        }

        private static MainViewModel NewMain(SystemProfile? profile = null, List<TweakDescriptor>? gpu = null, List<TweakDescriptor>? windows = null)
        {
            var main = new MainViewModel(new SilentDialogs());
            Load(main, profile, gpu, windows);
            return main;
        }

        private static void Load(MainViewModel main, SystemProfile? profile = null, List<TweakDescriptor>? gpu = null, List<TweakDescriptor>? windows = null,
            BackupSnapshot? backup = null, TweakOperationLog[]? done = null) =>
            main.Load(profile ?? main.Profile, windows ?? [], gpu ?? [], backup ?? new BackupSnapshot(), done ?? []);

        /// <summary>With this hardware part or status row selected on the home page.</summary>
        private static MainViewModel Open(string tile, SystemProfile profile)
        {
            var main = NewMain(profile);
            main.CheckPage.Parts.Concat(main.CheckPage.BottomItems).First(t => t.Key == tile).SelectCommand.Execute(null);
            return main;
        }

        private static void Pick(TweaksPageViewModel page, int item, string? value) =>
            page.Items[item].Options.First(o => o.Value == value).SelectCommand.Execute(null);

        private static TweakDescriptor Tweak(string id, TweakControlKind kind, string value, string recommended, params string[] options) => new TweakDescriptor
        {
            Id = id, ControlKind = kind, CurrentValue = value, SelectedValue = value, RecommendedValue = recommended,
            Options = options.Select(o => new SelectOption(o, "OptOn")).ToList()
        };

        private static List<TweakDescriptor> GpuList() =>
        [
            Tweak(GpuTweaks.IdNvGsync, TweakControlKind.Select, "off", "fullscreen", "off", "fullscreen", "windowed"),
            Tweak(GpuTweaks.IdNvVsync, TweakControlKind.Select, "app", "", "app", "off", "on"),
            Tweak(GpuTweaks.IdNvMaxFps, TweakControlKind.FpsCap, "0", "", "0", "141")
        ];

        private static List<TweakDescriptor> AmdList() =>
        [
            Tweak(GpuTweaks.IdAmdFreeSync, TweakControlKind.Toggle, "false", "true"),
            Tweak(GpuTweaks.IdAmdVsync, TweakControlKind.Select, "1", "", "0", "1", "3"),
            Tweak(GpuTweaks.IdAmdFrtc, TweakControlKind.FpsCap, "0", "", "0", "141")
        ];

        private static List<TweakDescriptor> WindowsList() =>
        [
            Tweak(WindowsTweaks.IdPowerMode, TweakControlKind.Select, "", "balanced_best", "balanced_best", "balanced"),
            Tweak(WindowsTweaks.IdSvcHostMerge, TweakControlKind.Toggle, "false", "false")
        ];

        private static SystemProfile Hz144() => new SystemProfile { PrimaryMaxHz = 144 };

        private static SystemProfile Connected(params int[] maxHz) => new SystemProfile
        {
            GpuVendor = GpuVendor.Nvidia, PrimaryMaxHz = maxHz[0], Displays = maxHz.Select(hz => new DisplayInfo { CurrentHz = hz - 1, MaxHz = hz }).ToList()
        };

        private static CheckItem Item(string id, CheckSeverity severity = CheckSeverity.Ok, string? action = null, string value = "") => new CheckItem
        {
            Id = id, TitleKey = "NavCheck", Severity = severity, ActionLabelKey = action, ValueText = value, HelpKey = id == "freshness" ? "HomeRestoreGuide" : null
        };

        /// <summary>Four to-dos and one check without a problem.</summary>
        private static SystemProfile WithTodos() => new SystemProfile
        {
            Checks = { Item("freshness", action: "BtnRefresh"), Item("cpu"), Item("mouse", CheckSeverity.Warn), Item("ram", CheckSeverity.Warn), Item("pagefile", CheckSeverity.Danger) }
        };

        private static VerifyRunMetrics Metrics(double avg, double low, double p99) => new VerifyRunMetrics { AvgFps = avg, OnePercentLowFps = low, P99FrameTimeMs = p99 };

        private static TweakOperationLog Log(string id, bool success, string message = "") => new TweakOperationLog { TweakId = id, Success = success, Message = message };

        // The self-check runs without a language, so Loc.Get returns the key
        private static string? Text(string language, string key) =>
            new ResourceDictionary { Source = new Uri($"pack://application:,,,/Localization/Strings.{language}.xaml") }[key] as string;

        private static bool HaveText(params string[] keys) => new[] { "zh-CN", "en-US" }.All(language => keys.All(key => !string.IsNullOrEmpty(Text(language, key))));

        /// <summary>Whether these texts have a place for their detail, such as the reason, in both languages.</summary>
        private static bool ShowDetail(params string[] keys) =>
            new[] { "zh-CN", "en-US" }.All(language => keys.All(key => Text(language, key)?.Contains("{0}") == true));

        private static void WaitFor(Task task)
        {
            var frame = new DispatcherFrame(); // Blocking would keep the task from coming back to this thread
            task.ContinueWith(_ => frame.Continue = false);
            Dispatcher.PushFrame(frame);
        }

        /// <summary>What Windows reports for No in the UAC prompt, once the prompt is answered.</summary>
        private static Exception Refused(ManualResetEventSlim answer)
        {
            answer.Wait(5000);
            return new Win32Exception(1223);
        }

        private static void NavLabelFits(Part part)
        {
            // Narrowest sidebar minus its side margins: the smallest window, and a window just above the compact limit
            foreach (var (compact, limit) in new[] { (true, 142), (false, 145) })
            {
                var button = new RadioButton // The longest label, in bold and with a two-digit badge
                {
                    DataContext = new MainViewModel(new SilentDialogs()) { IsCompactLayout = compact },
                    Style = (Style)Application.Current.Resources["SidebarNavButton"],
                    FontFamily = (FontFamily)Application.Current.Resources["AppFont"], // This and the formatting mode come from the window
                    Content = Text("zh-CN", "NavWindows"), Tag = "88", IsChecked = true
                };
                TextOptions.SetTextFormattingMode(button, TextFormattingMode.Display);
                button.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                part(button.DesiredSize.Width <= limit, compact ? "compact" : "standard", $"{button.DesiredSize.Width}/{limit}");
            }
        }

        private static void FocusTarget(Part part)
        {
            Button before = new Button(), used = new Button(), after = new Button(), caption = new Button(), outside = new Button();
            var row = new StackPanel { Children = { before, used, after } };
            var titleBar = new StackPanel { Name = FocusKeeper.CaptionButtonsName, Children = { caption } };
            var root = new StackPanel { Children = { row, titleBar, outside } };
            // Controls only count as visible inside a window. This one is never shown.
            using var source = new HwndSource(new HwndSourceParameters("Untweak self-check") { WindowStyle = 0 }) { RootVisual = root };

            var path = FocusKeeper.PathOf(used);
            void Finds(UIElement? expected, string name) => part(FocusKeeper.FindUsable(path) == expected, name);
            Finds(used, "same");
            used.IsEnabled = false;
            Finds(after, "next");
            after.Visibility = Visibility.Collapsed;
            Finds(before, "previous");
            row.Children.Remove(used);
            Finds(before, "replaced");
            row.IsEnabled = false;
            Finds(outside, "further");
            outside.IsEnabled = false;
            Finds(null, "none");
        }

        private static void FirstCheck(Part part)
        {
            var notChecked = new MainViewModel(new SilentDialogs());
            var noGpu = NewMain(new SystemProfile { Checks = { Item("cpu") } });
            part(notChecked.CheckPage.Header == Loc.Get("HomeCheckingTitle") && noGpu.CheckPage.Header == Loc.Get("HomeAllGoodTitle"), "headers");
            part(notChecked.GpuPage is { IsEmptyPage: true, EmptyText: null } && notChecked.GpuPage.EmptyTitle == Loc.Get("HomeCheckingTitle") &&
                noGpu.GpuPage.IsEmptyPage && noGpu.GpuPage.EmptyTitle == Loc.Get("GpuNoDiscreteTitle"), "gpuHeaders");

            // Load() without results is what a language switch during the first check does
            SystemCheckViewModel AfterFirstCheck(bool pickCpu)
            {
                var main = new MainViewModel(new SilentDialogs());
                if (pickCpu) main.CheckPage.Parts[1].SelectCommand.Execute(null);
                main.CheckPage.Load();
                Load(main, WithTodos());
                return main.CheckPage;
            }
            SystemCheckViewModel untouched = AfterFirstCheck(pickCpu: false), picked = AfterFirstCheck(pickCpu: true);
            part(untouched.Detail.Position == "1" && untouched.Parts.All(p => !p.IsSelected), "firstTodo");
            part(picked.Detail.Position == null && picked.Parts[1].IsSelected, "pickKept");

            var parts = notChecked.CheckPage.Parts;
            parts[4].SelectCommand.Execute(null); // The system drive
            string unread = $"{parts[4].Value},{parts[5].Value},{notChecked.CheckPage.Detail.Rows[0].Value}";
            part(unread == "—,—,—", "diskNetFreeSpace", unread);

            // Checked, but Windows did not report the free space, the refresh rate or the memory size
            void Shows(string expected, string tile, SystemProfile profile, Func<SystemCheckViewModel, TileViewModel, string> read)
            {
                profile.Checks.Add(Item("cpu"));
                var page = Open(tile, profile).CheckPage;
                string shown = read(page, page.Parts.Single(t => t.Key == tile));
                part(shown == expected, tile, shown);
            }
            foreach (bool known in new[] { false, true })
            {
                Shows(known ? $"{Loc.Format("HomeDiskFreeFmt", "123")},123 GB" : "—,—", "disk",
                    new SystemProfile { SystemDriveKnown = known, SystemDriveFreeGb = 123 }, (page, tile) => $"{tile.Value},{page.Detail.Rows[0].Value}");
                Shows(known ? "1920×1080,144 Hz" : "1920×1080,—", "monitor",
                    new SystemProfile { PrimaryWidth = 1920, PrimaryHeight = 1080, PrimaryCurrentHz = known ? 144 : 0 }, (_, tile) => $"{tile.Value},{tile.SecondLine}");
                Shows(known ? "16 GB" : "—", "ram", // The card must not show the text of the check
                    new SystemProfile { TotalRamGb = known ? 16 : 0, Checks = { Item("ram", value: "Unavailable") } }, (_, tile) => tile.Value);
            }
        }

        private static void OrderAndPaging(Part part)
        {
            var profile = WithTodos();
            string order = string.Join(",", SystemCheckViewModel.ComputePending(profile, false).Select(c => c.Id));
            part(order == "pagefile,mouse,ram,freshness" && SystemCheckViewModel.ComputePending(profile, true).Count == 3, "order", order);

            var page = NewMain(profile).CheckPage;
            string Shown(int step)
            {
                page.Step(step);
                return $"{page.Detail.Position}:{string.Join("", page.PendingPage.Select(t => t.Number))}";
            }
            string shown = $"{Shown(0)} {Shown(-1)} {Shown(1)}"; // Wraps to the last one, alone on the second page
            part(shown == "1:123 4:4 1:123", "paging", shown);

            // Here the restore point is optional, so that card is not one of the to-dos
            var optional = Open("freshness", new SystemProfile { Checks = { Item("freshness"), Item("mouse", CheckSeverity.Warn) } }).CheckPage;
            part(optional.Detail.BackLabel != null && optional.Detail.Position == null, "back");

            var empty = NewMain().CheckPage;
            empty.Step(1);
            part(empty.PendingPage.Count == 0 && empty.Detail.Position == null && !empty.HasSeveralPending, "none");
        }

        private static void PendingTileFits(Part part)
        {
            // The real text element of the card, so that its line height, maximum height and weight are the ones on the page
            var card = (Button)((DataTemplate)new SystemCheckView().Resources["PendingTile"]).LoadContent();
            var title = ((Grid)card.Content).Children.OfType<TextBlock>().Single();
            double lineHeight = title.LineHeight, maxHeight = title.MaxHeight;
            title.MaxHeight = double.PositiveInfinity; // Otherwise a cut-off title would measure as exactly the maximum
            title.FontSize = 16; // PendingFontSize in English
            title.FontFamily = (FontFamily)Application.Current.Resources["AppFont"]; // This and the next come from the window
            TextOptions.SetTextFormattingMode(title, TextFormattingMode.Display);
            double HeightOf(string text, double width)
            {
                title.Text = text;
                title.Measure(new Size(width, double.PositiveInfinity));
                return title.DesiredSize.Height;
            }

            var english = new ResourceDictionary { Source = new Uri("pack://application:,,,/Localization/Strings.en-US.xaml") };
            var titles = english.Keys.OfType<string>().Where(k => k.StartsWith("HomeAction", StringComparison.Ordinal)).Select(k => (string)english[k]).ToList();
            part(titles.Count > 0, "titles");
            // Narrowest text in each layout: a maximized window just above the compact limit, and the smallest window.
            // A word wider than the card would be split between two lines, so each word must fit on one.
            foreach (double width in new[] { 146.0, 114.0 })
                foreach (string text in titles)
                    part(HeightOf(text, width) <= maxHeight + 0.5 && text.Split(' ').All(word => HeightOf(word, width) <= lineHeight + 0.5), $"'{text}'@{width}");
        }

        private static void StatusRowLayout(Part part)
        {
            // Same values as the BottomRow template of the home page
            var title = new TextBlock { Text = "Anti-Cheat Security", FontSize = 15, TextWrapping = TextWrapping.Wrap };
            var value = new TextBlock { Text = "Memory integrity off", FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 0, 0, 0) };
            var panel = new TitlePanel { CanStack = true, MinTitleHeight = 0, StackGap = 2, ActionsOffset = 12, Children = { title, value } };
            double HeightAt(double width)
            {
                panel.Measure(new Size(width, double.PositiveInfinity));
                panel.Arrange(new Rect(panel.DesiredSize));
                return panel.DesiredSize.Height;
            }
            bool FitsBelow(double width) => panel.DesiredSize.Width <= width && value.ActualWidth <= width &&
                Math.Abs(VisualTreeHelper.GetOffset(value).X) < 0.01; // In line with the title

            double wide = HeightAt(400), line = title.DesiredSize.Height;
            part(line > 0 && Math.Abs(wide - line) < 0.01, "oneLine", $"{wide:F1}/{line:F1}");
            double narrow = HeightAt(220);
            part(narrow > wide && FitsBelow(220), "stacked", $"{wide:F1}/{narrow:F1}");
            double tight = HeightAt(100); // Too narrow even for the value alone
            part(tight > narrow && value.DesiredSize.Height > line && FitsBelow(100), "wrapped", $"{narrow:F1}/{tight:F1}");
        }

        private static void HvciConfigured(Part part)
        {
            foreach (var (enabled, key) in new[] { (true, "HomeHvciConfiguredOn"), (false, "HomeHvciConfiguredOff") })
            {
                var page = Open("security", new SystemProfile { HvciEnabled = enabled, Checks = { Item("security") } }).CheckPage;
                string shown = page.Detail.Rows.Single(row => row.Key == Loc.Get("HomeDetailHvci")).Value;
                part(shown == Loc.Get(key) && HaveText(key), key, shown);
            }
        }

        private static void SeveralDisplays(Part part)
        {
            // Rows on the home page / each limit with the number of displays it is for
            void Shows(string expected, params int[] maxHz)
            {
                var profile = Connected(maxHz);
                var main = Open("monitor", profile);
                Load(main, gpu: [Tweak(GpuTweaks.IdNvMaxFps, TweakControlKind.FpsCap, "0", "", GpuTweaks.FpsCapOptions(profile).Select(o => o.Value).ToArray())]);
                bool hasNote = main.CheckPage.Parts.First(t => t.Key == "monitor").Note.Length > 0, hasTestNote = main.VerifyPage.SameDisplayNote != null;
                part(hasNote == profile.HasSeveralDisplays && hasTestNote == profile.HasSeveralDisplays, $"note{maxHz.Length}");

                var limits = main.GpuPage.Items[0].Options.Where(o => o.Value != null).ToList();
                foreach (var option in limits)
                {
                    option.SelectCommand.Execute(null);
                    part(main.GpuPage.Items[0].Options.Count(o => o.IsSelected) == 1 && option.IsSelected, $"selection{maxHz.Length}:{option.Value}");
                }
                string shown = $"{main.CheckPage.Detail.Displays?.Count ?? 0}/" + string.Join(",", limits
                    .Select(o => $"{o.Value}:{o.Displays?.Split(new[] { Loc.Get("DisplaySeparator") }, StringSplitOptions.None).Length ?? 0}"));
                part(shown == expected, $"shown{maxHz.Length}", shown);
            }
            Shows("0/0:0,237:0", 240);
            Shows("2/0:0,237:1,141:1", 240, 144);
            Shows("4/0:0,237:1,141:2,57:1", 240, 144, 144, 60);
            Shows("5/0:0,237:1,141:2,57:1,72:1", 240, 144, 144, 60, 75);

            var several = Connected(60, 144, 165);
            part(new DisplayRow(0, several.Displays[0]).MaxRate == null, "rateRounded"); // One below the maximum is only rounding
            several.Displays[1].CurrentHz = 60;
            part(new DisplayRow(1, several.Displays[1]).MaxRate != null, "rateBelowMax");

            several.Displays[0].VrrSupported = false;
            several.Displays[2].VrrSupported = true;
            several.Checks.Add(Item("vrr", CheckSeverity.Warn, "BtnOpenSettings"));
            var home = NewMain(several);
            home.CheckPage.PrimaryCommand.Execute(null);
            string? uri = ((SilentDialogs)home.Dialogs).LastUri;
            part(home.CheckPage.PendingPage[0].Title == Loc.Get("HomeActionSwapMain") && uri == "ms-settings:display", "swapMain", uri);
        }

        private static void SeveralDisplaysVrr(Part part)
        {
            // The VRR state is above the list of displays, unless it is already one of the to-dos
            void Shows(string expected, CheckSeverity severity, string value, string? action = null)
            {
                var profile = Connected(240, 144);
                profile.Checks.Add(Item("vrr", severity, action, value));
                var page = Open("monitor", profile).CheckPage;
                var rows = page.Detail.Rows.Where(row => row.Key == Loc.Get("HomeDetailVrr")).Select(row => row.Value);
                string shown = $"{page.PendingCount}/{page.Detail.Displays?.Count ?? 0}/{string.Join(",", rows)}";
                part(shown == expected, value, shown);
            }
            Shows("0/2/on", CheckSeverity.Ok, "on");
            Shows("0/2/unsupported", CheckSeverity.Neutral, "unsupported");
            Shows("1/2/", CheckSeverity.Neutral, "off", "BtnViewSettings");
        }

        private static void EditsCountedAndKept(Part part)
        {
            var main = NewMain(Hz144(), GpuList());
            var page = main.GpuPage;
            Pick(page, 1, "off");
            part(page.DirtyCount == 1 && main.GpuBadge == "1" && page.HasEdits && !page.CanUseRecommended, "counted");
            var row = page.Items[1];
            Load(main, gpu: GpuList()); // Same settings read again, as after Refresh: the edit and the row objects stay
            part(page.DirtyCount == 1 && page.Items[1] == row && row.SelectedValue == "off", "keptOnRefresh");
            Load(main, gpu: GpuList(), done: [Log(GpuTweaks.IdNvVsync, true)]); // Settled by a successful apply: the edit is gone
            part(page.DirtyCount == 0 && main.GpuBadge == null, "afterApply", $"{page.DirtyCount}");
        }

        private static void RecommendedAndDiscard(Part part)
        {
            var page = NewMain(Hz144(), GpuList()).GpuPage;
            void HasValues(string expected, string name)
            {
                string values = string.Join(",", page.Items.Select(i => i.SelectedValue));
                part(values == expected, name, values);
            }
            bool Recommends(string vsync, string maxFps) => page.Items[1].IsOptionRecommended(vsync) && page.Items[2].IsOptionRecommended(maxFps);
            Pick(page, 0, "fullscreen");
            part(Recommends("on", "141"), "gsyncOn");
            page.Discard();
            part(Recommends("app", "0") && page.DirtyCount == 0, "gsyncOff");
            page.UseRecommended();
            HasValues("fullscreen,on,141", "nvidia");

            page = NewMain(Hz144(), AmdList()).GpuPage;
            page.UseRecommended();
            HasValues("true,3,141", "amd");
            page.Discard();
            HasValues("false,1,0", "discarded");
        }

        private static void CustomFpsLimits(Part part)
        {
            var page = NewMain(Hz144(), AmdList()).GpuPage;
            var fps = page.Items[2];
            Pick(page, 2, null);
            part(fps.ShowCustomFps && !fps.HasCustomFpsError && !fps.IsDirty, "opened");
            foreach (var (text, valid) in new[] { ("30", true), ("1000", true), ("29", false), ("1001", false), ("", false) })
            {
                fps.CustomFpsText = text;
                part(fps.HasCustomFpsError == !valid && fps.IsDirty == valid && (valid ? fps.SelectedValue == text : fps.ShowCustomFps), $"limit'{text}'");
            }
            Pick(page, 2, "0");
            part(!fps.ShowCustomFps, "closed");
        }

        private static void MouseSpeedBetweenNotches(Part part)
        {
            part(Enumerable.Range(1, 20).Select(DisplayText.SpeedToNotchIndex).Distinct().Count() == 20 &&
                DisplayText.ClassicMouseSpeedNotches.Select(DisplayText.SpeedToNotchIndex).SequenceEqual(Enumerable.Range(1, 11).Select(i => (double)i)), "distinct");

            List<TweakDescriptor> Speed() => [Tweak(WindowsTweaks.IdMouseSpeed, TweakControlKind.Slider, "11", "10")];
            var main = NewMain(windows: Speed());
            var speed = main.WindowsPage.Items[0];
            void Untouched(string name) => part(speed.NotchIndex == 6.5 && speed.SelectedValue == "11" && !speed.IsDirty, name, $"{speed.NotchIndex}/{speed.SelectedValue}");
            Untouched("loaded");
            Load(main, windows: Speed());
            speed.NotchIndex = 6.5; // The slider reporting back what it was given
            Untouched("keptOnLoad");
            speed.NotchIndex = 6;
            part(speed.SelectedValue == "10" && speed.IsDirty && speed.NotchIndex == 6, "picked");
            main.WindowsPage.Discard();
            Untouched("discarded");
        }

        private static void OnlyTogglesSideBySide(Part part)
        {
            var rows = NewMain(windows: WindowsList()).WindowsPage.Items;
            part(!rows[0].HasTwoOptions && rows[1].HasTwoOptions, "selectAndToggle", $"{rows[0].HasTwoOptions}/{rows[1].HasTwoOptions}");
        }

        private static void DndLinkText(Part part)
        {
            foreach (var (build, key) in new[] { (19045, "BtnOpenDndWin10"), (SystemProfile.Windows11Build, "BtnOpenDnd") })
            {
                string shown = NewMain(new SystemProfile { OsBuild = build }).WindowsPage.HeaderLinkText;
                part(shown == Loc.Get(key) && HaveText(key), key, shown);
            }
        }

        private static void MixedValues(Part part)
        {
            var freeSync = Tweak(GpuTweaks.IdAmdFreeSync, TweakControlKind.Toggle, "mixed", "true");
            freeSync.MixedDetail = "2/3";
            var page = NewMain(gpu: [freeSync, Tweak(GpuTweaks.IdAmdScaling, TweakControlKind.Select, "mixed", "", "0", "1", "2")]).GpuPage;
            TweakItemViewModel first = page.Items[0], second = page.Items[1];
            part(first.DisplayValue == Loc.Get("OptMixedOnFmt") && second.DisplayValue == Loc.Get("OptMixed") &&
                first.MixedNote == Loc.Get("MixedOnNoteFmt") && second.MixedNote == Loc.Get("MixedNote"), "shown");
            part(page.DirtyCount == 0 && page.Items.All(i => i.Options.Count > 1 && i.Options.All(o => !o.IsSelected)), "noneSelected");
            first.Options[0].SelectCommand.Execute(null);
            part(page.DirtyCount == 1 && first.Options[0].IsSelected && first.CurrentText == Loc.Get("OptMixedOnFmt"), "picked");
        }

        private static void GpuKinds(Part part)
        {
            MainViewModel Pc(GpuVendor vendor, bool integrated, string adlxProblem = "") => Open("gpu", new SystemProfile
            {
                GpuVendor = vendor, AdlxProblem = adlxProblem, GpuShortName = "model", GpuIsIntegrated = integrated, IntegratedGpuName = "integrated", Checks = { Item("gpu") }
            });
            string Home(MainViewModel main) => $"{main.CheckPage.Parts[0].Title},{main.CheckPage.Detail.Title},{main.CheckPage.Detail.Rows.Count}";
            MainViewModel igpu = Pc(GpuVendor.Intel, true), arc = Pc(GpuVendor.Intel, false);
            part(Home(igpu) == "HomePartIgpu,HomePartIgpu,2", "integrated", Home(igpu));
            part(Home(arc) == "HomePartGpu,HomePartGpu,3", "discrete", Home(arc));
            part(igpu.GpuPage is { IsIntelGpu: true, EmptyTitle: "model", EmptyText: "GpuIntelDesc" }, "integratedPage");
            part(arc.GpuPage is { IsIntelGpu: true, EmptyText: "GpuIntelDesc" }, "discretePage");
            part(Pc(GpuVendor.Amd, false, "GetGPUs=3").GpuPage is { IsIntelGpu: false, EmptyText: "GpuAmdFailedDesc" }, "amdPage");
            part(Pc(GpuVendor.Amd, false, AmdAdlx.DllMissing).GpuPage is { EmptyTitle: "GpuAmdFailedTitle", EmptyText: "GpuAmdNoDriverDesc" }, "amdNoDriverPage");
            part(ShowDetail("GpuAmdFailedTitle", "GpuAmdFailedDesc"), "detailShown");
        }

        private static void AmdCleanupOff(Part part)
        {
            List<TweakDescriptor> Cleanup() => [Tweak(GpuTweaks.IdAmdCleanup, TweakControlKind.Toggle, "true", "true")];
            var main = NewMain(gpu: Cleanup());
            var item = main.GpuPage.Items[0];
            // Whether "Off" can be picked, with the note if not, and whether it is picked
            void Shows(bool canTurnOff, bool turnedOff, string name) => part(item.CanTurnOff == canTurnOff && item.Options[1].IsEnabled == canTurnOff &&
                item.MixedNote == (canTurnOff ? null : Loc.Get("AmdCleanupAlreadyOffNote")) && item.Options[0].IsEnabled &&
                item.IsDirty == turnedOff && item.Options[turnedOff ? 1 : 0].IsSelected, name);

            main.GpuPage.Tweaks[0].CanTurnOff = false;
            item.SelectOption("false");
            Shows(false, false, "blocked");
            main.GpuPage.Tweaks[0].CanTurnOff = true;
            Shows(true, false, "allowed");
            item.SelectOption("false");
            Shows(true, true, "turnedOff");

            // Read again: the edit only stays while the backup has something to turn back on
            var record = new TweakBackupRecord { AmdGroups = { new AmdAdlxGroupBackup { RsrSupported = true, RsrEnabled = true } } };
            Load(main, gpu: Cleanup(), backup: new BackupSnapshot { Records = { [GpuTweaks.IdAmdCleanup] = record } });
            item = main.GpuPage.Items[0];
            Shows(true, true, "kept");
            Load(main, gpu: Cleanup());
            item = main.GpuPage.Items[0];
            Shows(false, false, "dropped");
        }

        private static void AmdScalingOff(Part part)
        {
            var main = NewMain(gpu: [Tweak(GpuTweaks.IdAmdScaling, TweakControlKind.Select, "off", "", "0", "1", "2")]);
            var page = main.GpuPage;
            var item = page.Items[0];
            string off = Loc.Get("OptAmdGpuScalingOff");
            bool Untouched() => item.SelectedValue == "off" && item.DisplayValue == off && !item.IsDirty && page.DirtyCount == 0 && main.GpuBadge == null &&
                item.Options.Count == 3 && item.Options.All(o => !o.IsSelected);
            part(Untouched() && HaveText("OptAmdGpuScalingOff"), "shown");
            item.Options[0].SelectCommand.Execute(null);
            part(item.SelectedValue == "0" && item.IsDirty && item.Options[0].IsSelected && item.CurrentText == off &&
                page.DirtyCount == 1 && main.GpuBadge == "1", "picked");
            page.DiscardCommand.Execute(null);
            part(Untouched(), "discarded");
        }

        private static void Steps(Part part)
        {
            var store = new VerifyStoreState();
            var main = NewMain(Hz144(), GpuList());
            var page = new VerifyViewModel(main, () => store);
            void Next(VerifyStep expected) => part(page.DefaultStep(store) == expected, $"next{expected}", $"{page.DefaultStep(store)}");

            page.SelectStep(VerifyStep.After);
            part(page.CurrentStep == VerifyStep.Before && page.Warning != null && page.Steps[0].IsSelected, "afterWithoutBefore");
            Next(VerifyStep.Before);
            store.Before = Metrics(100, 60, 16);
            Next(VerifyStep.Apply);
            page.SelectStep(VerifyStep.After);
            part(page.CurrentStep == VerifyStep.After && page.Warning == null, "afterAllowed");
            Load(main, gpu: GpuList(), backup: new BackupSnapshot { Records = { [GpuTweaks.IdNvGsync] = new TweakBackupRecord() } }); // One change is applied
            Next(VerifyStep.After);
            store.After = Metrics(110, 66, 15);
            Next(VerifyStep.Result);
            page.SelectStep(VerifyStep.Result);
            part(page.Metrics.Count == 6, "rows", $"{page.Metrics.Count}");
        }

        private static void OutdatedResults(Part part)
        {
            TweakOperationLog ok = Log(GpuTweaks.IdNvGsync, true), failed = Log(GpuTweaks.IdNvVsync, false);
            var store = new VerifyStoreState { Before = Metrics(100, 100, 10) };
            var page = new VerifyViewModel(NewMain(Hz144(), GpuList()), () => store); // No backups, as after restoring everything
            part(!page.OnApplied([ok]) && !store.AfterOutdated, "nothingToOutdate");
            store.After = Metrics(110, 110, 10);
            part(!page.OnApplied([failed]) && !store.AfterOutdated && page.DefaultStep(store) == VerifyStep.Result, "failedIgnored");
            part(page.OnApplied([ok, failed]) && store.HasResults && store.AfterOutdated, "marked");
            page.OnShown();
            part(page.CurrentStep == VerifyStep.After && page.OutdatedNote != null && !page.Steps[2].IsDone, "guided");
            page.SelectStep(VerifyStep.Result);
            part(page.Metrics.Count == 6 && page.OutdatedNote != null, "oldShown");

            page.SelectStep(VerifyStep.After);
            page.OnTestCompleted(null); // Ended without data while another page was open
            page.OnShown();
            part(page.Warning != null && page.CurrentStep == VerifyStep.After && store.AfterOutdated, "noDataWarning");
            page.OnApplied([ok]);
            part(page.Warning == null, "warningGone");
            VerifyViewModel.Record(store, VerifyStep.After, Metrics(120, 120, 10));
            page.OnShown();
            part(!store.AfterOutdated && page.CurrentStep == VerifyStep.Result && page.OutdatedNote == null, "cleared");
        }

        private static void Verdicts(Part part)
        {
            var store = new VerifyStoreState { Before = Metrics(100, 100, 10), AfterOutdated = true };
            var page = new VerifyViewModel(NewMain(), () => store);
            void Shows(string key, VerifyRunMetrics after, bool comparable = true, bool hasNumbers = true, bool asksForAfterOnly = true)
            {
                store.After = after;
                page.SelectStep(VerifyStep.Result);
                part(page.Verdict == key && page.VerdictText == key + "Text" && HaveText(key, key + "Text"), key, $"{page.Verdict},{page.VerdictText}");
                part(!ShowDetail(key) && (page.ResultHelp?.HeaderLine == key) == !comparable, $"{key}:noAverage", page.ResultHelp?.HeaderLine);
                part(page.Metrics.Count == (hasNumbers ? 6 : 0) && page.ShowMetrics == hasNumbers, $"{key}:rows", $"{page.Metrics.Count}");
                part((page.OutdatedNote != null) == asksForAfterOnly, $"{key}:outdatedNote");
            }
            Shows("VerifyOverallBetter", Metrics(110, 100, 10));
            Shows("VerifyOverallWorse", Metrics(90, 100, 10));
            Shows("VerifyOverallMixed", Metrics(110, 90, 10));
            Shows("VerifyOverallSame", Metrics(102, 98, 10));
            Shows("VerifyInsufficientData", new VerifyRunMetrics(), comparable: false, asksForAfterOnly: false);
            store.Before!.ProcessName = "cs2.exe";
            var other = Metrics(110, 110, 10);
            other.ProcessName = "other.exe";
            Shows("VerifyOtherGame", other, comparable: false, hasNumbers: false);
            part(new[] { "zh-CN", "en-US" }.All(language => Text(language, "VerifyOtherGameText") is { } text && text.Contains("{0}") && text.Contains("{1}")), "bothGamesNamed");
        }

        private static void TestConditions(Part part)
        {
            VerifyRunMetrics Run(string? game, int? hz, double gpuMs = 0)
            {
                var run = Metrics(100, 100, 10);
                (run.ProcessName, run.DisplayWidth, run.DisplayHeight, run.DisplayHz, run.GpuFrameTimeMs) = (game, 2560, 1440, hz, gpuMs);
                return run;
            }
            foreach (var (run, expected) in new (VerifyRunMetrics?, string?)[] { (Run("cs2.exe", 240), "cs2.exe · 2560×1440 @ 240Hz"), (Run("cs2.exe", null), "cs2.exe"),
                (Run(null, 240), "2560×1440 @ 240Hz"), (Run(" ", null), null), (null, null) })
                part(DisplayText.RunConditions(run) == expected, $"text'{expected}'", DisplayText.RunConditions(run));

            var store = new VerifyStoreState { Before = Run("cs2.exe", 240, 4), After = Run("CS2.exe", 120, 5) };
            var page = new VerifyViewModel(NewMain(), () => store);
            page.SelectStep(VerifyStep.Before);
            part(page.BeforeRunNote != null && page.AfterRunNote == null && page.DisplayWarning == null, "beforeStep");
            page.SelectStep(VerifyStep.After);
            part(page.BeforeRunNote != null && page.AfterRunNote != null && page.FirstLine == Loc.Get("VerifyAfterLine1"), "afterStep");
            page.SelectStep(VerifyStep.Result);
            part(page.DisplayWarning != null && page.ShowMetrics && ShowDetail("VerifyDisplayMismatch", "VerifyRunFmt"), "otherDisplay");
            part(page.Metrics[4] is { IsNeutral: true, IsChanged: true, IsWorse: false } && page.Metrics[5].IsNeutral && page.Metrics.Take(4).All(m => !m.IsNeutral), "busyTimeNeutral");
            store.After = Run("other.exe", 120);
            page.Refresh();
            part(page.DisplayWarning == null && !page.ShowMetrics, "otherGameFirst");
            store.Before = store.After = Metrics(100, 100, 10); // Saved by an older version
            page.Refresh();
            part(page.BeforeRunNote == null && page.AfterRunNote == null && page.DisplayWarning == null && page.ShowMetrics, "notRecorded");
        }

        /// <summary>Also covers refusing the UAC prompt without canceling first.</summary>
        private static void CancelWhileStarting(Part part)
        {
            var page = new VerifyViewModel(NewMain(), () => new VerifyStoreState());
            using var asked = new ManualResetEventSlim();
            using var answer = new ManualResetEventSlim();
            page.Flow.StartWorker = _ =>
            {
                asked.Set();
                throw Refused(answer);
            };
            var start = page.Flow.StartAsync();
            asked.Wait(5000);
            part(page.IsTestActive && !page.CanStart, "offered");
            page.CancelCommand.Execute(null);
            part(!page.IsTestActive && page.CanStart && page.StartCommand.CanExecute(null), "retry");
            part(page.Warning == null, "noWarning");
            answer.Set();
            WaitFor(start);
            part(page.Warning == null, "noLateWarning");

            WaitFor(page.Flow.StartAsync());
            part(page.Warning == Loc.Get("VerifyUacCanceledWarn") && page.CanStart, "UacCanceled", page.Warning);
        }

        private static void TestFailure(Part part)
        {
            string body = Loc.Get("VerifyFailedBody");
            foreach (var (reason, expected) in new[] { ("simulated start failure", $"{body}\n\nsimulated start failure"), ("", body) })
            {
                var main = NewMain();
                var flow = new VerifyViewModel(main, () => new VerifyStoreState()).Flow;
                flow.StartWorker = _ => throw new InvalidOperationException(reason);
                WaitFor(flow.StartAsync());
                string? shown = ((SilentDialogs)main.Dialogs).LastError;
                part(shown == expected, $"reason'{reason}'", shown?.Replace("\n", "|"));
            }
        }

        private static void RestoreDuringTest(Part part)
        {
            var dialogs = new SilentDialogs();
            var main = new MainViewModel(dialogs, previewRestore: _ => new RestoreAllPreview { ToolChangedIds = { WindowsTweaks.IdMouseSpeed } });
            using var answer = new ManualResetEventSlim();
            main.VerifyPage.Flow.StartWorker = _ => throw Refused(answer);
            var start = main.VerifyPage.Flow.StartAsync();
            WaitFor(main.RestoreAllAsync(page: null));
            part(main.VerifyPage.IsTestActive && dialogs.ConfirmCount == 0 && dialogs.LastError == Loc.Get("VerifyTestInProgress"), "blockedWithoutQuestion");
            main.VerifyPage.Flow.Cancel();
            WaitFor(main.RestoreAllAsync(page: null)); // The question is answered with No, so nothing is restored
            part(dialogs.ConfirmCount == 1, "askedAfterCancel");
            answer.Set();
            WaitFor(start);
        }

        private static void Messages(Part part)
        {
            var list = WindowsList();
            TweakDescriptor power = list[0], svcHost = list[1];
            part(DisplayText.FormatTweakListValue(power) == Loc.Get("OptOther") && DisplayText.FormatTweakOptionLabel(power, "high") == Loc.Get("OptOther") &&
                DisplayText.FormatTweakOptionLabel(power, "balanced") == Loc.Get("OptOn"), "otherValue");

            svcHost.RequiresReboot = true;
            var main = NewMain(windows: list);
            bool Reminds(string doneKey, bool svcHostOk) => main.OutcomeText(doneKey, [Log(power.Id, !svcHostOk), Log(svcHost.Id, svcHostOk)])
                .EndsWith(Loc.Get("StatusNeedsReboot"), StringComparison.Ordinal);
            part(Reminds("StatusDoneOk", true) && Reminds("StatusRestoredOk", true) && !Reminds("StatusRestoredOk", false), "rebootOnlyIfDone");

            // Neither a recommended nor a default value, unless given. Locked wins over the default value.
            foreach (var (locked, value, expected) in new[] { (false, "", Loc.Get("HelpFmtPrefOnly")), (true, "", Loc.Get("TagLocked")), (true, "true", Loc.Get("TagLocked")),
                (false, "true", Loc.Format("HelpFmtPrefAndDef", Loc.Get("HelpDefPrefixSys"), Loc.Get("OptOn"))) })
            {
                var plain = Tweak("plain", TweakControlKind.Toggle, "", "");
                plain.IsLocked = locked;
                plain.DefaultValue = value;
                string header = DisplayText.FormatTweakHelp(plain).HeaderLine;
                part(header == expected, $"help:locked={locked},default='{value}'", header);
            }
        }

        private static void KeptFailures(Part part)
        {
            // What the log shows when a request with a failed item is followed by another request
            void Shows(string expected, string name, string? doneKey, bool success, bool logSuccess, string failedId = GpuTweaks.IdNvVsync)
            {
                var main = new MainViewModel(new SilentDialogs());
                main.RecordLogs(new WorkerResponse { Logs = { Log(failedId, false, "old") } }, "StatusDoneOk");
                main.RecordLogs(new WorkerResponse { Success = success, Logs = { Log("restore_point", logSuccess, "new") } }, doneKey);
                main.ShowLog();
                string shown = string.Join(",", ((SilentDialogs)main.Dialogs).LastLogs.Select(l => l.Message));
                part(shown == expected, name, shown);
            }
            Shows("old", "homeOk", null, true, true);
            Shows("new", "homeFailed", null, false, false);
            Shows("new", "homeFailedItem", null, true, false);
            Shows("new", "applied", "StatusDoneOk", true, true);
            Shows("new", "redone", null, true, true, "restore_point");
            Shows("new", "redoneOtherId", null, true, true, "create_restore_point");
        }

        private static void FailuresShown(Part part)
        {
            var dialogs = new SilentDialogs();
            var main = new MainViewModel(dialogs, _ => throw new InvalidOperationException("simulated read failure"));
            foreach (var page in new[] { main.WindowsPage, null })
            {
                // There is no such setting, so this fails without an UAC prompt or a change
                string id = page == null ? "none.verify" : "none.page";
                WaitFor(main.RunWorkerAsync(new WorkerRequest { Action = "restore", TweakIds = { id } }, "StatusRestoredOk", page));
                part(dialogs.LastLogs.Count == 1 && dialogs.LastLogs[0] is { Success: false } log && log.TweakId == id && !dialogs.CanUndoRest && main.IsIdle, id);
            }

            TweakOperationLog ok = Log(GpuTweaks.IdNvGsync, true, "done"), failed = Log(GpuTweaks.IdNvVsync, false, "reason");
            void OffersUndo(bool expected, string doneKey, params TweakOperationLog[] logs)
            {
                main.RecordLogs(new WorkerResponse { Logs = logs.ToList() }, doneKey);
                main.ShowLog();
                part(dialogs.CanUndoRest == expected, $"undo:{doneKey},{logs.Length}");
            }
            OffersUndo(true, "StatusDoneOk", ok, failed);
            OffersUndo(false, "StatusDoneOk", failed);
            OffersUndo(false, "StatusRestoredOk", ok, failed);

            // The windows are only created, never shown
            void HasSections(string expected, params TweakOperationLog[] logs)
            {
                var window = new OperationLogDialog(logs, canUndoRest: true);
                string shown = string.Join(",", new UIElement[] { window.EmptyText, window.DoneCard, window.NothingDoneText, window.FailedCard, window.NextCard }
                    .Select(e => e.Visibility == Visibility.Visible ? 1 : 0)) + $"/{window.DoneList.Items.Count},{window.FailedList.Items.Count},{window.NextList.Items.Count}";
                part(shown == expected, $"sections{logs.Length}:{expected}", shown);
            }
            HasSections("1,0,1,0,0/0,0,3"); // The third one is inside the hidden second one
            HasSections("0,1,0,0,0/1,0,3", ok);
            HasSections("0,1,1,1,1/0,1,3", failed);
            HasSections("0,1,0,1,1/1,1,3", ok, failed);
            part(HaveText("LogNothingDone", "LogNextTitle", "LogNextRetry", "LogNextElsewhere", "LogNextUndo") && ShowDetail("LogFailedTitle", "LogDoneFmt", "LogFailedFmt"), "texts");
        }

        private static void RestorePreview(Part part)
        {
            const string power = WindowsTweaks.IdPowerMode, svcHost = WindowsTweaks.IdSvcHostMerge;
            void Shows(string? question, string? message, string name, Func<RestoreAllPreview> preview, bool edited = false)
            {
                var dialogs = new SilentDialogs();
                var main = new MainViewModel(dialogs, previewRestore: _ => preview());
                var list = WindowsList();
                (list[0].TitleKey, list[1].TitleKey) = ("TwWinPowerTitle", "TwWinSvchostTitle");
                if (edited) list[1].SelectedValue = "true";
                Load(main, windows: list);
                WaitFor(main.RestoreAllAsync(main.WindowsPage));
                part(dialogs.RestoreQuestion == question && dialogs.LastError == message && dialogs.LastLogs.Count == 0 && main.IsIdle, name, $"{dialogs.RestoreQuestion}/{dialogs.LastError}");
            }
            Shows(null, "RestoreNothingBody", "nothing", () => new RestoreAllPreview());
            Shows(null, "RestoreNothingReadableBody", "onlyUnreadable", () => new RestoreAllPreview { ReadErrors = { Log(power, false, "reason") } });
            Shows("TwWinPowerTitle|TwWinSvchostTitle,unknown||False", null, "groups",
                () => new RestoreAllPreview { ToolChangedIds = { power }, ExternalChangedIds = { svcHost, "unknown" } });
            Shows("|TwWinPowerTitle|TwWinSvchostTitle|True", null, "unreadableAndEdits",
                () => new RestoreAllPreview { ExternalChangedIds = { power }, ReadErrors = { Log(svcHost, false, "reason") } }, edited: true);
            Shows(null, "RestorePreviewFailedBody", "previewFailed", () => throw new InvalidOperationException("simulated"));

            var window = new RestoreAllDialog(["a", "b"], [], [Log("c", false, "reason")], discardsEdits: false);
            part(window.Groups.Items.Count == 2 && window.EditsNote.Visibility == Visibility.Collapsed, "emptyGroupHidden", $"{window.Groups.Items.Count}");
            part(HaveText("ConfirmRestoreTitle", "ConfirmRestoreBody", "RestoreEditsNote", "RestoreKeptNote", "RestoreNothingBody") && ShowDetail("RestoreGroupToolFmt",
                "RestoreGroupElsewhereFmt", "RestoreGroupUnreadableFmt", "RestoreNothingReadableBody", "RestorePreviewFailedBody"), "texts");
            part(Text("zh-CN", "BtnRestoreAll") == "恢复初始设置" && Text("en-US", "BtnRestoreAll") == "Restore Initial Settings", "renamed");
        }

        private static void Feedback(Part part)
        {
            var main = NewMain(Hz144(), GpuList());
            var dialogs = (SilentDialogs)main.Dialogs;
            var page = main.GpuPage;
            main.ReportUacCanceled(page);
            part(dialogs.LastError == null && page.StatusText == Loc.Get("StatusUacCanceled"), "uacCanceledOnPage");
            main.ReportUacCanceled(null);
            part(dialogs.LastError == Loc.Get("StatusUacCanceled"), "uacCanceledWithoutPage");

            // What the question before restoring everything promises when one item fails
            page.Items[1].SelectedValue = "off";
            page.Items[2].SelectedValue = "141";
            TweakOperationLog[] logs = [Log(GpuTweaks.IdNvVsync, true), Log(GpuTweaks.IdNvMaxFps, false), Log("enable_trim", true)];
            Load(main, gpu: GpuList(), done: logs);
            part(page.Items[1].SelectedValue == "app" && page.Items[2].SelectedValue == "141" && page.DirtyCount == 1, "failedRestoreKeepsEdit");

            page.Tweaks[1].TitleKey = "TwNvVsyncTitle";
            part(main.WithTitles(logs)[0].TweakId == $"{Loc.Get("TwNvVsyncTitle")} ({GpuTweaks.IdNvVsync})" && logs[0].TweakId == GpuTweaks.IdNvVsync, "logTitle");
            foreach (var (id, key) in new[] { ("restore_point", "HomeActionCreateRestore"), ("create_restore_point", "HomeActionCreateRestore"),
                ("enable_trim", "HomeActionEnableTrim"), ("restore_all", "BtnRestoreAll"), ("unknown", "") })
            {
                string shown = main.WithTitles([Log(id, true)])[0].TweakId;
                part(key == "" ? shown == id : shown == $"{Loc.Get(key)} ({id})" && HaveText(key), $"logTitle:{id}", shown);
            }

            var options = page.Items[0].Options; // "off" is current, "fullscreen" recommended
            void Speaks(string name, int option, params string[] keys) =>
                part(options[option].SpokenName == string.Join(", ", keys.Select(Loc.Get).Prepend(options[option].Label)), name, options[option].SpokenName);
            Speaks("spokenOffBefore", 0, "SpokenSelected");
            Speaks("spokenFullscreenBefore", 1, "SpokenRecommended");
            options[1].SelectCommand.Execute(null);
            Speaks("spokenOffAfter", 0, "LabelNow");
            Speaks("spokenFullscreenAfter", 1, "SpokenSelected", "SpokenRecommended");
        }

        /// <summary>Also covers clearing the status an earlier request left on a page.</summary>
        private static void ReadFailure(Part part)
        {
            const string reason = "simulated read failure";
            int reads = 0;
            var dialogs = new SilentDialogs();
            var main = new MainViewModel(dialogs, _ =>
            {
                reads++;
                throw new InvalidOperationException(reason);
            });
            bool Handled(Task task, string bodyKey)
            {
                WaitFor(task);
                return task.Status == TaskStatus.RanToCompletion && main.IsIdle && dialogs.LastError == Loc.Format(bodyKey, reason);
            }
            part(Handled(main.RefreshStateAsync(), "CheckFailedBody") && main.CheckPage.Header == Loc.Get("CheckFailedTitle") &&
                new[] { main.WindowsPage, main.GpuPage }.All(p => p.IsEmptyPage && p.EmptyTitle == Loc.Get("CheckFailedTitle")), "firstCheck", dialogs.LastError);
            part(Handled(main.RefreshStateAsync(), "CheckFailedBody") && reads == 2, "retry", $"reads={reads}");

            // Nothing to apply, so no UAC prompt and no change; only the reading afterwards fails
            var page = main.WindowsPage;
            Task Apply(TweaksPageViewModel? on) => main.RunWorkerAsync(new WorkerRequest { Action = "apply" }, "StatusDoneOk", on);
            main.GpuPage.SetStatus(() => "old");
            part(Handled(Apply(page), "RereadFailedBody") && reads == 3 && page.StatusText == Loc.Format("StatusDoneOk", 0), "afterApply", page.StatusText);
            part(main.GpuPage.StatusText == "", "oldStatusCleared:otherPage", main.GpuPage.StatusText);
            main.GpuPage.SetStatus(() => "old");
            part(Handled(Apply(null), "RereadFailedBody") && page.StatusText == "" && main.GpuPage.StatusText == "", "oldStatusCleared:fromVerifyPage");
            part(ShowDetail("CheckFailedBody", "RereadFailedBody", "WorkerErrorBody"), "reasonShown");

            // A later check works
            Load(main, new SystemProfile { Checks = { Item("cpu") } }, windows: [Tweak(WindowsTweaks.IdMouseSpeed, TweakControlKind.Slider, "10", "10")]);
            part(page.HasItems && !page.IsEmptyPage, "recovered");
        }
    }
}
