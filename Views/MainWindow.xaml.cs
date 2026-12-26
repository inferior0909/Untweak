using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Untweak.Backup;
using Untweak.Localization;
using Untweak.Models;
using Untweak.SystemCheck;
using Untweak.Tweaks.Gpu;
using Untweak.Tweaks.Windows;
using Untweak.Verify;

namespace Untweak.Views
{
    public partial class MainWindow : Window
    {
        private const double DesignWidth = 1120.0;
        private const double DesignHeight = 740.0;

        private SystemProfile _profile = new SystemProfile();
        private List<TweakDescriptor> _winTweaks = new List<TweakDescriptor>();
        private List<TweakDescriptor> _gpuTweaks = new List<TweakDescriptor>();
        private readonly List<TweakOperationLog> _lastLogs = new List<TweakOperationLog>();
        private int _backupCount;
        private bool _isBusy;

        public MainWindow()
        {
            InitializeComponent();

            SourceInitialized += MainWindow_SourceInitialized;
            StateChanged += MainWindow_StateChanged;
            SizeChanged += (_, __) => { UiHelpers.CloseActiveHelpPopup(); UpdateScaleLayout(); };
            LocationChanged += (_, __) => UiHelpers.CloseActiveHelpPopup();
            PreviewMouseDown += (_, e) => UiHelpers.HandleWindowPreviewMouseDown(e.OriginalSource as DependencyObject);
            PreviewMouseWheel += (_, __) => { if (UiHelpers.IsHelpPopupOpen) UiHelpers.CloseActiveHelpPopup(); };
            Deactivated += (_, __) => UiHelpers.CloseActiveHelpPopup();
            PreviewKeyDown += MainWindow_PreviewKeyDown;
            Closing += MainWindow_Closing;

            Loc.ThemeChanged += (_, __) => { UpdateThemeButtonText(); ReRenderAllViews(); };
            Loc.LanguageChanged += (_, __) =>
            {
                if (_profile.Checks.Count > 0)
                {
                    SystemChecker.BuildCheckCards(_profile, Loc.IsZh);
                    CheckView.UpdateData(_profile);
                }
                UpdateThemeButtonText();
                ReRenderAllViews();
            };

            WireViewEvents();

            Loaded += async (_, __) =>
            {
                UpdateScaleLayout();
                await RefreshStateAsync();
            };
        }

        private void WireViewEvents()
        {
            CheckView.RefreshRequested += async (_, __) =>
            {
                UiHelpers.CloseActiveHelpPopup();
                await RefreshStateAsync();
            };

            CheckView.NavigateToWindowsTweak += (_, tweakId) =>
            {
                NavWindows.IsChecked = true;
                if (!string.IsNullOrWhiteSpace(tweakId))
                    WindowsView.SelectTweak(tweakId);
            };

            CheckView.ExecuteCheckCommand += async (cmdId, onDone) =>
            {
                var resp = await RunWorkerAsync(new WorkerRequest { Action = cmdId });
                bool ok = resp?.Success == true;
                onDone(ok, ok ? null : resp?.Logs.FirstOrDefault(l => !l.Success)?.Message);
                if (ok)
                    await RefreshStateAsync();
            };

            foreach (var page in new[] { WindowsView, GpuView })
            {
                page.SelectionOrEditChanged += (_, __) => UpdateSidebarBadges();
                page.ApplyRequested += async (_, dirty) => await ApplyTweaksAsync(dirty, page);
                page.RestoreOneRequested += async (_, id) =>
                    await RunWorkerAsync(new WorkerRequest { Action = "restore", TweakIds = new List<string> { id } }, "StatusRestoredOk", page);
                page.RestoreAllRequested += async (_, __) => await RestoreAllAsync(page);
                page.ViewLogRequested += (_, __) => UiHelpers.ShowOperationLogDialog(this, _lastLogs);
            }

            VerifyPageView.NavigateToTab += (_, tab) =>
            {
                if (string.Equals(tab, "gpu", StringComparison.OrdinalIgnoreCase))
                    NavGpu.IsChecked = true;
                else
                    NavWindows.IsChecked = true;
            };
            VerifyPageView.ApplyAllDirtyRequested += async (_, dirty) => await ApplyTweaksAsync(dirty, page: null);
            VerifyPageView.RestoreAllRequested += async (_, __) => await RestoreAllAsync(page: null);
        }

        private void MainWindow_SourceInitialized(object? sender, EventArgs e)
        {
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY)
            {
                VerifyPageView.HandleHotkeyPressed();
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && UiHelpers.IsHelpPopupOpen)
            {
                UiHelpers.CloseActiveHelpPopup();
                e.Handled = true;
            }
        }

        private void MainWindow_StateChanged(object? sender, EventArgs e)
        {
            if (WindowState == WindowState.Maximized)
            {
                var pad = SystemParameters.WindowResizeBorderThickness;
                WindowOuterBorder.Padding = new Thickness(pad.Left + 3, pad.Top + 3, pad.Right + 3, pad.Bottom + 3);
            }
            else
            {
                WindowOuterBorder.Padding = new Thickness(0);
            }
            UpdateScaleLayout();
        }

        private void UpdateScaleLayout()
        {
            if (ScaleHost == null || RootLayout == null || RootScale == null) return;
            double w = ScaleHost.ActualWidth;
            double h = ScaleHost.ActualHeight;
            if (w <= 0 || h <= 0) return;

            if (w < DesignWidth || h < DesignHeight)
            {
                double scale = Math.Min(1.0, Math.Min(w / DesignWidth, h / DesignHeight));
                RootScale.ScaleX = scale;
                RootScale.ScaleY = scale;
                RootLayout.Width = w / scale;
                RootLayout.Height = h / scale;
            }
            else
            {
                RootScale.ScaleX = 1.0;
                RootScale.ScaleY = 1.0;
                RootLayout.Width = w;
                RootLayout.Height = h;
            }
        }

        private void UpdateThemeButtonText()
        {
            BtnTheme.Content = Loc.Get(Loc.IsDarkTheme ? "BtnThemeLight" : "BtnThemeDark");
        }

        /// <summary>Re-reads the system. Unapplied edits survive, except for the items <paramref name="done"/> just settled.</summary>
        private async Task RefreshStateAsync(IEnumerable<TweakOperationLog>? done = null)
        {
            var settled = (done ?? Enumerable.Empty<TweakOperationLog>()).Where(l => l.Success).Select(l => l.TweakId).ToList();
            bool zh = Loc.IsZh;
            var data = await Task.Run(() =>
            {
                var p = SystemChecker.RunAll(zh);
                var wt = WindowsTweaks.BuildDescriptors(p);
                var gt = GpuTweaks.BuildDescriptors(p);
                int backupCount = BackupStore.Count();
                return (p, wt, gt, backupCount);
            });

            var edits = _winTweaks.Concat(_gpuTweaks)
                .Where(t => t.IsDirty && !settled.Contains(t.Id))
                .ToDictionary(t => t.Id, t => t.SelectedValue, StringComparer.OrdinalIgnoreCase);

            _profile = data.p;
            _winTweaks = data.wt;
            _gpuTweaks = data.gt;
            _backupCount = data.backupCount;

            foreach (var t in _winTweaks.Concat(_gpuTweaks))
                if (!t.IsLocked && edits.TryGetValue(t.Id, out var v)) t.SelectedValue = v;

            UpdateThemeButtonText();
            CheckView.UpdateData(_profile);
            WindowsView.UpdateData(_winTweaks, _profile, _backupCount, _isBusy);
            GpuView.UpdateData(_gpuTweaks, _profile, _backupCount, _isBusy);
            UpdateSidebarBadges();
        }

        private void ReRenderAllViews()
        {
            CheckView.RefreshLocalizedText();
            WindowsView.RefreshLocalizedText();
            GpuView.RefreshLocalizedText();
            VerifyPageView.RefreshLocalizedText();
            UpdateSidebarBadges();
        }

        private void UpdateSidebarBadges()
        {
            int pending = CheckView.GetPendingCount();
            NavCheck.Tag = pending > 0 ? pending.ToString() : null;

            int winDirty = _winTweaks.Count(t => t.IsDirty);
            NavWindows.Tag = winDirty > 0 ? winDirty.ToString() : null;

            int gpuDirty = _gpuTweaks.Count(t => t.IsDirty);
            NavGpu.Tag = gpuDirty > 0 ? gpuDirty.ToString() : null;

            VerifyPageView.UpdateData(_winTweaks, _gpuTweaks, _backupCount, _isBusy);
        }

        /// <summary>
        /// Runs one request with the pages locked and keeps its log for viewing. Returns null if another one is running or the
        /// user refused the UAC prompt. With a <paramref name="doneKey"/> (applies and restores) it also notes a pending
        /// reboot, re-reads the system and shows the outcome on <paramref name="page"/>.
        /// </summary>
        private async Task<WorkerResponse?> RunWorkerAsync(WorkerRequest req, string? doneKey = null, TweaksPageView? page = null)
        {
            if (_isBusy) return null;
            SetBusy(true);
            try
            {
                req.Language = Loc.CurrentLanguage;
                req.BackupFilePath = BackupStore.DefaultFilePath;
                bool canceled = false;
                var resp = await Task.Run(() => ElevationWorker.Execute(req, out canceled));
                if (canceled)
                {
                    page?.SetStatusMessage(Loc.Get("StatusUacCanceled"));
                    return null;
                }

                _lastLogs.Clear();
                _lastLogs.AddRange(resp.Logs);
                if (doneKey == null) return resp;

                if (_winTweaks.Concat(_gpuTweaks).Any(t => t.RequiresReboot && resp.Logs.Any(l => l.Success && l.TweakId == t.Id)))
                    VerifyStore.MarkRebootPending();
                await RefreshStateAsync(resp.Logs);

                int ok = resp.Logs.Count(l => l.Success);
                int fail = resp.Logs.Count - ok;
                string partialKey = doneKey == "StatusRestoredOk" ? "StatusRestorePartial" : "StatusDonePartial";
                page?.SetStatusMessage(fail > 0 ? Loc.Format(partialKey, ok, fail) : Loc.Format(doneKey, ok));
                return resp;
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async Task ApplyTweaksAsync(Dictionary<string, string> dirty, TweaksPageView? page)
        {
            if (dirty.Count == 0) return;
            bool needsReboot = _winTweaks.Concat(_gpuTweaks).Any(t => dirty.ContainsKey(t.Id) && t.RequiresReboot);
            await RunWorkerAsync(new WorkerRequest { Action = "apply", TweakValues = dirty }, needsReboot ? "StatusDoneOkReboot" : "StatusDoneOk", page);
        }

        private async Task RestoreAllAsync(TweaksPageView? page)
        {
            if (_isBusy) return;
            if (UiHelpers.ShowConfirmDialog(
                    this,
                    Loc.Get("ConfirmRestoreTitle"),
                    Loc.Get("ConfirmRestoreBody"),
                    Loc.Get("BtnRestoreAll"),
                    Loc.Get("BtnCancel")))
            {
                await RunWorkerAsync(new WorkerRequest { Action = "restore_all" }, "StatusRestoredOk", page);
            }
        }

        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            WindowsView.SetBusy(busy);
            GpuView.SetBusy(busy);
            VerifyPageView.UpdateData(_winTweaks, _gpuTweaks, _backupCount, busy);
            Cursor = busy ? Cursors.Wait : null;
        }

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            UiHelpers.CloseActiveHelpPopup();
            if (CheckView == null) return;

            CheckView.Visibility = NavCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            WindowsView.Visibility = NavWindows.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            GpuView.Visibility = NavGpu.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            VerifyPageView.Visibility = NavVerify.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

            if (NavVerify.IsChecked == true)
                VerifyPageView.OnTabShown();
        }

        private void BtnTheme_Click(object sender, RoutedEventArgs e)
        {
            Loc.ToggleTheme();
            UserSettingsStore.SaveDarkTheme(Loc.IsDarkTheme);
        }

        private void BtnLang_Click(object sender, RoutedEventArgs e)
        {
            Loc.ToggleLanguage();
            UserSettingsStore.SaveLanguage(Loc.CurrentLanguage);
        }

        private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void BtnMaximize_Click(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

        private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_isBusy)
            {
                e.Cancel = true;
                return;
            }

            int dirty = _winTweaks.Count(t => t.IsDirty) + _gpuTweaks.Count(t => t.IsDirty);
            if (dirty > 0)
            {
                bool quit = UiHelpers.ShowConfirmDialog(
                    this,
                    Loc.Get("ConfirmCloseUnsavedTitle"),
                    Loc.Format("ConfirmCloseUnsavedBody", dirty),
                    Loc.Get("BtnOk"),
                    Loc.Get("BtnCancel"));
                if (!quit)
                {
                    e.Cancel = true;
                    return;
                }
            }

            // Closing during a test cancels it, so no PresentMon process is left running
            VerifyPageView.CancelActiveTest();
        }
    }
}
