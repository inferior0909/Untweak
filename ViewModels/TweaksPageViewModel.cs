using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Untweak.Localization;
using Untweak.Models;
using Untweak.Tweaks.Gpu;

namespace Untweak.ViewModels
{
    /// <summary>The Windows page and the GPU page: a list of settings, the selected one, and the edits not applied yet.</summary>
    public sealed class TweaksPageViewModel : ObservableObject
    {
        private readonly bool _isGpu;
        private TweakItemViewModel? _selectedItem;
        private Func<string>? _status; // Not the text itself, so that it follows a language switch

        public MainViewModel Main { get; }
        public List<TweakDescriptor> Tweaks { get; private set; } = new List<TweakDescriptor>();
        public List<TweakItemViewModel> Items { get; private set; } = new List<TweakItemViewModel>();

        public ICommand OpenHeaderLinkCommand { get; }
        public ICommand OpenIntelAppCommand { get; }
        public ICommand ViewLogCommand { get; }
        public ICommand RestoreAllCommand { get; }
        public ICommand DiscardCommand { get; }
        public ICommand ApplyCommand { get; }
        public ICommand UseRecommendedCommand { get; }

        public TweaksPageViewModel(MainViewModel main, bool isGpu)
        {
            Main = main;
            _isGpu = isGpu;
            OpenHeaderLinkCommand = new RelayCommand(OpenHeaderLink);
            OpenIntelAppCommand = new RelayCommand(OpenIntelApp);
            ViewLogCommand = new RelayCommand(main.ShowLog);
            RestoreAllCommand = new AsyncRelayCommand(() => main.RestoreAllAsync(this));
            DiscardCommand = new RelayCommand(Discard);
            ApplyCommand = new AsyncRelayCommand(() => main.ApplyAsync(Tweaks, this));
            UseRecommendedCommand = new RelayCommand(UseRecommended);
        }

        public TweakItemViewModel? SelectedItem
        {
            get => _selectedItem;
            set
            {
                if (value == null || value == _selectedItem) return; // The list reports null while its items are replaced
                _selectedItem?.CloseCustomFps();
                _selectedItem = value;
                OnPropertyChanged();
            }
        }

        public string Title => Loc.Get(_isGpu ? "NavGpu" : "NavWindows");
        public bool HasItems => Tweaks.Count > 0;
        public bool IsEmptyPage => !HasItems && (_isGpu || !Main.HasCheckResults); // With results, only the GPU page can be empty
        public bool IsIntelGpu => IsEmptyPage && Main.HasCheckResults && Main.Profile.GpuVendor == GpuVendor.Intel;
        private bool IsUnreadableAmd => IsEmptyPage && Main.HasCheckResults && Main.Profile.GpuVendor == GpuVendor.Amd;

        public string EmptyTitle
        {
            get
            {
                if (!Main.HasCheckResults) return Main.NoResultsTitle;
                if (IsIntelGpu) return Main.Profile.GpuShortName;
                if (IsUnreadableAmd) return Loc.Format("GpuAmdFailedTitle", Main.Profile.GpuShortName);
                return Loc.Get("GpuNoDiscreteTitle");
            }
        }

        public string? EmptyText
        {
            get
            {
                if (!Main.HasCheckResults) return null;
                if (IsIntelGpu) return Loc.Get("GpuIntelDesc");
                if (!IsUnreadableAmd) return Loc.Get("GpuNoDiscreteDesc");
                string problem = Main.Profile.AdlxProblem;
                return problem == AmdAdlx.DllMissing ? Loc.Get("GpuAmdNoDriverDesc") : Loc.Format("GpuAmdFailedDesc", problem);
            }
        }

        public bool ShowHeaderLink => !_isGpu || (HasItems && Main.Profile.GpuVendor == GpuVendor.Nvidia);
        public string HeaderLinkText => Loc.Get(!_isGpu ? (Main.Profile.IsWindows11 ? "BtnOpenDnd" : "BtnOpenDndWin10")
            : GpuTweaks.FindNvidiaAppExePath() != null ? "BtnOpenNvidiaApp" : "BtnDownloadNvidiaApp");
        public HelpContent HeaderHelp => DisplayText.ParagraphHelp(
            _isGpu ? "TipNvidiaAppGuide" : Main.Profile.IsWindows11 ? "TipDndGuide" : "TipDndGuideWin10");

        public int DirtyCount => Tweaks.Count(t => t.IsDirty);
        public bool HasEdits => DirtyCount > 0;
        public bool CanUseRecommended => !HasEdits && Tweaks.Any(t => t.DiffersFromRecommended);
        public bool CanRestoreAll => Main.RestoreCount > 0;
        public string ApplyText => Loc.Format("BtnApplyCount", DirtyCount);
        public string StatusText => Main.IsBusy ? Loc.Get("StatusWorking") : _status?.Invoke() ?? string.Empty;

        internal void Load(List<TweakDescriptor> tweaks)
        {
            Tweaks = tweaks;
            UpdateRecommendations();
            if (Items.Select(i => i.Id).SequenceEqual(tweaks.Select(t => t.Id)))
            {
                for (int i = 0; i < tweaks.Count; i++) Items[i].Load(tweaks[i]);
            }
            else
            {
                string? selected = _selectedItem?.Id;
                Items = tweaks.Select(t => new TweakItemViewModel(this, t)).ToList();
                _selectedItem = Items.FirstOrDefault(i => i.Id == selected) ?? Items.FirstOrDefault();
            }
            Refresh();
        }

        public override void Refresh()
        {
            foreach (var item in Items) item.Refresh();
            base.Refresh();
        }

        internal void SelectTweak(string id) => SelectedItem = Items.FirstOrDefault(i => i.Id == id);

        internal void SetStatus(Func<string>? status)
        {
            _status = status;
            OnPropertyChanged(nameof(StatusText));
        }

        internal void OnEdited(TweakItemViewModel item)
        {
            _status = null;
            if (GpuTweaks.IsVrrSwitch(item.Id))
            {
                UpdateRecommendations(); // Other rows change too
                foreach (var other in Items) other.Refresh();
            }
            else
            {
                item.Refresh();
            }
            base.Refresh();
            Main.OnCountsChanged();
        }

        private void UpdateRecommendations()
        {
            if (_isGpu) GpuTweaks.UpdateDynamicRecommendations(Tweaks, Main.Profile);
        }

        internal void Discard()
        {
            foreach (var t in Tweaks)
                if (!t.IsLocked) t.SelectedValue = t.CurrentValue;
            UpdateRecommendations();
            OnAllEdited();
        }

        internal void UseRecommended()
        {
            void Recommend(TweakDescriptor t)
            {
                if (!t.IsLocked && !string.IsNullOrEmpty(t.RecommendedValue)) t.SelectedValue = t.RecommendedValue;
            }

            // First, because the other recommendations depend on it
            foreach (var t in Tweaks.Where(t => GpuTweaks.IsVrrSwitch(t.Id))) Recommend(t);
            UpdateRecommendations();
            foreach (var t in Tweaks) Recommend(t);
            OnAllEdited();
        }

        private void OnAllEdited()
        {
            _status = null;
            _selectedItem?.CloseCustomFps();
            Refresh();
            Main.OnCountsChanged();
        }

        private void OpenHeaderLink() => Main.Dialogs.OpenUri(
            !_isGpu ? (Main.Profile.IsWindows11 ? "ms-settings:notifications" : "ms-settings:quiethours")
            : GpuTweaks.FindNvidiaAppExePath() ?? (Loc.IsZh
                ? "https://www.nvidia.cn/software/nvidia-app/"
                : "https://www.nvidia.com/en-us/software/nvidia-app/"));

        private void OpenIntelApp() => Main.Dialogs.OpenUri(GpuTweaks.FindIntelGraphicsApp() ?? (Loc.IsZh
            ? "https://www.intel.cn/content/www/cn/zh/support/detect.html"
            : "https://www.intel.com/content/www/us/en/support/detect.html"));
    }
}
