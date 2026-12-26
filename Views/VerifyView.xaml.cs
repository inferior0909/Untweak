using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Media;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Untweak.Localization;
using Untweak.Models;
using Untweak.SystemCheck;
using Untweak.Verify;

namespace Untweak.Views
{
    public enum VerifyStep
    {
        Before = 1,
        Apply = 2,
        After = 3,
        Result = 4
    }

    public enum TestPhase
    {
        Idle,
        Starting,
        WaitingKey,
        Running
    }

    public partial class VerifyView : UserControl
    {
        private const int HotkeyId = 0x5554;
        private const double ProgressBarWidth = 240.0;

        public event EventHandler<string>? NavigateToTab;
        public event EventHandler<Dictionary<string, string>>? ApplyAllDirtyRequested;
        public event EventHandler? RestoreAllRequested;

        private readonly (Button Tile, Border Badge, TextBlock Label)[] _stepTiles;
        private readonly uint _currentPid;
        private List<TweakDescriptor> _winTweaks = new List<TweakDescriptor>();
        private List<TweakDescriptor> _gpuTweaks = new List<TweakDescriptor>();
        private int _backupCount;
        private bool _isBusy;

        private VerifyStep _currentStep = VerifyStep.Before;
        private TestPhase _phase = TestPhase.Idle;
        private VerifyStep _activeCaptureStep = VerifyStep.Before;
        private bool _manualStepOverride;
        private bool _initialized;

        private string? _inlineWarningKey;

        private VerifySessionController? _session;
        private bool _hotkeyRegistered;
        private IntPtr _registeredHwnd = IntPtr.Zero;
        private DispatcherTimer? _countdownTimer;
        private int _secondsRemaining = PresentMonService.CaptureDurationSeconds;
        private TextBlock? _countdownNumberText;
        private Border? _progressFillBorder;

        public bool IsTestActive => _phase == TestPhase.WaitingKey || _phase == TestPhase.Running;

        public VerifyView()
        {
            InitializeComponent();
            _stepTiles = BuildStepTiles();
            _currentPid = (uint)Process.GetCurrentProcess().Id;
            RefreshLocalizedText();
        }

        private (Button Tile, Border Badge, TextBlock Label)[] BuildStepTiles()
        {
            var tiles = new (Button, Border, TextBlock)[3];
            for (int i = 0; i < 3; i++)
            {
                var step = (VerifyStep)(i + 1);
                var badge = new Border
                {
                    Width = 28,
                    Height = 28,
                    CornerRadius = new CornerRadius(14),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top
                };
                var label = UiHelpers.MakeText("", 20, null, FontWeights.Bold, h: HorizontalAlignment.Left, v: VerticalAlignment.Bottom);
                var inner = new Grid();
                inner.Children.Add(badge);
                inner.Children.Add(label);

                var btn = new Button
                {
                    Height = 104,
                    Padding = new Thickness(18, 16, 18, 16),
                    Content = inner
                };
                btn.SetResourceReference(StyleProperty, "TileCardButton");
                btn.Click += (_, __) => SelectStepManually(step);
                StepTilesGrid.Put(btn, i * 2);
                tiles[i] = (btn, badge, label);
            }
            return tiles;
        }

        private static Button MakeActionButton(
            string content,
            string styleKey,
            RoutedEventHandler onClick,
            double minWidth = 0,
            Thickness? margin = null,
            bool isEnabled = true)
        {
            var btn = new Button
            {
                Content = content,
                Height = 52,
                MinWidth = minWidth,
                Padding = new Thickness(28, 0, 28, 0),
                FontSize = 17,
                Margin = margin ?? new Thickness(0),
                IsEnabled = isEnabled
            };
            btn.SetResourceReference(StyleProperty, styleKey);
            btn.Click += onClick;
            return btn;
        }

        private Button MakeSeeResultsButton(bool isEnabled = true) =>
            MakeActionButton(
                Loc.Get("BtnSeeResults"),
                "SecondaryOnCardButton",
                (_, __) =>
                {
                    _manualStepOverride = false;
                    _inlineWarningKey = null;
                    _currentStep = VerifyStep.Result;
                    Render();
                },
                margin: new Thickness(8, 0, 0, 0),
                isEnabled: isEnabled);

        public void UpdateData(List<TweakDescriptor> winTweaks, List<TweakDescriptor> gpuTweaks, int backupCount, bool isBusy = false)
        {
            int prevDirty = GetDirtyTweaks().Count;
            int prevBackup = _backupCount;

            _winTweaks = winTweaks;
            _gpuTweaks = gpuTweaks;
            _backupCount = backupCount;
            _isBusy = isBusy;

            int newDirty = GetDirtyTweaks().Count;
            bool stateChanged = !_initialized || prevDirty != newDirty || prevBackup != backupCount;
            _initialized = true;

            if (stateChanged && !IsTestActive && _phase != TestPhase.Starting && !_manualStepOverride)
            {
                _currentStep = ComputeDefaultStep(VerifyStore.Load());
            }
            else if (stateChanged && !IsTestActive && _phase != TestPhase.Starting && _currentStep == VerifyStep.Apply && newDirty == 0 && backupCount > 0 && prevDirty > 0)
            {
                // Auto-advance from Apply to After right after applying changes
                _manualStepOverride = false;
                _currentStep = ComputeDefaultStep(VerifyStore.Load());
            }

            Render();
        }

        public void OnTabShown()
        {
            if (!IsTestActive && _phase != TestPhase.Starting)
            {
                _manualStepOverride = false;
                _inlineWarningKey = null;
                _currentStep = ComputeDefaultStep(VerifyStore.Load());
            }
            Render();
        }

        public void RefreshLocalizedText()
        {
            PageTitleText.Text = Loc.Get("VerifyTitle");
            string[] stepKeys = { "VerifyStep1Label", "VerifyStep2Label", "VerifyStep3Label" };
            for (int i = 0; i < _stepTiles.Length; i++)
                _stepTiles[i].Label.Text = Loc.Get(stepKeys[i]);
            Render();
        }

        public async void HandleHotkeyPressed()
        {
            if (_phase != TestPhase.WaitingKey || _session == null)
                return;

            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero)
                return;

            NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
            if (pid == 0 || pid == _currentPid)
                return;

            UnregisterHotkey();

            var session = _session;
            bool started = await Task.Run(() => session.SendTargetPid(pid)); // Waits up to 10 s for the worker
            if (!ReferenceEquals(_session, session)) return; // Canceled meanwhile
            if (!started)
            {
                string err = session.LastError;
                CleanupActiveSession();
                _phase = TestPhase.Idle;
                Render();
                ShowError(err);
                return;
            }

            _phase = TestPhase.Running;
            _secondsRemaining = PresentMonService.CaptureDurationSeconds;
            StartCountdownTimer();
            Render();
        }

        public void CancelActiveTest()
        {
            bool hadSession = _session != null || _phase != TestPhase.Idle;
            CleanupActiveSession();
            _phase = TestPhase.Idle;
            if (hadSession && IsLoaded)
                Render();
        }

        private void SelectStepManually(VerifyStep step)
        {
            if (IsTestActive || _phase == TestPhase.Starting)
                return;

            _inlineWarningKey = null;
            _manualStepOverride = true;
            _currentStep = step;
            Render();
        }

        private VerifyStep ComputeDefaultStep(VerifyStoreState store)
        {
            if (store.Before != null && store.After != null)
                return VerifyStep.Result;

            if (store.Before == null)
                return VerifyStep.Before;

            int dirtyCount = GetDirtyTweaks().Count;
            bool hasAnyBackupOrApplied = _backupCount > 0;

            if (dirtyCount > 0 || !hasAnyBackupOrApplied)
                return VerifyStep.Apply;

            return VerifyStep.After;
        }

        private List<TweakDescriptor> GetDirtyTweaks()
        {
            return _winTweaks.Concat(_gpuTweaks).Where(t => t.IsDirty).ToList();
        }

        private void Render()
        {
            UiHelpers.CloseActiveHelpPopup();

            var store = VerifyStore.Load();
            if (_currentStep == VerifyStep.Result && (store.Before == null || store.After == null))
                _currentStep = ComputeDefaultStep(store);
            int dirtyCount = GetDirtyTweaks().Count;

            bool beforeDone = store.Before != null;
            bool applyDone = (store.Before != null && store.After != null)
                             || (store.Before != null && dirtyCount == 0 && _backupCount > 0);
            bool afterDone = store.After != null;

            bool locked = IsTestActive || _phase == TestPhase.Starting;

            bool[] doneFlags = { beforeDone, applyDone, afterDone };
            for (int i = 0; i < _stepTiles.Length; i++)
            {
                var (tile, badge, label) = _stepTiles[i];
                ApplyStepTileStyle(tile, badge, label, (i + 1).ToString(), _currentStep == (VerifyStep)(i + 1), doneFlags[i], locked);
            }

            _countdownNumberText = null;
            _progressFillBorder = null;

            CardHost.Children.Clear();
            switch (_currentStep)
            {
                case VerifyStep.Before:
                    CardHost.Children.Add(BuildTestView(VerifyStep.Before, store));
                    break;
                case VerifyStep.Apply:
                    CardHost.Children.Add(BuildApplyView(store));
                    break;
                case VerifyStep.After:
                    CardHost.Children.Add(BuildTestView(VerifyStep.After, store));
                    break;
                case VerifyStep.Result:
                    CardHost.Children.Add(BuildResultView(store.Before!, store.After!));
                    break;
            }
        }

        private static void ApplyStepTileStyle(
            Button tile,
            Border badge,
            TextBlock label,
            string numberText,
            bool isSelected,
            bool isDone,
            bool navLocked)
        {
            tile.SetResourceReference(Control.BackgroundProperty, isSelected ? "inv" : "sheet");
            tile.SetResourceReference(Control.ForegroundProperty, isSelected ? "onInv" : "ink");
            tile.Cursor = navLocked ? Cursors.Arrow : Cursors.Hand;

            badge.SetResourceReference(Border.BackgroundProperty, isSelected ? "StepBadgeOnInvBg" : "well");
            var fgBrush = (Brush)Application.Current.FindResource(isSelected ? "onInv" : "ink");
            label.Foreground = fgBrush;

            if (isDone)
            {
                var check = UiHelpers.BuildCheckmarkIcon(fgBrush, 2.4);
                check.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                check.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                badge.Child = check;
            }
            else
            {
                badge.Child = UiHelpers.MakeText(numberText, 16, isSelected ? "onInv" : "ink", FontWeights.Bold,
                    h: HorizontalAlignment.Center, v: VerticalAlignment.Center);
            }
        }

        private UIElement BuildTestView(VerifyStep step, VerifyStoreState store)
        {
            bool isBefore = step == VerifyStep.Before;
            bool hasResults = store.Before != null && store.After != null;

            var grid = UiHelpers.MakeGrid("* Auto");

            var left = UiHelpers.MakeGrid("", "Auto Auto * Auto", new Thickness(40, 40, 24, 40));

            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(UiHelpers.MakeText(Loc.Get(isBefore ? "VerifyBeforeTitle" : "VerifyAfterTitle"), 30, "ink", FontWeights.Bold,
                lineHeight: 37.5, v: VerticalAlignment.Center));

            var helpBtn = UiHelpers.BuildHelpTrigger(
                () => UiHelpers.ParagraphHelp("VerifyMeasureHelp"),
                onPageBg: false,
                maxWidth: 420,
                leftAlignTargetProvider: () => left);
            helpBtn.Margin = new Thickness(12, 0, 0, 0);
            titleRow.Children.Add(helpBtn);

            left.Put(titleRow);

            var lines = new StackPanel { Margin = new Thickness(0, 22, 0, 0) };

            // Every second part is bold
            void AddLine(params string[] parts)
            {
                var tb = UiHelpers.MakeText("", 19, lineHeight: 42, wrap: true);
                for (int i = 0; i < parts.Length; i++)
                    tb.Inlines.Add(i % 2 == 0 ? (Inline)new Run(parts[i]) : new Bold(new Run(parts[i])));
                lines.Children.Add(tb);
            }

            if (_phase == TestPhase.Idle && !string.IsNullOrEmpty(_inlineWarningKey))
                AddLine(Loc.Get(_inlineWarningKey!));
            else if (isBefore && _backupCount > 0)
                AddLine(
                    _backupCount == 1 ? Loc.Get("VerifyChangedWarnPreOne") : Loc.Format("VerifyChangedWarnPre", _backupCount),
                    Loc.Get("VerifyChangedWarnBold"),
                    Loc.Get("VerifyChangedWarnPost"));
            else if (!isBefore && VerifyStore.IsRebootStillPending())
                AddLine(Loc.Get("VerifyRebootFirst"));

            AddLine(Loc.Get(isBefore ? "VerifyBeforeLine1" : "VerifyAfterLine1"));
            AddLine(
                Loc.Get("VerifyBeforeLine2Pre"),
                Loc.Get("VerifyBeforeLine2Bold1"),
                Loc.Get("VerifyBeforeLine2Mid"),
                Loc.Get("VerifyBeforeLine2Bold2"),
                Loc.Get("VerifyBeforeLine2Post"));
            AddLine(Loc.Get("VerifyLine3"));
            left.Put(lines, row: 1);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            if (_phase == TestPhase.WaitingKey || _phase == TestPhase.Running)
            {
                btnRow.Children.Add(MakeActionButton(
                    Loc.Get("BtnCancelTest"), "SecondaryOnCardButton",
                    (_, __) => CancelActiveTest(), minWidth: 180));
            }
            else
            {
                btnRow.Children.Add(MakeActionButton(
                    Loc.Get("BtnStartTest"), "PrimaryButton",
                    async (_, __) => await StartTestAsync(),
                    minWidth: 180, isEnabled: _phase == TestPhase.Idle && !_isBusy));

                if (isBefore && _backupCount > 0)
                {
                    btnRow.Children.Add(MakeActionButton(
                        Loc.Get("BtnRestoreAll"), "SecondaryOnCardButton",
                        (_, __) => RestoreAllRequested?.Invoke(this, EventArgs.Empty),
                        margin: new Thickness(8, 0, 0, 0), isEnabled: _phase == TestPhase.Idle && !_isBusy));
                }

                if (hasResults)
                    btnRow.Children.Add(MakeSeeResultsButton(isEnabled: _phase == TestPhase.Idle));
            }

            left.Put(btnRow, row: 3);

            grid.Put(left);

            var rightPanel = new Border
            {
                Width = 372,
                Margin = new Thickness(12),
                CornerRadius = new CornerRadius(12)
            };
            bool inverted = _phase == TestPhase.WaitingKey || _phase == TestPhase.Running;
            rightPanel.SetResourceReference(Border.BackgroundProperty, inverted ? "inv" : "well");

            var rightStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            if (_phase == TestPhase.Running)
            {
                var numRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                _countdownNumberText = UiHelpers.MakeText(_secondsRemaining.ToString(CultureInfo.InvariantCulture), 128, "onInv", FontWeights.Bold,
                    lineHeight: 128, v: VerticalAlignment.Bottom);
                Typography.SetNumeralAlignment(_countdownNumberText, FontNumeralAlignment.Tabular);

                numRow.Children.Add(_countdownNumberText);
                numRow.Children.Add(UiHelpers.MakeText(Loc.Get("VerifySecondsUnit"), 26, "onInv", margin: new Thickness(8, 0, 0, 14), v: VerticalAlignment.Bottom));
                rightStack.Children.Add(numRow);

                var track = new Border
                {
                    Width = ProgressBarWidth,
                    Height = 8,
                    CornerRadius = new CornerRadius(4),
                    Margin = new Thickness(0, 34, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    ClipToBounds = true
                };
                track.SetResourceReference(Border.BackgroundProperty, "ProgressTrackOnInv");

                _progressFillBorder = new Border
                {
                    Height = 8,
                    CornerRadius = new CornerRadius(4),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Width = ComputeProgressWidth()
                };
                _progressFillBorder.SetResourceReference(Border.BackgroundProperty, "onInv");
                track.Child = _progressFillBorder;
                rightStack.Children.Add(track);
            }
            else
            {
                bool waiting = _phase == TestPhase.WaitingKey;
                var keycapEdge = new Border
                {
                    Width = 176,
                    Height = 160,
                    CornerRadius = new CornerRadius(26),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                keycapEdge.SetResourceReference(Border.BackgroundProperty, waiting ? "KeycapWaitEdge" : "KeycapIdleEdge");

                var keycapFace = new Border
                {
                    Margin = new Thickness(0, 0, 0, 16),
                    CornerRadius = new CornerRadius(26)
                };
                keycapFace.SetResourceReference(Border.BackgroundProperty, waiting ? "KeycapWaitBg" : "sheet");

                keycapFace.Child = UiHelpers.MakeText("F11", 56, waiting ? "KeycapWaitFg" : "ink", FontWeights.Bold,
                    h: HorizontalAlignment.Center, v: VerticalAlignment.Center);
                keycapEdge.Child = keycapFace;
                rightStack.Children.Add(keycapEdge);

                if (waiting)
                    rightStack.Children.Add(UiHelpers.MakeText(Loc.Get("VerifyWaitHint"), 22, "onInv", FontWeights.SemiBold,
                        margin: new Thickness(0, 34, 0, 0), h: HorizontalAlignment.Center));
            }

            rightPanel.Child = rightStack;
            grid.Put(rightPanel, 1);

            return grid;
        }

        private UIElement BuildApplyView(VerifyStoreState store)
        {
            bool isZh = Loc.IsZh;
            var dirty = GetDirtyTweaks();
            bool hasResults = store.Before != null && store.After != null;

            var root = UiHelpers.MakeGrid("", dirty.Count == 0 ? "" : "Auto * Auto", new Thickness(40));

            if (dirty.Count == 0)
            {
                var stack = new StackPanel();
                stack.Children.Add(UiHelpers.MakeText(Loc.Get("VerifyNoChangesTitle"), 30, "ink", FontWeights.Bold, lineHeight: 37.5));

                var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 24, 0, 0) };
                btnRow.Children.Add(MakeActionButton(
                    Loc.Get("NavWindows"), "PrimaryButton",
                    (_, __) => NavigateToTab?.Invoke(this, "windows"), minWidth: 180));
                btnRow.Children.Add(MakeActionButton(
                    Loc.Get("NavGpu"), "PrimaryButton",
                    (_, __) => NavigateToTab?.Invoke(this, "gpu"),
                    minWidth: 180, margin: new Thickness(8, 0, 0, 0)));

                if (hasResults)
                    btnRow.Children.Add(MakeSeeResultsButton());

                stack.Children.Add(btnRow);
                root.Children.Add(stack);
                return root;
            }

            string titleText = (!isZh && dirty.Count == 1)
                ? Loc.Get("VerifyApplyTitleOne")
                : Loc.Format("VerifyApplyTitle", dirty.Count);

            root.Put(UiHelpers.MakeText(titleText, 30, "ink", FontWeights.Bold, lineHeight: 37.5));

            var scroll = new ScrollViewer
            {
                Margin = new Thickness(0, 24, 0, 24),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var listStack = new StackPanel();
            var muteBrush = (Brush)Application.Current.FindResource("mute");

            for (int i = 0; i < dirty.Count; i++)
            {
                var t = dirty[i];
                var rowBorder = new Border
                {
                    Height = 60,
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(20, 0, 20, 0),
                    Margin = i < dirty.Count - 1 ? new Thickness(0, 0, 0, 6) : new Thickness(0)
                };
                rowBorder.SetResourceReference(Border.BackgroundProperty, "well");

                var rowGrid = UiHelpers.MakeGrid("* Auto");

                var namePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                namePanel.Children.Add(UiHelpers.MakeText(Loc.Get(t.TitleKey), 17, "ink", FontWeights.SemiBold, ellipsis: true, v: VerticalAlignment.Center));

                if (t.RequiresReboot)
                {
                    var rebootPill = UiHelpers.MakePillTag(Loc.Get("TagReboot"), "TagRebootBg", "warn");
                    rebootPill.Margin = new Thickness(12, 0, 0, 0);
                    namePanel.Children.Add(rebootPill);
                }

                rowGrid.Put(namePanel);

                var diffPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
                var arrowEl = UiHelpers.BuildRightArrowLine(muteBrush);
                arrowEl.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 12, 0));
                diffPanel.Children.Add(UiHelpers.MakeText(UiHelpers.FormatTweakOptionLabel(t, t.CurrentValue), 17, "mute", v: VerticalAlignment.Center));
                diffPanel.Children.Add(arrowEl);
                diffPanel.Children.Add(UiHelpers.MakeText(UiHelpers.FormatTweakOptionLabel(t, t.SelectedValue), 17, "ink", FontWeights.Bold, v: VerticalAlignment.Center));
                rowGrid.Put(diffPanel, 1);

                rowBorder.Child = rowGrid;
                listStack.Children.Add(rowBorder);
            }

            scroll.Content = listStack;
            root.Put(scroll, row: 1);

            var actionRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            actionRow.Children.Add(MakeActionButton(
                Loc.Format("BtnApplyCount", dirty.Count), "ApplyButton",
                (_, __) =>
                {
                    var payload = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var t in GetDirtyTweaks())
                        payload[t.Id] = t.SelectedValue;
                    if (payload.Count > 0)
                        ApplyAllDirtyRequested?.Invoke(this, payload);
                },
                isEnabled: !_isBusy));

            actionRow.Children.Add(MakeActionButton(
                Loc.Get("BtnContinueChanging"), "SecondaryOnCardButton",
                (_, __) => NavigateToTab?.Invoke(this, "windows"),
                margin: new Thickness(8, 0, 0, 0)));

            if (hasResults)
                actionRow.Children.Add(MakeSeeResultsButton());

            root.Put(actionRow, row: 2);

            return root;
        }

        private UIElement BuildResultView(VerifyRunMetrics before, VerifyRunMetrics after)
        {
            bool isZh = Loc.IsZh;
            var cmp = PresentMonService.Compare(before, after);

            var root = UiHelpers.MakeGrid("", "Auto *", new Thickness(40, 32, 40, 40));

            var headerGrid = UiHelpers.MakeGrid("* Auto");

            var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            int overallAbs = Math.Abs(cmp.OverallDeltaRounded);
            string verdictText = cmp.OverallVerdict switch
            {
                VerifyVerdict.Better => Loc.Format("VerifyOverallBetter", overallAbs),
                VerifyVerdict.Worse => Loc.Format("VerifyOverallWorse", overallAbs),
                _ => Loc.Get("VerifyOverallSame")
            };

            titleStack.Children.Add(UiHelpers.MakeText(verdictText, 36, "ink", FontWeights.Bold, lineHeight: 45, v: VerticalAlignment.Center));

            var helpBtn = UiHelpers.BuildHelpTrigger(
                () =>
                {
                    string avgPhrase = FormatFpsHelpPhrase(cmp.AvgFps, isZh);
                    string lowPhrase = FormatFpsHelpPhrase(cmp.OnePercentLow, isZh);
                    return new HelpContent
                    {
                        IsHeaderBold = false,
                        HeaderLine = Loc.Format("VerifyResultHelpLine1Fmt", avgPhrase, lowPhrase),
                        BodyLines = UiHelpers.SplitParagraphs(Loc.Get("VerifyResultHelpBody"))
                    };
                },
                onPageBg: false,
                maxWidth: isZh ? 420 : 460,
                leftAlignTargetProvider: () => headerGrid);
            helpBtn.Margin = new Thickness(12, 0, 0, 0);
            titleStack.Children.Add(helpBtn);

            headerGrid.Put(titleStack);

            var testAgainBtn = MakeActionButton(
                Loc.Get("BtnTestAgain"), "SecondaryOnCardButton",
                (_, __) =>
                {
                    VerifyStore.ClearResults();
                    _inlineWarningKey = null;
                    _manualStepOverride = false;
                    _currentStep = VerifyStep.Before;
                    Render();
                });
            headerGrid.Put(testAgainBtn, 1);

            root.Put(headerGrid);

            var table = UiHelpers.MakeGrid("124 16 * 16 96 16 96 16 116", "34", new Thickness(0, 14, 0, 12));
            for (int r = 0; r < 6; r++)
                table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MaxHeight = 52 });

            table.Put(BuildLegendCell(Loc.Get("VerifyStep1Label"), "ResultBeforeBar"), 4);
            table.Put(BuildLegendCell(Loc.Get("VerifyStep3Label"), "inv"), 6);

            var rows = new (string Label, VerifyMetricDiff Diff, bool IsFps)[]
            {
                (Loc.Get("VerifyMetricAvgFps"), cmp.AvgFps, true),
                (Loc.Get("VerifyMetric1Low"), cmp.OnePercentLow, true),
                (Loc.Get("VerifyMetricP99"), cmp.P99FrameTime, false),
                (Loc.Get("VerifyMetricLatency"), cmp.DisplayLatency, false),
                (Loc.Get("VerifyMetricGpuTime"), cmp.GpuFrameTime, false),
                (Loc.Get("VerifyMetricCpuTime"), cmp.CpuFrameTime, false)
            };

            string FormatMetricValue(double val, bool available, bool isFps) =>
                !available ? "—"
                : (isFps ? Math.Round(val, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)
                         : Loc.Format("VerifyMsUnit", val.ToString("0.0", CultureInfo.InvariantCulture)));

            for (int i = 0; i < rows.Length; i++)
            {
                int rowIdx = i + 1;
                var (label, diff, isFps) = rows[i];

                table.Put(UiHelpers.MakeText(label, 17, "ink", FontWeights.SemiBold, v: VerticalAlignment.Center), 0, rowIdx);

                // Dual horizontal bars (top=Before, bottom=After)
                var barStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                if (diff.Available && (diff.Before > 0 || diff.After > 0))
                {
                    double maxVal = Math.Max(diff.Before, diff.After);
                    double bRatio = maxVal > 0 ? Math.Max(0, Math.Min(1, diff.Before / maxVal)) : 0;
                    double aRatio = maxVal > 0 ? Math.Max(0, Math.Min(1, diff.After / maxVal)) : 0;

                    barStack.Children.Add(BuildProportionalBar(bRatio, "ResultBeforeBar", new Thickness(0, 0, 0, 2)));
                    barStack.Children.Add(BuildProportionalBar(aRatio, "inv", new Thickness(0)));
                }
                table.Put(barStack, 2, rowIdx);

                var beforeTb = UiHelpers.MakeText(FormatMetricValue(diff.Before, diff.Available, isFps), 17, "mute",
                    h: HorizontalAlignment.Right, v: VerticalAlignment.Center);
                Typography.SetNumeralAlignment(beforeTb, FontNumeralAlignment.Tabular);
                table.Put(beforeTb, 4, rowIdx);

                var afterTb = UiHelpers.MakeText(FormatMetricValue(diff.After, diff.Available, isFps), 17, "ink", FontWeights.Bold,
                    h: HorizontalAlignment.Right, v: VerticalAlignment.Center);
                Typography.SetNumeralAlignment(afterTb, FontNumeralAlignment.Tabular);
                table.Put(afterTb, 6, rowIdx);

                bool changed = diff.Available && !diff.IsNoChange;
                string deltaText = !diff.Available ? "—" : Loc.Get("VerifyDeltaSame");
                if (changed)
                {
                    string deltaKey = diff.HigherIsBetter
                        ? (diff.DeltaPercentRounded > 0 ? "VerifyDeltaUpFps" : "VerifyDeltaDownFps")
                        : (diff.DeltaPercentRounded > 0 ? "VerifyDeltaUpMs" : "VerifyDeltaDownMs");
                    deltaText = Loc.Format(deltaKey, Math.Abs(diff.DeltaPercentRounded));
                }
                table.Put(UiHelpers.MakeText(deltaText, 17, !changed ? "mute" : diff.IsWorse ? "bad" : "ink", changed ? FontWeights.Bold : FontWeights.Normal,
                    h: HorizontalAlignment.Right, v: VerticalAlignment.Center), 8, rowIdx);
            }

            root.Put(table, row: 1);

            return root;
        }

        private static StackPanel BuildLegendCell(string text, string swatchKey)
        {
            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            var swatch = new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            swatch.SetResourceReference(Border.BackgroundProperty, swatchKey);
            panel.Children.Add(swatch);
            panel.Children.Add(UiHelpers.MakeText(text, 16, "mute", v: VerticalAlignment.Center));
            return panel;
        }

        private static Grid BuildProportionalBar(double ratio, string fillKey, Thickness margin)
        {
            var g = new Grid { Height = 8, Margin = margin };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 1.0 - ratio), GridUnitType.Star) });

            var fill = new Border
            {
                Height = 8,
                CornerRadius = new CornerRadius(0, 4, 4, 0)
            };
            fill.SetResourceReference(Border.BackgroundProperty, fillKey);
            g.Put(fill);
            return g;
        }

        private async Task StartTestAsync()
        {
            if (_phase != TestPhase.Idle)
                return;

            _inlineWarningKey = null;
            _activeCaptureStep = _currentStep == VerifyStep.After ? VerifyStep.After : VerifyStep.Before;
            _phase = TestPhase.Starting;
            Render();

            var session = new VerifySessionController();
            session.Completed += metrics => OnSessionCompleted(session, metrics);
            session.Faulted += error => OnSessionFaulted(session, error);
            _session = session;

            StartWaitResult result = await session.StartAndWaitReadyAsync();

            if (!ReferenceEquals(_session, session))
                return;

            if (result == StartWaitResult.UacCanceled)
            {
                CleanupActiveSession();
                _phase = TestPhase.Idle;
                Render();
                return;
            }

            if (result == StartWaitResult.Failed)
            {
                string err = session.LastError;
                CleanupActiveSession();
                _phase = TestPhase.Idle;
                Render();
                ShowError(err);
                return;
            }

            if (!TryRegisterHotkey())
            {
                CleanupActiveSession();
                _phase = TestPhase.Idle;
                _inlineWarningKey = "VerifyHotkeyBusyWarn";
                Render();
                return;
            }

            _phase = TestPhase.WaitingKey;
            Render();
        }

        private void OnSessionCompleted(VerifySessionController session, VerifyRunMetrics? metrics)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(_session, session))
                    return;

                CleanupActiveSession();
                _phase = TestPhase.Idle;

                if (metrics == null)
                {
                    _inlineWarningKey = "VerifyNoDataWarn";
                    Render();
                    return;
                }

                var state = VerifyStore.Load();
                if (_activeCaptureStep == VerifyStep.Before)
                {
                    state.Before = metrics;
                    state.After = null;
                }
                else
                    state.After = metrics;
                VerifyStore.Save(state);

                try { SystemSounds.Asterisk.Play(); } catch { }

                _inlineWarningKey = null;
                _manualStepOverride = false;
                _currentStep = _activeCaptureStep == VerifyStep.After && state.Before != null
                    ? VerifyStep.Result
                    : ComputeDefaultStep(state);
                Render();
            }));
        }

        private void OnSessionFaulted(VerifySessionController session, string error)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(_session, session))
                    return;

                CleanupActiveSession();
                _phase = TestPhase.Idle;
                Render();
                ShowError(error);
            }));
        }

        private bool TryRegisterHotkey()
        {
            UnregisterHotkey();
            var win = Window.GetWindow(this);
            if (win == null)
                return false;

            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            if (hwnd == IntPtr.Zero)
                return false;

            if (!NativeMethods.RegisterHotKey(hwnd, HotkeyId, NativeMethods.MOD_NOREPEAT, NativeMethods.VK_F11))
                return false;

            _registeredHwnd = hwnd;
            _hotkeyRegistered = true;
            return true;
        }

        private void UnregisterHotkey()
        {
            if (_hotkeyRegistered && _registeredHwnd != IntPtr.Zero)
            {
                try { NativeMethods.UnregisterHotKey(_registeredHwnd, HotkeyId); } catch { }
            }
            _hotkeyRegistered = false;
            _registeredHwnd = IntPtr.Zero;
        }

        private void StartCountdownTimer()
        {
            StopCountdownTimer();
            _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _countdownTimer.Tick += (_, __) =>
            {
                if (_secondsRemaining > 0)
                {
                    _secondsRemaining--;
                    if (_countdownNumberText != null)
                        _countdownNumberText.Text = _secondsRemaining.ToString(CultureInfo.InvariantCulture);
                    if (_progressFillBorder != null)
                        _progressFillBorder.Width = ComputeProgressWidth();
                }
                else
                {
                    StopCountdownTimer();
                }
            };
            _countdownTimer.Start();
        }

        private void StopCountdownTimer()
        {
            if (_countdownTimer != null)
            {
                _countdownTimer.Stop();
                _countdownTimer = null;
            }
        }

        private double ComputeProgressWidth()
        {
            int elapsed = Math.Max(0, Math.Min(PresentMonService.CaptureDurationSeconds, PresentMonService.CaptureDurationSeconds - _secondsRemaining));
            return ProgressBarWidth * elapsed / PresentMonService.CaptureDurationSeconds;
        }

        private void CleanupActiveSession()
        {
            StopCountdownTimer();
            UnregisterHotkey();

            var session = _session;
            _session = null;
            if (session != null)
            {
                try { session.Dispose(); } catch { }
            }
        }

        private void ShowError(string message)
        {
            bool isZh = Loc.IsZh;
            string title = isZh ? "测试未能完成" : "Test Failed";
            string body = string.IsNullOrWhiteSpace(message)
                ? (isZh ? "启动测试时出错，请重试。" : "An error occurred while running the test.")
                : message;
            UiHelpers.ShowErrorDialog(Window.GetWindow(this), title, body);
        }

        private static string FormatFpsHelpPhrase(VerifyMetricDiff diff, bool isZh)
        {
            if (diff.IsNoChange)
                return isZh ? "基本没变" : "no change";

            int absPct = Math.Abs(diff.DeltaPercentRounded);
            if (isZh)
                return diff.DeltaPercentRounded > 0 ? $"提升 {absPct}%" : $"下降 {absPct}%";
            return diff.DeltaPercentRounded > 0 ? $"{absPct}% higher" : $"{absPct}% lower";
        }
    }
}
