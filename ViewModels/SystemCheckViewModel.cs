using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Untweak.Backup;
using Untweak.Localization;
using Untweak.Models;
using Untweak.SystemCheck;
using Untweak.Tweaks.Windows;

namespace Untweak.ViewModels
{
    /// <summary>One connected display in the card on the right.</summary>
    public sealed class DisplayRow
    {
        public string Title { get; }
        public string Name { get; }
        public string Resolution { get; }
        public string RefreshRate { get; }
        public string? MaxRate { get; }

        internal DisplayRow(int index, DisplayInfo display)
        {
            Title = DisplayText.DisplayName(index);
            Name = display.Name;
            Resolution = SystemCheckViewModel.FormatResolution(display.Width, display.Height);
            RefreshRate = SystemCheckViewModel.FormatHz(display.CurrentHz);
            // Same tolerance as the refresh_rate check: Windows lists 59.94 Hz as both 59 and 60
            if (display.CurrentHz < display.MaxHz - 1) MaxRate = Loc.Format("HomeMaxHzFmt", display.MaxHz);
        }
    }

    /// <summary>What the card on the right shows for the selected to-do, hardware part or status row.</summary>
    public sealed class CheckDetail
    {
        public string Title { get; set; } = string.Empty;
        public HelpContent? Help { get; set; }
        public string? Position { get; set; } // To-dos only: which one of how many
        public string PositionTotal { get; set; } = string.Empty;
        public string? NowValue { get; set; }
        public string? RecommendedValue { get; set; }
        public string? SingleValue { get; set; }
        public List<KeyValuePair<string, string>> Rows { get; } = new List<KeyValuePair<string, string>>();
        public List<DisplayRow>? Displays { get; set; } // Only when there are several
        public string? PrimaryLabel { get; set; }
        public bool CanRunPrimary { get; set; } = true;
        public bool ShowRestoreLinks { get; set; }
        public string? BackLabel { get; set; }

        internal void AddRow(string labelKey, string value) => Rows.Add(new KeyValuePair<string, string>(Loc.Get(labelKey), value));

        internal void Compare(string now, string recommended)
        {
            NowValue = now;
            RecommendedValue = recommended;
        }
    }

    public sealed class SystemCheckViewModel : ObservableObject
    {
        private const int TilesPerPage = 3;
        private const string RestorePointAction = "create_restore_point";
        private const string TrimAction = "enable_trim";

        private enum SelectionKind
        {
            Pending,
            Part,
            BottomItem
        }

        private List<CheckItem> _pending = new List<CheckItem>();
        private List<TileViewModel> _pendingTiles = new List<TileViewModel>();
        private SelectionKind _selectionKind = SelectionKind.Pending;
        private int _pendingIndex;
        private string _selectedPart = "gpu";
        private string _selectedBottom = string.Empty;
        private bool _createdRestorePoint;
        private string? _runningAction;

        public MainViewModel Main { get; }
        public List<TileViewModel> PendingPage { get; private set; } = new List<TileViewModel>();
        public List<TileViewModel> Parts { get; }
        public List<TileViewModel> BottomItems { get; private set; } = new List<TileViewModel>();
        public CheckDetail Detail { get; private set; } = new CheckDetail();

        public ICommand RefreshCommand { get; }
        public ICommand PreviousCommand { get; }
        public ICommand NextCommand { get; }
        public ICommand PrimaryCommand { get; }
        public ICommand BackCommand { get; }
        public ICommand OpenSystemProtectionCommand { get; }
        public ICommand OpenBackupFolderCommand { get; }

        public SystemCheckViewModel(MainViewModel main)
        {
            Main = main;
            Parts = new[] { "gpu", "cpu", "ram", "monitor", "disk", "net" }
                .Select(key => new TileViewModel(key, 0, () => { _selectedPart = key; Select(SelectionKind.Part); })).ToList();

            RefreshCommand = new AsyncRelayCommand(main.RefreshStateAsync);
            PreviousCommand = new RelayCommand(() => Step(-1));
            NextCommand = new RelayCommand(() => Step(1));
            PrimaryCommand = new AsyncRelayCommand(RunPrimaryAsync);
            BackCommand = new RelayCommand(() => Select(SelectionKind.Pending));
            OpenSystemProtectionCommand = new RelayCommand(() =>
                main.Dialogs.OpenUri(Path.Combine(Environment.SystemDirectory, "SystemPropertiesProtection.exe")));
            OpenBackupFolderCommand = new RelayCommand(() =>
            {
                try { Directory.CreateDirectory(BackupStore.DefaultDirectory); } catch { }
                main.Dialogs.OpenUri(BackupStore.DefaultDirectory);
            });
        }

        private SystemProfile Profile => Main.Profile;
        public bool IsGpuIntegrated => Profile.GpuIsIntegrated;
        public int PendingCount => _pending.Count;
        public bool HasSeveralPending => _pending.Count > 1;
        public string Header => _pending.Count > 0 ? Loc.Format("HomePendingTitle", _pending.Count)
            : Main.HasCheckResults ? Loc.Get("HomeAllGoodTitle") : Main.NoResultsTitle;
        public double PendingFontSize => Loc.IsZh ? 18 : 16;

        /// <summary>Shows Main.Profile. The selection stays where it still makes sense.</summary>
        internal void Load()
        {
            string? selectedPending = _pendingIndex < _pending.Count ? _pending[_pendingIndex].Id : null;
            _pending = ComputePending(Profile, _createdRestorePoint);
            int found = _pending.FindIndex(c => c.Id == selectedPending);
            _pendingIndex = found >= 0 ? found : Math.Max(0, Math.Min(_pendingIndex, _pending.Count - 1));
            _pendingTiles = SameTilesOr(_pendingTiles, _pending, i => { _pendingIndex = i; Select(SelectionKind.Pending); });

            var bottom = GetBottomItems();
            BottomItems = SameTilesOr(BottomItems, bottom, i => { _selectedBottom = BottomItems[i].Key; Select(SelectionKind.BottomItem); });

            if (_selectionKind == SelectionKind.BottomItem && bottom.All(c => c.Id != _selectedBottom))
            {
                _selectionKind = SelectionKind.Pending;
                _pendingIndex = 0;
                _selectedPart = "gpu";
            }
            // A language switch loads the page before there are results; the first to-do must still be selected when they arrive
            if (Main.HasCheckResults && _selectionKind == SelectionKind.Pending && _pending.Count == 0) _selectionKind = SelectionKind.Part;
            Refresh();
        }

        /// <summary>Danger first, then warnings, then the rest that has something to do.</summary>
        internal static List<CheckItem> ComputePending(SystemProfile profile, bool createdRestorePoint) => profile.Checks
            .Where(c => (c.Severity is CheckSeverity.Warn or CheckSeverity.Danger || !string.IsNullOrEmpty(c.ActionLabelKey)) &&
                !(c.Id == "freshness" && createdRestorePoint))
            .OrderBy(c => c.Severity == CheckSeverity.Danger ? 0 : c.Severity == CheckSeverity.Warn ? 1 : 2)
            .ToList();

        // Replacing the tiles would drop the keyboard focus
        private static List<TileViewModel> SameTilesOr(List<TileViewModel> old, List<CheckItem> items, Action<int> select) =>
            old.Select(t => t.Key).SequenceEqual(items.Select(c => c.Id))
                ? old
                : items.Select((c, i) => new TileViewModel(c.Id, i + 1, () => select(i))).ToList();

        private void Select(SelectionKind kind)
        {
            _selectionKind = kind;
            Refresh();
        }

        internal void Step(int delta)
        {
            if (_pending.Count <= 1) return;
            _pendingIndex = (_pendingIndex + delta + _pending.Count) % _pending.Count;
            Refresh();
        }

        public override void Refresh()
        {
            for (int i = 0; i < _pendingTiles.Count; i++)
            {
                _pendingTiles[i].Title = GetActionLabel(_pending[i]);
                _pendingTiles[i].IsSelected = _selectionKind == SelectionKind.Pending && i == _pendingIndex;
            }
            var page = _pendingTiles.Skip(_pendingIndex / TilesPerPage * TilesPerPage).Take(TilesPerPage).ToList();
            if (!page.SequenceEqual(PendingPage)) PendingPage = page;

            foreach (var part in Parts)
            {
                part.Title = GetPartLabel(part.Key);
                (part.Value, part.SecondLine) = GetPartValue(part.Key);
                part.Note = part.Key == "monitor" && Profile.HasSeveralDisplays ? Loc.Format("HomeMoreMonitorsFmt", Profile.Displays.Count - 1) : string.Empty;
                part.IsSelected = _selectionKind == SelectionKind.Part && part.Key == _selectedPart;
            }
            foreach (var (tile, item) in BottomItems.Zip(GetBottomItems(), (tile, item) => (tile, item)))
            {
                tile.Title = Loc.Get(item.TitleKey);
                tile.Value = GetBottomValue(item);
                tile.IsSelected = _selectionKind == SelectionKind.BottomItem && tile.Key == _selectedBottom;
            }

            Detail = BuildDetail();
            base.Refresh();
        }

        private CheckItem? SelectedAction => _selectionKind switch
        {
            SelectionKind.Pending => _pending.ElementAtOrDefault(_pendingIndex),
            SelectionKind.BottomItem when _selectedBottom == "freshness" => Profile.Checks.FirstOrDefault(c => c.Id == "freshness"),
            _ => null
        };

        private CheckDetail BuildDetail()
        {
            var detail = SelectedAction is { } action ? BuildActionDetail(action)
                : _selectionKind == SelectionKind.BottomItem ? BuildBottomDetail() : BuildPartDetail();
            if (_pending.Count == 0) return detail;

            if (_selectionKind == SelectionKind.Pending)
            {
                detail.Position = (_pendingIndex + 1).ToString();
                detail.PositionTotal = $" / {_pending.Count}";
            }
            else detail.BackLabel = Loc.Format("HomeBackToPending", _pending.Count);
            return detail;
        }

        private CheckDetail BuildBottomDetail()
        {
            var item = GetBottomItems().First(c => c.Id == _selectedBottom);
            var d = new CheckDetail { Title = Loc.Get(item.TitleKey) };
            if (item.Id == "security")
            {
                d.AddRow("HomeDetailSecureBoot", Loc.Get(Profile.SecureBootEnabled ? "OptOn" : "OptOffShort"));
                // "Configured", because only the setting is read, not whether it is running
                d.AddRow("HomeDetailHvci", Loc.Get(Profile.HvciEnabled ? "HomeHvciConfiguredOn" : "HomeHvciConfiguredOff"));
            }
            else
            {
                d.SingleValue = item.ValueText;
            }
            return d;
        }

        private CheckDetail BuildPartDetail()
        {
            var d = new CheckDetail { Title = GetPartLabel(_selectedPart) };
            switch (_selectedPart)
            {
                case "gpu":
                    d.AddRow("HomeDetailModel", GetCheckValue("gpu"));
                    if (!Profile.GpuIsIntegrated && Profile.IntegratedGpuName.Length > 0) d.AddRow("HomePartIgpu", Profile.IntegratedGpuName);
                    d.AddRow("HomeDetailRebar", GetCheckValue("rebar"));
                    break;

                case "cpu":
                    d.SingleValue = GetCheckValue("cpu");
                    break;

                case "ram":
                    d.AddRow("HomeDetailCapacity", Profile.TotalRamGb > 0 ? $"{Profile.TotalRamGb} GB" : "—");
                    if (Profile.RamModulesCount > 0) d.AddRow("HomeDetailModules", Profile.RamModulesCount.ToString());
                    if (Profile.RamSpeedMhz > 0) d.AddRow("HomeDetailSpeed", $"{Profile.RamSpeedMhz} MT/s");
                    break;

                case "monitor" when Profile.HasSeveralDisplays:
                    d.Title = Loc.Get("HomeDetailMonitors");
                    if (!IsPending("vrr")) d.AddRow("HomeDetailVrr", GetCheckValue("vrr"));
                    d.Displays = Profile.Displays.Select((display, i) => new DisplayRow(i, display)).ToList();
                    break;

                case "monitor":
                    d.AddRow("HomeDetailResolution", FormatResolution(Profile.PrimaryWidth, Profile.PrimaryHeight));
                    d.AddRow("HomeDetailRefreshRate", FormatHz(Profile.PrimaryCurrentHz));
                    if (!IsPending("vrr")) d.AddRow("HomeDetailVrr", GetCheckValue("vrr"));
                    break;

                case "disk":
                    d.AddRow("HomeDetailFreeSpace", Main.HasCheckResults && Profile.SystemDriveKnown ? $"{Profile.SystemDriveFreeGb:F0} GB" : "—");
                    d.AddRow("HomeDetailTrim", GetCheckValue("trim"));
                    break;

                case "net":
                    d.SingleValue = GetCheckValue("network");
                    break;
            }
            return d;
        }

        private CheckDetail BuildActionDetail(CheckItem item)
        {
            var d = new CheckDetail
            {
                Title = Loc.Get(item.TitleKey),
                PrimaryLabel = string.IsNullOrEmpty(item.ActionLabelKey) ? null : Loc.Get(item.ActionLabelKey!)
            };

            switch (item.Id)
            {
                case "freshness":
                    d.Title = Loc.Get("HomeActionCreateRestore");
                    d.PrimaryLabel = Loc.Get(_createdRestorePoint ? "BtnCreated"
                        : _runningAction == RestorePointAction ? "BtnCreating" : "BtnCreateRestorePointShort");
                    d.CanRunPrimary = !_createdRestorePoint;
                    d.ShowRestoreLinks = true;
                    break;
                case "display_port":
                    d.Compare(Loc.Get("HomePortMotherboard"), Loc.Get("HomePortGpu"));
                    break;
                case "vrr" when Profile.GsyncOnlyOnSecondary:
                    d.Compare(Loc.Get("HomeMainNoGsync"),
                        Loc.Format("HomeRecMainFmt", DisplayText.DisplayName(Profile.Displays.FindIndex(display => display.VrrSupported == true))));
                    break;
                case "vrr":
                case "rebar":
                    d.Compare(Loc.Get("HomeStateOff"), Loc.Get("HomeRecOn"));
                    break;
                case "power_plan" when IsHybridWin10Prompt(item):
                    d.Compare("Windows 10", "Windows 11");
                    break;
                case "power_plan":
                    d.Compare(item.ValueText, Loc.Get("OptPowerBalancedBest"));
                    break;
                case "refresh_rate":
                    d.Compare($"{Profile.PrimaryCurrentHz} Hz", $"{Profile.PrimaryMaxHz} Hz");
                    break;
                case "ram":
                    d.Compare(Loc.Get("HomeRamOneModule"), Loc.Get("HomeRecDualChannel"));
                    break;
                case "mouse":
                    d.Compare(item.ValueText, Loc.Get("OptOff"));
                    break;
                case "trim":
                    d.Compare(Loc.Get("HomeStateDisabled"), Loc.Get("HomeRecOn"));
                    d.PrimaryLabel = Loc.Get(_runningAction == TrimAction ? "BtnEnabling" : "HomeActionEnableTrim");
                    break;
                case "system_drive":
                    d.Compare(Loc.Format("HomeDiskFreeFmt", $"{Profile.SystemDriveFreeGb:F0}"), Loc.Get("HomeRecMinDisk"));
                    break;
                case "pagefile":
                    d.Compare(Loc.Get("HomeStateClosed"), Loc.Get("HomeRecAutoManage"));
                    break;
                case "network" when Profile.IsSlowWired:
                    d.Compare(SystemChecker.FormatLinkSpeed(Profile.LinkSpeedMbps), "1 Gbps");
                    break;
                case "network":
                    d.Compare("Wi-Fi", Loc.Get("HomeRecWired"));
                    break;
            }

            if (!string.IsNullOrEmpty(item.HelpKey)) d.Help = DisplayText.ParagraphHelp(item.HelpKey!);
            return d;
        }

        private async Task RunPrimaryAsync()
        {
            switch (SelectedAction?.Id)
            {
                case "freshness":
                    await RunWorkerActionAsync(RestorePointAction);
                    break;
                case "trim":
                    await RunWorkerActionAsync(TrimAction);
                    break;
                case "vrr":
                    Main.Dialogs.OpenUri(Profile.GsyncOnlyOnSecondary ? "ms-settings:display" : "ms-settings:display-advancedgraphics");
                    break;
                case "refresh_rate":
                    Main.Dialogs.OpenUri("ms-settings:display-advanced");
                    break;
                case "power_plan":
                    GoToTweak(WindowsTweaks.IdPowerMode);
                    break;
                case "mouse":
                    GoToTweak(WindowsTweaks.IdMouseAccel);
                    break;
            }
        }

        private void GoToTweak(string id)
        {
            Main.ActiveTab = AppTab.Windows;
            Main.WindowsPage.SelectTweak(id);
        }

        private async Task RunWorkerActionAsync(string action)
        {
            if (Main.IsBusy) return;
            _runningAction = action;
            Refresh();
            WorkerResponse? resp;
            try { resp = await Main.RunWorkerAsync(new WorkerRequest { Action = action }); }
            finally { _runningAction = null; }

            bool ok = resp?.Success == true;
            if (ok && action == RestorePointAction) _createdRestorePoint = true;
            Refresh();
            if (ok)
                await Main.RefreshStateAsync();
            else if (resp?.Logs.FirstOrDefault(l => !l.Success)?.Message is { Length: > 0 } error)
                Main.Dialogs.ShowError(Loc.Get("ErrorDialogTitle"), error);
        }

        private bool IsPending(string id) => _pending.Any(c => c.Id == id);

        private List<CheckItem> GetBottomItems() =>
            new[] { "form_factor", "mouse", "hags", "pagefile", "security", "power_plan", "freshness" }
                .Where(id => id is not ("power_plan" or "freshness") || !IsPending(id))
                .Select(id => Profile.Checks.FirstOrDefault(c => c.Id == id))
                .OfType<CheckItem>().ToList();

        private string GetBottomValue(CheckItem item) => item.Id switch
        {
            "security" => Loc.Get((Profile.SecureBootEnabled, Profile.HvciEnabled) switch
            {
                (true, true) => "HomeSecurityBothOn",
                (false, true) => "HomeSecuritySbOff",
                (true, false) => "HomeSecurityHvciOff",
                _ => "HomeSecurityBothOff"
            }),
            "freshness" => Loc.Get(_createdRestorePoint ? "BtnCreated" : "HomeFreshNormalValue"),
            _ => item.ValueText
        };

        private string GetPartLabel(string part) => Loc.Get(part switch
        {
            "gpu" => Profile.GpuIsIntegrated ? "HomePartIgpu" : "HomePartGpu",
            "cpu" => "HomePartCpu",
            "ram" => "HomePartRam",
            "monitor" => Profile.HasSeveralDisplays ? "HomePartMainMonitor" : "HomePartMonitor",
            "disk" => "HomePartDisk",
            _ => Profile.IsWifiOnly ? "HomePartWifi" : "HomePartWired"
        });

        private (string First, string Second) GetPartValue(string part)
        {
            if (!Main.HasCheckResults) return ("—", ""); // An empty profile would read as a full disk and no network
            switch (part)
            {
                case "ram":
                    return (Profile.TotalRamGb > 0 ? $"{Profile.TotalRamGb} GB" : "—", "");
                case "monitor":
                    return Profile.PrimaryWidth > 0 && Profile.PrimaryHeight > 0
                        ? (FormatResolution(Profile.PrimaryWidth, Profile.PrimaryHeight), FormatHz(Profile.PrimaryCurrentHz)) : ("—", "");
                case "disk":
                    return (Profile.SystemDriveKnown ? Loc.Format("HomeDiskFreeFmt", $"{Profile.SystemDriveFreeGb:F0}") : "—", "");
                case "net":
                    return (Profile.IsEthernetActive || Profile.IsWifiActive
                        ? SystemChecker.FormatLinkSpeed(Profile.LinkSpeedMbps) : Loc.Get("HomeNetOffline"), "");
                default:
                    return (GetCheckValue(part), "");
            }
        }

        internal static string FormatResolution(int width, int height) => width > 0 ? $"{width}×{height}" : "—";

        internal static string FormatHz(int hz) => hz > 0 ? $"{hz} Hz" : "—";

        private string GetCheckValue(string id) => Profile.Checks.FirstOrDefault(c => c.Id == id)?.ValueText ?? "—";

        private string GetActionLabel(CheckItem item) => Loc.Get(item.Id switch
        {
            "freshness" => "HomeActionCreateRestore",
            "display_port" => "HomeActionMoveCable",
            "vrr" => Profile.GsyncOnlyOnSecondary ? "HomeActionSwapMain" : "HomeActionEnableVrr",
            "power_plan" => IsHybridWin10Prompt(item) ? "HomeActionUpgradeWin11" : "HomeActionChangePower",
            "refresh_rate" => "HomeActionRaiseHz",
            "rebar" => "HomeActionEnableRebar",
            "ram" => "HomeActionAddRam",
            "mouse" => "HomeActionDisableMouseAccel",
            "trim" => "HomeActionEnableTrim",
            "system_drive" => "HomeActionCleanDisk",
            "pagefile" => "HomeActionEnablePagefile",
            "network" => Profile.IsSlowWired ? "HomeActionCheckCable" : "HomeActionUseEthernet",
            _ => item.TitleKey
        });

        private static bool IsHybridWin10Prompt(CheckItem item) => item.HelpKey == "ChkPowerPlanHybridWin10Guide";
    }
}
