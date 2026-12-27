using System;
using System.Collections.Generic;
using System.Linq;
using Untweak.Backup;
using Untweak.Models;
using Untweak.Services;
using Untweak.Tweaks.Gpu;

namespace Untweak.ViewModels
{
    /// <summary>The part of --self-check that covers the pages. Uses made-up data: no window, no system change, no user file.</summary>
    internal static class ViewModelChecks
    {
        private sealed class SilentDialogs : IDialogService
        {
            public bool Confirm(string title, string body, string confirmText) => false;
            public void ShowError(string title, string message) { }
            public void ShowLog(IReadOnlyList<TweakOperationLog> logs) { }
            public void OpenUri(string uri) { }
        }

        public static void Run(Action<string, bool, string> check)
        {
            CheckTweaksPage(check);
            CheckSystemPage(check);
            CheckVerifyPage(check);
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

        private static void CheckSystemPage(Action<string, bool, string> check)
        {
            CheckItem Item(string id, CheckSeverity severity, string? action = null) =>
                new CheckItem { Id = id, TitleKey = "NavCheck", Severity = severity, ActionLabelKey = action };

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

            var empty = NewMain(new SystemProfile(), new List<TweakDescriptor>()).CheckPage;
            empty.Step(1);
            bool none = empty.PendingPage.Count == 0 && empty.Detail.Position == null && !empty.HasSeveralPending;
            check("CheckPage.OrderAndPaging", sorted && first == "1:123" && last == "4:4" && again == first && none,
                $"order={order} first={first} last={last} again={again} none={none}");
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
    }
}
