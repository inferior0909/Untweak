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
            public int ConfirmCount { get; private set; }
            public bool Confirm(string title, string body, string confirmText)
            {
                ConfirmCount++;
                return false;
            }
            public void ShowError(string title, string message) => LastError = message;
            public void ShowLog(IReadOnlyList<TweakOperationLog> logs) => LastLogs = logs;
            public int AboutCount { get; private set; }
            public void ShowAbout() => AboutCount++;
            public void OpenUri(string uri) => LastUri = uri;
        }

        public static void Run(Action<string, bool, string> check)
        {
            CheckTweaksPage(check);
            CheckMouseSpeed(check);
            CheckSystemPage(check);
            CheckSeveralDisplays(check);
            CheckMixedValues(check);
            CheckGpuKinds(check);
            CheckAmdCleanup(check);
            CheckAmdScalingOff(check);
            CheckVerifyPage(check);
            CheckOutdatedResults(check);
            CheckMessages(check);
            CheckKeptFailures(check);
            CheckFeedback(check);
            CheckInsufficientData(check);
            CheckCancelWhileStarting(check);
            CheckRestoreDuringTest(check);
            CheckTestFailure(check);
            CheckReadFailure(check);
            CheckFocusTarget(check);
            CheckStatusRowLayout(check);
            CheckPendingTileFits(check);
            CheckNavLabelFits(check);
            CheckStateWording(check);
            CheckAbout(check);
        }

        private static void CheckNavLabelFits(Action<string, bool, string> check)
        {
            // The longest label, in bold and with a two-digit badge
            double WidthOf(bool compact)
            {
                var button = new RadioButton
                {
                    DataContext = new MainViewModel(new SilentDialogs()) { IsCompactLayout = compact },
                    Style = (Style)Application.Current.Resources["SidebarNavButton"],
                    FontFamily = (FontFamily)Application.Current.Resources["AppFont"], // This and the formatting mode come from the window
                    Content = Text("zh-CN", "NavWindows"),
                    Tag = "88",
                    IsChecked = true
                };
                TextOptions.SetTextFormattingMode(button, TextFormattingMode.Display);
                button.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return button.DesiredSize.Width;
            }
            // Narrowest sidebar minus its side margins: the smallest window, and a window just above the compact limit
            double compactWidth = WidthOf(true), standardWidth = WidthOf(false);
            check("Window.NavLabelFits", compactWidth <= 142 && standardWidth <= 145, $"compact={compactWidth}/142 standard={standardWidth}/145");
        }

        private static void CheckStateWording(Action<string, bool, string> check)
        {
            string DndLink(int build) => NewMain(new SystemProfile { OsBuild = build }, new List<TweakDescriptor>()).WindowsPage.HeaderLinkText;
            string Hvci(bool enabled)
            {
                var profile = new SystemProfile { HvciEnabled = enabled };
                profile.Checks.Add(new CheckItem { Id = "security" });
                var page = NewMain(profile, new List<TweakDescriptor>()).CheckPage;
                page.BottomItems.Single().SelectCommand.Execute(null);
                return page.Detail.Rows.Single(row => row.Key == Loc.Get("HomeDetailHvci")).Value;
            }
            bool InBothLanguages(params string[] keys) =>
                new[] { "zh-CN", "en-US" }.All(language => keys.All(key => !string.IsNullOrEmpty(Text(language, key))));

            string win10 = DndLink(19045), win11 = DndLink(SystemProfile.Windows11Build);
            check("TweaksPage.DndLinkText", win10 == Loc.Get("BtnOpenDndWin10") && win11 == Loc.Get("BtnOpenDnd") &&
                InBothLanguages("BtnOpenDnd", "BtnOpenDndWin10"), $"win10={win10} win11={win11}");
            string on = Hvci(true), off = Hvci(false);
            check("CheckPage.HvciConfigured", on == Loc.Get("HomeHvciConfiguredOn") && off == Loc.Get("HomeHvciConfiguredOff") &&
                InBothLanguages("HomeHvciConfiguredOn", "HomeHvciConfiguredOff"), $"on={on} off={off}");
        }

        private static void CheckAbout(Action<string, bool, string> check)
        {
            var dialogs = new SilentDialogs();
            new MainViewModel(dialogs).ShowAboutCommand.Execute(null);
            string version = AboutDialog.AboutVersion;
            check("Window.About", dialogs.AboutCount == 1 && Regex.IsMatch(version, @"^v\d+\.\d+\.\d+$"), $"opened={dialogs.AboutCount} version={version}");
        }

        private static void CheckPendingTileFits(Action<string, bool, string> check)
        {
            // The real text element of the card, so that its line height, maximum height and weight are the ones on the page
            var card = (Button)((DataTemplate)new SystemCheckView().Resources["PendingTile"]).LoadContent();
            var title = ((Grid)card.Content).Children.OfType<TextBlock>().Single();
            double lineHeight = title.LineHeight, maxHeight = title.MaxHeight;
            title.MaxHeight = double.PositiveInfinity; // Otherwise a cut-off title would measure as exactly the maximum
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
            var bad = new List<string>();
            title.FontSize = 16; // PendingFontSize in English
            // Narrowest text in each layout: a maximized window just above the compact limit, and the smallest window
            foreach (double width in new[] { 146.0, 114.0 })
            {
                // A word wider than the card would be split between two lines, so each word must fit on one
                bad.AddRange(titles.Where(t => HeightOf(t, width) > maxHeight + 0.5 || t.Split(' ').Any(word => HeightOf(word, width) > lineHeight + 0.5))
                    .Select(t => $"{t}@{width}"));
            }
            check("CheckPage.PendingTileFits", titles.Count > 0 && bad.Count == 0, $"titles={titles.Count} maxHeight={maxHeight} bad=[{string.Join(",", bad)}]");
        }

        private static void CheckStatusRowLayout(Action<string, bool, string> check)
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
            bool oneLine = line > 0 && Math.Abs(wide - line) < 0.01;
            double narrow = HeightAt(220);
            bool stacked = narrow > wide && FitsBelow(220);
            double tight = HeightAt(100); // Too narrow even for the value alone
            bool wrapped = tight > narrow && value.DesiredSize.Height > line && FitsBelow(100);
            check("CheckPage.StatusRowLayout", oneLine && stacked && wrapped,
                $"oneLine={oneLine} stacked={stacked} wrapped={wrapped} heights={wide:F1}/{narrow:F1}/{tight:F1}");
        }

        private static void CheckFocusTarget(Action<string, bool, string> check)
        {
            Button before = new Button(), used = new Button(), after = new Button(), caption = new Button(), outside = new Button();
            var row = new StackPanel { Children = { before, used, after } };
            var titleBar = new StackPanel { Name = FocusKeeper.CaptionButtonsName, Children = { caption } };
            var root = new StackPanel { Children = { row, titleBar, outside } };
            // Controls only count as visible inside a window. This one is never shown.
            using var source = new HwndSource(new HwndSourceParameters("Untweak self-check") { WindowStyle = 0 }) { RootVisual = root };

            var path = FocusKeeper.PathOf(used);
            bool Finds(UIElement expected) => FocusKeeper.FindUsable(path) == expected;
            bool kept = Finds(used);
            used.IsEnabled = false;
            bool next = Finds(after);
            after.Visibility = Visibility.Collapsed;
            bool previous = Finds(before);
            row.Children.Remove(used);
            bool replaced = Finds(before);
            row.IsEnabled = false;
            bool further = Finds(outside);
            outside.IsEnabled = false;
            bool none = FocusKeeper.FindUsable(path) == null;
            check("Window.FocusTarget", kept && next && previous && replaced && further && none,
                $"same={kept} next={next} previous={previous} replaced={replaced} further={further} none={none}");
        }

        private static TweakDescriptor Tweak(string id, TweakControlKind kind, string value, string recommended, params string[] options) =>
            new TweakDescriptor
            {
                Id = id,
                ControlKind = kind,
                CurrentValue = value,
                SelectedValue = value,
                RecommendedValue = recommended,
                Options = options.Select(o => new SelectOption(o, "OptOn")).ToList()
            };

        private static List<TweakDescriptor> GpuList() => new List<TweakDescriptor>
        {
            Tweak(GpuTweaks.IdNvGsync, TweakControlKind.Select, "off", "fullscreen", "off", "fullscreen", "windowed"),
            Tweak(GpuTweaks.IdNvVsync, TweakControlKind.Select, "app", "", "app", "off", "on"),
            Tweak(GpuTweaks.IdNvMaxFps, TweakControlKind.FpsCap, "0", "", "0", "141")
        };

        private static List<TweakDescriptor> AmdList() => new List<TweakDescriptor>
        {
            Tweak(GpuTweaks.IdAmdFreeSync, TweakControlKind.Toggle, "false", "true"),
            Tweak(GpuTweaks.IdAmdVsync, TweakControlKind.Select, "1", "", "0", "1", "3"),
            Tweak(GpuTweaks.IdAmdFrtc, TweakControlKind.FpsCap, "0", "", "0", "141")
        };

        private static MainViewModel NewMain(SystemProfile profile, List<TweakDescriptor> gpu)
        {
            var main = new MainViewModel(new SilentDialogs());
            main.Load(profile, new List<TweakDescriptor>(), gpu, new BackupSnapshot(), Array.Empty<TweakOperationLog>());
            return main;
        }

        private static void CheckTweaksPage(Action<string, bool, string> check)
        {
            var profile = new SystemProfile { PrimaryMaxHz = 144 };
            var main = NewMain(profile, GpuList());
            var page = main.GpuPage;
            string Values() => string.Join(",", page.Items.Select(i => i.SelectedValue));
            void Pick(int item, string? value) => page.Items[item].Options.First(o => o.Value == value).SelectCommand.Execute(null);

            Pick(1, "off");
            bool counted = page.DirtyCount == 1 && main.GpuBadge == "1" && page.HasEdits && !page.CanUseRecommended;

            // Same settings read again, as after Refresh: the edit and the row objects stay
            var row = page.Items[1];
            main.Load(profile, new List<TweakDescriptor>(), GpuList(), new BackupSnapshot(), Array.Empty<TweakOperationLog>());
            bool kept = page.DirtyCount == 1 && page.Items[1] == row && row.SelectedValue == "off";
            // Settled by a successful apply: the edit is gone
            main.Load(profile, new List<TweakDescriptor>(), GpuList(), new BackupSnapshot(),
                new[] { new TweakOperationLog { TweakId = GpuTweaks.IdNvVsync, Success = true } });
            check("TweaksPage.EditsCountedAndKept", counted && kept && page.DirtyCount == 0 && main.GpuBadge == null,
                $"counted={counted} keptOnRefresh={kept} afterApply={page.DirtyCount}");

            bool Recommends(int item, string value) => page.Items[item].IsOptionRecommended(value);
            Pick(0, "fullscreen");
            bool on = Recommends(1, "on") && Recommends(2, "141");
            page.Discard();
            bool off = Recommends(1, "app") && Recommends(2, "0") && page.DirtyCount == 0;
            page.UseRecommended();
            string used = Values();
            page = NewMain(profile, AmdList()).GpuPage;
            page.UseRecommended();
            string usedAmd = Values();
            page.Discard();
            check("TweaksPage.RecommendedAndDiscard", on && off && used == "fullscreen,on,141" && usedAmd == "true,3,141" && Values() == "false,1,0",
                $"gsyncOn={on} gsyncOff={off} nvidia={used} amd={usedAmd} discarded={Values()}");

            var fps = page.Items[2];
            Pick(2, null);
            bool opened = fps.ShowCustomFps && !fps.HasCustomFpsError && !fps.IsDirty;
            bool Accepts(string text)
            {
                fps.CustomFpsText = text;
                return !fps.HasCustomFpsError && fps.IsDirty && fps.SelectedValue == text;
            }
            bool Rejects(string text)
            {
                fps.CustomFpsText = text;
                return fps.HasCustomFpsError && !fps.IsDirty && fps.ShowCustomFps;
            }
            bool limits = Accepts("30") && Accepts("1000") && Rejects("29") && Rejects("1001") && Rejects("");
            Pick(2, "0");
            check("TweaksPage.CustomFpsLimits", opened && limits && !fps.ShowCustomFps, $"opened={opened} limits={limits} closed={!fps.ShowCustomFps}");
        }

        private static void CheckMouseSpeed(Action<string, bool, string> check)
        {
            bool distinct = Enumerable.Range(1, 20).Select(DisplayText.SpeedToNotchIndex).Distinct().Count() == 20 &&
                DisplayText.ClassicMouseSpeedNotches.Select(DisplayText.SpeedToNotchIndex).SequenceEqual(Enumerable.Range(1, 11).Select(i => (double)i));

            var main = NewMain(new SystemProfile(), new List<TweakDescriptor>());
            void Read() => main.Load(main.Profile, new List<TweakDescriptor> { Tweak(WindowsTweaks.IdMouseSpeed, TweakControlKind.Slider, "11", "10") },
                new List<TweakDescriptor>(), new BackupSnapshot(), Array.Empty<TweakOperationLog>());
            Read();
            var speed = main.WindowsPage.Items[0];
            bool Untouched() => speed.NotchIndex == 6.5 && speed.SelectedValue == "11" && !speed.IsDirty;
            bool kept = Untouched();
            Read();
            speed.NotchIndex = 6.5; // The slider reporting back what it was given
            kept &= Untouched();

            speed.NotchIndex = 6;
            bool picked = speed.SelectedValue == "10" && speed.IsDirty && speed.NotchIndex == 6;
            main.WindowsPage.Discard();
            bool discarded = Untouched();
            check("TweaksPage.MouseSpeedBetweenNotches", distinct && kept && picked && discarded,
                $"distinct={distinct} keptOnLoad={kept} picked={picked} discarded={discarded}");
        }

        private static void CheckSystemPage(Action<string, bool, string> check)
        {
            CheckItem Item(string id, CheckSeverity severity, string? action = null) =>
                new CheckItem { Id = id, TitleKey = "NavCheck", Severity = severity, ActionLabelKey = action, HelpKey = id == "freshness" ? "HomeRestoreGuide" : null };

            var profile = new SystemProfile();
            profile.Checks.AddRange(new[]
            {
                Item("freshness", CheckSeverity.Ok, "BtnRefresh"), Item("cpu", CheckSeverity.Ok), Item("mouse", CheckSeverity.Warn),
                Item("ram", CheckSeverity.Warn), Item("pagefile", CheckSeverity.Danger)
            });
            string order = string.Join(",", SystemCheckViewModel.ComputePending(profile, false).Select(c => c.Id));
            bool sorted = order == "pagefile,mouse,ram,freshness" && SystemCheckViewModel.ComputePending(profile, true).Count == 3;

            var page = NewMain(profile, new List<TweakDescriptor>()).CheckPage;
            string Shown() => $"{page.Detail.Position}:{string.Join("", page.PendingPage.Select(t => t.Number))}";
            string first = Shown();
            page.Step(-1); // Wraps to the last one, alone on the second page
            string last = Shown();
            page.Step(1);
            string again = Shown();

            var fresh = new SystemProfile(); // Its restore point is optional, so that card is not one of the to-dos
            fresh.Checks.AddRange(new[] { Item("freshness", CheckSeverity.Ok), Item("mouse", CheckSeverity.Warn) });
            var optional = NewMain(fresh, new List<TweakDescriptor>()).CheckPage;
            optional.BottomItems.First(t => t.Key == "freshness").SelectCommand.Execute(null);
            bool back = optional.Detail.BackLabel != null && optional.Detail.Position == null;

            var empty = NewMain(new SystemProfile(), new List<TweakDescriptor>()).CheckPage;
            empty.Step(1);
            bool none = empty.PendingPage.Count == 0 && empty.Detail.Position == null && !empty.HasSeveralPending;
            check("CheckPage.OrderAndPaging", sorted && first == "1:123" && last == "4:4" && again == first && back && none,
                $"order={order} first={first} last={last} again={again} back={back} none={none}");

            // Load() without results is what a language switch during the first check does
            SystemCheckViewModel FirstCheck(bool pickCpu)
            {
                var main = new MainViewModel(new SilentDialogs());
                if (pickCpu) main.CheckPage.Parts[1].SelectCommand.Execute(null);
                main.CheckPage.Load();
                main.Load(profile, new List<TweakDescriptor>(), new List<TweakDescriptor>(), new BackupSnapshot(), Array.Empty<TweakOperationLog>());
                return main.CheckPage;
            }
            var fine = new SystemProfile();
            fine.Checks.Add(Item("cpu", CheckSeverity.Ok));
            var notChecked = new MainViewModel(new SilentDialogs());
            var noGpu = NewMain(fine, new List<TweakDescriptor>());
            bool headers = notChecked.CheckPage.Header == Loc.Get("HomeCheckingTitle") && noGpu.CheckPage.Header == Loc.Get("HomeAllGoodTitle");
            bool gpuHeaders = notChecked.GpuPage is { IsEmptyPage: true, EmptyText: null } && notChecked.GpuPage.EmptyTitle == Loc.Get("HomeCheckingTitle") &&
                noGpu.GpuPage.IsEmptyPage && noGpu.GpuPage.EmptyTitle == Loc.Get("GpuNoDiscreteTitle");
            var untouched = FirstCheck(pickCpu: false);
            var picked = FirstCheck(pickCpu: true);
            bool firstTodo = untouched.Detail.Position == "1" && untouched.Parts.All(p => !p.IsSelected);
            bool pickKept = picked.Detail.Position == null && picked.Parts[1].IsSelected;

            var parts = notChecked.CheckPage.Parts;
            parts[4].SelectCommand.Execute(null); // The system drive
            string unread = $"{parts[4].Value},{parts[5].Value},{notChecked.CheckPage.Detail.Rows[0].Value}";

            // Checked, but Windows did not report the free space, the refresh rate or the memory size
            SystemCheckViewModel Checked(SystemProfile p, int part)
            {
                p.Checks.Add(Item("cpu", CheckSeverity.Ok));
                var checkedPage = NewMain(p, new List<TweakDescriptor>()).CheckPage;
                checkedPage.Parts[part].SelectCommand.Execute(null);
                return checkedPage;
            }
            string Drive(bool known)
            {
                var drive = Checked(new SystemProfile { SystemDriveKnown = known, SystemDriveFreeGb = 123 }, 4);
                return $"{drive.Parts[4].Value},{drive.Detail.Rows[0].Value}";
            }
            string unknownDrive = Drive(false), knownDrive = Drive(true);
            bool driveShown = unknownDrive == "—,—" && knownDrive == $"{Loc.Format("HomeDiskFreeFmt", "123")},123 GB";
            string Monitor(int hz)
            {
                var tile = Checked(new SystemProfile { PrimaryWidth = 1920, PrimaryHeight = 1080, PrimaryCurrentHz = hz }, 3).Parts[3];
                return $"{tile.Value},{tile.SecondLine}";
            }
            string unknownRate = Monitor(0), knownRate = Monitor(144);
            bool rateShown = unknownRate == "1920×1080,—" && knownRate == "1920×1080,144 Hz";
            string Ram(int gb)
            {
                var ramProfile = new SystemProfile { TotalRamGb = gb };
                ramProfile.Checks.Add(new CheckItem { Id = "ram", TitleKey = "ChkRam", ValueText = "Unavailable" }); // The card must not show this text
                return Checked(ramProfile, 2).Parts[2].Value;
            }
            string unknownRam = Ram(0), knownRam = Ram(16);
            bool ramShown = unknownRam == "—" && knownRam == "16 GB";
            check("CheckPage.FirstCheck", headers && gpuHeaders && firstTodo && pickKept && unread == "—,—,—" && driveShown && rateShown && ramShown,
                $"headers={headers} gpuHeaders={gpuHeaders} firstTodo={firstTodo} pickKept={pickKept} diskNetFreeSpace={unread} " +
                $"drive={unknownDrive}/{knownDrive} monitor={unknownRate}/{knownRate} ram={unknownRam}/{knownRam}");
        }

        private static void CheckSeveralDisplays(Action<string, bool, string> check)
        {
            SystemProfile Connected(params int[] maxHz)
            {
                var p = new SystemProfile { GpuVendor = GpuVendor.Nvidia, PrimaryMaxHz = maxHz[0] };
                p.Displays.AddRange(maxHz.Select(hz => new DisplayInfo { CurrentHz = hz - 1, MaxHz = hz }));
                return p;
            }
            // Per number of displays: rows on the home page / each limit with the number of displays it is for
            string Shown(SystemProfile p)
            {
                var cap = Tweak(GpuTweaks.IdNvMaxFps, TweakControlKind.FpsCap, "0", "", GpuTweaks.FpsCapOptions(p).Select(o => o.Value).ToArray());
                var main = NewMain(p, new List<TweakDescriptor> { cap });
                var tile = main.CheckPage.Parts.First(t => t.Key == "monitor");
                tile.SelectCommand.Execute(null);
                if (p.HasSeveralDisplays != (tile.Note.Length > 0) || p.HasSeveralDisplays != (main.VerifyPage.SameDisplayNote != null)) return "note";

                var item = main.GpuPage.Items[0];
                foreach (var option in item.Options.Where(o => o.Value != null))
                {
                    option.SelectCommand.Execute(null);
                    if (item.Options.Count(o => o.IsSelected) != 1 || !option.IsSelected) return "selection";
                }
                return $"{main.CheckPage.Detail.Displays?.Count ?? 0}/" + string.Join(",", item.Options.Where(o => o.Value != null)
                    .Select(o => $"{o.Value}:{o.Displays?.Split(new[] { Loc.Get("DisplaySeparator") }, StringSplitOptions.None).Length ?? 0}"));
            }
            string shown = string.Join(" ", new[] { Connected(240), Connected(240, 144), Connected(240, 144, 144, 60), Connected(240, 144, 144, 60, 75) }.Select(Shown));

            var several = Connected(60, 144, 165);
            bool rate = new DisplayRow(0, several.Displays[0]).MaxRate == null; // One below the maximum is only rounding
            several.Displays[1].CurrentHz = 60;
            rate &= new DisplayRow(1, several.Displays[1]).MaxRate != null;

            several.Displays[0].VrrSupported = false;
            several.Displays[2].VrrSupported = true;
            several.Checks.Add(new CheckItem { Id = "vrr", TitleKey = "HomeVrrTitle", Severity = CheckSeverity.Warn, ActionLabelKey = "BtnOpenSettings" });
            var dialogs = new SilentDialogs();
            var home = new MainViewModel(dialogs);
            home.Load(several, new List<TweakDescriptor>(), new List<TweakDescriptor>(), new BackupSnapshot(), Array.Empty<TweakOperationLog>());
            home.CheckPage.PrimaryCommand.Execute(null);
            bool swap = home.CheckPage.PendingPage[0].Title == Loc.Get("HomeActionSwapMain") && dialogs.LastUri == "ms-settings:display";
            check("Pages.SeveralDisplays", shown == "0/0:0,237:0 2/0:0,237:1,141:1 4/0:0,237:1,141:2,57:1 5/0:0,237:1,141:2,57:1,72:1" && rate && swap,
                $"shown={shown} rate={rate} swapMain={swap}");
        }

        private static void CheckMixedValues(Action<string, bool, string> check)
        {
            var freeSync = Tweak(GpuTweaks.IdAmdFreeSync, TweakControlKind.Toggle, "mixed", "true");
            freeSync.MixedDetail = "2/3";
            var page = NewMain(new SystemProfile(), new List<TweakDescriptor>
            {
                freeSync, Tweak(GpuTweaks.IdAmdScaling, TweakControlKind.Select, "mixed", "", "0", "1", "2")
            }).GpuPage;
            bool shown = page.Items[0].DisplayValue == Loc.Get("OptMixedOnFmt") && page.Items[1].DisplayValue == Loc.Get("OptMixed") &&
                page.Items[0].MixedNote == Loc.Get("MixedOnNoteFmt") && page.Items[1].MixedNote == Loc.Get("MixedNote");
            bool open = page.DirtyCount == 0 && page.Items.All(i => i.Options.Count > 1 && i.Options.All(o => !o.IsSelected));
            page.Items[0].Options[0].SelectCommand.Execute(null);
            bool picked = page.DirtyCount == 1 && page.Items[0].Options[0].IsSelected && page.Items[0].CurrentText == Loc.Get("OptMixedOnFmt");
            check("GpuPage.MixedValues", shown && open && picked, $"shown={shown} noneSelected={open} picked={picked}");
        }

        private static void CheckGpuKinds(Action<string, bool, string> check)
        {
            MainViewModel Pc(GpuVendor vendor, bool integrated, string adlxProblem = "")
            {
                var profile = new SystemProfile { GpuVendor = vendor, AdlxProblem = adlxProblem, GpuShortName = "model", GpuIsIntegrated = integrated, IntegratedGpuName = "integrated" };
                profile.Checks.Add(new CheckItem { Id = "gpu" });
                var main = NewMain(profile, new List<TweakDescriptor>());
                main.CheckPage.Parts[0].SelectCommand.Execute(null);
                return main;
            }
            string Home(MainViewModel main) => $"{main.CheckPage.Parts[0].Title},{main.CheckPage.Detail.Title},{main.CheckPage.Detail.Rows.Count}";
            MainViewModel igpu = Pc(GpuVendor.Intel, true), arc = Pc(GpuVendor.Intel, false), amd = Pc(GpuVendor.Amd, false, "GetGPUs=3"),
                amdNoDriver = Pc(GpuVendor.Amd, false, AmdAdlx.DllMissing);
            bool titles = Home(igpu) == "HomePartIgpu,HomePartIgpu,2" && Home(arc) == "HomePartGpu,HomePartGpu,3";
            bool pages = igpu.GpuPage is { IsIntelGpu: true, EmptyTitle: "model", EmptyText: "GpuIntelDesc" } &&
                arc.GpuPage is { IsIntelGpu: true, EmptyText: "GpuIntelDesc" } &&
                amd.GpuPage is { IsIntelGpu: false, EmptyText: "GpuAmdFailedDesc" } &&
                amdNoDriver.GpuPage is { EmptyTitle: "GpuAmdFailedTitle", EmptyText: "GpuAmdNoDriverDesc" };
            bool details = ShowDetail("GpuAmdFailedTitle", "GpuAmdFailedDesc");
            check("Pages.GpuKinds", titles && pages && details, $"integrated={Home(igpu)} discrete={Home(arc)} pages={pages} detailShown={details}");
        }

        private static void CheckAmdCleanup(Action<string, bool, string> check)
        {
            List<TweakDescriptor> Cleanup() => new List<TweakDescriptor> { Tweak(GpuTweaks.IdAmdCleanup, TweakControlKind.Toggle, "true", "true") };
            var main = NewMain(new SystemProfile(), Cleanup());
            var page = main.GpuPage;
            var item = page.Items[0];
            TweakOptionViewModel on = item.Options[0], off = item.Options[1];

            page.Tweaks[0].CanTurnOff = false;
            item.SelectOption("false");
            bool blocked = !off.IsEnabled && on.IsEnabled && !item.IsDirty && on.IsSelected && item.MixedNote == Loc.Get("AmdCleanupAlreadyOffNote");

            page.Tweaks[0].CanTurnOff = true;
            bool allowed = off.IsEnabled && item.MixedNote == null;
            item.SelectOption("false");
            allowed &= item.IsDirty && off.IsSelected;

            // Read again: the edit only stays while the backup has something to turn back on
            void Reread(BackupSnapshot backup)
            {
                main.Load(main.Profile, new List<TweakDescriptor>(), Cleanup(), backup, Array.Empty<TweakOperationLog>());
                item = page.Items[0];
            }
            var restorable = new BackupSnapshot();
            restorable.Records[GpuTweaks.IdAmdCleanup] = new TweakBackupRecord { AmdGroups = { new AmdAdlxGroupBackup { RsrSupported = true, RsrEnabled = true } } };
            Reread(restorable);
            bool kept = item.CanTurnOff && item.Options[1].IsEnabled && item.IsDirty && item.Options[1].IsSelected && item.MixedNote == null;
            Reread(new BackupSnapshot());
            bool dropped = !item.CanTurnOff && !item.Options[1].IsEnabled && !item.IsDirty && item.Options[0].IsSelected &&
                item.MixedNote == Loc.Get("AmdCleanupAlreadyOffNote");
            check("GpuPage.AmdCleanupOff", blocked && allowed && kept && dropped, $"blocked={blocked} allowed={allowed} kept={kept} dropped={dropped}");
        }

        private static void CheckAmdScalingOff(Action<string, bool, string> check)
        {
            var main = NewMain(new SystemProfile(), new List<TweakDescriptor> { Tweak(GpuTweaks.IdAmdScaling, TweakControlKind.Select, "off", "", "0", "1", "2") });
            var page = main.GpuPage;
            var item = page.Items[0];
            string off = Loc.Get("OptAmdGpuScalingOff");
            bool Untouched() => item.SelectedValue == "off" && item.DisplayValue == off && !item.IsDirty && page.DirtyCount == 0 && main.GpuBadge == null &&
                item.Options.Count == 3 && item.Options.All(o => !o.IsSelected);

            bool shown = Untouched() && new[] { "zh-CN", "en-US" }.All(language => !string.IsNullOrEmpty(Text(language, "OptAmdGpuScalingOff")));
            item.Options[0].SelectCommand.Execute(null);
            bool picked = item.SelectedValue == "0" && item.IsDirty && item.Options[0].IsSelected && item.CurrentText == off &&
                page.DirtyCount == 1 && main.GpuBadge == "1";
            page.DiscardCommand.Execute(null);
            bool discarded = Untouched();
            check("GpuPage.AmdScalingOff", shown && picked && discarded, $"shown={shown} picked={picked} discarded={discarded}");
        }

        private static void CheckVerifyPage(Action<string, bool, string> check)
        {
            var store = new VerifyStoreState();
            var main = NewMain(new SystemProfile { PrimaryMaxHz = 144 }, GpuList());
            var page = new VerifyViewModel(main, () => store);

            page.SelectStep(VerifyStep.After);
            bool sentBack = page.CurrentStep == VerifyStep.Before && page.Warning != null && page.Steps[0].IsSelected;

            var steps = new List<VerifyStep>();
            void Next() => steps.Add(page.DefaultStep(store));
            Next();
            store.Before = new VerifyRunMetrics { AvgFps = 100, OnePercentLowFps = 60, P99FrameTimeMs = 16 };
            Next();
            page.SelectStep(VerifyStep.After);
            bool allowed = page.CurrentStep == VerifyStep.After && page.Warning == null;

            var backup = new BackupSnapshot();
            backup.Records[GpuTweaks.IdNvGsync] = new TweakBackupRecord(); // One change is applied
            main.Load(main.Profile, new List<TweakDescriptor>(), GpuList(), backup, Array.Empty<TweakOperationLog>());
            Next();
            store.After = new VerifyRunMetrics { AvgFps = 110, OnePercentLowFps = 66, P99FrameTimeMs = 15 };
            Next();
            page.SelectStep(VerifyStep.Result);

            check("VerifyPage.Steps", sentBack && allowed && page.Metrics.Count == 6 &&
                steps.SequenceEqual(new[] { VerifyStep.Before, VerifyStep.Apply, VerifyStep.After, VerifyStep.Result }),
                $"afterWithoutBefore={sentBack} afterAllowed={allowed} order={string.Join(">", steps)} rows={page.Metrics.Count}");
        }

        private static TweakOperationLog Log(string id, bool success) => new TweakOperationLog { TweakId = id, Success = success };

        private static void CheckOutdatedResults(Action<string, bool, string> check)
        {
            VerifyRunMetrics Metrics(double fps) => new VerifyRunMetrics { AvgFps = fps, OnePercentLowFps = fps, P99FrameTimeMs = 10 };
            var ok = Log(GpuTweaks.IdNvGsync, true);
            var failed = Log(GpuTweaks.IdNvVsync, false);

            var store = new VerifyStoreState { Before = Metrics(100) };
            var main = NewMain(new SystemProfile { PrimaryMaxHz = 144 }, GpuList()); // No backups, as after Restore All
            var page = new VerifyViewModel(main, () => store);
            bool ignored = !page.OnApplied(new[] { ok }) && !store.AfterOutdated; // Nothing to outdate yet
            store.After = Metrics(110);
            ignored &= !page.OnApplied(new[] { failed }) && !store.AfterOutdated && page.DefaultStep(store) == VerifyStep.Result;

            bool marked = page.OnApplied(new[] { ok, failed }) && store.HasResults && store.AfterOutdated;
            page.OnShown();
            bool guided = page.CurrentStep == VerifyStep.After && page.OutdatedNote != null && !page.Steps[2].IsDone;
            page.SelectStep(VerifyStep.Result);
            bool oldShown = page.Metrics.Count == 6 && page.OutdatedNote != null;

            page.SelectStep(VerifyStep.After);
            page.OnTestCompleted(null); // Ended without data while another page was open
            page.OnShown();
            bool warned = page.Warning != null && page.CurrentStep == VerifyStep.After && store.AfterOutdated;
            page.OnApplied(new[] { ok });
            warned &= page.Warning == null;

            VerifyViewModel.Record(store, VerifyStep.After, Metrics(120));
            page.OnShown();
            bool cleared = !store.AfterOutdated && page.CurrentStep == VerifyStep.Result && page.OutdatedNote == null;
            check("VerifyPage.OutdatedResults", ignored && marked && guided && oldShown && warned && cleared,
                $"ignored={ignored} marked={marked} guided={guided} oldShown={oldShown} noDataWarning={warned} cleared={cleared}");
        }

        private static void CheckMessages(Action<string, bool, string> check)
        {
            var power = Tweak(WindowsTweaks.IdPowerMode, TweakControlKind.Select, "", "balanced_best", "balanced_best", "balanced");
            bool other = DisplayText.FormatTweakListValue(power) == Loc.Get("OptOther") &&
                DisplayText.FormatTweakOptionLabel(power, "high") == Loc.Get("OptOther") &&
                DisplayText.FormatTweakOptionLabel(power, "balanced") == Loc.Get("OptOn");

            var svcHost = Tweak(WindowsTweaks.IdSvcHostMerge, TweakControlKind.Toggle, "false", "false");
            svcHost.RequiresReboot = true;
            var main = NewMain(new SystemProfile(), new List<TweakDescriptor>());
            main.Load(main.Profile, new List<TweakDescriptor> { power, svcHost }, new List<TweakDescriptor>(), new BackupSnapshot(), Array.Empty<TweakOperationLog>());
            var rows = main.WindowsPage.Items;
            check("TweaksPage.OnlyTogglesSideBySide", !rows[0].HasTwoOptions && rows[1].HasTwoOptions, $"select={rows[0].HasTwoOptions} toggle={rows[1].HasTwoOptions}");
            bool Reminds(string doneKey, bool svcHostOk) => main.OutcomeText(doneKey, new List<TweakOperationLog>
                { Log(power.Id, !svcHostOk), Log(svcHost.Id, svcHostOk) }).EndsWith(Loc.Get("StatusNeedsReboot"), StringComparison.Ordinal);
            bool reboot = Reminds("StatusDoneOk", true) && Reminds("StatusRestoredOk", true) && !Reminds("StatusRestoredOk", false);

            var plain = Tweak("plain", TweakControlKind.Toggle, "", ""); // Neither a recommended nor a default value
            bool helpHeader = DisplayText.FormatTweakHelp(plain).HeaderLine == Loc.Get("HelpFmtPrefOnly");
            plain.IsLocked = true;
            helpHeader &= DisplayText.FormatTweakHelp(plain).HeaderLine == Loc.Get("TagLocked");
            plain.DefaultValue = "true"; // Locked wins over the default value
            helpHeader &= DisplayText.FormatTweakHelp(plain).HeaderLine == Loc.Get("TagLocked");
            plain.IsLocked = false;
            helpHeader &= DisplayText.FormatTweakHelp(plain).HeaderLine == Loc.Format("HelpFmtPrefAndDef", Loc.Get("HelpDefPrefixSys"), Loc.Get("OptOn"));
            check("Pages.Messages", other && reboot && helpHeader, $"otherValue={other} rebootOnlyIfDone={reboot} helpHeader={helpHeader}");
        }

        private static void CheckKeptFailures(Action<string, bool, string> check)
        {
            // What the log shows when a request with a failed item is followed by another request
            string After(string? doneKey, bool success, bool logSuccess, string failedId = GpuTweaks.IdNvVsync)
            {
                var dialogs = new SilentDialogs();
                var main = new MainViewModel(dialogs);
                main.RecordLogs(new WorkerResponse { Logs = { new TweakOperationLog { TweakId = failedId, Message = "old" } } }, "StatusDoneOk");
                main.RecordLogs(new WorkerResponse
                {
                    Success = success,
                    Logs = { new TweakOperationLog { TweakId = "restore_point", Success = logSuccess, Message = "new" } }
                }, doneKey);
                main.ShowLog();
                return string.Join(",", dialogs.LastLogs.Select(l => l.Message));
            }
            string homeOk = After(null, true, true), homeFailed = After(null, false, false), homeFailedItem = After(null, true, false),
                applied = After("StatusDoneOk", true, true), redone = After(null, true, true, "restore_point"),
                redoneOtherId = After(null, true, true, "create_restore_point");
            check("Pages.KeptFailures", homeOk == "old" && homeFailed == "new" && homeFailedItem == "new" && applied == "new" &&
                redone == "new" && redoneOtherId == "new",
                $"homeOk={homeOk} homeFailed={homeFailed} homeFailedItem={homeFailedItem} applied={applied} redone={redone} redoneOtherId={redoneOtherId}");
        }

        private static void CheckFeedback(Action<string, bool, string> check)
        {
            var main = NewMain(new SystemProfile { PrimaryMaxHz = 144 }, GpuList());
            var dialogs = (SilentDialogs)main.Dialogs;
            var page = main.GpuPage;

            main.ReportUacCanceled(page);
            bool canceled = dialogs.LastError == null && page.StatusText == Loc.Get("StatusUacCanceled");
            main.ReportUacCanceled(null);
            canceled &= dialogs.LastError == Loc.Get("StatusUacCanceled");

            // What the Restore All question promises when one item fails
            page.Items[1].SelectedValue = "off";
            page.Items[2].SelectedValue = "141";
            var logs = new[] { Log(GpuTweaks.IdNvVsync, true), Log(GpuTweaks.IdNvMaxFps, false), Log("enable_trim", true) };
            main.Load(main.Profile, new List<TweakDescriptor>(), GpuList(), new BackupSnapshot(), logs);
            bool kept = page.Items[1].SelectedValue == "app" && page.Items[2].SelectedValue == "141" && page.DirtyCount == 1;

            page.Tweaks[1].TitleKey = "TwNvVsyncTitle";
            var named = main.WithTitles(logs);
            bool ActionNamed(string id, string key) => main.WithTitles(new[] { Log(id, true) })[0].TweakId == $"{Loc.Get(key)} ({id})" &&
                new[] { "zh-CN", "en-US" }.All(language => !string.IsNullOrEmpty(Text(language, key)));
            bool titles = named[0].TweakId == $"{Loc.Get("TwNvVsyncTitle")} ({GpuTweaks.IdNvVsync})" && logs[0].TweakId == GpuTweaks.IdNvVsync &&
                ActionNamed("restore_point", "HomeActionCreateRestore") && ActionNamed("create_restore_point", "HomeActionCreateRestore") &&
                ActionNamed("enable_trim", "HomeActionEnableTrim") && ActionNamed("restore_all", "BtnRestoreAll") &&
                main.WithTitles(new[] { Log("unknown", true) })[0].TweakId == "unknown";

            var options = page.Items[0].Options; // "off" is current, "fullscreen" recommended
            string Spoken(int option, params string[] keys) =>
                options[option].SpokenName == string.Join(", ", keys.Select(Loc.Get).Prepend(options[option].Label)) ? "ok" : options[option].SpokenName;
            string before = Spoken(0, "SpokenSelected") + "/" + Spoken(1, "SpokenRecommended");
            options[1].SelectCommand.Execute(null);
            string after = Spoken(0, "LabelNow") + "/" + Spoken(1, "SpokenSelected", "SpokenRecommended");
            check("Pages.Feedback", canceled && kept && titles && before == "ok/ok" && after == "ok/ok",
                $"uacCanceled={canceled} failedRestoreKeepsEdit={kept} logTitles={titles} spokenBefore={before} spokenAfter={after}");
        }

        // The self-check runs without a language, so Loc.Get returns the key
        private static string? Text(string language, string key) =>
            new ResourceDictionary { Source = new Uri($"pack://application:,,,/Localization/Strings.{language}.xaml") }[key] as string;

        /// <summary>Whether these texts have a place for their detail, such as the reason, in both languages.</summary>
        private static bool ShowDetail(params string[] keys) =>
            new[] { "zh-CN", "en-US" }.All(language => keys.All(key => Text(language, key)?.Contains("{0}") == true));

        private static void CheckInsufficientData(Action<string, bool, string> check)
        {
            var store = new VerifyStoreState { Before = new VerifyRunMetrics(), After = new VerifyRunMetrics(), AfterOutdated = true };
            var page = new VerifyViewModel(NewMain(new SystemProfile(), new List<TweakDescriptor>()), () => store);
            page.SelectStep(VerifyStep.Result);

            string text = Loc.Get("VerifyInsufficientData");
            page.Comparison = new VerifyComparison { OverallVerdict = VerifyVerdict.InsufficientData };
            bool shown = page.Verdict == text && page.ResultHelp?.HeaderLine == text && page.OutdatedNote == null;
            page.Comparison = new VerifyComparison { OverallVerdict = VerifyVerdict.NoChange };
            bool same = page.Verdict == Loc.Get("VerifyOverallSame") && page.ResultHelp?.HeaderLine != text && page.OutdatedNote != null;
            bool wording = Text("zh-CN", "VerifyInsufficientData") == "测试数据不足，无法比较，请重新测试。";
            check("VerifyPage.InsufficientData", shown && same && wording, $"shown={shown} noChangeKept={same} wording={wording}");
        }

        private static void CheckCancelWhileStarting(Action<string, bool, string> check)
        {
            var page = new VerifyViewModel(NewMain(new SystemProfile(), new List<TweakDescriptor>()), () => new VerifyStoreState());
            using var asked = new ManualResetEventSlim();
            using var answer = new ManualResetEventSlim();
            page.Flow.StartWorker = _ =>
            {
                asked.Set();
                answer.Wait(5000);
                throw new Win32Exception(1223); // What Windows reports for No
            };
            var start = page.Flow.StartAsync();
            asked.Wait(5000);
            bool offered = page.IsTestActive && !page.CanStart;
            page.CancelCommand.Execute(null);
            bool retry = !page.IsTestActive && page.CanStart && page.StartCommand.CanExecute(null);
            bool silent = page.Warning == null;
            answer.Set();
            WaitFor(start);
            silent &= page.Warning == null;
            check("VerifyPage.CancelWhileStarting", offered && retry && silent, $"offered={offered} retry={retry} noWarning={silent}");

            WaitFor(page.Flow.StartAsync());
            bool told = page.Warning == Loc.Get("VerifyUacCanceledWarn") && page.CanStart;
            check("VerifyPage.UacCanceled", told, $"told={told}");
        }

        private static void CheckRestoreDuringTest(Action<string, bool, string> check)
        {
            var main = NewMain(new SystemProfile(), new List<TweakDescriptor>());
            var dialogs = (SilentDialogs)main.Dialogs;
            var flow = main.VerifyPage.Flow;
            using var answer = new ManualResetEventSlim();
            flow.StartWorker = _ =>
            {
                answer.Wait(5000);
                throw new Win32Exception(1223);
            };
            var start = flow.StartAsync();
            WaitFor(main.RestoreAllAsync(page: null));
            bool blocked = main.VerifyPage.IsTestActive && dialogs.ConfirmCount == 0 && dialogs.LastError == Loc.Get("VerifyTestInProgress");
            flow.Cancel();
            WaitFor(main.RestoreAllAsync(page: null)); // The question is answered with No, so nothing is restored
            bool asked = dialogs.ConfirmCount == 1;
            answer.Set();
            WaitFor(start);
            check("Pages.RestoreDuringTest", blocked && asked, $"blockedWithoutQuestion={blocked} askedAfterCancel={asked}");
        }

        private static void CheckTestFailure(Action<string, bool, string> check)
        {
            string? shown = null;
            foreach (string reason in new[] { "simulated start failure", "" })
            {
                var dialogs = new SilentDialogs();
                var page = new VerifyViewModel(new MainViewModel(dialogs), () => new VerifyStoreState());
                page.Flow.StartWorker = _ => throw new InvalidOperationException(reason);
                WaitFor(page.Flow.StartAsync());
                shown += $"[{dialogs.LastError}]";
            }
            string body = Loc.Get("VerifyFailedBody");
            check("VerifyPage.TestFailure", shown == $"[{body}\n\nsimulated start failure][{body}]", $"shown={shown?.Replace("\n", "|")}");
        }

        private static void WaitFor(Task task)
        {
            var frame = new DispatcherFrame(); // Blocking would keep the task from coming back to this thread
            task.ContinueWith(_ => frame.Continue = false);
            Dispatcher.PushFrame(frame);
        }

        private static void CheckReadFailure(Action<string, bool, string> check)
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

            bool first = Handled(main.RefreshStateAsync(), "CheckFailedBody") && main.CheckPage.Header == Loc.Get("CheckFailedTitle") &&
                new[] { main.WindowsPage, main.GpuPage }.All(p => p.IsEmptyPage && p.EmptyTitle == Loc.Get("CheckFailedTitle"));
            bool retried = Handled(main.RefreshStateAsync(), "CheckFailedBody") && reads == 2;
            // Nothing to apply, so no UAC prompt and no change; only the reading afterwards fails
            var page = main.WindowsPage;
            Task Apply(TweaksPageViewModel? on) => main.RunWorkerAsync(new WorkerRequest { Action = "apply" }, "StatusDoneOk", on);
            main.GpuPage.SetStatus(() => "old");
            bool applied = Handled(Apply(page), "RereadFailedBody") && reads == 3 && page.StatusText == Loc.Format("StatusDoneOk", 0);
            bool reasons = ShowDetail("CheckFailedBody", "RereadFailedBody", "WorkerErrorBody");
            bool otherCleared = main.GpuPage.StatusText == "";
            main.GpuPage.SetStatus(() => "old");
            bool bothCleared = Handled(Apply(null), "RereadFailedBody") && page.StatusText == "" && main.GpuPage.StatusText == "";

            var profile = new SystemProfile(); // A later check works
            profile.Checks.Add(new CheckItem { Id = "cpu" });
            main.Load(profile, new List<TweakDescriptor> { Tweak(WindowsTweaks.IdMouseSpeed, TweakControlKind.Slider, "10", "10") },
                new List<TweakDescriptor>(), new BackupSnapshot(), Array.Empty<TweakOperationLog>());
            bool recovered = page.HasItems && !page.IsEmptyPage;
            check("Pages.ReadFailure", first && retried && applied && reasons && recovered,
                $"firstCheck={first} retry={retried} afterApply={applied} reasonShown={reasons} recovered={recovered}");
            check("Pages.OldStatusCleared", otherCleared && bothCleared, $"otherPage={otherCleared} fromVerifyPage={bothCleared}");
        }
    }
}
