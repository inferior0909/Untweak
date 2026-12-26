using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Untweak.Backup;
using Untweak.Localization;
using Untweak.Models;
using Untweak.SystemCheck;
using Untweak.Tweaks.Windows;

namespace Untweak.Views
{
    public partial class SystemCheckView : UserControl
    {
        private enum SelectionKind
        {
            Pending,
            Part,
            BottomItem
        }

        public event EventHandler? RefreshRequested;
        public event EventHandler<string>? NavigateToWindowsTweak;
        public event Action<string, Action<bool, string?>>? ExecuteCheckCommand;

        private SystemProfile _profile = new SystemProfile();
        private List<CheckItem> _pending = new List<CheckItem>();
        private SelectionKind _selectionKind = SelectionKind.Pending;
        private int _pendingIndex;
        private string? _selectedPendingId;
        private string _selectedPartKey = "gpu";
        private string? _selectedBottomId;

        private bool _createdRestorePointInSession;
        private bool _enabledTrimInSession;
        private bool _restoreInProgress;
        private bool _trimInProgress;

        private bool IsZh => Loc.IsZh;

        public SystemCheckView()
        {
            InitializeComponent();
        }

        public int GetPendingCount() => _pending.Count;

        public void UpdateData(SystemProfile profile)
        {
            _profile = profile;
            _pending = ComputePending(profile);
            PreserveSensibleSelection();
            Render();
        }

        public void RefreshLocalizedText() => Render();

        private List<CheckItem> ComputePending(SystemProfile profile)
        {
            return profile.Checks
                .Select((item, idx) => (item, idx))
                .Where(x =>
                    (x.item.Severity == CheckSeverity.Warn ||
                     x.item.Severity == CheckSeverity.Danger ||
                     !string.IsNullOrEmpty(x.item.ActionLabelKey))
                    && !(x.item.Id == "freshness" && _createdRestorePointInSession)
                    && !(x.item.Id == "trim" && _enabledTrimInSession))
                .OrderBy(x => x.item.Severity == CheckSeverity.Danger ? 0 : (x.item.Severity == CheckSeverity.Warn ? 1 : 2))
                .ThenBy(x => x.idx)
                .Select(x => x.item)
                .ToList();
        }

        private void PreserveSensibleSelection()
        {
            if (_selectionKind == SelectionKind.Pending)
            {
                if (_pending.Count == 0)
                {
                    _selectionKind = SelectionKind.Part;
                    if (string.IsNullOrEmpty(_selectedPartKey)) _selectedPartKey = "gpu";
                    _pendingIndex = 0;
                    _selectedPendingId = null;
                    return;
                }

                if (!string.IsNullOrEmpty(_selectedPendingId))
                {
                    int idx = _pending.FindIndex(c => c.Id == _selectedPendingId);
                    if (idx >= 0)
                    {
                        _pendingIndex = idx;
                        return;
                    }
                }

                _pendingIndex = Math.Max(0, Math.Min(_pendingIndex, _pending.Count - 1));
                _selectedPendingId = _pending[_pendingIndex].Id;
                return;
            }

            if (_selectionKind == SelectionKind.BottomItem)
            {
                var bottomIds = GetBottomItems().Select(x => x.Id).ToList();
                if (!string.IsNullOrEmpty(_selectedBottomId) && bottomIds.Contains(_selectedBottomId!))
                    return;

                if (_pending.Count > 0)
                {
                    _selectionKind = SelectionKind.Pending;
                    _pendingIndex = 0;
                    _selectedPendingId = _pending[0].Id;
                }
                else
                {
                    _selectionKind = SelectionKind.Part;
                    _selectedPartKey = "gpu";
                }
            }
        }

        private void Render()
        {
            UiHelpers.CloseActiveHelpPopup();
            BtnRefresh.Content = Loc.Get("BtnRefresh");
            HeaderTitleText.Text = _pending.Count > 0
                ? Loc.Format("HomePendingTitle", _pending.Count)
                : Loc.Get("HomeAllGoodTitle");

            RenderPendingTiles();
            RenderPartsGrid();
            RenderDetailCard();
            RenderBottomList();
        }

        private void RenderPendingTiles()
        {
            PendingTilesGrid.Children.Clear();
            if (_pending.Count == 0)
            {
                PendingTilesGrid.Visibility = Visibility.Collapsed;
                return;
            }

            PendingTilesGrid.Visibility = Visibility.Visible;
            int clampedIdx = Math.Max(0, Math.Min(_pendingIndex, _pending.Count - 1));
            int pageStart = (clampedIdx / 3) * 3;
            int pageEnd = Math.Min(pageStart + 3, _pending.Count);

            for (int i = pageStart; i < pageEnd; i++)
            {
                int itemIndex = i;
                var item = _pending[i];
                bool isSelected = _selectionKind == SelectionKind.Pending && itemIndex == clampedIdx;

                var btn = new Button
                {
                    Height = 104,
                    Padding = new Thickness(18, 16, 18, 16)
                };
                btn.SetResourceReference(StyleProperty, "TileCardButton");
                btn.SetResourceReference(BackgroundProperty, isSelected ? "inv" : "sheet");
                btn.SetResourceReference(ForegroundProperty, isSelected ? "onInv" : "ink");

                var inner = UiHelpers.MakeGrid("", "Auto *");

                var badge = new Border
                {
                    Width = 28,
                    Height = 28,
                    CornerRadius = new CornerRadius(14),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top
                };
                badge.SetResourceReference(Border.BackgroundProperty, "hot");
                badge.Child = UiHelpers.MakeText((itemIndex + 1).ToString(), 16, "onHot", FontWeights.Bold,
                    h: HorizontalAlignment.Center, v: VerticalAlignment.Center);
                inner.Put(badge);

                var label = UiHelpers.MakeText(GetPendingActionLabel(item), IsZh ? 18 : 16, isSelected ? "onInv" : "ink", FontWeights.Bold,
                    lineHeight: IsZh ? 23.4 : 20, wrap: true, ellipsis: true, h: HorizontalAlignment.Left, v: VerticalAlignment.Bottom);
                label.MaxHeight = 46;
                inner.Put(label, row: 1);

                btn.Content = inner;
                btn.Click += (_, __) =>
                {
                    _selectionKind = SelectionKind.Pending;
                    _pendingIndex = itemIndex;
                    _selectedPendingId = item.Id;
                    Render();
                };

                PendingTilesGrid.Put(btn, (i - pageStart) * 2); // columns 0, 2, 4 with 8px spacer columns 1, 3
            }
        }

        private void RenderPartsGrid()
        {
            PartsGrid.Children.Clear();

            AddPartTile("gpu", 0, 0, 4);
            AddPartTile("cpu", 0, 4, 2);
            AddPartTile("ram", 1, 0, 2);
            AddPartTile("monitor", 1, 2, 4);
            AddPartTile("disk", 2, 0, 4);
            AddPartTile("net", 2, 4, 2);
        }

        private void AddPartTile(string partKey, int row, int col, int colSpan)
        {
            bool isSelected = _selectionKind == SelectionKind.Part && _selectedPartKey == partKey;

            var btn = new Button
            {
                Margin = new Thickness(4),
                Padding = new Thickness(0)
            };
            btn.SetResourceReference(StyleProperty, "TileCardButton");
            btn.SetResourceReference(BackgroundProperty, isSelected ? "inv" : "sheet");
            btn.SetResourceReference(ForegroundProperty, isSelected ? "onInv" : "ink");

            var container = new Grid { ClipToBounds = true };

            var artwork = UiHelpers.BuildPartArtwork(partKey, isSelected);
            container.Children.Add(artwork);

            var textStack = new StackPanel
            {
                Margin = new Thickness(20, 18, 20, 18),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };

            textStack.Children.Add(UiHelpers.MakeText(GetPartLabel(partKey), 16, isSelected ? "PartInvMute" : "mute",
                ellipsis: true, margin: new Thickness(0, 0, 0, 2)));

            void AddValue(string text, double maxWidth = double.PositiveInfinity, bool wrap = false)
            {
                var tb = UiHelpers.MakeText(text, 22, isSelected ? "onInv" : "ink", FontWeights.Bold, lineHeight: 28.6, wrap: wrap, ellipsis: true);
                tb.MaxWidth = maxWidth;
                if (wrap) tb.MaxHeight = 58;
                textStack.Children.Add(tb);
            }

            switch (partKey)
            {
                case "gpu":
                    AddValue(GetCheckValue("gpu"), 250, wrap: true);
                    break;

                case "cpu":
                    string cpuText = GetCheckValue("cpu");
                    int lastSpace = cpuText.LastIndexOf(' ');
                    if (lastSpace > 0 && lastSpace < cpuText.Length - 1)
                    {
                        AddValue(cpuText.Substring(0, lastSpace), 152);
                        AddValue(cpuText.Substring(lastSpace + 1), 152);
                    }
                    else
                    {
                        AddValue(cpuText, 152, wrap: true);
                    }
                    break;

                case "ram":
                    AddValue(_profile.TotalRamGb > 0 ? $"{_profile.TotalRamGb} GB" : GetCheckValue("ram"), 152);
                    break;

                case "monitor":
                    if (_profile.PrimaryWidth > 0 && _profile.PrimaryHeight > 0)
                    {
                        AddValue($"{_profile.PrimaryWidth}×{_profile.PrimaryHeight}");
                        AddValue($"{_profile.PrimaryCurrentHz} Hz");
                    }
                    else
                    {
                        AddValue("—");
                    }
                    break;

                case "disk":
                    AddValue(Loc.Format("HomeDiskFreeFmt", $"{_profile.SystemDriveFreeGb:F0}"), 240);
                    break;

                case "net":
                    AddValue((_profile.IsEthernetActive || _profile.IsWifiActive)
                        ? SystemChecker.FormatLinkSpeed(_profile.LinkSpeedMbps)
                        : (IsZh ? "未连接" : "Offline"), 152);
                    break;
            }

            container.Children.Add(textStack);
            btn.Content = container;
            btn.Click += (_, __) =>
            {
                _selectionKind = SelectionKind.Part;
                _selectedPartKey = partKey;
                Render();
            };

            Grid.SetColumnSpan(btn, colSpan);
            PartsGrid.Put(btn, col, row);
        }

        private void RenderDetailCard()
        {
            DetailContent.Children.Clear();

            if (_selectionKind == SelectionKind.Pending && _pending.Count > 0)
            {
                int idx = Math.Max(0, Math.Min(_pendingIndex, _pending.Count - 1));
                RenderPendingDetail(_pending[idx], idx);
                return;
            }

            if (_selectionKind == SelectionKind.BottomItem && !string.IsNullOrEmpty(_selectedBottomId))
            {
                var item = GetBottomItems().FirstOrDefault(x => x.Id == _selectedBottomId);
                if (item != null)
                {
                    RenderBottomItemDetail(item);
                    return;
                }
            }

            RenderPartDetail(_selectedPartKey);
        }

        private void RenderPendingDetail(CheckItem item, int index)
        {
            var header = UiHelpers.MakeGrid("* Auto");
            header.Height = 40;

            var countText = UiHelpers.MakeText("", 18, null, v: VerticalAlignment.Center);
            var curRun = new Run((index + 1).ToString()) { FontWeight = FontWeights.Bold };
            curRun.SetResourceReference(TextElement.ForegroundProperty, "ink");
            var totalRun = new Run($" / {_pending.Count}");
            totalRun.SetResourceReference(TextElement.ForegroundProperty, "mute");
            countText.Inlines.Add(curRun);
            countText.Inlines.Add(totalRun);
            header.Put(countText);

            var arrows = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, -8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var inkBrush = (Brush)Application.Current.FindResource("ink");

            Button MakeArrowBtn(bool right, string name, RoutedEventHandler onClick, Thickness? margin = null)
            {
                var b = new Button
                {
                    Content = UiHelpers.BuildArrowIcon(right, inkBrush),
                    IsEnabled = _pending.Count > 1,
                    Margin = margin ?? new Thickness(0)
                };
                b.SetResourceReference(StyleProperty, "ArrowIconButton");
                System.Windows.Automation.AutomationProperties.SetName(b, name);
                b.Click += onClick;
                return b;
            }

            void StepPending(int delta)
            {
                if (_pending.Count <= 1) return;
                _pendingIndex = (_pendingIndex + delta + _pending.Count) % _pending.Count;
                _selectedPendingId = _pending[_pendingIndex].Id;
                Render();
            }

            arrows.Children.Add(MakeArrowBtn(false, IsZh ? "上一项" : "Previous", (_, __) => StepPending(-1), new Thickness(0, 0, 6, 0)));
            arrows.Children.Add(MakeArrowBtn(true, IsZh ? "下一项" : "Next", (_, __) => StepPending(1)));
            header.Put(arrows, 1);
            DetailContent.Children.Add(header);

            var meta = GetPendingMeta(item);
            var titleRow = UiHelpers.MakeGrid("Auto Auto *", margin: new Thickness(0, 14, 0, 0));
            titleRow.MinHeight = 44;
            var titleTb = UiHelpers.MakeText(meta.DetailTitle, 27, "ink", FontWeights.Bold, lineHeight: 33.75, wrap: true, v: VerticalAlignment.Center);
            titleTb.MaxWidth = 246;
            titleRow.Put(titleTb);

            if (!string.IsNullOrEmpty(meta.HelpKey))
            {
                var helpBtn = UiHelpers.BuildHelpTrigger(
                    () => UiHelpers.ParagraphHelp(meta.HelpKey!),
                    onPageBg: false,
                    leftAlignTargetProvider: () => DetailContent);
                helpBtn.Margin = new Thickness(10, 0, 0, 0);
                titleRow.Put(helpBtn, 1);
            }

            DetailContent.Children.Add(titleRow);

            if (meta.ShowCompare)
            {
                var box = new Border
                {
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(18, 16, 18, 16),
                    Margin = new Thickness(0, 14, 0, 0)
                };
                box.SetResourceReference(Border.BackgroundProperty, "well");

                var cg = UiHelpers.MakeGrid("48 8 *", "Auto 10 Auto");
                cg.Put(UiHelpers.MakeText(Loc.Get("LabelNow"), 17, "mute", v: VerticalAlignment.Top));
                cg.Put(UiHelpers.MakeText(meta.NowValue, 17, wrap: true, v: VerticalAlignment.Top), 2);
                cg.Put(UiHelpers.MakeText(Loc.Get("LabelRecommended"), 17, "mute", v: VerticalAlignment.Top), 0, 2);
                cg.Put(UiHelpers.MakeText(meta.RecValue, 17, "ink", FontWeights.Bold, wrap: true, v: VerticalAlignment.Top), 2, 2);
                box.Child = cg;
                DetailContent.Children.Add(box);
            }

            if (!string.IsNullOrEmpty(meta.PrimaryLabel) || item.Id == "freshness")
            {
                var btnStack = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };

                if (!string.IsNullOrEmpty(meta.PrimaryLabel))
                {
                    var primary = new Button
                    {
                        Content = meta.PrimaryLabel,
                        Height = 48,
                        FontSize = 16,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        IsEnabled = meta.PrimaryEnabled
                    };
                    primary.SetResourceReference(StyleProperty, "PrimaryButton");
                    primary.Click += (_, __) => HandlePendingAction(item);
                    btnStack.Children.Add(primary);
                }

                if (item.Id == "freshness")
                {
                    var secRow = UiHelpers.MakeGrid("* 6 *", margin: new Thickness(0, 6, 0, 0));

                    Button MakeSecBtn(string labelKey, Action open)
                    {
                        var b = new Button
                        {
                            Content = Loc.Get(labelKey),
                            Height = 44,
                            FontSize = 15,
                            HorizontalAlignment = HorizontalAlignment.Stretch
                        };
                        b.SetResourceReference(StyleProperty, "SecondaryOnCardButton");
                        b.Click += (_, __) => open();
                        return b;
                    }

                    secRow.Put(MakeSecBtn("BtnOpenSysProtection", () => UiHelpers.OpenUri("SystemPropertiesProtection.exe")));
                    secRow.Put(MakeSecBtn("BtnOpenBackupFolder", () =>
                    {
                        try { Directory.CreateDirectory(BackupStore.DefaultDirectory); } catch { }
                        UiHelpers.OpenUri(BackupStore.DefaultDirectory);
                    }), 2);

                    btnStack.Children.Add(secRow);
                }

                DetailContent.Children.Add(btnStack);
            }
        }

        private void HandlePendingAction(CheckItem item)
        {
            switch (item.Id)
            {
                case "freshness":
                    RunPendingCommand("create_restore_point",
                        () => !_restoreInProgress && !_createdRestorePointInSession,
                        busy => _restoreInProgress = busy,
                        () => _createdRestorePointInSession = true);
                    break;

                case "trim":
                    RunPendingCommand("enable_trim",
                        () => !_trimInProgress && !_enabledTrimInSession,
                        busy => _trimInProgress = busy,
                        () => _enabledTrimInSession = true);
                    break;

                case "vrr":
                    UiHelpers.OpenUri("ms-settings:display-advancedgraphics");
                    break;

                case "refresh_rate":
                    UiHelpers.OpenUri("ms-settings:display-advanced");
                    break;

                case "power_plan":
                    NavigateToWindowsTweak?.Invoke(this, WindowsTweaks.IdPowerMode);
                    break;

                case "mouse":
                    NavigateToWindowsTweak?.Invoke(this, WindowsTweaks.IdMouseAccel);
                    break;
            }
        }

        private void RenderPartDetail(string partKey)
        {
            var rows = new List<(string Label, string Value)>();
            string title = GetPartLabel(partKey);
            string? singleValue = null;

            switch (partKey)
            {
                case "gpu":
                    rows.Add((IsZh ? "型号" : "Model", GetCheckValue("gpu")));
                    rows.Add((Loc.Get("HomeDetailRebar"), GetCheckValue("rebar")));
                    break;

                case "cpu":
                    singleValue = GetCheckValue("cpu");
                    break;

                case "ram":
                    rows.Add((Loc.Get("HomeDetailCapacity"), _profile.TotalRamGb > 0 ? $"{_profile.TotalRamGb} GB" : "—"));
                    if (_profile.RamModulesCount >= 2)
                        rows.Add((Loc.Get("HomeDetailChannel"), Loc.Get("HomeRecDualChannel")));
                    else if (_profile.RamModulesCount == 1)
                        rows.Add((Loc.Get("HomeDetailChannel"), IsZh ? "单通道" : "Single-channel"));
                    if (_profile.RamSpeedMhz > 0)
                        rows.Add((Loc.Get("HomeDetailSpeed"), $"{_profile.RamSpeedMhz} MT/s"));
                    break;

                case "monitor":
                    rows.Add((Loc.Get("HomeDetailResolution"), _profile.PrimaryWidth > 0 ? $"{_profile.PrimaryWidth}×{_profile.PrimaryHeight}" : "—"));
                    rows.Add((Loc.Get("HomeDetailRefreshRate"), _profile.PrimaryCurrentHz > 0 ? $"{_profile.PrimaryCurrentHz} Hz" : "—"));
                    if (!_pending.Any(c => c.Id == "vrr"))
                        rows.Add((Loc.Get("HomeDetailVrr"), GetCheckValue("vrr")));
                    break;

                case "disk":
                    rows.Add((Loc.Get("HomeDetailFreeSpace"), $"{_profile.SystemDriveFreeGb:F0} GB"));
                    rows.Add((Loc.Get("HomeDetailTrim"), GetCheckValue("trim")));
                    break;

                case "net":
                    singleValue = GetCheckValue("network");
                    break;
            }

            BuildNormalDetailBody(title, rows, singleValue);
        }

        private void RenderBottomItemDetail(CheckItem item)
        {
            string title = Loc.Get(item.TitleKey);
            if (item.Id == "security")
            {
                var rows = new List<(string Label, string Value)>
                {
                    (Loc.Get("HomeDetailSecureBoot"), Loc.Get(_profile.SecureBootEnabled ? "OptOn" : "OptOffShort")),
                    (Loc.Get("HomeDetailHvci"), Loc.Get(_profile.HvciEnabled ? "OptOn" : "OptOffShort"))
                };
                BuildNormalDetailBody(title, rows, null);
                return;
            }

            string val = item.Id == "freshness" ? Loc.Get("HomeFreshNormalValue") : item.ValueText;
            BuildNormalDetailBody(title, null, val);
        }

        private void BuildNormalDetailBody(string title, List<(string Label, string Value)>? rows, string? singleValue)
        {
            var titleTb = UiHelpers.MakeText(title, 27, "ink", FontWeights.Bold, lineHeight: 33.75, wrap: true);
            titleTb.MinHeight = 44;
            DetailContent.Children.Add(titleTb);

            if (!string.IsNullOrEmpty(singleValue))
            {
                DetailContent.Children.Add(UiHelpers.MakeText(singleValue!, 20, "ink", FontWeights.SemiBold, wrap: true, margin: new Thickness(0, 14, 0, 0)));
            }
            else if (rows != null && rows.Count > 0)
            {
                var listStack = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
                for (int i = 0; i < rows.Count; i++)
                {
                    var r = UiHelpers.MakeGrid("Auto *", margin: new Thickness(0, i == 0 ? 0 : 12, 0, 0));
                    r.Put(UiHelpers.MakeText(rows[i].Label, 17, "mute", margin: new Thickness(0, 0, 12, 0), v: VerticalAlignment.Top));
                    var val = UiHelpers.MakeText(rows[i].Value, 17, "ink", FontWeights.SemiBold, wrap: true, h: HorizontalAlignment.Right, v: VerticalAlignment.Top);
                    val.TextAlignment = TextAlignment.Right;
                    r.Put(val, 1);

                    listStack.Children.Add(r);
                }
                DetailContent.Children.Add(listStack);
            }

            if (_pending.Count > 0)
            {
                var backBtn = new Button
                {
                    Content = Loc.Format("HomeBackToPending", _pending.Count),
                    Height = 48,
                    FontSize = 16,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 18, 0, 0)
                };
                backBtn.SetResourceReference(StyleProperty, "SecondaryOnCardButton");
                backBtn.Click += (_, __) =>
                {
                    _selectionKind = SelectionKind.Pending;
                    _pendingIndex = Math.Max(0, Math.Min(_pendingIndex, _pending.Count - 1));
                    _selectedPendingId = _pending[_pendingIndex].Id;
                    Render();
                };
                DetailContent.Children.Add(backBtn);
            }
        }

        private void RenderBottomList()
        {
            BottomListPanel.Children.Clear();
            var items = GetBottomItems();
            foreach (var item in items)
            {
                bool isSelected = _selectionKind == SelectionKind.BottomItem && _selectedBottomId == item.Id;

                var btn = new Button
                {
                    Height = 46,
                    Padding = new Thickness(16, 0, 16, 0)
                };
                btn.SetResourceReference(StyleProperty, "ListRowButton");
                if (isSelected)
                    btn.SetResourceReference(BackgroundProperty, "well");
                else
                    btn.Background = Brushes.Transparent;

                var row = UiHelpers.MakeGrid("* Auto");
                row.Put(UiHelpers.MakeText(Loc.Get(item.TitleKey), 15, ellipsis: true, v: VerticalAlignment.Center));
                var valTb = UiHelpers.MakeText(GetBottomItemDisplayValue(item), 15, "mute", ellipsis: true, margin: new Thickness(12, 0, 0, 0), v: VerticalAlignment.Center);
                valTb.MaxWidth = 150;
                row.Put(valTb, 1);

                btn.Content = row;
                btn.Click += (_, __) =>
                {
                    _selectionKind = SelectionKind.BottomItem;
                    _selectedBottomId = item.Id;
                    Render();
                };

                BottomListPanel.Children.Add(btn);
            }
        }

        private List<CheckItem> GetBottomItems()
        {
            var result = new List<CheckItem>();
            string[] fixedOrder = { "form_factor", "mouse", "hags", "pagefile", "security" };
            foreach (var id in fixedOrder)
            {
                var found = _profile.Checks.FirstOrDefault(c => c.Id == id);
                if (found != null) result.Add(found);
            }

            if (!_pending.Any(c => c.Id == "power_plan"))
            {
                var pp = _profile.Checks.FirstOrDefault(c => c.Id == "power_plan");
                if (pp != null) result.Add(pp);
            }

            if (_profile.IsFreshInstall && !_pending.Any(c => c.Id == "freshness"))
            {
                var fr = _profile.Checks.FirstOrDefault(c => c.Id == "freshness");
                if (fr != null) result.Add(fr);
            }

            return result;
        }

        private string GetBottomItemDisplayValue(CheckItem item)
        {
            if (item.Id == "security")
            {
                if (_profile.SecureBootEnabled && _profile.HvciEnabled) return Loc.Get("HomeSecurityBothOn");
                if (!_profile.SecureBootEnabled && _profile.HvciEnabled) return Loc.Get("HomeSecuritySbOff");
                if (_profile.SecureBootEnabled && !_profile.HvciEnabled) return Loc.Get("HomeSecurityHvciOff");
                return Loc.Get("HomeSecurityBothOff");
            }
            if (item.Id == "freshness")
                return Loc.Get("HomeFreshNormalValue");
            return item.ValueText;
        }

        private string GetPartLabel(string partKey)
        {
            return partKey switch
            {
                "gpu" => Loc.Get("HomePartGpu"),
                "cpu" => Loc.Get("HomePartCpu"),
                "ram" => Loc.Get("HomePartRam"),
                "monitor" => Loc.Get("HomePartMonitor"),
                "disk" => Loc.Get("HomePartDisk"),
                "net" => Loc.Get((!_profile.IsEthernetActive && _profile.IsWifiActive) ? "HomePartWifi" : "HomePartWired"),
                _ => partKey
            };
        }

        private string GetCheckValue(string id)
        {
            var c = _profile.Checks.FirstOrDefault(x => x.Id == id);
            return c != null ? c.ValueText : "—";
        }

        private string GetPendingActionLabel(CheckItem item)
        {
            return item.Id switch
            {
                "freshness" => Loc.Get("HomeActionCreateRestore"),
                "vrr" => Loc.Get("HomeActionEnableVrr"),
                "power_plan" => Loc.Get(IsHybridWin10Prompt(item) ? "HomeActionUpgradeWin11" : "HomeActionChangePower"),
                "refresh_rate" => Loc.Get("HomeActionRaiseHz"),
                "rebar" => Loc.Get("HomeActionEnableRebar"),
                "ram" => Loc.Get("HomeActionAddRam"),
                "mouse" => Loc.Get("HomeActionDisableMouseAccel"),
                "trim" => Loc.Get("HomeActionEnableTrim"),
                "system_drive" => Loc.Get("HomeActionCleanDisk"),
                "pagefile" => Loc.Get("HomeActionEnablePagefile"),
                "network" => Loc.Get(_profile.IsSlowWired ? "HomeActionCheckCable" : "HomeActionUseEthernet"),
                _ => Loc.Get(item.TitleKey)
            };
        }

        private bool IsHybridWin10Prompt(CheckItem item) =>
            item.Id == "power_plan" && item.HelpKey == "ChkPowerPlanHybridWin10Guide";

        private sealed class PendingMeta
        {
            public string DetailTitle { get; set; } = string.Empty;
            public bool ShowCompare { get; set; }
            public string NowValue { get; set; } = string.Empty;
            public string RecValue { get; set; } = string.Empty;
            public string? PrimaryLabel { get; set; }
            public bool PrimaryEnabled { get; set; } = true;
            public string? HelpKey { get; set; }
        }

        private PendingMeta GetPendingMeta(CheckItem item)
        {
            var meta = new PendingMeta
            {
                DetailTitle = Loc.Get(item.TitleKey),
                PrimaryLabel = !string.IsNullOrEmpty(item.ActionLabelKey) ? Loc.Get(item.ActionLabelKey!) : null,
                HelpKey = item.HelpKey
            };

            switch (item.Id)
            {
                case "freshness":
                    meta.DetailTitle = Loc.Get("HomeActionCreateRestore");
                    meta.PrimaryLabel = _createdRestorePointInSession
                        ? Loc.Get("BtnCreated")
                        : (_restoreInProgress ? Loc.Get("BtnCreating") : Loc.Get("BtnCreateRestorePointShort"));
                    meta.PrimaryEnabled = !_createdRestorePointInSession && !_restoreInProgress;
                    break;
                case "vrr":
                    meta.DetailTitle = Loc.Get("HomeVrrTitle");
                    meta.ShowCompare = true;
                    meta.NowValue = Loc.Get("HomeStateOff");
                    meta.RecValue = Loc.Get("HomeRecOn");
                    break;
                case "power_plan":
                    meta.ShowCompare = true;
                    if (IsHybridWin10Prompt(item))
                    {
                        meta.NowValue = "Windows 10";
                        meta.RecValue = "Windows 11";
                    }
                    else
                    {
                        meta.NowValue = item.ValueText;
                        meta.RecValue = Loc.Get("OptPowerBalancedBest");
                    }
                    break;
                case "refresh_rate":
                    meta.ShowCompare = true;
                    meta.NowValue = $"{_profile.PrimaryCurrentHz} Hz";
                    meta.RecValue = $"{_profile.PrimaryMaxHz} Hz";
                    break;
                case "rebar":
                    meta.DetailTitle = Loc.Get("HomeDetailRebar");
                    meta.ShowCompare = true;
                    meta.NowValue = Loc.Get("HomeStateOff");
                    meta.RecValue = Loc.Get("HomeRecOn");
                    break;
                case "ram":
                    meta.ShowCompare = true;
                    meta.NowValue = IsZh ? "单通道" : "Single-channel";
                    meta.RecValue = Loc.Get("HomeRecDualChannel");
                    break;
                case "mouse":
                    meta.ShowCompare = true;
                    meta.NowValue = item.ValueText;
                    meta.RecValue = Loc.Get("OptOff");
                    break;
                case "trim":
                    meta.DetailTitle = Loc.Get("HomeDetailTrim");
                    meta.ShowCompare = true;
                    meta.NowValue = Loc.Get("HomeStateDisabled");
                    meta.RecValue = Loc.Get("HomeRecOn");
                    meta.PrimaryLabel = _enabledTrimInSession
                        ? Loc.Get("BtnEnabled")
                        : (_trimInProgress ? Loc.Get("BtnEnabling") : Loc.Get("BtnEnableTrim"));
                    meta.PrimaryEnabled = !_enabledTrimInSession && !_trimInProgress;
                    break;
                case "system_drive":
                    meta.ShowCompare = true;
                    meta.NowValue = Loc.Format("HomeDiskFreeFmt", $"{_profile.SystemDriveFreeGb:F0}");
                    meta.RecValue = Loc.Get("HomeRecMinDisk");
                    break;
                case "pagefile":
                    meta.ShowCompare = true;
                    meta.NowValue = Loc.Get("HomeStateClosed");
                    meta.RecValue = Loc.Get("HomeRecAutoManage");
                    break;
                case "network":
                    meta.ShowCompare = true;
                    if (_profile.IsSlowWired)
                    {
                        meta.NowValue = SystemChecker.FormatLinkSpeed(_profile.LinkSpeedMbps);
                        meta.RecValue = "1 Gbps";
                    }
                    else
                    {
                        meta.NowValue = "Wi-Fi";
                        meta.RecValue = Loc.Get("HomeRecWired");
                    }
                    break;
            }

            return meta;
        }

        private void RunPendingCommand(string cmdId, Func<bool> canStart, Action<bool> setBusy, Action markDone)
        {
            if (!canStart()) return;
            setBusy(true);
            RenderDetailCard();
            ExecuteCheckCommand?.Invoke(cmdId, (ok, err) =>
            {
                setBusy(false);
                if (ok)
                    markDone();
                else if (!string.IsNullOrEmpty(err))
                    UiHelpers.ShowErrorDialog(Window.GetWindow(this), Loc.Get("ErrorDialogTitle"), err!);
                RenderDetailCard();
            });
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            RefreshRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
