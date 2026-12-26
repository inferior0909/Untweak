using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Untweak.Localization;
using Untweak.Models;
using Untweak.Tweaks.Gpu;

namespace Untweak.Views
{
    public enum TweaksPageMode
    {
        Windows,
        Gpu
    }

    public partial class TweaksPageView : UserControl
    {
        private sealed class RowVisualRefs
        {
            public Button RowButton { get; set; } = null!;
            public TextBlock ValueText { get; set; } = null!;
            public Border DirtyDot { get; set; } = null!;
        }

        private List<TweakDescriptor> _tweaks = new List<TweakDescriptor>();
        private SystemProfile _profile = new SystemProfile();
        private int _totalBackupCount;
        private bool _isBusy;
        private string? _selectedTweakId;
        private string _statusMessage = string.Empty;
        private bool _fpsCustomMode;

        private readonly Dictionary<string, RowVisualRefs> _rowRefs =
            new Dictionary<string, RowVisualRefs>(StringComparer.OrdinalIgnoreCase);

        public TweaksPageMode Mode { get; set; }

        public event EventHandler? SelectionOrEditChanged;
        public event EventHandler<Dictionary<string, string>>? ApplyRequested;
        public event EventHandler<string>? RestoreOneRequested;
        public event EventHandler? RestoreAllRequested;
        public event EventHandler? ViewLogRequested;

        public TweaksPageView()
        {
            InitializeComponent();
            DndHelpHost.Content = UiHelpers.BuildHelpTrigger(
                () => UiHelpers.ParagraphHelp(Mode == TweaksPageMode.Windows ? "TipDndGuide" : "TipNvidiaAppGuide"),
                onPageBg: true,
                maxWidth: 360,
                leftAlignTargetProvider: () => ListHeaderGrid);
            Loaded += (_, __) => RenderAll();
        }

        public void UpdateData(List<TweakDescriptor> tweaks, SystemProfile profile, int totalBackupCount, bool isBusy = false)
        {
            _tweaks = tweaks;
            _profile = profile;
            _totalBackupCount = totalBackupCount;
            _isBusy = isBusy;

            if (Mode == TweaksPageMode.Gpu && _tweaks.Count > 0)
                GpuTweaks.UpdateDynamicRecommendations(_tweaks, _profile);

            if (_tweaks.Count == 0)
            {
                _selectedTweakId = null;
            }
            else if (string.IsNullOrEmpty(_selectedTweakId) ||
                     !_tweaks.Any(t => string.Equals(t.Id, _selectedTweakId, StringComparison.OrdinalIgnoreCase)))
            {
                _selectedTweakId = _tweaks[0].Id;
                _fpsCustomMode = false;
            }

            RenderAll();
        }

        public void SelectTweak(string tweakId)
        {
            var match = _tweaks.FirstOrDefault(t => string.Equals(t.Id, tweakId, StringComparison.OrdinalIgnoreCase));
            if (match == null) return;

            bool changed = !string.Equals(_selectedTweakId, match.Id, StringComparison.OrdinalIgnoreCase);
            _selectedTweakId = match.Id;
            if (changed) _fpsCustomMode = false;

            RenderList();
            RenderDetail();

            if (_rowRefs.TryGetValue(match.Id, out var refs))
            {
                Dispatcher.BeginInvoke(new Action(() => refs.RowButton.BringIntoView()));
            }
        }

        public void SetStatusMessage(string message)
        {
            _statusMessage = message;
            RenderStatusText();
        }

        public void SetBusy(bool busy)
        {
            _isBusy = busy;
            RenderAll();
        }

        public void RefreshLocalizedText()
        {
            RenderAll();
        }

        public void DiscardChanges()
        {
            foreach (var t in _tweaks)
            {
                if (!t.IsLocked)
                    t.SelectedValue = t.CurrentValue;
            }
            _fpsCustomMode = false;
            if (Mode == TweaksPageMode.Gpu && _tweaks.Count > 0)
                GpuTweaks.UpdateDynamicRecommendations(_tweaks, _profile);

            _statusMessage = string.Empty;
            RenderAll();
            SelectionOrEditChanged?.Invoke(this, EventArgs.Empty);
        }

        public void ApplyRecommendedPreset()
        {
            TweakDescriptor? vrr = null;
            if (Mode == TweaksPageMode.Gpu)
            {
                vrr = _tweaks.FirstOrDefault(t =>
                    string.Equals(t.Id, GpuTweaks.IdNvGsync, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(t.Id, GpuTweaks.IdAmdFreeSync, StringComparison.OrdinalIgnoreCase));
                if (vrr != null && !vrr.IsLocked && !string.IsNullOrEmpty(vrr.RecommendedValue))
                    vrr.SelectedValue = vrr.RecommendedValue;

                if (_tweaks.Count > 0)
                    GpuTweaks.UpdateDynamicRecommendations(_tweaks, _profile);
            }

            foreach (var t in _tweaks)
            {
                if (t == vrr || t.IsLocked || string.IsNullOrEmpty(t.RecommendedValue)) continue;
                t.SelectedValue = t.RecommendedValue;
            }

            _fpsCustomMode = false;
            _statusMessage = string.Empty;
            RenderAll();
            SelectionOrEditChanged?.Invoke(this, EventArgs.Empty);
        }

        private void RenderAll()
        {
            bool isEmptyGpu = Mode == TweaksPageMode.Gpu && _tweaks.Count == 0;
            EmptyGpuCard.Visibility = isEmptyGpu ? Visibility.Visible : Visibility.Collapsed;
            MainSplitGrid.Visibility = isEmptyGpu ? Visibility.Collapsed : Visibility.Visible;

            if (isEmptyGpu)
            {
                EmptyGpuTitleText.Text = Loc.Get("GpuNoDiscreteTitle");
                EmptyGpuDescText.Text = Loc.Get("GpuNoDiscreteDesc");
            }

            PageTitleText.Text = Loc.Get(Mode == TweaksPageMode.Windows ? "NavWindows" : "NavGpu");
            bool showNvidiaAppHeader = Mode == TweaksPageMode.Gpu && _profile.GpuVendor == GpuVendor.Nvidia && _tweaks.Count > 0;
            DndHeaderPanel.Visibility = (Mode == TweaksPageMode.Windows || showNvidiaAppHeader) ? Visibility.Visible : Visibility.Collapsed;
            BtnOpenDnd.Content = Mode == TweaksPageMode.Windows
                ? Loc.Get("BtnOpenDnd")
                : Loc.Get(GpuTweaks.FindNvidiaAppExePath() != null ? "BtnOpenNvidiaApp" : "BtnDownloadNvidiaApp");
            BtnOpenDnd.IsEnabled = !_isBusy;
            if (DndHelpHost.Content is Button dndHelpBtn)
                dndHelpBtn.IsEnabled = !_isBusy;

            if (!isEmptyGpu)
            {
                RenderList();
                RenderDetail();
            }

            UpdateBottomBar();
        }

        private void RenderList()
        {
            ListGroupsHost.Children.Clear();
            _rowRefs.Clear();

            if (_tweaks.Count == 0) return;

            double rowHeight = _tweaks[0].Scope switch
            {
                TweakScope.Nvidia => 39,
                TweakScope.Amd => 56,
                _ => 34
            };

            foreach (var group in _tweaks.GroupBy(t => t.GroupKey))
            {
                var groupPanel = new StackPanel
                {
                    Margin = new Thickness(0, ListGroupsHost.Children.Count > 0 ? 10 : 0, 0, 0)
                };
                AutomationProperties.SetName(groupPanel, Loc.Get(group.Key));

                foreach (var t in group)
                    groupPanel.Children.Add(BuildListRow(t, rowHeight));

                ListGroupsHost.Children.Add(groupPanel);
            }
        }

        private Button BuildListRow(TweakDescriptor t, double rowHeight)
        {
            bool isSelected = string.Equals(t.Id, _selectedTweakId, StringComparison.OrdinalIgnoreCase);

            var btn = new Button
            {
                Height = rowHeight,
                Padding = new Thickness(12, 0, 12, 0),
                IsEnabled = !_isBusy
            };
            btn.SetResourceReference(StyleProperty, "ListRowButton");
            if (isSelected)
                btn.SetResourceReference(Control.BackgroundProperty, "sheet");
            else
                btn.Background = Brushes.Transparent;

            var grid = UiHelpers.MakeGrid("* Auto");
            grid.Put(UiHelpers.MakeText(Loc.Get(t.TitleKey), 15, "ink", isSelected ? FontWeights.Bold : FontWeights.Normal,
                ellipsis: true, v: VerticalAlignment.Center));

            var right = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };

            var valTb = UiHelpers.MakeText("", 15, null, v: VerticalAlignment.Center);

            var dirtyDot = new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(5),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            dirtyDot.SetResourceReference(Border.BackgroundProperty, "hot");

            right.Children.Add(valTb);
            right.Children.Add(dirtyDot);
            grid.Put(right, 1);

            btn.Content = grid;

            var refs = new RowVisualRefs
            {
                RowButton = btn,
                ValueText = valTb,
                DirtyDot = dirtyDot
            };
            _rowRefs[t.Id] = refs;
            ApplyRowValueVisual(t, refs);

            string id = t.Id;
            btn.Click += (_, __) =>
            {
                if (_isBusy) return;
                if (string.Equals(_selectedTweakId, id, StringComparison.OrdinalIgnoreCase)) return;
                _selectedTweakId = id;
                _fpsCustomMode = false;
                RenderList();
                RenderDetail();
            };

            return btn;
        }

        private void ApplyRowValueVisual(TweakDescriptor t, RowVisualRefs refs)
        {
            refs.ValueText.Text = UiHelpers.FormatTweakListValue(t);
            bool highlight = !t.IsLocked && (t.IsDirty ||
                (!string.IsNullOrEmpty(t.RecommendedValue) &&
                 !string.Equals(t.SelectedValue, t.RecommendedValue, StringComparison.OrdinalIgnoreCase)));

            refs.ValueText.SetResourceReference(TextBlock.ForegroundProperty, highlight ? "warn" : "mute");
            refs.ValueText.FontWeight = highlight ? FontWeights.SemiBold : FontWeights.Normal;
            refs.DirtyDot.Visibility = t.IsDirty ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateListRowVisual(TweakDescriptor t)
        {
            if (_rowRefs.TryGetValue(t.Id, out var refs))
                ApplyRowValueVisual(t, refs);
        }

        private TweakDescriptor? GetSelectedTweak()
        {
            if (_tweaks.Count == 0) return null;
            var t = _tweaks.FirstOrDefault(x => string.Equals(x.Id, _selectedTweakId, StringComparison.OrdinalIgnoreCase));
            return t ?? _tweaks[0];
        }

        private void RenderDetail()
        {
            var t = GetSelectedTweak();
            if (t == null)
            {
                DetailCard.Visibility = Visibility.Collapsed;
                return;
            }
            DetailCard.Visibility = Visibility.Visible;

            DetailTitleText.Text = Loc.Get(t.TitleKey);
            var helpBtn = UiHelpers.BuildHelpTrigger(
                () => UiHelpers.FormatTweakHelp(t),
                onPageBg: false,
                maxWidth: 404,
                leftAlignTargetProvider: () => DetailCardInner);
            helpBtn.IsEnabled = !_isBusy;
            DetailHelpHost.Content = helpBtn;

            DetailHeaderRightPanel.Children.Clear();
            if (t.RequiresReboot)
            {
                DetailHeaderRightPanel.Children.Add(UiHelpers.MakePillTag(Loc.Get("TagReboot"), "TagRebootBg", "warn"));
            }
            if (t.IsLocked)
            {
                var lockTag = UiHelpers.MakePillTag(Loc.Get("TagLocked"), "TagRebootBg", "warn");
                if (DetailHeaderRightPanel.Children.Count > 0)
                    lockTag.Margin = new Thickness(8, 0, 0, 0);
                DetailHeaderRightPanel.Children.Add(lockTag);
            }
            if (t.HasBackup)
            {
                var restoreBtn = new Button
                {
                    Content = Loc.Get("BtnRestoreOne"),
                    Height = 44,
                    Padding = new Thickness(18, 0, 18, 0),
                    IsEnabled = !_isBusy
                };
                restoreBtn.SetResourceReference(StyleProperty, "CompactSecondaryOnCardButton");
                if (DetailHeaderRightPanel.Children.Count > 0)
                    restoreBtn.Margin = new Thickness(8, 0, 0, 0);
                string tweakId = t.Id;
                restoreBtn.Click += (_, __) =>
                {
                    if (!_isBusy) RestoreOneRequested?.Invoke(this, tweakId);
                };
                DetailHeaderRightPanel.Children.Add(restoreBtn);
            }
            DetailHeaderRightPanel.Visibility = DetailHeaderRightPanel.Children.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;

            UIElement body = t.ControlKind switch
            {
                TweakControlKind.Slider => BuildSliderBody(t),
                TweakControlKind.Toggle => BuildTwoColumnOptions(t, new List<SelectOption>
                {
                    new SelectOption("true", "OptOn"),
                    new SelectOption("false", "OptOffShort")
                }),
                TweakControlKind.FpsCap => BuildFpsCapBody(t),
                _ => t.Options.Count == 2
                    ? BuildTwoColumnOptions(t, t.Options)
                    : BuildVerticalOptions(t, t.Options)
            };

            if (t.IsLocked || _isBusy)
            {
                // Styled controls (OptionTileButton, MouseSpeedSlider, CustomFpsTextBox) already apply 0.45 opacity when disabled
                body = new Border
                {
                    IsEnabled = false,
                    Child = body
                };
            }

            DetailOptionsHost.Content = body;
        }

        private UIElement BuildSliderBody(TweakDescriptor t)
        {
            var outer = UiHelpers.MakeGrid("Auto * Auto");
            outer.Put(UiHelpers.MakeText(Loc.Get("SliderSlow"), 17, margin: new Thickness(0, 2, 16, 0), v: VerticalAlignment.Top));
            outer.Put(UiHelpers.MakeText(Loc.Get("SliderFast"), 17, margin: new Thickness(16, 2, 0, 0), v: VerticalAlignment.Top), 2);

            var mid = new StackPanel();
            int curSpeed = int.TryParse(t.SelectedValue, out int parsed) ? parsed : 10;

            var slider = new Slider
            {
                Minimum = 0,
                Maximum = UiHelpers.ClassicMouseSpeedNotches.Length - 1,
                IsSnapToTickEnabled = true,
                TickFrequency = 1,
                Value = UiHelpers.SpeedToNotchIndex(curSpeed)
            };
            slider.SetResourceReference(StyleProperty, "MouseSpeedSlider");

            slider.ValueChanged += (_, e) =>
            {
                if (t.IsLocked || _isBusy) return;
                int idx = Math.Max(0, Math.Min(UiHelpers.ClassicMouseSpeedNotches.Length - 1, (int)Math.Round(e.NewValue)));
                string nextVal = UiHelpers.ClassicMouseSpeedNotches[idx].ToString();
                if (string.Equals(t.SelectedValue, nextVal, StringComparison.OrdinalIgnoreCase)) return;

                t.SelectedValue = nextVal;
                _statusMessage = string.Empty;
                UpdateListRowVisual(t);
                UpdateBottomBar();
                SelectionOrEditChanged?.Invoke(this, EventArgs.Empty);
            };
            mid.Children.Add(slider);

            // 10 equal columns give 11 exact grid lines aligned to thumb centers (Margin 8 matches Thumb Width/2)
            var tickGrid = new Grid
            {
                Height = 8,
                Margin = new Thickness(8, 5, 8, 0)
            };
            for (int c = 0; c < 10; c++)
                tickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            for (int i = 0; i <= 10; i++)
            {
                var tick = new Border
                {
                    Width = 2,
                    Height = 8,
                    HorizontalAlignment = i == 10 ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                    Margin = i == 10 ? new Thickness(0, 0, -1, 0) : new Thickness(-1, 0, 0, 0)
                };
                tick.SetResourceReference(Border.BackgroundProperty, "mute");
                Grid.SetColumn(tick, Math.Min(i, 9));
                tickGrid.Children.Add(tick);
            }
            mid.Children.Add(tickGrid);

            var recTag = UiHelpers.MakePillTag(Loc.Get("LabelRecommended"), "hot", "onHot");
            if (recTag.Child is TextBlock recTb)
                recTb.FontSize = 16;
            recTag.HorizontalAlignment = HorizontalAlignment.Center;
            recTag.Margin = new Thickness(8, 8, 8, 0);
            mid.Children.Add(recTag);

            outer.Put(mid, 1);
            return outer;
        }

        private UIElement BuildTwoColumnOptions(TweakDescriptor t, List<SelectOption> options)
        {
            var grid = UiHelpers.MakeGrid("* 6 *");
            for (int i = 0; i < 2; i++)
                grid.Put(BuildOptionTile(t, options[i].LiteralLabel ?? Loc.Get(options[i].LabelKey), options[i].Value, 80, 22), i * 2);
            return grid;
        }

        private UIElement BuildVerticalOptions(TweakDescriptor t, List<SelectOption> options)
        {
            var stack = new StackPanel();
            foreach (var opt in options)
                AddTile(stack, BuildOptionTile(t, opt.LiteralLabel ?? Loc.Get(opt.LabelKey), opt.Value, 60, 17));
            return stack;
        }

        private static void AddTile(StackPanel stack, Button tile)
        {
            if (stack.Children.Count > 0) tile.Margin = new Thickness(0, 6, 0, 0);
            stack.Children.Add(tile);
        }

        private UIElement BuildFpsCapBody(TweakDescriptor t)
        {
            string autoCap = t.Options.Count > 1 ? t.Options[1].Value : "0";
            bool IsCustom(string value) => !string.IsNullOrEmpty(value) && value != "0" &&
                !string.Equals(value, autoCap, StringComparison.OrdinalIgnoreCase);
            bool selectedIsCustom = _fpsCustomMode || IsCustom(t.SelectedValue);

            var stack = new StackPanel();
            AddTile(stack, BuildOptionTile(t, Loc.Get("OptOffShort"), "0", 60, 17));
            AddTile(stack, BuildOptionTile(t, UiHelpers.FormatTweakOptionLabel(t, autoCap), autoCap, 60, 17));
            AddTile(stack, BuildOptionTile(
                t,
                Loc.Get("OptCustom"),
                60, 17,
                isSelected: selectedIsCustom,
                isCurrent: t.IsDirty && IsCustom(t.CurrentValue),
                isRec: false,
                onClick: () =>
                {
                    _fpsCustomMode = true;
                    RenderDetail();
                }));

            if (selectedIsCustom)
            {
                var inputBorder = new Border
                {
                    Height = 60,
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(20, 0, 20, 0),
                    Margin = new Thickness(0, 6, 0, 0)
                };
                inputBorder.SetResourceReference(Border.BackgroundProperty, "well");

                var inputGrid = UiHelpers.MakeGrid("* Auto");

                var box = new TextBox
                {
                    MaxLength = 4,
                    Text = IsCustom(t.SelectedValue) ? t.SelectedValue : string.Empty
                };
                box.SetResourceReference(StyleProperty, "CustomFpsTextBox");

                box.PreviewTextInput += (_, e) =>
                {
                    e.Handled = e.Text.Any(c => c < '0' || c > '9');
                };
                DataObject.AddPastingHandler(box, (_, e) =>
                {
                    if (e.DataObject.GetDataPresent(typeof(string)))
                    {
                        var pasted = e.DataObject.GetData(typeof(string)) as string ?? string.Empty;
                        if (pasted.Length == 0 || pasted.Any(c => c < '0' || c > '9'))
                            e.CancelCommand();
                    }
                    else
                    {
                        e.CancelCommand();
                    }
                });
                var unit = UiHelpers.MakeText(Loc.Get("LabelFpsUnit"), 17, "mute", margin: new Thickness(12, 0, 0, 0), v: VerticalAlignment.Center);
                box.TextChanged += (_, __) =>
                {
                    if (t.IsLocked || _isBusy) return;
                    bool valid = int.TryParse(box.Text, out int fps) && fps >= GpuTweaks.MinFpsCap && fps <= GpuTweaks.MaxFpsCap;
                    unit.Text = (valid ? "" : $"{GpuTweaks.MinFpsCap}–{GpuTweaks.MaxFpsCap} ") + Loc.Get("LabelFpsUnit");
                    unit.SetResourceReference(Control.ForegroundProperty, valid ? "mute" : "bad");
                    string next = valid ? fps.ToString() : t.CurrentValue;
                    if (t.SelectedValue == next) return;
                    t.SelectedValue = next;
                    _statusMessage = string.Empty;
                    UpdateListRowVisual(t);
                    UpdateBottomBar();
                    SelectionOrEditChanged?.Invoke(this, EventArgs.Empty);
                };

                inputGrid.Put(box);
                inputGrid.Put(unit, 1);
                inputBorder.Child = inputGrid;
                stack.Children.Add(inputBorder);
            }

            return stack;
        }

        /// <summary>A tile that stands for one fixed value.</summary>
        private Button BuildOptionTile(TweakDescriptor t, string label, string value, double minHeight, double fontSize)
        {
            bool Is(string? other) => string.Equals(other, value, StringComparison.OrdinalIgnoreCase);
            return BuildOptionTile(
                t, label, minHeight, fontSize,
                isSelected: !_fpsCustomMode && Is(t.SelectedValue),
                isCurrent: t.IsDirty && Is(t.CurrentValue),
                isRec: Is(t.RecommendedValue),
                onClick: () =>
                {
                    _fpsCustomMode = false;
                    SelectOptionValue(t, value);
                });
        }

        private Button BuildOptionTile(
            TweakDescriptor t,
            string label,
            double minHeight,
            double fontSize,
            bool isSelected,
            bool isCurrent,
            bool isRec,
            Action onClick)
        {
            var btn = new Button
            {
                MinHeight = minHeight,
                Padding = new Thickness(20, 0, 20, 0)
            };
            btn.SetResourceReference(StyleProperty, "OptionTileButton");
            btn.SetResourceReference(Control.BackgroundProperty, isSelected ? "inv" : "well");
            btn.SetResourceReference(Control.ForegroundProperty, isSelected ? "onInv" : "ink");

            var grid = UiHelpers.MakeGrid("* Auto");
            grid.Put(UiHelpers.MakeText(label, fontSize, null, isSelected ? FontWeights.Bold : FontWeights.Normal,
                ellipsis: true, v: VerticalAlignment.Center));

            if (isCurrent || isRec)
            {
                var right = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(12, 0, 0, 0)
                };

                if (isCurrent)
                    right.Children.Add(UiHelpers.MakeText(Loc.Get("LabelNow"), 15, null, FontWeights.Normal, v: VerticalAlignment.Center));

                if (isRec)
                {
                    var recPill = UiHelpers.MakePillTag(
                        Loc.Get("LabelRecommended"),
                        isSelected ? "RecOnInvBg" : "hot",
                        isSelected ? "RecOnInvFg" : "onHot");
                    if (right.Children.Count > 0)
                        recPill.Margin = new Thickness(10, 0, 0, 0);
                    right.Children.Add(recPill);
                }

                grid.Put(right, 1);
            }

            btn.Content = grid;
            btn.Click += (_, __) =>
            {
                if (t.IsLocked || _isBusy) return;
                onClick();
            };
            return btn;
        }

        private void SelectOptionValue(TweakDescriptor t, string value)
        {
            t.SelectedValue = value;
            if (Mode == TweaksPageMode.Gpu &&
                (string.Equals(t.Id, GpuTweaks.IdNvGsync, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(t.Id, GpuTweaks.IdAmdFreeSync, StringComparison.OrdinalIgnoreCase)))
            {
                GpuTweaks.UpdateDynamicRecommendations(_tweaks, _profile);
            }

            _statusMessage = string.Empty;
            RenderList();
            RenderDetail();
            UpdateBottomBar();
            SelectionOrEditChanged?.Invoke(this, EventArgs.Empty);
        }

        private void UpdateBottomBar()
        {
            bool isEmptyGpu = Mode == TweaksPageMode.Gpu && _tweaks.Count == 0;

            BtnLog.Content = Loc.Get("BtnLog");
            BtnLog.IsEnabled = !_isBusy;

            BtnRestoreAll.Content = Loc.Get("BtnRestoreAll");
            BtnRestoreAll.IsEnabled = _totalBackupCount > 0 && !_isBusy;

            RenderStatusText();

            if (isEmptyGpu)
            {
                RightActionPanel.Visibility = Visibility.Collapsed;
                return;
            }
            RightActionPanel.Visibility = Visibility.Visible;

            int dirtyCount = _tweaks.Count(t => t.IsDirty);
            bool hasDiffFromRec = _tweaks.Any(t =>
                !t.IsLocked &&
                !string.IsNullOrEmpty(t.RecommendedValue) &&
                !string.Equals(t.SelectedValue, t.RecommendedValue, StringComparison.OrdinalIgnoreCase));

            if (dirtyCount > 0)
            {
                BtnDiscard.Content = Loc.Get("BtnDiscard");
                BtnDiscard.IsEnabled = !_isBusy;
                BtnDiscard.Visibility = Visibility.Visible;

                BtnApply.Content = Loc.Format("BtnApplyCount", dirtyCount);
                BtnApply.IsEnabled = !_isBusy;
                BtnApply.Visibility = Visibility.Visible;

                BtnRecommended.Visibility = Visibility.Collapsed;
            }
            else if (hasDiffFromRec)
            {
                BtnDiscard.Visibility = Visibility.Collapsed;
                BtnApply.Visibility = Visibility.Collapsed;

                BtnRecommended.Content = Loc.Get("BtnRecommendedPreset");
                BtnRecommended.IsEnabled = !_isBusy;
                BtnRecommended.Visibility = Visibility.Visible;
            }
            else
            {
                BtnDiscard.Visibility = Visibility.Collapsed;
                BtnApply.Visibility = Visibility.Collapsed;
                BtnRecommended.Visibility = Visibility.Collapsed;
            }
        }

        private void RenderStatusText()
        {
            StatusText.Text = _isBusy ? Loc.Get("StatusWorking") : _statusMessage;
        }

        private void BtnOpenDnd_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            if (Mode == TweaksPageMode.Windows)
                UiHelpers.OpenUri(_profile.IsWindows11 ? "ms-settings:notifications" : "ms-settings:quiethours");
            else
                UiHelpers.OpenUri(GpuTweaks.FindNvidiaAppExePath() ?? (Loc.IsZh
                    ? "https://www.nvidia.cn/software/nvidia-app/"
                    : "https://www.nvidia.com/en-us/software/nvidia-app/"));
        }

        private void BtnLog_Click(object sender, RoutedEventArgs e)
        {
            if (!_isBusy) ViewLogRequested?.Invoke(this, EventArgs.Empty);
        }

        private void BtnRestoreAll_Click(object sender, RoutedEventArgs e)
        {
            if (!_isBusy && _totalBackupCount > 0) RestoreAllRequested?.Invoke(this, EventArgs.Empty);
        }

        private void BtnDiscard_Click(object sender, RoutedEventArgs e)
        {
            if (!_isBusy) DiscardChanges();
        }

        private void BtnApply_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            var dirty = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in _tweaks)
            {
                if (t.IsDirty) dirty[t.Id] = t.SelectedValue;
            }
            if (dirty.Count > 0)
                ApplyRequested?.Invoke(this, dirty);
        }

        private void BtnRecommended_Click(object sender, RoutedEventArgs e)
        {
            if (!_isBusy) ApplyRecommendedPreset();
        }
    }
}
