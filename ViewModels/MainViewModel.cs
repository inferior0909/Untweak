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
        private readonly Func<bool, SystemProfile> _runChecks;
        private readonly Func<SystemProfile, RestoreAllPreview> _previewRestore;
        private bool _lastWasApply;
        private bool _checkFailed;
        private string _shownBackupErrors = string.Empty;
        private AppTab _activeTab;
        private bool _isBusy;
        private bool _isCompactLayout;

        public IDialogService Dialogs { get; }
        public SystemProfile Profile { get; private set; } = new SystemProfile();
        internal bool HasCheckResults => Profile.Checks.Count > 0; // False until the first check is done
        internal string NoResultsTitle => Loc.Get(_checkFailed ? "CheckFailedTitle" : "HomeCheckingTitle");
        public int BackupCount { get; private set; }
        public int RestoreCount { get; private set; }

        public SystemCheckViewModel CheckPage { get; }
        public TweaksPageViewModel WindowsPage { get; }
        public TweaksPageViewModel GpuPage { get; }
        public VerifyViewModel VerifyPage { get; }

        public ICommand ToggleThemeCommand { get; }
        public ICommand ToggleLanguageCommand { get; }
        public ICommand ShowAboutCommand { get; }

        /// <param name="runChecks">Only for the self-check, to make reading the system fail.</param>
        /// <param name="previewRestore">Only for the self-check, which must not depend on the saved backup.</param>
        public MainViewModel(IDialogService dialogs, Func<bool, SystemProfile>? runChecks = null,
            Func<SystemProfile, RestoreAllPreview>? previewRestore = null)
        {
            Dialogs = dialogs;
            _runChecks = runChecks ?? SystemChecker.RunAll;
            // Strict: a backup that cannot be read must not look like "nothing to restore"
            _previewRestore = previewRestore ?? (profile => BackupStore.PreviewRestoreAll(BackupStore.LoadStrict(), profile));
            CheckPage = new SystemCheckViewModel(this);
            WindowsPage = new TweaksPageViewModel(this, isGpu: false);
            GpuPage = new TweaksPageViewModel(this, isGpu: true);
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
            ShowAboutCommand = new RelayCommand(Dialogs.ShowAbout);
            Loc.LanguageChanged += (_, __) =>
            {
                if (HasCheckResults) SystemChecker.BuildCheckCards(Profile, Loc.IsZh);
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
            SetCheckFailed(false);
            IsBusy = true;
            try { await RefreshStateAsync(Array.Empty<TweakOperationLog>()); }
            catch (Exception ex)
            {
                SetCheckFailed(true);
                Dialogs.ShowError(Loc.Get("CheckFailedTitle"), Loc.Format("CheckFailedBody", ex.Message));
            }
            finally { IsBusy = false; }
        }

        private void SetCheckFailed(bool failed)
        {
            if (_checkFailed == failed) return;
            _checkFailed = failed;
            CheckPage.Refresh(); // The other pages follow IsBusy
        }

        private async Task RefreshStateAsync(IEnumerable<TweakOperationLog> done)
        {
            bool zh = Loc.IsZh;
            var data = await Task.Run(() =>
            {
                var p = _runChecks(zh);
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
                t.CanTurnOff = GpuTweaks.CanTurnOffCleanup(t, backup);
                if (t.IsLocked || !edits.TryGetValue(t.Id, out var v)) continue;
                if (!t.CanTurnOff && string.Equals(v, "false", StringComparison.OrdinalIgnoreCase)) continue;
                t.SelectedValue = v;
            }
            RestoreCount = backup.InitialRecords.Count;
            CheckPage.Load();
            WindowsPage.Load(winTweaks);
            GpuPage.Load(gpuTweaks);
            BackupCount = AllTweaks.Count(t => t.HasBackup);
            OnCountsChanged();
        }

        /// <summary>Whether a request may run now. A running test is reported to the user.</summary>
        private bool CanRunWorker()
        {
            if (IsBusy) return false;
            if (!VerifyPage.IsTestActive) return true;
            Dialogs.ShowError(Loc.Get("NavVerify"), Loc.Get("VerifyTestInProgress"));
            return false;
        }

        /// <summary>
        /// Runs one request with the pages locked and keeps its log for viewing, unless <see cref="RecordLogs"/> holds on to
        /// earlier failures. Returns null if another one is running or the user refused the UAC prompt. With a
        /// <paramref name="doneKey"/> (applies and restores) it also notes a pending reboot and outdated test results,
        /// re-reads the system and shows the outcome on <paramref name="page"/>. If anything failed, the log opens by itself.
        /// </summary>
        internal async Task<WorkerResponse?> RunWorkerAsync(WorkerRequest req, string? doneKey = null, TweaksPageViewModel? page = null)
        {
            if (!CanRunWorker()) return null;
            IsBusy = true;
            try
            {
                req.Language = Loc.CurrentLanguage;
                req.BackupFilePath = BackupStore.DefaultFilePath;
                bool canceled = false;
                var resp = await Task.Run(() => ElevationWorker.Execute(req, out canceled));
                if (canceled)
                {
                    ReportUacCanceled(page);
                    return null;
                }

                RecordLogs(resp, doneKey);
                if (doneKey == null) return resp;

                bool outdated = VerifyPage.OnApplied(resp.Logs);
                if (NeedsReboot(resp.Logs)) VerifyStore.MarkRebootPending(ReportSaveError); // Saves the outdated mark too
                else if (outdated) VerifyStore.Save(VerifyStore.Load(), ReportSaveError);
                if (req.Action == "restore_all" && resp.Success)
                    foreach (var item in AllTweaks) item.SelectedValue = item.CurrentValue;
                try { await RefreshStateAsync(resp.Logs); }
                catch (Exception ex)
                {
                    // The request itself is done, so its outcome is still shown below
                    Dialogs.ShowError(Loc.Get("RereadFailedTitle"), Loc.Format("RereadFailedBody", ex.Message));
                }

                // Also clears what an earlier request left on the other page
                foreach (var each in new[] { WindowsPage, GpuPage })
                    each.SetStatus(each == page ? () => OutcomeText(doneKey, resp.Logs) : null);
                if (resp.Logs.Any(l => !l.Success))
                {
                    IsBusy = false; // The page behind the log would otherwise still say "Working…"
                    ShowLog();
                }
                return resp;
            }
            catch (Exception ex)
            {
                Dialogs.ShowError(Loc.Get("ErrorDialogTitle"), Loc.Format("WorkerErrorBody", ex.Message));
                return null;
            }
            finally
            {
                IsBusy = false;
            }
        }

        internal void RecordLogs(WorkerResponse resp, string? doneKey)
        {
            // A home page action that worked must not hide failures the user may not have looked at yet, except those it made up for.
            // Compared by title, because one action can be logged under two ids.
            string Subject(TweakOperationLog log) => TitleKeyOf(log.TweakId) ?? log.TweakId;
            if (doneKey == null && resp.Success && resp.Logs.All(l => l.Success) &&
                _lastLogs.Any(old => !old.Success && resp.Logs.All(l => Subject(l) != Subject(old)))) return;
            _lastLogs.Clear();
            _lastLogs.AddRange(resp.Logs);
            _lastWasApply = doneKey == "StatusDoneOk";
        }

        /// <summary>Without a <paramref name="page"/> there is no status text to put it in.</summary>
        internal void ReportUacCanceled(TweaksPageViewModel? page)
        {
            if (page != null) page.SetStatus(() => Loc.Get("StatusUacCanceled"));
            else Dialogs.ShowError(Loc.Get("ErrorDialogTitle"), Loc.Get("StatusUacCanceled"));
        }

        private bool NeedsReboot(List<TweakOperationLog> logs) =>
            AllTweaks.Any(t => t.RequiresReboot && logs.Any(l => l.Success && l.TweakId == t.Id));

        internal string OutcomeText(string doneKey, List<TweakOperationLog> logs)
        {
            int ok = logs.Count(l => l.Success);
            int fail = logs.Count - ok;
            string partialKey = doneKey == "StatusRestoredOk" ? "StatusRestorePartial" : "StatusDonePartial";
            return (fail > 0 ? Loc.Format(partialKey, ok, fail) : Loc.Format(doneKey, ok)) +
                (NeedsReboot(logs) ? Loc.Get("StatusNeedsReboot") : string.Empty);
        }

        /// <summary>Applies the unapplied edits among <paramref name="tweaks"/>.</summary>
        internal async Task ApplyAsync(IEnumerable<TweakDescriptor> tweaks, TweaksPageViewModel? page)
        {
            var dirty = tweaks.Where(t => t.IsDirty).ToList();
            if (dirty.Count == 0) return;
            var req = new WorkerRequest { Action = "apply" };
            foreach (var t in dirty) req.TweakValues[t.Id] = t.SelectedValue;
            await RunWorkerAsync(req, "StatusDoneOk", page);
        }

        internal Task ApplyAllAsync() => ApplyAsync(AllTweaks, page: null);

        internal async Task RestoreAllAsync(TweaksPageViewModel? page)
        {
            if (!CanRunWorker()) return; // Before the question, so that it is not answered for nothing
            RestoreAllPreview preview;
            IsBusy = true; // Asking the graphics driver can take a moment
            try
            {
                var profile = Profile;
                preview = await Task.Run(() => _previewRestore(profile));
            }
            catch (Exception ex)
            {
                Dialogs.ShowError(Loc.Get("ErrorDialogTitle"), Loc.Format("RestorePreviewFailedBody", ex.Message));
                return;
            }
            finally { IsBusy = false; }

            string NameOf(string id) => TitleKeyOf(id) is { } key ? Loc.Get(key) : id;
            var unreadable = preview.ReadErrors.Select(e => TweakOperationLog.Fail(NameOf(e.TweakId), e.Message)).ToList();
            if (preview.TotalCount == 0)
            {
                // Nothing to write, so no UAC prompt either
                string body = unreadable.Count == 0 ? Loc.Get("RestoreNothingBody")
                    : Loc.Format("RestoreNothingReadableBody", string.Join(Environment.NewLine, unreadable.Select(e => $"{e.TweakId}: {e.Message}")));
                Dialogs.ShowError(Loc.Get("BtnRestoreAll"), body);
                return;
            }
            if (Dialogs.ConfirmRestoreAll(preview.ToolChangedIds.Select(NameOf).ToList(), preview.ExternalChangedIds.Select(NameOf).ToList(),
                unreadable, AllTweaks.Any(t => t.IsDirty)))
                await RunWorkerAsync(new WorkerRequest { Action = "restore_all" }, "StatusRestoredOk", page);
        }

        internal void ShowLog() => Dialogs.ShowLog(WithTitles(_lastLogs), _lastWasApply && _lastLogs.Any(l => l.Success));

        /// <summary>Copies for display, with the title of the setting or action in front of its id.</summary>
        internal List<TweakOperationLog> WithTitles(IEnumerable<TweakOperationLog> logs) => logs.Select(log => new TweakOperationLog
        {
            TweakId = TitleKeyOf(log.TweakId) is { } key ? $"{Loc.Get(key)} ({log.TweakId})" : log.TweakId,
            Success = log.Success,
            Message = log.Message
        }).ToList();

        // A request that fails as a whole is logged under its action name
        private string? TitleKeyOf(string id) => AllTweaks.FirstOrDefault(t => t.Id == id)?.TitleKey ?? id switch
        {
            "restore_point" or "create_restore_point" => "HomeActionCreateRestore",
            "enable_trim" => "HomeActionEnableTrim",
            "restore_all" => "BtnRestoreAll",
            _ => null
        };

        internal void ReportSaveError(Exception ex) =>
            Dialogs.ShowError(Loc.Get("VerifySaveFailed"), Loc.Format("VerifySaveFailedBody", ex.Message));

        /// <summary>Asks about unapplied edits. When the window may close, a running test is canceled so that no PresentMon process is left.</summary>
        public bool CanClose()
        {
            if (IsBusy)
            {
                Dialogs.ShowError(Loc.Get("StatusWorking"), Loc.Get("CloseWhileBusyBody"));
                return false;
            }
            int dirty = WindowsPage.DirtyCount + GpuPage.DirtyCount;
            if (dirty > 0 && !Dialogs.Confirm(Loc.Get("ConfirmCloseUnsavedTitle"), Loc.Format("ConfirmCloseUnsavedBody", dirty), Loc.Get("BtnOk")))
                return false;
            VerifyPage.Flow.Cancel();
            return true;
        }
    }
}
