using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Untweak.Backup;
using Untweak.Localization;
using Untweak.Models;
using Untweak.Services;
using Untweak.SystemCheck;
using Untweak.Tweaks.Gpu;
using Untweak.Tweaks.Windows;
using Untweak.Verify;

namespace Untweak.ViewModels
{
    public enum AppTab
    {
        Check,
        Windows,
        Gpu,
        Verify
    }

    /// <summary>Owns the four pages and everything they share: the system data, the busy lock and the elevated worker.</summary>
    public sealed class MainViewModel : ObservableObject
    {
        private readonly List<TweakOperationLog> _lastLogs = new List<TweakOperationLog>();
        private string _shownBackupErrors = string.Empty;
        private AppTab _activeTab;
        private bool _isBusy;
        private bool _isCompactLayout;

        public IDialogService Dialogs { get; }
        public SystemProfile Profile { get; private set; } = new SystemProfile();
        public int BackupCount { get; private set; }
        public int RestoreCount { get; private set; }

        public SystemCheckViewModel CheckPage { get; }
        public TweaksPageViewModel WindowsPage { get; }
        public TweaksPageViewModel GpuPage { get; }
        public VerifyViewModel VerifyPage { get; }

        public ICommand ToggleThemeCommand { get; }
        public ICommand ToggleLanguageCommand { get; }

        public MainViewModel(IDialogService dialogs)
        {
            Dialogs = dialogs;
            CheckPage = new SystemCheckViewModel(this);
            WindowsPage = new TweaksPageViewModel(this, TweaksPageMode.Windows);
            GpuPage = new TweaksPageViewModel(this, TweaksPageMode.Gpu);
            VerifyPage = new VerifyViewModel(this);

            ToggleThemeCommand = new RelayCommand(() =>
            {
                Loc.ToggleTheme();
                UserSettingsStore.SaveDarkTheme(Loc.IsDarkTheme);
                OnPropertyChanged(nameof(ThemeButtonText));
            });
            ToggleLanguageCommand = new RelayCommand(() =>
            {
                Loc.ToggleLanguage();
                UserSettingsStore.SaveLanguage(Loc.CurrentLanguage);
            });
            Loc.LanguageChanged += (_, __) =>
            {
                if (Profile.Checks.Count > 0) SystemChecker.BuildCheckCards(Profile, Loc.IsZh);
                CheckPage.Load();
                WindowsPage.Refresh();
                GpuPage.Refresh();
                VerifyPage.Refresh();
                Refresh();
            };
        }

        public AppTab ActiveTab
        {
            get => _activeTab;
            set { if (SetProperty(ref _activeTab, value) && value == AppTab.Verify) VerifyPage.OnShown(); }
        }

        public bool IsCompactLayout { get => _isCompactLayout; set => SetProperty(ref _isCompactLayout, value); }

        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (!SetProperty(ref _isBusy, value)) return;
                OnPropertyChanged(nameof(IsIdle));
                WindowsPage.Refresh();
                GpuPage.Refresh();
                VerifyPage.Refresh();
            }
        }

        public bool IsIdle => !_isBusy;

        public string ThemeButtonText => Loc.Get(Loc.IsDarkTheme ? "BtnThemeLight" : "BtnThemeDark");
        public string? CheckBadge => Badge(CheckPage.PendingCount);
        public string? WindowsBadge => Badge(WindowsPage.DirtyCount);
        public string? GpuBadge => Badge(GpuPage.DirtyCount);

        private static string? Badge(int count) => count > 0 ? count.ToString() : null;

        public IEnumerable<TweakItemViewModel> AllItems => WindowsPage.Items.Concat(GpuPage.Items);
        private IEnumerable<TweakDescriptor> AllTweaks => WindowsPage.Tweaks.Concat(GpuPage.Tweaks);

        /// <summary>An unapplied edit or the number of to-dos changed.</summary>
        internal void OnCountsChanged()
        {
            OnPropertyChanged(nameof(CheckBadge));
            OnPropertyChanged(nameof(WindowsBadge));
            OnPropertyChanged(nameof(GpuBadge));
            VerifyPage.OnCountsChanged();
        }

        public async Task RefreshStateAsync()
        {
            if (IsBusy) return;
            IsBusy = true;
            try { await RefreshStateAsync(Array.Empty<TweakOperationLog>()); }
            finally { IsBusy = false; }
        }

        private async Task RefreshStateAsync(IEnumerable<TweakOperationLog> done)
        {
            bool zh = Loc.IsZh;
            var data = await Task.Run(() =>
            {
                var p = SystemChecker.RunAll(zh);
                var wt = WindowsTweaks.BuildDescriptors(p);
                var gt = GpuTweaks.BuildDescriptors(p);
                var errors = new List<string>();
                try { errors = BackupStore.SaveInitial(p, wt.Concat(gt)); }
                catch (Exception ex) { errors.Add(ex.Message); }
                var backup = BackupStore.Load();
                return (p, wt, gt, backup, errors);
            });
            if (zh != Loc.IsZh) SystemChecker.BuildCheckCards(data.p, Loc.IsZh); // Language switched while reading
            Load(data.p, data.wt, data.gt, data.backup, done);

            // A value that can never be saved would otherwise bring this up after every refresh.
            string backupErrors = string.Join(Environment.NewLine, data.errors);
            if (backupErrors == _shownBackupErrors) return;
            _shownBackupErrors = backupErrors;
            if (backupErrors.Length > 0) Dialogs.ShowError(Loc.Get("InitialBackupFailed"), backupErrors);
        }

        /// <summary>Shows newly read data. Unapplied edits survive, except for the items <paramref name="done"/> just settled.</summary>
        internal void Load(SystemProfile profile, List<TweakDescriptor> winTweaks, List<TweakDescriptor> gpuTweaks,
            BackupSnapshot backup, IEnumerable<TweakOperationLog> done)
        {
            var settled = done.Where(l => l.Success).Select(l => l.TweakId).ToList();
            var edits = AllTweaks
                .Where(t => t.IsDirty && !settled.Contains(t.Id))
                .ToDictionary(t => t.Id, t => t.SelectedValue, StringComparer.OrdinalIgnoreCase);

            Profile = profile;
            foreach (var t in winTweaks.Concat(gpuTweaks))
            {
                t.HasBackup = backup.Records.ContainsKey(t.Id);
                if (!t.IsLocked && edits.TryGetValue(t.Id, out var v)) t.SelectedValue = v;
            }
            RestoreCount = backup.InitialRecords.Count;
            CheckPage.Load();
            WindowsPage.Load(winTweaks);
            GpuPage.Load(gpuTweaks);
            BackupCount = AllTweaks.Count(t => t.HasBackup);
            OnCountsChanged();
        }

        /// <summary>
        /// Runs one request with the pages locked and keeps its log for viewing. Returns null if another one is running or the
        /// user refused the UAC prompt. With a <paramref name="doneKey"/> (applies and restores) it also notes a pending
        /// reboot, re-reads the system and shows the outcome on <paramref name="page"/>.
        /// </summary>
        internal async Task<WorkerResponse?> RunWorkerAsync(WorkerRequest req, string? doneKey = null, TweaksPageViewModel? page = null)
        {
            if (IsBusy) return null;
            if (VerifyPage.IsTestActive)
            {
                Dialogs.ShowError(Loc.Get("VerifyTitle"), Loc.Get("VerifyTestInProgress"));
                return null;
            }
            IsBusy = true;
            try
            {
                req.Language = Loc.CurrentLanguage;
                req.BackupFilePath = BackupStore.DefaultFilePath;
                bool canceled = false;
                var resp = await Task.Run(() => ElevationWorker.Execute(req, out canceled));
                if (canceled)
                {
                    page?.SetStatus(() => Loc.Get("StatusUacCanceled"));
                    return null;
                }

                _lastLogs.Clear();
                _lastLogs.AddRange(resp.Logs);
                if (doneKey == null) return resp;

                if (AllTweaks.Any(t => t.RequiresReboot && resp.Logs.Any(l => l.Success && l.TweakId == t.Id)))
                    VerifyStore.MarkRebootPending(ReportSaveError);
                if (req.Action == "restore_all" && resp.Success)
                    foreach (var item in AllTweaks) item.SelectedValue = item.CurrentValue;
                await RefreshStateAsync(resp.Logs);

                int ok = resp.Logs.Count(l => l.Success);
                int fail = resp.Logs.Count - ok;
                string partialKey = doneKey == "StatusRestoredOk" ? "StatusRestorePartial" : "StatusDonePartial";
                page?.SetStatus(() => fail > 0 ? Loc.Format(partialKey, ok, fail) : Loc.Format(doneKey, ok));
                if (page == null && fail > 0) ShowLog(); // The Verify page has no status text
                return resp;
            }
            finally
            {
                IsBusy = false;
            }
        }

        /// <summary>Applies the unapplied edits among <paramref name="tweaks"/>.</summary>
        internal async Task ApplyAsync(IEnumerable<TweakDescriptor> tweaks, TweaksPageViewModel? page)
        {
            var dirty = tweaks.Where(t => t.IsDirty).ToList();
            if (dirty.Count == 0) return;
            var req = new WorkerRequest { Action = "apply" };
            foreach (var t in dirty) req.TweakValues[t.Id] = t.SelectedValue;
            await RunWorkerAsync(req, dirty.Any(t => t.RequiresReboot) ? "StatusDoneOkReboot" : "StatusDoneOk", page);
        }

        internal Task ApplyAllAsync() => ApplyAsync(AllTweaks, page: null);

        internal async Task RestoreAllAsync(TweaksPageViewModel? page)
        {
            if (IsBusy) return;
            if (Dialogs.Confirm(Loc.Get("ConfirmRestoreTitle"), Loc.Get("ConfirmRestoreBody"), Loc.Get("BtnRestoreAll")))
                await RunWorkerAsync(new WorkerRequest { Action = "restore_all" }, "StatusRestoredOk", page);
        }

        internal void ShowLog() => Dialogs.ShowLog(_lastLogs);

        internal void ReportSaveError(Exception ex) =>
            Dialogs.ShowError(Loc.Get("VerifySaveFailed"), Loc.Format("VerifySaveFailedBody", ex.Message));

        /// <summary>Asks about unapplied edits. When the window may close, a running test is canceled so that no PresentMon process is left.</summary>
        public bool CanClose()
        {
            if (IsBusy) return false;
            int dirty = WindowsPage.DirtyCount + GpuPage.DirtyCount;
            if (dirty > 0 && !Dialogs.Confirm(Loc.Get("ConfirmCloseUnsavedTitle"), Loc.Format("ConfirmCloseUnsavedBody", dirty), Loc.Get("BtnOk")))
                return false;
            VerifyPage.Flow.Cancel();
            return true;
        }
    }
}
