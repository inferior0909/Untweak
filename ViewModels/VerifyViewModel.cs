using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Untweak.Localization;
using Untweak.Models;
using Untweak.Services;
using Untweak.Verify;

namespace Untweak.ViewModels
{
    public enum VerifyStep
    {
        Before = 1,
        Apply = 2,
        After = 3,
        Result = 4
    }

    /// <summary>The before / apply / after steps and the comparison at the end. <see cref="Flow"/> runs the test itself.</summary>
    public sealed class VerifyViewModel : ObservableObject
    {
        private readonly Func<VerifyStoreState> _loadStore;
        private VerifyStep _captureStep = VerifyStep.Before;
        private TestPhase _shownPhase;
        private bool _stepChosenByUser;
        private string? _warningKey;
        private int _dirtyCount;
        private int _backupCount;

        public MainViewModel Main { get; }
        public VerifyFlowService Flow { get; } = new VerifyFlowService();
        public List<TileViewModel> Steps { get; }
        public VerifyStep CurrentStep { get; private set; } = VerifyStep.Before;

        public ICommand StartCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand SeeResultsCommand { get; }
        public ICommand TestAgainCommand { get; }
        public ICommand ApplyCommand { get; }
        public ICommand RestoreAllCommand { get; }
        public ICommand OpenWindowsPageCommand { get; }
        public ICommand OpenGpuPageCommand { get; }

        /// <param name="loadStore">Only for the self-check, which must not depend on saved results.</param>
        public VerifyViewModel(MainViewModel main, Func<VerifyStoreState>? loadStore = null)
        {
            Main = main;
            _loadStore = loadStore ?? VerifyStore.Load;
            Steps = new[] { VerifyStep.Before, VerifyStep.Apply, VerifyStep.After }
                .Select(step => new TileViewModel($"VerifyStep{(int)step}Label", (int)step, () => SelectStep(step))).ToList();

            // Not an AsyncRelayCommand: that would block a retry until the canceled start has returned. CanStart stops a second start.
            StartCommand = new RelayCommand(async () => await StartAsync());
            CancelCommand = new RelayCommand(Flow.Cancel);
            SeeResultsCommand = new RelayCommand(() => GoTo(VerifyStep.Result));
            TestAgainCommand = new RelayCommand(() =>
            {
                if (!main.Dialogs.Confirm(Loc.Get("BtnTestAgain"), Loc.Get("ConfirmTestAgainBody"), Loc.Get("BtnTestAgain"))) return;
                VerifyStore.ClearResults(main.ReportSaveError);
                GoTo(VerifyStep.Before);
            });
            ApplyCommand = new AsyncRelayCommand(main.ApplyAllAsync);
            RestoreAllCommand = new AsyncRelayCommand(() => main.RestoreAllAsync(page: null));
            OpenWindowsPageCommand = new RelayCommand(() => main.ActiveTab = AppTab.Windows);
            OpenGpuPageCommand = new RelayCommand(() => main.ActiveTab = AppTab.Gpu);

            Flow.Changed += OnFlowChanged;
            Flow.Completed += OnTestCompleted;
            Flow.Failed += error => main.Dialogs.ShowError(Loc.Get("VerifyFailedTitle"),
                string.IsNullOrWhiteSpace(error) ? Loc.Get("VerifyFailedBody") : $"{Loc.Get("VerifyFailedBody")}\n\n{error}");
            Flow.HotkeyBusy += () => Warn("VerifyHotkeyBusyWarn");
            Flow.UacCanceled += () => Warn("VerifyUacCanceledWarn");
        }

        public bool IsTestActive => Flow.Phase != TestPhase.Idle;
        public bool IsWaitingKey => Flow.Phase == TestPhase.WaitingKey;
        public bool IsRunning => Flow.Phase == TestPhase.Running;
        public bool CanStart => !IsTestActive && Main.IsIdle;
        public int SecondsRemaining => Flow.SecondsRemaining;
        public double ProgressRatio => 1 - (double)Flow.SecondsRemaining / PresentMonService.CaptureDurationSeconds;

        private bool IsBeforeStep => CurrentStep == VerifyStep.Before;
        public bool IsResultStep => CurrentStep == VerifyStep.Result;
        public bool HasResults => _loadStore().HasResults;
        private bool IsOutdated => _loadStore().AfterOutdated;
        public string SeeResultsText => Loc.Get(IsOutdated ? "BtnSeeOldResults" : "BtnSeeResults");
        // It asks for the After test only, which is not enough when the results cannot be compared
        public string? OutdatedNote => IsOutdated && !IsBeforeStep && !IsDataInsufficient ? Loc.Get("VerifyOutdated") : null;

        // --- Test card
        public string TestTitle => Loc.Get(IsBeforeStep ? "VerifyBeforeTitle" : "VerifyAfterTitle");
        public HelpContent MeasureHelp => DisplayText.ParagraphHelp("VerifyMeasureHelp");
        public string? Warning => !IsTestActive && _warningKey != null ? Loc.Get(_warningKey) : null;
        public bool ShowRestoreAll => IsBeforeStep && Main.BackupCount > 0;
        public bool ShowChangedWarning => ShowRestoreAll && Warning == null;
        public string ChangedWarningStart => Main.BackupCount == 1
            ? Loc.Get("VerifyChangedWarnPreOne") : Loc.Format("VerifyChangedWarnPre", Main.BackupCount);
        public string? RebootNote => VerifyStore.IsRebootStillPending(_loadStore()) ? Loc.Get("VerifyRebootFirst") : null;
        public string FirstLine => Loc.Get(IsBeforeStep ? "VerifyBeforeLine1" : "VerifyAfterLine1");

        // What the saved tests were run with. The After test shows the Before one too, as that is what it has to match.
        public string? BeforeRunNote => RunNote("VerifyStep1Label", _loadStore().Before);
        public string? AfterRunNote => IsBeforeStep ? null : RunNote("VerifyStep3Label", _loadStore().After);

        private static string? RunNote(string stepKey, VerifyRunMetrics? run) =>
            DisplayText.RunConditions(run) is { } conditions ? Loc.Format("VerifyRunFmt", Loc.Get(stepKey), conditions) : null;

        public string? SameDisplayNote => Main.Profile.HasSeveralDisplays ? Loc.Format("VerifySameDisplayFmt", Main.Profile.Displays.Count) : null;

        // --- Apply card
        public List<TweakItemViewModel> DirtyItems { get; private set; } = new List<TweakItemViewModel>();
        public bool HasDirtyItems => DirtyItems.Count > 0;
        public string ApplyTitle => !HasDirtyItems ? Loc.Get("VerifyNoChangesTitle")
            : DirtyItems.Count == 1 ? Loc.Get("VerifyApplyTitleOne") : Loc.Format("VerifyApplyTitle", DirtyItems.Count);
        public string ApplyText => Loc.Format("BtnApplyCount", DirtyItems.Count);

        // --- Result card
        public List<VerifyMetricRowViewModel> Metrics { get; private set; } = new List<VerifyMetricRowViewModel>();

        internal VerifyComparison? Comparison { get; set; } // Null on the other steps
        private bool IsDataInsufficient => Comparison?.OverallVerdict == VerifyVerdict.InsufficientData;

        private bool IsOtherGame => Comparison?.OverallVerdict == VerifyVerdict.ProcessMismatch;
        public bool ShowMetrics => Metrics.Count > 0;

        private string VerdictKey => Comparison?.OverallVerdict switch
        {
            VerifyVerdict.Better => "VerifyOverallBetter",
            VerifyVerdict.Worse => "VerifyOverallWorse",
            VerifyVerdict.Mixed => "VerifyOverallMixed",
            VerifyVerdict.ProcessMismatch => "VerifyOtherGame",
            VerifyVerdict.InsufficientData => "VerifyInsufficientData",
            _ => "VerifyOverallSame"
        };
        public string Verdict => Loc.Get(VerdictKey);

        /// <summary>What the verdict is based on, or what to do when there is none.</summary>
        public string VerdictText => IsOtherGame
            ? Loc.Format("VerifyOtherGameText", Comparison!.BeforeProcess ?? "—", Comparison.AfterProcess ?? "—") : Loc.Get(VerdictKey + "Text");

        /// <summary>The numbers are still shown, unlike those of two different games.</summary>
        public string? DisplayWarning => Comparison is { DisplayMismatch: true } c && !IsOtherGame
            ? Loc.Format("VerifyDisplayMismatch", c.BeforeDisplaySummary ?? "—", c.AfterDisplaySummary ?? "—") : null;

        public HelpContent? ResultHelp => Comparison == null ? null : new HelpContent
        {
            HeaderLine = IsDataInsufficient || IsOtherGame ? Verdict
                : Loc.Format("VerifyResultHelpLine1Fmt", HelpPhrase(Comparison.AvgFps), HelpPhrase(Comparison.OnePercentLow)),
            BodyLines = DisplayText.SplitParagraphs(Loc.Get("VerifyResultHelpBody"))
        };

        private static string HelpPhrase(VerifyMetricDiff diff) => diff.IsNoChange ? Loc.Get("VerifyHelpSame")
            : Loc.Format(diff.DeltaPercentRounded > 0 ? "VerifyDeltaUpFps" : "VerifyDeltaDownFps", Math.Abs(diff.DeltaPercentRounded));

        internal void OnShown()
        {
            if (IsTestActive || _warningKey != null) Refresh(); // The test may have ended while another page was open
            else GoToDefaultStep();
        }

        /// <summary>An apply or restore has finished. Returns true if that made the saved results outdated; the caller saves the mark.</summary>
        internal bool OnApplied(IReadOnlyCollection<TweakOperationLog> logs)
        {
            if (!logs.Any(l => l.Success)) return false;
            _warningKey = null; // It would keep OnShown from leading to the next step
            var store = _loadStore();
            if (!store.HasResults || store.AfterOutdated) return false;
            store.AfterOutdated = true;
            return true;
        }

        internal void OnCountsChanged()
        {
            int dirty = CountDirty();
            bool changed = dirty != _dirtyCount || Main.BackupCount != _backupCount;
            bool justApplied = CurrentStep == VerifyStep.Apply && dirty == 0 && _dirtyCount > 0 && Main.BackupCount > 0;
            _dirtyCount = dirty;
            _backupCount = Main.BackupCount;

            if (Main.ActiveTab != AppTab.Verify) return; // OnShown catches up
            if (changed && !IsTestActive && (!_stepChosenByUser || justApplied)) GoToDefaultStep();
            else Refresh();
        }

        private int CountDirty() => Main.AllItems.Count(i => i.IsDirty);

        private void GoToDefaultStep() => GoTo(DefaultStep(_loadStore()));

        internal VerifyStep DefaultStep(VerifyStoreState store) =>
            store.HasResults && !store.AfterOutdated ? VerifyStep.Result
            : store.Before == null ? VerifyStep.Before
            : IsApplyDone(store) ? VerifyStep.After
            : VerifyStep.Apply;

        // Outdated results mean something was changed, even if a restore has left no backups
        private bool IsApplyDone(VerifyStoreState store) => CountDirty() == 0 && (Main.BackupCount > 0 || store.AfterOutdated);

        private void GoTo(VerifyStep step)
        {
            _stepChosenByUser = false;
            _warningKey = null;
            CurrentStep = step;
            Refresh();
        }

        internal void SelectStep(VerifyStep step)
        {
            if (IsTestActive) return;
            bool needsBefore = step == VerifyStep.After && _loadStore().Before == null;
            _warningKey = needsBefore ? "VerifyBeforeRequired" : null;
            _stepChosenByUser = true;
            CurrentStep = needsBefore ? VerifyStep.Before : step;
            Refresh();
        }

        public override void Refresh()
        {
            var store = _loadStore();
            if (IsResultStep && !store.HasResults) CurrentStep = DefaultStep(store);
            DirtyItems = Main.AllItems.Where(i => i.IsDirty).ToList();

            bool[] done =
            {
                store.Before != null,
                (store.HasResults && !store.AfterOutdated) || (store.Before != null && IsApplyDone(store)),
                store.After != null && !store.AfterOutdated
            };
            for (int i = 0; i < Steps.Count; i++)
            {
                Steps[i].Title = Loc.Get(Steps[i].Key);
                Steps[i].IsDone = done[i];
                Steps[i].IsSelected = (int)CurrentStep == Steps[i].Number;
            }

            Comparison = IsResultStep ? PresentMonService.Compare(store.Before!, store.After!) : null;
            Metrics = Comparison is not { } c || IsOtherGame ? new List<VerifyMetricRowViewModel>() : new List<VerifyMetricRowViewModel>
            {
                new VerifyMetricRowViewModel("VerifyMetricAvgFps", c.AvgFps, isFps: true),
                new VerifyMetricRowViewModel("VerifyMetric1Low", c.OnePercentLow, isFps: true),
                new VerifyMetricRowViewModel("VerifyMetricP99", c.P99FrameTime, isFps: false),
                new VerifyMetricRowViewModel("VerifyMetricLatency", c.DisplayLatency, isFps: false),
                new VerifyMetricRowViewModel("VerifyMetricGpuTime", c.GpuFrameTime, isFps: false),
                new VerifyMetricRowViewModel("VerifyMetricCpuTime", c.CpuFrameTime, isFps: false)
            };
            base.Refresh();
        }

        private Task StartAsync()
        {
            if (!CanStart) return Task.CompletedTask;
            _warningKey = null;
            _captureStep = CurrentStep == VerifyStep.After ? VerifyStep.After : VerifyStep.Before;
            return Flow.StartAsync();
        }

        private void Warn(string key)
        {
            _warningKey = key;
            Refresh();
        }

        private void OnFlowChanged()
        {
            if (Flow.Phase != _shownPhase)
            {
                _shownPhase = Flow.Phase;
                Refresh();
                return;
            }
            OnPropertyChanged(nameof(SecondsRemaining));
            OnPropertyChanged(nameof(ProgressRatio));
        }

        internal void OnTestCompleted(VerifyRunMetrics? metrics)
        {
            if (metrics == null)
            {
                Warn("VerifyNoDataWarn");
                return;
            }

            var state = _loadStore();
            Record(state, _captureStep, metrics);

            // Saved before anything is drawn; a failure is only shown once the new step is on screen
            Exception? saveError = null;
            VerifyStore.Save(state, ex => saveError = ex);
            GoToDefaultStep();
            if (saveError != null) Main.ReportSaveError(saveError);
        }

        internal static void Record(VerifyStoreState store, VerifyStep step, VerifyRunMetrics metrics)
        {
            if (step == VerifyStep.Before)
            {
                store.Before = metrics;
                store.After = null;
            }
            else
            {
                store.After = metrics;
            }
            store.AfterOutdated = false;
        }
    }
}
