using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Untweak.Backup;
using Untweak.Localization;
using Untweak.Models;
using Untweak.Services;
using Untweak.SystemCheck;
using Untweak.Tweaks.Gpu;
using Untweak.Tweaks.Windows;
using Untweak.Verify;
using Untweak.ViewModels;
using Untweak.Views;

namespace Untweak
{
    public partial class App : Application
    {
        private Mutex? _instanceMutex; // Held while the window is open

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        protected override void OnStartup(StartupEventArgs e)
        {
            // Silent elevated worker mode (never shows UI, bypasses single-instance lock)
            if (e.Args.Length > 0 && string.Equals(e.Args[0], "--worker", StringComparison.OrdinalIgnoreCase))
            {
                Shutdown(e.Args.Length >= 4 ? ElevationWorker.RunWorkerMain(e.Args[1], e.Args[2], e.Args[3]) : 2);
                return;
            }

            // Interactive elevated PresentMon verify worker mode
            if (e.Args.Length >= 2 && string.Equals(e.Args[0], "--verify-worker", StringComparison.OrdinalIgnoreCase))
            {
                int exitCode = PresentMonService.RunElevatedVerifySession(e.Args[1]);
                Shutdown(exitCode);
                return;
            }

            // Read-only self-check mode (never modifies any system setting, bypasses single-instance lock)
            if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--self-check", StringComparison.OrdinalIgnoreCase))
            {
                string? outPath = e.Args.Length >= 2 ? e.Args[1] : null;
                int code = RunSelfCheck(outPath);
                Shutdown(code);
                return;
            }

            // Single-instance guard for interactive UI
            _instanceMutex = new Mutex(true, @"Local\Untweak_SingleInstance_Mutex", out bool createdNew);
            if (!createdNew)
            {
                BringExistingInstanceToFront();
                Shutdown(0);
                return;
            }

            base.OnStartup(e);

            Loc.Initialize(UserSettingsStore.ResolveInitialLanguage(), UserSettingsStore.ResolveInitialDarkTheme());
            var main = new MainWindow();
            MainWindow = main;
            main.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _instanceMutex?.Dispose(); // Stopping PresentMon can outlast the window; the app can be opened again meanwhile
            base.OnExit(e);
        }

        private static void BringExistingInstanceToFront()
        {
            using var current = Process.GetCurrentProcess();
            // The first instance can own the mutex before its window exists.
            var elapsed = Stopwatch.StartNew();
            while (!TryActivateInstance(current.Id) && elapsed.ElapsedMilliseconds < 1000)
                Thread.Sleep(100);
        }

        private static bool IsInstanceWindow(string title, string processName) =>
            title == "Untweak" && !string.Equals(processName, "explorer", StringComparison.OrdinalIgnoreCase);

        private static bool TryActivateInstance(int currentPid)
        {
            Process[] processes;
            try { processes = Process.GetProcesses(); }
            catch { return false; }
            try
            {
                foreach (var proc in processes)
                {
                    try
                    {
                        if (proc.Id == currentPid) continue;
                        var handle = proc.MainWindowHandle;
                        if (handle == IntPtr.Zero || !IsInstanceWindow(proc.MainWindowTitle, proc.ProcessName)) continue;
                        if (NativeMethods.IsIconic(handle)) // Restoring a maximized window would shrink it
                            NativeMethods.ShowWindow(handle, NativeMethods.SW_RESTORE);
                        if (NativeMethods.SetForegroundWindow(handle)) return true;
                    }
                    catch { } // A process can exit or deny access during enumeration.
                }
                return false;
            }
            finally { foreach (var proc in processes) proc.Dispose(); }
        }

        private static bool CheckWorkerExitBeforeF11()
        {
            static void WaitFor(Task task)
            {
                var frame = new DispatcherFrame();
                Task.WhenAny(task, Task.Delay(5000)).ContinueWith(_ => frame.Continue = false);
                Dispatcher.PushFrame(frame);
            }

            bool registered = false;
            var flow = new VerifyFlowService { TestHotkey = enable => registered = enable };
            var failed = new TaskCompletionSource<string>();
            int failures = 0;
            flow.Failed += error => { failures++; failed.TrySetResult(error); };
            TaskCompletionSource<int> Start(bool waitForCancel = false)
            {
                var exit = new TaskCompletionSource<int>();
                WaitFor(flow.StartAsync(async name =>
                {
                    using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut);
                    client.Connect(1000);
                    byte[] ready = Encoding.ASCII.GetBytes("READY\n");
                    await client.WriteAsync(ready, 0, ready.Length).ConfigureAwait(false);
                    if (waitForCancel)
                        await client.ReadAsync(new byte[32], 0, 32).ConfigureAwait(false);
                    return await exit.Task.ConfigureAwait(false);
                }));
                return exit;
            }

            var first = Start();
            bool waiting = registered && flow.Phase == TestPhase.WaitingKey;
            first.SetResult(42);
            WaitFor(failed.Task);
            bool cleaned = !registered && flow.Phase == TestPhase.Idle &&
                failed.Task.IsCompleted && failed.Task.Result.Contains("42");

            // Queue a failure, then replace its session before the UI handles it.
            var old = Start();
            Task.Run(() => old.SetResult(43)).Wait();
            flow.Cancel();
            var next = Start(waitForCancel: true);
            WaitFor(Dispatcher.CurrentDispatcher.InvokeAsync(() => { }).Task);
            bool unaffected = registered && flow.Phase == TestPhase.WaitingKey && failures == 1;
            flow.Cancel();
            next.SetResult(0);
            return waiting && cleaned && unaffected && !registered;
        }

        private static void CheckDisplays(Action<string, bool, string> check)
        {
            check("RefreshRate.Normalize", SystemChecker.NormalizeRefreshRate(0) == 0 &&
                SystemChecker.NormalizeRefreshRate(1) == 0 && SystemChecker.NormalizeRefreshRate(60) == 60 &&
                SystemChecker.NormalizeRefreshRate(144) == 144, "hardware defaults and real refresh rates");
            NativeMethods.DISPLAY_DEVICEW Device(string name, string id, bool main = false) =>
                new NativeMethods.DISPLAY_DEVICEW { DeviceName = name, DeviceID = id, StateFlags = main ? NativeMethods.DISPLAY_DEVICE_PRIMARY_DEVICE : 0 };
            var p = new SystemProfile { GpuVendor = GpuVendor.Nvidia, GsyncSupported = true, GsyncConfigured = true };
            SystemChecker.CollectDisplays(p, new[] {
                Device("usb", @"USB\hub"), Device("usb", @"USB\hub"), Device("bad", "bad"),
                Device("remote", @"root\remote"), Device("virtual", @"SWD\virtual"), Device("main", @"ROOT\main", true)
            }, name => name == "bad" ? null : new DisplayInfo { Width = 1920, Height = 1080, CurrentHz = 120, MaxHz = name == "main" ? 240 : 144 });
            check("Displays.Filter", p.HasSeveralDisplays && p.Displays.Count == 2 && p.Displays[0].IsPrimary &&
                p.Displays[1].AdapterId == @"USB\hub" && p.PrimaryWidth == 1920 && p.PrimaryHeight == 1080 &&
                p.PrimaryCurrentHz == 120 && p.PrimaryMaxHz == 240, "clone, virtual, failed and USB displays");
            var fallback = new SystemProfile();
            SystemChecker.CollectDisplays(fallback, Array.Empty<NativeMethods.DISPLAY_DEVICEW>(), _ => new DisplayInfo { MaxHz = 75 });
            check("Displays.Fallback", fallback.Displays.Count == 0 && fallback.PrimaryMaxHz == 75, "legacy primary mode");
            SystemChecker.CollectDisplays(fallback, new[] { Device("main", "a", true), Device("side", "b") },
                name => name == "side" ? new DisplayInfo { MaxHz = 144 } : null);
            check("Displays.UnknownMain", fallback.Displays.Count == 2 && fallback.Displays[0].IsPrimary &&
                fallback.PrimaryMaxHz == 0 && fallback.Displays[1].MaxHz == 144, "keep secondary when primary mode is unavailable");

            string Caps() => string.Join(",", GpuTweaks.FpsCapOptions(p).Select(o => o.Value));
            p.Displays[1].VrrSupported = true;
            bool unknown = !p.GsyncOnlyOnSecondary && Caps() == "0,237,141";
            p.Displays[0].VrrSupported = false;
            SystemChecker.BuildCheckCards(p, true);
            var cap = new TweakDescriptor { Id = GpuTweaks.IdNvMaxFps };
            GpuTweaks.UpdateDynamicRecommendations(new List<TweakDescriptor> { cap }, p);
            check("Displays.Secondary", unknown && p.GsyncOnlyOnSecondary && Caps() == "0,141,237" && cap.RecommendedValue == "141" &&
                p.Checks.Exists(c => c.Id == "vrr" && c.Severity == CheckSeverity.Warn && c.ActionLabelKey == "BtnOpenSettings" && c.HelpKey == "HomeVrrGuideNvMain") &&
                p.Checks.Exists(c => c.Id == "refresh_rate" && c.Severity == CheckSeverity.Warn), Caps());
            p.Displays[0].VrrSupported = true;
            p.Displays.Add(new DisplayInfo { MaxHz = 144 });
            p.Displays.Add(new DisplayInfo { MaxHz = 60 });
            check("Displays.Four", !p.GsyncOnlyOnSecondary && Caps() == "0,237,141,57", Caps());
            p.Displays[2].MaxHz = 165;
            p.Displays.Add(new DisplayInfo { MaxHz = 75 });
            check("Displays.Five", Caps() == "0,237,141,162,57", Caps());
            p.Displays[1].MaxHz = 30;
            p.Displays[2].MaxHz = 1004;
            check("Displays.Range", Caps() == "0,237,57,72", Caps());
            p.Displays.RemoveRange(1, 4);
            check("Displays.Single", !p.HasSeveralDisplays && Caps() == "0,237", Caps());

            bool Port(string id, bool desktop = true, bool discrete = true)
            {
                var pc = new SystemProfile { IsDesktop = desktop };
                pc.Displays.Add(new DisplayInfo { IsPrimary = true, AdapterId = id });
                var cards = new List<(string, string, string)> { ("Intel UHD Graphics", "", @"PCI\IG\1") };
                if (discrete) cards.AddRange(new[] { ("NVIDIA GeForce RTX 5060 Ti", "", @"PCI\NV\2"), ("AMD Radeon VII", "", @"PCI\AMD\3") });
                SystemChecker.SelectGpu(pc, cards);
                SystemChecker.BuildCheckCards(pc, false);
                if (SystemCheckViewModel.ComputePending(pc, false).FirstOrDefault() is not { } first) return false;
                return first.Id == "display_port" && first.Severity == CheckSeverity.Warn &&
                    first.TitleKey == "ChkDisplayPort" && first.HelpKey == "ChkDisplayPortGuide" && string.IsNullOrEmpty(first.ActionLabelKey);
            }
            check("Displays.Connection", Port(@"pci\ig") && !Port(@"PCI\IG", false) && !Port(@"PCI\IG", discrete: false) &&
                !Port(@"PCI\NV") && !Port(@"PCI\AMD") && !Port(@"ROOT\virtual") && !Port(""), "desktop cable routing");

            bool RamCard(bool zh, int gb, int modules, CheckSeverity severity, string value, string? help = null)
            {
                var pc = new SystemProfile { TotalRamGb = gb, RamModulesCount = modules };
                SystemChecker.BuildCheckCards(pc, zh);
                return pc.Checks.Exists(c => c.Id == "ram" && c.Severity == severity && c.ValueText == value && c.HelpKey == help);
            }
            check("Ram.UnknownAndSingle", new[] { 0, 1 }.All(count =>
                RamCard(true, 0, count, CheckSeverity.Neutral, "未能检测") &&
                RamCard(false, 0, count, CheckSeverity.Neutral, "Unavailable")) &&
                RamCard(true, 16, 1, CheckSeverity.Warn, "16 GB", "ChkRamGuide") &&
                RamCard(false, 32, 2, CheckSeverity.Ok, "32 GB"), "unknown capacity, single and dual modules");

            bool StorageCards(bool zh, bool known, bool problem, CheckSeverity expected)
            {
                var pc = new SystemProfile
                {
                    SystemDriveKnown = known, PagefileKnown = known,
                    SystemDriveLowSpace = problem, PagefileDisabled = problem
                };
                SystemChecker.BuildCheckCards(pc, zh);
                return new[] { "system_drive", "pagefile" }.All(id => pc.Checks.Exists(c =>
                    c.Id == id && c.Severity == expected &&
                    (known || (c.HelpKey == null && c.ValueText == (zh ? "未能检测" : "Unavailable")))));
            }
            check("StorageAndPagefile.Unknown",
                StorageCards(true, false, false, CheckSeverity.Neutral) &&
                StorageCards(false, false, true, CheckSeverity.Neutral) &&
                StorageCards(true, true, false, CheckSeverity.Ok) &&
                StorageCards(false, true, true, CheckSeverity.Danger), "unknown, normal and warning states");

            p.GpuVendor = GpuVendor.Amd;
            p.GsyncSupported = false;
            var displays = new List<AmdDisplayBackup> {
                new AmdDisplayBackup { FreeSyncSupported = true, FreeSyncEnabled = true, ScalingModeSupported = true },
                new AmdDisplayBackup { FreeSyncSupported = true, FreeSyncEnabled = true, ScalingModeSupported = true, ScalingMode = 1 },
                new AmdDisplayBackup { FreeSyncSupported = true }, new AmdDisplayBackup { FreeSyncEnabled = true }
            };
            var groups = new List<AmdAdlxGroupBackup> { new AmdAdlxGroupBackup { VsyncSupported = true, FrtcSupported = true } };
            (p.FreeSyncSupportedCount, p.FreeSyncEnabledCount) = AmdAdlx.FreeSyncCounts(displays);
            SystemChecker.BuildCheckCards(p, true);
            var items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
            var supported = GpuTweaks.BuildAmdDescriptors(p, displays, new List<AmdAdlxGroupBackup>
                { new AmdAdlxGroupBackup { VsyncSupported = true, EnhancedSyncSupported = true } });
            var request = new WorkerRequest { Action = "apply", TweakValues =
                { [GpuTweaks.IdAmdVsync] = "1", [GpuTweaks.IdAmdEnhancedSync] = "TRUE" } };
            var blocked = ElevationWorker.PrepareAmdSync(request, supported, request.TweakValues.ToList(), true, out bool saveBlocked);
            bool SkipsPair(List<TweakDescriptor> descriptors) =>
                ElevationWorker.PrepareAmdSync(request, descriptors, request.TweakValues.ToList(), true, out bool save) == null && !save;
            bool locked = SkipsPair(items);
            request.TweakValues[GpuTweaks.IdAmdVsync] = "invalid";
            bool invalid = SkipsPair(supported);
            request.TweakValues[GpuTweaks.IdAmdEnhancedSync] = "False";
            bool skipInvalid = SkipsPair(supported);
            request.TweakValues[GpuTweaks.IdAmdVsync] = "1";
            bool skipLocked = SkipsPair(items);
            var changes = request.TweakValues.ToList();
            check("Amd.SyncConflict", blocked?.Logs.Count == 2 && blocked.Logs.All(l => !l.Success) &&
                blocked.Logs.Select(l => l.TweakId).Distinct().Count() == 2 && locked && invalid, "conflict, locked and invalid");
            check("Amd.SyncPreSave", !saveBlocked && skipInvalid && skipLocked &&
                ElevationWorker.PrepareAmdSync(request, supported, changes, true, out bool savePair) == null && savePair &&
                changes[0].Key == GpuTweaks.IdAmdEnhancedSync, "only back up a valid pair before disabling Enhanced Sync");
            request.TweakValues[WindowsTweaks.IdMouseSpeed] = "10";
            request.TweakValues[GpuTweaks.IdAmdEnhancedSync] = "true";
            bool AllFailed(WorkerResponse response) => !response.Success && response.Logs.Count == 3 &&
                response.Logs.All(l => !l.Success) && request.TweakValues.Keys.All(id => response.Logs.Exists(l => l.TweakId == id));
            var direct = ElevationWorker.PrepareAmdSync(request, supported, request.TweakValues.ToList(), true, out _);
            check("Amd.SyncConflict.Elevated", direct?.CancelAll == true && AllFailed(direct), "cancel all three settings");

            bool userRan = false, disabledFirst = false;
            WorkerResponse RunAdmin(WorkerRequest admin, out bool canceled)
            {
                canceled = false;
                var batch = admin.TweakValues.ToList();
                var conflict = ElevationWorker.PrepareAmdSync(admin, supported, batch, true, out _);
                disabledFirst = batch.Count == 2 && batch[0].Key == GpuTweaks.IdAmdEnhancedSync && batch[0].Value == "false";
                return conflict ?? new WorkerResponse { Success = true };
            }
            WorkerResponse RunUser(WorkerRequest user)
            {
                userRan = true;
                return new WorkerResponse { Logs = { TweakOperationLog.Ok(user.TweakValues.Keys.Single(), "") } };
            }
            var split = ElevationWorker.ExecuteSplit(request, RunAdmin, RunUser, out _);
            check("Amd.SyncConflict.Split", !userRan && AllFailed(split) &&
                split.Logs.All(l => l.Message == direct?.Logs.FirstOrDefault()?.Message), "skip mouse speed on conflict");
            request.TweakValues[GpuTweaks.IdAmdEnhancedSync] = "false";
            var allowed = ElevationWorker.ExecuteSplit(request, RunAdmin, RunUser, out _);
            check("Amd.SyncConflict.DisableFirst", disabledFirst && userRan && allowed.Success &&
                allowed.Logs.Exists(l => l.TweakId == WindowsTweaks.IdMouseSpeed), "disable Enhanced Sync first, then run user settings");

            request.TweakValues.Remove(GpuTweaks.IdAmdEnhancedSync);
            userRan = false;
            var partial = ElevationWorker.ExecuteSplit(request, (WorkerRequest admin, out bool canceled) =>
            {
                canceled = false;
                return ElevationWorker.Failed(admin, "write failed");
            }, RunUser, out _);
            check("Worker.SingleFailure", userRan && !partial.Success && partial.Logs.Count == 2 &&
                partial.Logs.Exists(l => l.Success && l.TweakId == WindowsTweaks.IdMouseSpeed), "continue after one failure");

            check("Amd.GpuSelection",
                AmdAdlx.SelectGpus(1, 2, 2, 0).SequenceEqual(new[] { false, true, true, false }) &&
                AmdAdlx.SelectGpus(1, 1).All(x => x) && AmdAdlx.SelectGpus(0)[0] &&
                !AmdAdlx.SelectGpus(1, 0).Any(x => x), "prefer discrete GPUs");
            int restoredValue = 2;
            var failed = TweakOperationLog.Fail(GpuTweaks.IdAmdScaling, "write failed");
            GpuTweaks.RollbackAmd(failed, false, () => { restoredValue = 1; return true; });
            check("Amd.Rollback", restoredValue == 1 && !failed.Success && failed.Message == "write failed", "restore pre-write value");
            GpuTweaks.RollbackAmd(failed, false, () => false);
            check("Amd.RollbackFailed", failed.Message == "write failed Rollback failed. Restore from backup.", "keep original error");
            TweakDescriptor Item(string id) => items.First(t => t.Id == id);
            var sync = Item(GpuTweaks.IdAmdFreeSync);
            var scaling = Item(GpuTweaks.IdAmdScaling);
            check("Amd.Mixed", sync.CurrentValue == "mixed" && sync.MixedDetail == "2/3" && scaling.CurrentValue == "mixed" &&
                scaling.MixedDetail == "" && !sync.IsDirty && !ElevationWorker.Accepts(sync, "mixed") && !ElevationWorker.Accepts(scaling, "mixed") &&
                Item(GpuTweaks.IdAmdVsync).RecommendedValue == "3" && Item(GpuTweaks.IdAmdFrtc).RecommendedValue == "237" &&
                p.Checks.Exists(c => c.Id == "vrr" && c.ValueText == "FreeSync 部分开启（2/3）" && c.Severity == CheckSeverity.Ok), sync.MixedDetail);
            sync.SelectedValue = "false";
            GpuTweaks.UpdateDynamicRecommendations(items, p);
            check("Amd.Explicit", sync.IsDirty && ElevationWorker.Accepts(sync, "false") && Item(GpuTweaks.IdAmdFrtc).RecommendedValue == "0", "mixed to off");
            displays[2].FreeSyncEnabled = true;
            displays[0].ScalingMode = 1;
            items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
            bool uniform = Item(GpuTweaks.IdAmdFreeSync).CurrentValue == "true" && Item(GpuTweaks.IdAmdScaling).CurrentValue == "1";
            displays.ForEach(d => d.FreeSyncEnabled = false);
            items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
            check("Amd.Uniform", uniform && Item(GpuTweaks.IdAmdFreeSync).CurrentValue == "false", "all on, all off and identical scaling");

            displays.RemoveAll(d => !d.ScalingModeSupported);
            displays.ForEach(d => { d.GpuScalingSupported = true; d.GpuScalingEnabled = false; d.ScalingMode = 0; });
            items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
            scaling = Item(GpuTweaks.IdAmdScaling);
            check("Amd.ScalingOff", scaling.CurrentValue == "off" && scaling.SelectedValue == "off" && !scaling.IsDirty &&
                !ElevationWorker.Accepts(scaling, "off") &&
                GpuTweaks.Apply(scaling.Id, "off", false).Message == "Invalid AMD scaling mode: off", "off is read-only");
            scaling.SelectedValue = "0";
            check("Amd.EnableScaling", scaling.IsDirty && ElevationWorker.Accepts(scaling, "0"), "enable with the stored mode");
            displays[0].GpuScalingEnabled = true;
            items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
            check("Amd.ScalingMixed", Item(GpuTweaks.IdAmdScaling).CurrentValue == "mixed", "same mode, different switches");
            displays.Clear();
            check("Amd.UnsupportedCodes", AmdAdlx.IsUnsupported(6) && AmdAdlx.IsUnsupported(12) &&
                !AmdAdlx.IsUnsupported(3), "unknown interface and unsupported feature are distinct from failure");
            items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
            check("Amd.Locked", Item(GpuTweaks.IdAmdFreeSync).LockReasonKey == "LockReasonNoFreeSyncDisplay" &&
                Item(GpuTweaks.IdAmdScaling).LockReasonKey == "LockReasonAmdUnsupported" &&
                items.Where(t => t.Id != GpuTweaks.IdAmdFrtc && t.Id != GpuTweaks.IdAmdVsync).All(t =>
                    t.IsLocked && t.CurrentValue == "" && t.SelectedValue == "" && !t.IsDirty && !t.DiffersFromRecommended &&
                    !ElevationWorker.Accepts(t, "true")), "unsupported items cannot be applied");
            items = GpuTweaks.BuildAmdDescriptors(p, displays, groups, displaysFailed: true);
            check("Amd.PartialReadFailed", Item(GpuTweaks.IdAmdFreeSync).LockReasonKey == "LockReasonAmdReadFailed" &&
                !Item(GpuTweaks.IdAmdFrtc).IsLocked && Item(GpuTweaks.IdAmdCleanup).LockReasonKey == "LockReasonAmdUnsupported",
                "display read failed, graphics settings available");

            var cleanup = Item(GpuTweaks.IdAmdCleanup);
            cleanup.CurrentValue = "True";
            var backup = new BackupSnapshot();
            bool noBackup = !GpuTweaks.CanTurnOffCleanup(cleanup, backup);
            var saved = new TweakBackupRecord { AmdGroups = groups };
            backup.Records[cleanup.Id] = saved;
            bool allOff = !GpuTweaks.CanTurnOffCleanup(cleanup, backup);
            groups[0].RsrEnabled = true;
            bool unsupported = !GpuTweaks.CanTurnOffCleanup(cleanup, backup);
            groups[0].RsrSupported = true;
            bool canRestore = GpuTweaks.CanTurnOffCleanup(cleanup, backup);
            cleanup.CurrentValue = "false";
            backup.Records.Clear();
            check("Amd.CleanupCanTurnOff", noBackup && allOff && unsupported && canRestore && GpuTweaks.CanTurnOffCleanup(cleanup, backup),
                "cleanup needs a previously enabled feature");

            var read = new TweakBackupRecord();
            read.AmdGroups.Add(new AmdAdlxGroupBackup { FrtcSupported = true, FrtcFps = 77 });
            groups[0].FrtcFps = 60;
            bool SameFrtc() => GpuTweaks.AmdValues(GpuTweaks.IdAmdFrtc, saved).SequenceEqual(GpuTweaks.AmdValues(GpuTweaks.IdAmdFrtc, read));
            bool sameWhileOff = SameFrtc();
            bool offMatches = GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdFrtc, saved, read) &&
                GpuTweaks.AmdMatchesTarget(GpuTweaks.IdAmdFrtc, "0", read);
            groups[0].FrtcEnabled = read.AmdGroups[0].FrtcEnabled = true;
            check("Amd.FrtcValues", sameWhileOff && !SameFrtc(), "compare 60 and 77 FPS only while enabled");
            check("Amd.ReadBackMatch", offMatches && !GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdFrtc, saved, read) &&
                !GpuTweaks.AmdMatchesTarget(GpuTweaks.IdAmdFrtc, "60", read), "ignore stored FPS only while disabled");
            read.AmdGroups[0].FrtcFps = 60;
            groups.Add(new AmdAdlxGroupBackup { GpuUniqueId = 1, FrtcSupported = true });
            check("Amd.MissingGpu", !GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdFrtc, saved, read), "second GPU missing");

            var gpu = read.AmdGroups[0];
            groups[0].AntiLagSupported = gpu.AntiLagSupported = true;
            groups[0].BoostSupported = gpu.BoostSupported = groups[0].BoostEnabled = true;
            var checkBoost = GpuTweaks.LegacyBoostTargets(GpuTweaks.IdAmdAntiLag, saved).Select(g => g.GpuUniqueId).ToList();
            bool boostOff = GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdAntiLag, saved, read) &&
                !GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdAntiLag, saved, read, checkBoost);
            saved.AntiLagLeavesBoost = true;
            bool leavesBoost = GpuTweaks.LegacyBoostTargets(GpuTweaks.IdAmdAntiLag, saved).Count == 0 &&
                GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdAntiLag, saved, read, checkBoost);
            saved.AntiLagLeavesBoost = false;
            var upgrade = new TweakBackupRecord { TweakId = GpuTweaks.IdAmdCleanup };
            var card = new AmdAdlxGroupBackup { GpuUniqueId = 1, BoostSupported = true, BoostEnabled = true, BoostResolution = 75, RsrSupported = true };
            upgrade.AmdGroups.Add(card);
            bool otherCard = !GpuTweaks.CleanupConflictsWithBoost(upgrade, checkBoost);
            card.GpuUniqueId = groups[0].GpuUniqueId;
            bool sameCard = GpuTweaks.CleanupConflictsWithBoost(upgrade, checkBoost);
            card.BoostSupported = false;
            bool noBoost = !GpuTweaks.CleanupConflictsWithBoost(upgrade, checkBoost);
            card.BoostSupported = true;
            gpu.BoostEnabled = true;
            check("Amd.LegacyBoost", boostOff && leavesBoost && otherCard && sameCard && noBoost &&
                GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdAntiLag, saved, read, checkBoost),
                "only legacy Anti-Lag conflicts with Cleanup covering Boost on the same GPU");
            backup.Records[GpuTweaks.IdAmdAntiLag] = saved;
            backup.Records[GpuTweaks.IdAmdCleanup] = upgrade;
            check("Amd.RestoreOrder", BackupStore.RestoreAllIds(backup, p, new List<TweakOperationLog>())
                .SequenceEqual(new[] { GpuTweaks.IdAmdCleanup, GpuTweaks.IdAmdAntiLag }), "restore Cleanup before Anti-Lag");
            var original = new TweakBackupRecord { TweakId = GpuTweaks.IdAmdCleanup,
                AmdGroups = { new AmdAdlxGroupBackup { RsrSupported = true, RsrEnabled = true } } };
            check("Amd.AddMissingFeatures", GpuTweaks.AddMissingDevices(original, upgrade) &&
                original.AmdGroups.Count == 1 && original.AmdGroups[0] is { RsrSupported: true, RsrEnabled: true,
                    BoostSupported: true, BoostEnabled: true, BoostResolution: 75 } && !GpuTweaks.AddMissingDevices(original, upgrade),
                "save newly supported Boost once and keep the original RSR value");
            groups[0].ChillSupported = true;
            check("Amd.LostChillSupport", !GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdAntiLag, saved, read), "Chill support lost");
            groups.Clear();
            check("Amd.NoData", GpuTweaks.BuildAmdDescriptors(p, displays, groups).Count == 0, "empty driver response");
        }

        private sealed class SelfCheckReader(Task<string?> read) : TextReader
        {
            public override Task<string?> ReadLineAsync() => read;
        }

        private static void CheckSessionRecords(Action<string, bool, string> check)
        {
            string path = Path.Combine(Path.GetTempPath(), $"untweak_sessions_{Guid.NewGuid():N}.json");
            var terminated = new List<string>();
            void Update(int pid, bool starting, bool success = true) =>
                PresentMonService.UpdateSessionRecords(path, pid, PresentMonService.BuildSessionName(pid), starting,
                    oldPid => oldPid != 11, () => 5000, (name, _) => { terminated.Add(name); return success; });
            bool Has(params string[] names) =>
                JsonFile.Read<string[][]>(path)?.Select(pair => pair[1]).SequenceEqual(names) == true;
            try
            {
                JsonFile.SaveAtomic(path, new[] { "11", "Untweak" });
                Update(12, true, success: false);
                check("PresentMon.LegacyRetry", terminated.SequenceEqual(new[] { "Untweak" }) && Has("Untweak", "Untweak_12"),
                    "keep the legacy record after failed cleanup");
                Update(12, false);
                check("PresentMon.PendingAfterExit", Has("Untweak"), "keep failed cleanup after the new worker exits");
                Update(12, true, success: false);
                Update(13, true);
                check("PresentMon.RetrySucceeded", terminated.SequenceEqual(new[] { "Untweak", "Untweak", "Untweak" }) &&
                    Has("Untweak_12", "Untweak_13"), "retry only the stopped worker");
                Update(12, false);
                check("PresentMon.OlderExitsFirst", Has("Untweak_13"), "keep the newer worker");
                Update(14, true);
                Update(14, false);
                check("PresentMon.NewerExitsFirst", Has("Untweak_13") && terminated.Count == 3, "keep the older worker");
                Update(13, false);
                check("PresentMon.LastExit", !File.Exists(path), "delete only when empty");

                File.WriteAllText(path, @"[null,42,[""11"",""Untweak_99""],[""12"",""Untweak_12""]]");
                Update(13, true);
                Update(13, true);
                check("PresentMon.InvalidRecords", Has("Untweak_12", "Untweak_13") && terminated.Count == 3,
                    "ignore malformed entries and avoid duplicate workers");

                int budget = 5000;
                terminated.Clear();
                PresentMonService.UpdateSessionRecords(path, 14, "Untweak_14", true, _ => false, () => budget,
                    (name, ms) => { terminated.Add(name); budget -= ms; return false; });
                check("PresentMon.CleanupTimeout", terminated.SequenceEqual(new[] { "Untweak_12" }) &&
                    Has("Untweak_12", "Untweak_13", "Untweak_14"), "keep timed-out and unattempted sessions for next time");
                const string missing = "warning: ignoring options\r\nerror: no existing sessions found: Untweak_12\r\n";
                check("PresentMon.MissingSession",
                    PresentMonService.SessionCleared(7, missing) &&
                    PresentMonService.SessionCleared(7, Encoding.UTF8.GetString(Encoding.Unicode.GetBytes(missing))) &&
                    !PresentMonService.SessionCleared(7, "error: failed to terminate existing session (5)"),
                    "only a confirmed missing session counts as success for exit code 7");
            }
            catch (Exception ex) { check("PresentMon.SessionRecords", false, ex.Message); }
            finally { JsonFile.TryDelete(path); }
        }

        private static int RunSelfCheck(string? outPath)
        {
            var lines = new List<string>();
            bool allOk = true;

            void Check(string name, bool cond, string detail)
            {
                if (!cond) allOk = false;
                lines.Add($"[{(cond ? "PASS" : "FAIL")}] {name}: {detail}");
            }

            SystemProfile Network(params (NetworkInterfaceType Type, bool Up, bool HasGateway, long SpeedBps)[] interfaces)
            {
                var p = new SystemProfile();
                SystemChecker.SelectNetwork(p, interfaces);
                return p;
            }
            var ppp = (NetworkInterfaceType.Ppp, true, true, 100_000_000L);
            var gigabit = Network(ppp, (NetworkInterfaceType.Ethernet, true, false, 1_000_000_000L));
            var slow = Network((NetworkInterfaceType.Ppp, true, true, 0), (NetworkInterfaceType.Ethernet, true, false, 100_000_000));
            var pppOnly = Network((NetworkInterfaceType.Ppp, true, true, 500_000_000));
            var wifi = Network((NetworkInterfaceType.Wireless80211, true, true, 866_000_000), ppp);
            var offline = Network((NetworkInterfaceType.Ppp, false, true, 100_000_000));
            Check("Network.Pppoe",
                gigabit.IsEthernetActive && gigabit.LinkSpeedMbps == 1000 && !gigabit.IsSlowWired &&
                slow.IsEthernetActive && slow.LinkSpeedMbps == 100 && slow.IsSlowWired &&
                pppOnly.IsEthernetActive && pppOnly.LinkSpeedMbps == 500 &&
                wifi.IsWifiActive && !wifi.IsEthernetActive && wifi.LinkSpeedMbps == 866 &&
                !offline.IsEthernetActive && !offline.IsWifiActive && offline.LinkSpeedMbps == 0,
                "gigabit, slow cable, PPP only, VPN over Wi-Fi, offline");

            int nvSize = NvidiaDrs.GetSettingStructSize();
            Check("NVDRS_SETTING_V1.Size", nvSize == 12320, $"actual={nvSize} expected=12320 (0x3020)");
            Check("NVDRS_SETTING_VER", NvidiaDrs.NVDRS_SETTING_VER == 0x00013020u, $"0x{NvidiaDrs.NVDRS_SETTING_VER:X8}");
            int vrrSize = NvidiaDrs.GetVrrInfoStructSize();
            Check("NV_GET_VRR_INFO_V1.Size", vrrSize == 24, $"actual={vrrSize} expected=24");
            int srStatSize = Marshal.SizeOf<NativeMethods.STATEMGRSTATUS>();
            Check("STATEMGRSTATUS.Size", srStatSize == 12, $"actual={srStatSize} expected=12 (Pack=1)");

            var zhDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/Localization/Strings.zh-CN.xaml") };
            var enDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/Localization/Strings.en-US.xaml") };
            void CheckKeys(string name, ResourceDictionary left, ResourceDictionary right, string first, string second)
            {
                List<string> Keys(ResourceDictionary dict) =>
                    dict.Keys.Cast<object>().Select(k => k.ToString()!).OrderBy(k => k).ToList();
                var x = Keys(left);
                var y = Keys(right);
                var missY = x.Except(y).ToList();
                var missX = y.Except(x).ToList();
                Check(name, missX.Count == 0 && missY.Count == 0,
                    $"{first.ToLowerInvariant()}={x.Count} {second.ToLowerInvariant()}={y.Count} " +
                    $"miss{second}=[{string.Join(",", missY)}] miss{first}=[{string.Join(",", missX)}]");
            }
            CheckKeys("Localization.KeyParity", zhDict, enDict, "Zh", "En");
            var lightDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Light.xaml") };
            var darkDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Dark.xaml") };
            CheckKeys("Theme.KeyParity", lightDict, darkDict, "Light", "Dark");

            Check("Nvidia.InvalidCacheSize", GpuTweaks.Apply(GpuTweaks.IdNvShaderCache, "invalid", false).Message ==
                "Invalid shader cache size: invalid", "reject invalid sizes before opening the driver");
            bool VerifyCap(Func<string> read) => GpuTweaks.VerifyNvidiaSave(GpuTweaks.IdNvMaxFps, "0", false, read).Success;
            Check("Nvidia.VerifySave", !VerifyCap(() => throw new InvalidOperationException("read failed")) &&
                VerifyCap(() => "0") && !VerifyCap(() => "60"), "read error, default and mismatch");

            Check("PresentMon.SessionOwnership", PresentMonService.BuildSessionName(12) == "Untweak_12" &&
                !PresentMonService.ShouldCleanupOldSession(12, 12, _ => false) &&
                !PresentMonService.ShouldCleanupOldSession(11, 12, _ => true) &&
                !PresentMonService.ShouldCleanupOldSession(11, 12, _ => throw new InvalidOperationException()) &&
                PresentMonService.ShouldCleanupOldSession(11, 12, _ => false) &&
                PresentMonService.IsValidSessionName("Untweak") && PresentMonService.IsValidSessionName("Untweak_11") &&
                !PresentMonService.IsValidSessionName("Untweak_11 --other"), "PID and session name");
            Check("PresentMon.CleanupFailure", !PresentMonService.TerminateSession(string.Empty, "Untweak_11"),
                "Keep the session record if cleanup cannot start");

            CheckSessionRecords(Check);

            bool LicenseContains(string name, params string[] texts)
            {
                var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
                if (stream == null) return false;
                using var reader = new StreamReader(stream);
                string license = reader.ReadToEnd();
                return texts.All(license.Contains);
            }

            try
            {
                using var icon = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Icon/Untweak.ico"))?.Stream;
                bool gpl = LicenseContains("Untweak.LICENSE", "GNU GENERAL PUBLIC LICENSE");
                bool mit = LicenseContains("Untweak.Assets.PresentMon-LICENSE.txt", "Intel Corporation",
                    "Permission is hereby granted, free of charge");
                Check("Resources.IconAndLicenses", icon?.Length > 0 && gpl && mit,
                    $"icon={icon?.Length ?? 0} bytes, GPL={gpl}, MIT={mit}");
            }
            catch (IOException ex) { Check("Resources.IconAndLicenses", false, ex.Message); }

            using (var resStream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PresentMonService.EmbeddedResourceName))
            {
                string actualSha = resStream != null ? PresentMonService.ComputeSha256Hex(resStream) : "MISSING";
                Check("PresentMon.EmbeddedSha256",
                    string.Equals(actualSha, PresentMonService.ExpectedSha256, StringComparison.OrdinalIgnoreCase),
                    $"actual={actualSha}");
            }

            string merged1 = RegistryHelper.UpsertSemicolonSetting("VRROptimizeEnable=1;AutoHDREnable=0;", "SwapEffectUpgradeEnable", "1");
            Check("Semicolon.UpsertPreserve",
                RegistryHelper.ReadSemicolonSetting(merged1, "VRROptimizeEnable") == "1" &&
                RegistryHelper.ReadSemicolonSetting(merged1, "AutoHDREnable") == "0" &&
                RegistryHelper.ReadSemicolonSetting(merged1, "SwapEffectUpgradeEnable") == "1",
                merged1);
            string merged2 = RegistryHelper.UpsertSemicolonSetting("SwapEffectUpgradeEnable=0;VRROptimizeEnable=1;", "SwapEffectUpgradeEnable", "1");
            Check("Semicolon.UpdateExisting",
                merged2 == "SwapEffectUpgradeEnable=1;VRROptimizeEnable=1;", merged2);
            var currentDx = new RegistryBackupEntry { Existed = true, StringValue = merged2 };
            WindowsTweaks.RestoreWindowedOption(new RegistryBackupEntry(), currentDx);
            bool keptVrr = currentDx.Existed && currentDx.StringValue == "VRROptimizeEnable=1;";
            WindowsTweaks.RestoreWindowedOption(new RegistryBackupEntry { Existed = true, StringValue = "SwapEffectUpgradeEnable=0;VRROptimizeEnable=0;" }, currentDx);
            bool putBack = currentDx.StringValue == "VRROptimizeEnable=1;SwapEffectUpgradeEnable=0;";
            currentDx.StringValue = "SwapEffectUpgradeEnable=1;";
            WindowsTweaks.RestoreWindowedOption(new RegistryBackupEntry(), currentDx);
            Check("Restore.WindowedOnly", keptVrr && putBack && !currentDx.Existed, "keep unrelated settings, remove new overrides");
            Check("Restore.AccessibilityPopupsOnly", WindowsTweaks.RestorePopupFlags(0x23, 0x0c) == 0x2f &&
                WindowsTweaks.RestorePopupFlags(0x2f, 0) == 0x23, "keep the feature and unrelated flags");

            // BackupStore round-trip + never-overwrite-first-baseline check (in temp dir)
            string tmpJson = Path.Combine(Path.GetTempPath(), $"untweak_sc_{Guid.NewGuid():N}.json");
            try
            {
                const string speedId = WindowsTweaks.IdMouseSpeed;
                bool first = BackupStore.EnsureSaved(speedId, () => new TweakBackupRecord { MouseSpeed = 7 }, tmpJson);
                bool second = BackupStore.EnsureSaved(speedId, () => new TweakBackupRecord { MouseSpeed = 9 }, tmpJson);
                var rec = BackupStore.GetRecord(speedId, tmpJson);
                bool preserved = first && !second && rec?.MouseSpeed == 7;
                BackupStore.RemoveRecord(speedId, tmpJson);
                bool removed = BackupStore.Count(tmpJson) == 0;
                Check("BackupStore.RoundTripAndNoOverwrite", preserved && removed, $"first={first} second={second} val={rec?.MouseSpeed} removed={removed}");
                File.WriteAllText(tmpJson, "{\"Records\":{\"win.mouse_speed\":{\"MouseSpeed\":8}}}");
                BackupStore.RemoveRecord(speedId, tmpJson);
                BackupStore.EnsureSaved(speedId, () => new TweakBackupRecord { MouseSpeed = 12 }, tmpJson);
                bool distinct = BackupStore.GetRecord(speedId, tmpJson)?.MouseSpeed == 12 &&
                                BackupStore.GetRecord(speedId, tmpJson, restoreAll: true)?.MouseSpeed == 8;
                BackupStore.RemoveRecord(speedId, tmpJson);
                Check("Restore.BaselineAndIndividual", distinct && BackupStore.LoadStrict(tmpJson).InitialRecords[speedId].MouseSpeed == 8,
                    "first baseline survives a later per-item undo");

                // Saved by a build that still noted "was running" and had no battery power mode
                var saved = JsonFile.FromString<TweakBackupRecord>(
                    "{\"Power\":{\"ActiveSchemeGuid\":\"381b4222-f694-41f0-9685-ff5bb260df2e\",\"OverlaySchemeGuid\":\"ded574b5-45a0-4f42-8737-46345c09c238\"}," +
                    "\"Services\":[{\"DelayedAutoStart\":true,\"ServiceName\":\"WSearch\",\"StartType\":2,\"WasRunning\":false}]}")!;
                Check("Backup.EarlierFormatStillReads", WindowsTweaks.HasOriginal(WindowsTweaks.IdPowerMode, saved) && saved.Power!.BatteryOverlayGuid == null &&
                    WindowsTweaks.HasOriginal(WindowsTweaks.IdWsearch, saved) && saved.Services[0].DelayedAutoStart == true && saved.Services[0].WasRunning == false, "power plan and search service");
                const string powerId = WindowsTweaks.IdPowerMode;
                BackupStore.EnsureSaved(powerId, () => new TweakBackupRecord { Power = saved.Power }, tmpJson);
                TweakBackupRecord PowerWithBattery(Guid mode) => new TweakBackupRecord { Power = new PowerBackupEntry
                    { ActiveSchemeGuid = WindowsTweaks.HighPerfSchemeGuid.ToString(), OverlaySchemeGuid = Guid.Empty.ToString(), BatteryOverlayGuid = mode } };
                BackupStore.EnsureSaved(powerId, () => PowerWithBattery(Guid.Empty), tmpJson);
                BackupStore.EnsureSaved(powerId, () => PowerWithBattery(WindowsTweaks.BestPerformanceOverlayGuid), tmpJson);
                var power = BackupStore.GetRecord(powerId, tmpJson, restoreAll: true)!.Power!;
                Check("Backup.BatteryModeUpgrade", power.BatteryOverlayGuid == Guid.Empty &&
                    power.ActiveSchemeGuid == saved.Power!.ActiveSchemeGuid && power.OverlaySchemeGuid == saved.Power.OverlaySchemeGuid &&
                    BackupStore.GetRecord(powerId, tmpJson)!.Power!.BatteryOverlayGuid == Guid.Empty,
                    "fill an unknown battery mode once and keep both original plugged-in values");

                var testProfile = new SystemProfile();
                var readErrors = new List<TweakOperationLog>();
                File.WriteAllText(tmpJson, "{\"Records\":{\"win.mouse_speed\":{\"MouseSpeed\":" +
                    WindowsTweaks.ReadCurrentValue(speedId) + "}}}");
                BackupStore.RemoveRecord(speedId, tmpJson);
                Check("Restore.LegacyNoChanges", BackupStore.RestoreAllIds(BackupStore.LoadStrict(tmpJson), testProfile, readErrors).Count == 0 &&
                    readErrors.Count == 0, "no repeated restore after undoing a legacy record");

                File.Delete(tmpJson);
                var supported = new[] { new TweakDescriptor { Id = speedId }, new TweakDescriptor { Id = "locked", IsLocked = true } };
                var errors = BackupStore.SaveInitial(testProfile, supported, tmpJson);
                var initial = BackupStore.LoadStrict(tmpJson);
                bool unchanged = initial.Records.Count == 0 && initial.InitialRecords.Count == 1 &&
                                 BackupStore.RestoreAllIds(initial, testProfile, readErrors).Count == 0;
                if (unchanged)
                {
                    initial.InitialRecords[speedId].MouseSpeed = 99; // Simulate a difference without writing to Windows.
                    BackupStore.Save(initial, tmpJson);
                    BackupStore.SaveInitial(testProfile, supported, tmpJson);
                }
                Check("Restore.FirstLaunchAndExternalChange", unchanged &&
                    BackupStore.RestoreAllIds(BackupStore.LoadStrict(tmpJson), testProfile, readErrors).SequenceEqual(new[] { speedId }) && readErrors.Count == 0,
                    $"unchanged={unchanged} errors=[{string.Join(",", errors)}]");

                var otherCard = new BackupSnapshot { InitialRecords = { [GpuTweaks.IdNvVsync] = new TweakBackupRecord() }, Records = { [GpuTweaks.IdNvVsync] = new TweakBackupRecord() } };
                Check("Restore.OtherBrandSkipped",
                    BackupStore.RestoreAllIds(otherCard, new SystemProfile { GpuVendor = GpuVendor.Amd }, readErrors).Count == 0 && readErrors.Count == 0 &&
                    BackupStore.RestoreAllIds(otherCard, new SystemProfile { GpuVendor = GpuVendor.Nvidia }, readErrors).Count == 1,
                    "a card of another brand is skipped, the same brand is not");

                const string tips = WindowsTweaks.IdTipsAds;
                RegistryBackupEntry Tip(string name, int value) => new RegistryBackupEntry
                    { Hive = "HKCU", SubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", ValueName = name, Existed = true, Kind = "DWord", DwordValue = value };
                Check("Backup.ConflictingRegistryValues", !WindowsTweaks.HasOriginal(tips, new TweakBackupRecord
                    { RegistryEntries = { Tip("SoftLandingEnabled", 0), Tip("softlandingenabled", 1) } }),
                    "reject conflicting originals before writing to Windows");
                BackupStore.EnsureSaved(tips, () => new TweakBackupRecord { RegistryEntries = { Tip("SoftLandingEnabled", 1) } }, tmpJson);
                BackupStore.RemoveRecord(tips, tmpJson);
                BackupStore.EnsureSaved(tips, () => new TweakBackupRecord { RegistryEntries = { Tip("SoftLandingEnabled", 0), Tip("SilentInstalledAppsEnabled", 1) } }, tmpJson);
                var baseline = BackupStore.GetRecord(tips, tmpJson, restoreAll: true)!.RegistryEntries;
                Check("Restore.UpgradeMissingValues", baseline.Count == 2 && baseline.All(r => r.DwordValue == 1) &&
                    BackupStore.GetRecord(tips, tmpJson)!.RegistryEntries[0].DwordValue == 0, "keep earlier values and add new ones");

                bool enhancedOn = true;
                TweakBackupRecord CaptureSync() => new TweakBackupRecord
                {
                    AmdGroups = { new AmdAdlxGroupBackup { GpuUniqueId = 1, VsyncSupported = true,
                        EnhancedSyncSupported = true, EnhancedSyncEnabled = enhancedOn } }
                };
                BackupStore.EnsureSaved(GpuTweaks.IdAmdEnhancedSync, CaptureSync, tmpJson);
                BackupStore.EnsureSaved(GpuTweaks.IdAmdVsync, CaptureSync, tmpJson);
                enhancedOn = false;
                BackupStore.EnsureSaved(GpuTweaks.IdAmdVsync, CaptureSync, tmpJson);
                bool KeptSync(bool all) => BackupStore.GetRecord(GpuTweaks.IdAmdVsync, tmpJson, all)?.AmdGroups.Single().EnhancedSyncEnabled == true;
                Check("Amd.SyncOriginal", KeptSync(false) && KeptSync(true), "VSync keeps the original Enhanced Sync state");

                const string cleanupId = GpuTweaks.IdAmdCleanup;
                AmdAdlxGroupBackup Card(int uid, bool? globals, bool boost) => new AmdAdlxGroupBackup
                {
                    GpuUniqueId = uid, BoostSupported = true, BoostEnabled = boost, BoostResolution = 75,
                    RsrSupported = globals.HasValue, RsrEnabled = globals == true,
                    AfmfSupported = globals.HasValue, AfmfEnabled = globals == true
                };
                TweakBackupRecord Cleanup(params AmdAdlxGroupBackup[] cards) =>
                    new TweakBackupRecord { TweakId = cleanupId, AmdGroups = cards.ToList() };
                BackupStore.EnsureSaved(cleanupId, () => Cleanup(Card(2, true, true)), tmpJson);
                BackupStore.EnsureSaved(cleanupId, () => Cleanup(Card(2, false, false), Card(1, false, false)), tmpJson);
                var restored = Cleanup(Card(1, true, false), Card(2, true, true));
                bool MatchesCleanup(TweakBackupRecord record) => record.AmdGroups.Count == 2 &&
                    record.AmdGroups.All(g => g.RsrEnabled && g.AfmfEnabled) &&
                    GpuTweaks.AmdRestoreMatches(cleanupId, record, restored);
                var added = BackupStore.LoadStrict(tmpJson);
                Check("Amd.NewGpuGlobals", MatchesCleanup(added.InitialRecords[cleanupId]) && MatchesCleanup(added.Records[cleanupId]),
                    "a second GPU inherits the original driver switches and keeps its own Boost");
                var upgraded = Cleanup(Card(2, null, true), Card(1, true, false));
                Check("Amd.NewGlobalSupport", GpuTweaks.AddMissingDevices(upgraded, Cleanup(Card(2, false, false))) &&
                    MatchesCleanup(upgraded), "the first GPU gains support after another GPU saved the switches");
                added.InitialRecords[cleanupId] = Cleanup(Card(2, true, true), Card(1, false, false));
                added.Records[cleanupId] = Cleanup(Card(2, false, true), Card(1, true, false));
                BackupStore.Save(added, tmpJson);
                var legacyCleanup = BackupStore.LoadStrict(tmpJson);
                Check("Amd.LegacyGlobals", MatchesCleanup(legacyCleanup.InitialRecords[cleanupId]) &&
                    legacyCleanup.Records[cleanupId].AmdGroups.All(g => !g.RsrEnabled && !g.AfmfEnabled) &&
                    GpuTweaks.AmdRestoreMatches(cleanupId, legacyCleanup.Records[cleanupId], Cleanup(Card(2, false, true), Card(1, false, false))),
                    "each backup uses its own first supported values");
                restored.AmdGroups[1].BoostResolution = 80;
                Check("Amd.PerGpuBoost", !GpuTweaks.AmdRestoreMatches(cleanupId, legacyCleanup.InitialRecords[cleanupId], restored),
                    "Boost resolution still has to match on the original GPU");

                const string scaling = GpuTweaks.IdAmdScaling;
                TweakBackupRecord Scaling(int mode, bool supported, bool enabled) => new TweakBackupRecord
                {
                    AmdDisplays = new List<AmdDisplayBackup> { new AmdDisplayBackup
                    {
                        DisplayUniqueId = 1, ScalingModeSupported = true, ScalingMode = mode,
                        GpuScalingSupported = supported, GpuScalingEnabled = enabled
                    } }
                };
                BackupStore.EnsureSaved(scaling, () => Scaling(1, supported: false, enabled: true), tmpJson);
                BackupStore.EnsureSaved(scaling, () => Scaling(2, supported: true, enabled: false), tmpJson);
                var scalingBackup = BackupStore.LoadStrict(tmpJson);
                bool KeptMode(TweakBackupRecord record) => record.AmdDisplays?.Single() is
                    { ScalingModeSupported: true, ScalingMode: 1, GpuScalingSupported: true, GpuScalingEnabled: false };
                Check("Amd.ScalingInitial", KeptMode(scalingBackup.InitialRecords[scaling]), "keep initial mode and add GPU scaling");
                Check("Amd.ScalingUndo", KeptMode(scalingBackup.Records[scaling]), "keep undo mode and add GPU scaling");

                const string sync = GpuTweaks.IdAmdFreeSync;
                AmdDisplayBackup Display(ulong id, bool on) => new AmdDisplayBackup
                    { DisplayUniqueId = id, FreeSyncSupported = true, FreeSyncEnabled = on };
                BackupStore.EnsureSaved(sync, () => new TweakBackupRecord
                    { AmdDisplays = new List<AmdDisplayBackup> { Display(1, false) } }, tmpJson);
                BackupStore.EnsureSaved(sync, () => new TweakBackupRecord
                    { AmdDisplays = new List<AmdDisplayBackup> { Display(1, true), Display(2, true) } }, tmpJson);
                bool BothDisplays(bool all) => BackupStore.GetRecord(sync, tmpJson, all)?.AmdDisplays is { Count: 2 } displays &&
                    !displays[0].FreeSyncEnabled && displays[1].DisplayUniqueId == 2 && displays[1].FreeSyncEnabled;
                Check("Restore.NewDisplay", BothDisplays(true) && BothDisplays(false), "both snapshots include newly connected displays");
                var originalSync = BackupStore.GetRecord(sync, tmpJson, true)!;
                var changedSync = BackupStore.GetRecord(sync, tmpJson)!;
                changedSync.AmdDisplays!.Reverse();
                changedSync.AmdDisplays[0].ScalingMode = 2;
                bool SameSync() => GpuTweaks.AmdValues(sync, originalSync).SequenceEqual(GpuTweaks.AmdValues(sync, changedSync));
                bool sameSync = SameSync();
                changedSync.AmdDisplays[0].FreeSyncEnabled = false;
                Check("Restore.AmdRelevantValues", sameSync && !SameSync(), "ignore display order and unrelated changes");

                var nvBackup = new TweakBackupRecord { NvSettings = {
                    new NvDrsBackupEntry { SettingId = NvidiaDrs.SET_VSYNC_MODE },
                    new NvDrsBackupEntry { SettingId = NvidiaDrs.SET_VSYNC_TEAR_CONTROL, Found = true, U32Value = 1 } } };
                bool VerifyRestore(Func<uint, NvDrsBackupEntry> read, bool expected)
                {
                    const string id = GpuTweaks.IdNvVsync;
                    BackupStore.EnsureSaved(id, () => nvBackup, tmpJson);
                    var result = GpuTweaks.VerifyNvidiaRestore(id, nvBackup, false, tmpJson, read);
                    return result.Success == expected && (BackupStore.GetRecord(id, tmpJson) == null) == expected &&
                        BackupStore.GetRecord(id, tmpJson, restoreAll: true)?.NvSettings[1].U32Value == 1;
                }
                Check("Nvidia.VerifyRestore",
                    VerifyRestore(_ => throw new InvalidOperationException("read failed"), false) &&
                    VerifyRestore(key => new NvDrsBackupEntry { Found = key == NvidiaDrs.SET_VSYNC_TEAR_CONTROL }, false) &&
                    VerifyRestore(_ => new NvDrsBackupEntry { Found = true, U32Value = 1 }, false) &&
                    VerifyRestore(key => nvBackup.NvSettings.First(s => s.SettingId == key), true) &&
                    VerifyRestore(key => key == NvidiaDrs.SET_VSYNC_MODE
                        ? new NvDrsBackupEntry { Found = true, WasPredefined = true } : nvBackup.NvSettings[1], true),
                    "keep failed restores, accept deleted or default settings and preserve the baseline");
                bool validNv = GpuTweaks.HasOriginal(GpuTweaks.IdNvVsync, nvBackup);
                nvBackup.NvSettings[1].SettingId = NvidiaDrs.SET_VSYNC_MODE;
                Check("Restore.NvidiaSettingIds", validNv && !GpuTweaks.HasOriginal(GpuTweaks.IdNvVsync, nvBackup) &&
                    !GpuTweaks.HasOriginal(GpuTweaks.IdNvShaderCache, nvBackup), "refuse mismatched or duplicate settings");
            }
            finally
            {
                if (File.Exists(tmpJson)) File.Delete(tmpJson);
            }

            // A damaged backup is never overwritten and shows up as a failed restore; machine-wide values are allowlisted
            string tmpBad = Path.Combine(Path.GetTempPath(), $"untweak_sc_{Guid.NewGuid():N}.json");
            try
            {
                File.WriteAllText(tmpBad, "{damaged");
                bool refused = false;
                try { BackupStore.EnsureSaved("win.test", () => new TweakBackupRecord(), tmpBad); }
                catch (IOException) { refused = true; }
                var restoreReq = new WorkerRequest { Action = "restore", TweakIds = { "win.test" }, BackupFilePath = tmpBad };
                var badLogs = ElevationWorker.ExecuteInProcess(restoreReq).Logs;
                bool kept = refused && File.ReadAllText(tmpBad) == "{damaged" && badLogs.Count == 1 && !badLogs[0].Success;

                File.Delete(tmpBad);
                var broken = new BackupSnapshot();
                broken.Records["win.test"] = new TweakBackupRecord
                {
                    RegistryEntries = { new RegistryBackupEntry { Hive = "HKLM", SubKey = "SOFTWARE\\UntweakSelfCheck", ValueName = "HwSchMode", Existed = false } }
                };
                broken.Records[WindowsTweaks.IdPowerMode] = new TweakBackupRecord
                {
                    Power = new PowerBackupEntry { ActiveSchemeGuid = Guid.Empty.ToString(), OverlaySchemeGuid = Guid.Empty.ToString() }
                };
                broken.Records[WindowsTweaks.IdMouseSpeed] = new TweakBackupRecord();
                BackupStore.Save(broken, tmpBad);
                var foreignLogs = ElevationWorker.ExecuteInProcess(restoreReq).Logs;
                bool blocked = foreignLogs.Count == 1 && !foreignLogs[0].Success && BackupStore.Count(tmpBad) == 3;
                Check("Restore.DamagedOrForeignBackup", kept && blocked, $"kept={kept} blocked={blocked}");
                var invalid = WindowsTweaks.Restore(WindowsTweaks.IdPowerMode, true, tmpBad);
                Check("Restore.InvalidPowerPlan", !invalid.Success && BackupStore.GetRecord(WindowsTweaks.IdPowerMode, tmpBad) != null,
                    "invalid plan refused and retained");
                bool rejected = false;
                try
                {
                    BackupStore.EnsureSaved(WindowsTweaks.IdHags, () => new TweakBackupRecord
                    {
                        RegistryEntries = { new RegistryBackupEntry { Hive = "HKLM", SubKey = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers",
                            ValueName = "HwSchMode", Existed = true, Kind = "None" } }
                    }, tmpBad);
                }
                catch (IOException) { rejected = true; }
                Check("Backup.UnrestorableValue", rejected && BackupStore.Count(tmpBad) == 3, "reject before creating an undo record");
                Check("Restore.EmptyRecord", !WindowsTweaks.Restore(WindowsTweaks.IdMouseSpeed, true, tmpBad).Success &&
                    BackupStore.GetRecord(WindowsTweaks.IdMouseSpeed, tmpBad) != null, "incomplete undo retained");
                bool Refused(string json)
                {
                    File.WriteAllText(tmpBad, json);
                    try { BackupStore.LoadStrict(tmpBad); return false; }
                    catch (IOException) { return File.ReadAllText(tmpBad) == json; }
                }
                Check("Backup.MissingFields", Refused("{\"InitialRecords\":null,\"Records\":{}}") &&
                    Refused("""{"Records":{"win.tips_ads":{"RegistryEntries":[null]}}}""") &&
                    Refused("{\"Records\":{\"win.hags\":{\"RegistryEntries\":[{\"Kind\":\"DWord\",\"DwordValue\":1}]}}}"),
                    "missing existence flag cannot authorize deleting a value");
                Check("Backup.MissingOriginals",
                    Refused("""{"Records":{"win.mouse_accel":{"Mouse":{}}}}""") &&
                    Refused("""{"Records":{"win.mouse_accel":{"Mouse":{"Threshold1":0,"Threshold2":0}}}}""") &&
                    Refused("""{"Records":{"win.accessibility_popups":{"Accessibility":{"StickySaved":true,"FilterSaved":true,"ToggleSaved":true}}}}""") &&
                    Refused("""{"Records":{"nv.max_fps":{"NvSettings":[{"SettingId":277041154}]}}}""") &&
                    Refused("""{"Records":{"amd.anti_lag":{"AmdGroups":[{"GpuUniqueId":1,"AntiLagSupported":true}]}}}""") &&
                    Refused("""{"Records":{"amd.freesync":{"AmdDisplays":[{"DisplayUniqueId":1,"FreeSyncSupported":true}]}}}"""),
                    "missing numbers and switches are not zero or false");
                File.WriteAllText(tmpBad, """{"Records":{"win.mouse_accel":{"Mouse":{"Threshold1":0,"Threshold2":0,"Speed":0}}}}""");
                Check("Backup.ExplicitZeros", BackupStore.GetRecord(WindowsTweaks.IdMouseAccel, tmpBad)?.Mouse is
                    { Threshold1: 0, Threshold2: 0, Speed: 0 }, "explicit zeros are valid");
            }
            finally
            {
                if (File.Exists(tmpBad)) File.Delete(tmpBad);
            }

            // Per-user items never go to the elevated process; a worker that dies fails every requested item
            var splitReq = new WorkerRequest
            {
                Action = "apply",
                TweakValues = { [WindowsTweaks.IdHags] = "true", [WindowsTweaks.IdMouseAccel] = "false", [GpuTweaks.IdNvVsync] = "on" }
            };
            var adminPart = ElevationWorker.SelectItems(splitReq, needsAdmin: true).TweakValues;
            var userPart = ElevationWorker.SelectItems(splitReq, needsAdmin: false).TweakValues;
            var deadLogs = ElevationWorker.Failed(splitReq, "x").Logs;
            Check("Worker.SplitAndFailure",
                adminPart.Count == 2 && userPart.Count == 1 && userPart.ContainsKey(WindowsTweaks.IdMouseAccel) && deadLogs.Count == 3 && deadLogs.All(l => !l.Success),
                $"admin=[{string.Join(",", adminPart.Keys)}] user=[{string.Join(",", userPart.Keys)}] failed={deadLogs.Count}");
            // CPU families by name, laptop X3D and i5 without efficiency cores included
            string[] x3dYes = { "AMD Ryzen 9 9950X3D 16-Core Processor", "AMD Ryzen 9 7950X3D 16-Core Processor", "AMD Ryzen 9 7945HX3D with Radeon Graphics", "AMD Ryzen 9 9955HX3D 16-Core Processor" };
            string[] hybridYes = { "12th Gen Intel(R) Core(TM) i5-12600K", "12th Gen Intel(R) Core(TM) i5-12450H", "12th Gen Intel(R) Core(TM) i5-1240P", "13th Gen Intel(R) Core(TM) i5-13400F", "Intel(R) Core(TM) Ultra 7 265KF", "Intel(R) Core(TM) 7 240H", "12th Gen Intel(R) Core(TM) i3-1215U" };
            string[] hybridNo = { "12th Gen Intel(R) Core(TM) i5-12400F", "12th Gen Intel(R) Core(TM) i5-12490F", "Intel(R) Core(TM) i7-10700K", "12th Gen Intel(R) Core(TM) i3-12100F" };
            var badCpus = x3dYes.Where(n => !SystemChecker.IsDualCcdX3D(n))
                .Concat(new[] { "AMD Ryzen 7 9800X3D 8-Core Processor" }.Where(SystemChecker.IsDualCcdX3D))
                .Concat(hybridYes.Where(n => !SystemChecker.IsHybridCore(n)))
                .Concat(hybridNo.Where(SystemChecker.IsHybridCore)).ToList();
            Check("Cpu.NamePatterns", badCpus.Count == 0, $"bad=[{string.Join(",", badCpus)}]");
            var cpuNames = new Dictionary<string, string>
            {
                ["AMD Ryzen 9 9950X3D 16-Core Processor"] = "Ryzen 9 9950X3D",
                ["AMD Ryzen 9 7945HX3D with Radeon Graphics"] = "Ryzen 9 7945HX3D",
                ["AMD Ryzen 7 7840HS w/ Radeon 780M Graphics"] = "Ryzen 7 7840HS",
                ["AMD Ryzen Threadripper PRO 5995WX 64-Cores"] = "Ryzen Threadripper PRO 5995WX",
                ["AMD FX(tm)-8350 Eight-Core Processor"] = "FX-8350",
                ["Intel(R) Core(TM) Ultra 7 265KF"] = "Ultra 7 265KF",
                ["Intel(R) Xeon(R) CPU E5-2680 v4 @ 2.40GHz"] = "Intel(R) Xeon(R) CPU E5-2680 v4 @ 2.40GHz"
            };
            var badNames = cpuNames.Where(n => SystemChecker.ShortenCpuName(n.Key) != n.Value).Select(n => SystemChecker.ShortenCpuName(n.Key)).ToList();
            Check("Cpu.ShortNames", badNames.Count == 0, $"bad=[{string.Join(",", badNames)}]");

            const string NtfsOn = "NTFS DisableDeleteNotify = 0  (Enabled)\r\nReFS DisableDeleteNotify = ";
            Check("Rebar.OnlySupportedCards",
                new[] { "RTX 5060 Ti", "RTX 3050 Laptop GPU", "NVIDIA RTX A2000", "RX 5700 XT", "RX 9070", "Intel(R) Arc(TM) B580 Graphics", "Intel(R) Arc(TM) A370M Graphics" }.All(SystemChecker.SupportsRebar) &&
                !new[] { "GTX 1660", "RTX 2060", "Quadro RTX 4000", "RX 580", "AMD Radeon(TM) Graphics", "Intel(R) UHD Graphics 770", "Intel(R) Arc(TM) 140V GPU", "Intel(R) Arc(TM) B390 GPU", "" }.Any(SystemChecker.SupportsRebar),
                "no BIOS advice for cards without the feature");
            Check("Trim.NtfsLineDecides",
                SystemChecker.ParseTrimEnabled(NtfsOn + "1") == true && SystemChecker.ParseTrimEnabled(NtfsOn + "0") == true &&
                SystemChecker.ParseTrimEnabled("NTFS DisableDeleteNotify = 1\r\nReFS DisableDeleteNotify = 0") == false &&
                SystemChecker.ParseTrimEnabled("DisableDeleteNotify = 1") == false &&
                SystemChecker.ParseTrimEnabled("ReFS DisableDeleteNotify = 0") == null &&
                SystemChecker.ParseTrimEnabled("Access is denied.") == null && SystemChecker.ParseTrimEnabled("") == null,
                "unknown unless NTFS or the legacy value is present");
            Check("Restore.NvidiaMissingSetting",
                NvidiaDrs.RestoreResult(true, NvidiaDrs.NVAPI_SETTING_NOT_FOUND) != NvidiaDrs.NVAPI_OK &&
                NvidiaDrs.RestoreResult(false, NvidiaDrs.NVAPI_SETTING_NOT_FOUND) == NvidiaDrs.NVAPI_OK &&
                NvidiaDrs.RestoreResult(false, -1) == -1, "only an already absent override can be ignored");

            // Synthetic Windows 10 + Intel Hybrid compatibility guards
            var simWin10 = new SystemProfile
            {
                OsBuild = 19045,
                IsIntelHybrid = true,
                ActivePowerPlanGuid = WindowsTweaks.BalancedSchemeGuid
            };
            SystemChecker.BuildCheckCards(simWin10, zh: true);
            Check("RefreshRate.Unknown", simWin10.Checks.Exists(c => c.Id == "refresh_rate" &&
                c.Severity == CheckSeverity.Neutral && c.ValueText == "未能检测" &&
                c.ActionLabelKey == null && c.HelpKey == null), "0/0 Hz");
            var simPow = simWin10.Checks.FirstOrDefault(c => c.Id == "power_plan");
            var simTweaks = WindowsTweaks.BuildDescriptors(simWin10);
            var simWinOpt = simTweaks.FirstOrDefault(t => t.Id == WindowsTweaks.IdWindowedGameOpt);
            var simTips10 = simTweaks.FirstOrDefault(t => t.Id == WindowsTweaks.IdTipsAds);
            var simHags10 = simTweaks.FirstOrDefault(t => t.Id == WindowsTweaks.IdHags);
            var cap = new TweakDescriptor { ControlKind = TweakControlKind.FpsCap };
            var plan = simTweaks.First(t => t.Id == WindowsTweaks.IdPowerMode);
            const string reqPath = @"C:\Temp\untweak_req_a.json", resPath = @"C:\Temp\untweak_res_b.json";
            Check("Worker.Paths", ElevationWorker.ValidWorkerPaths(reqPath, resPath) &&
                !ElevationWorker.ValidWorkerPaths(reqPath, @"C:\Temp\other.json") &&
                !ElevationWorker.ValidWorkerPaths(reqPath, @"C:\Other\untweak_res_b.json") &&
                ElevationWorker.ValidBackupPath(@"C:\Users\Other\Untweak\backup_snapshot.json") &&
                ElevationWorker.ValidBackupPath(@"C:\Users\a..b\Untweak\backup_snapshot.json") &&
                !ElevationWorker.ValidBackupPath(@"C:\Temp\Untweak\..\backup_snapshot.json") &&
                !ElevationWorker.ValidBackupPath(@"C:\Temp\backup_snapshot.json"),
                "only paired worker files and a full Untweak backup path are allowed");
            string requestFile = Path.Combine(Path.GetTempPath(), $"untweak_req_{Guid.NewGuid():N}.json");
            string responseFile = Path.Combine(Path.GetTempPath(), $"untweak_res_{Guid.NewGuid():N}.json");
            try
            {
                var request = new WorkerRequest { Action = "apply", Language = "zh-CN", BackupFilePath = @"C:\Temp\Untweak\backup_snapshot.json" };
                byte[] bytes = JsonFile.ToBytes(request);
                string hash = ElevationWorker.ComputeSha256Hex(bytes);
                JsonFile.SaveBytesAtomic(requestFile, bytes);
                var decoded = JsonFile.FromBytes<WorkerRequest>(bytes);
                Check("Worker.Hash", decoded?.Action == request.Action && decoded.BackupFilePath == request.BackupFilePath &&
                    ElevationWorker.RunWorkerMain(requestFile, responseFile, hash.ToUpperInvariant()) == 0 &&
                    JsonFile.Read<WorkerResponse>(responseFile)?.Success == true, "accept matching bytes and restore request");
                JsonFile.TryDelete(responseFile);
                bool Rejected(string value) => ElevationWorker.RunWorkerMain(requestFile, responseFile, value) == 2 &&
                    !File.Exists(responseFile);
                Check("Worker.InvalidHash", Rejected("") && Rejected(new string('g', 64)), "reject missing or malformed hash");
                bytes[Array.IndexOf(bytes, (byte)'z')] = (byte)'x';
                File.WriteAllBytes(requestFile, bytes);
                Check("Worker.Tampered", Rejected(hash), "reject a one-byte change without writing a response");
            }
            finally
            {
                JsonFile.TryDelete(requestFile);
                JsonFile.TryDelete(responseFile);
            }
            Check("Worker.RejectInvalidValues", !ElevationWorker.Accepts(simWinOpt, "true") &&
                !ElevationWorker.Accepts(null, "true") && !ElevationWorker.Accepts(simHags10, "treu") &&
                ElevationWorker.Accepts(plan, "balanced") && !ElevationWorker.Accepts(plan, "unknown") &&
                ElevationWorker.Accepts(cap, "0") && ElevationWorker.Accepts(cap, "300") &&
                !ElevationWorker.Accepts(cap, "29") && !ElevationWorker.Accepts(cap, "1001") &&
                !ElevationWorker.ExecuteInProcess(new WorkerRequest { Action = "unknown" }).Success,
                "locked, unknown and invalid requests cannot change settings");
            bool guardsOk = simPow?.Severity == CheckSeverity.Warn &&
                            simPow?.HelpKey == "ChkPowerPlanHybridWin10Guide" &&
                            simWinOpt?.IsLocked == true &&
                            simWinOpt?.LockReasonKey == "LockReasonWin11Only" &&
                            simHags10?.DefaultValue == "false" &&
                            simTips10?.HelpKey == "TwWinTipsAdsHelpWin10";
            Check("Win10.CompatibilityGuards", guardsOk,
                $"powSev={simPow?.Severity} powHelp={simPow?.HelpKey} winOptLocked={simWinOpt?.IsLocked}:{simWinOpt?.LockReasonKey} hagsDefault={simHags10?.DefaultValue} tipsHelp={simTips10?.HelpKey}");

            // Old Win10 (<2004) HAGS lock + AMD dual-CCD X3D protection guards
            var simOldWin10 = new SystemProfile { OsBuild = 18363 };
            var oldWin10Tweaks = WindowsTweaks.BuildDescriptors(simOldWin10);
            var oldHags = oldWin10Tweaks.FirstOrDefault(t => t.Id == WindowsTweaks.IdHags);
            var simX3D = new SystemProfile { OsBuild = 26100, IsAmdDualCcdX3D = true };
            var x3dTweaks = WindowsTweaks.BuildDescriptors(simX3D);
            var x3dPower = x3dTweaks.FirstOrDefault(t => t.Id == WindowsTweaks.IdPowerMode);
            var x3dDvr = x3dTweaks.FirstOrDefault(t => t.Id == WindowsTweaks.IdGameDvr);
            var x3dTips = x3dTweaks.FirstOrDefault(t => t.Id == WindowsTweaks.IdTipsAds);
            var x3dGameMode = x3dTweaks.FirstOrDefault(t => t.Id == WindowsTweaks.IdGameMode);
            var x3dGameBar = x3dTweaks.FirstOrDefault(t => t.Id == WindowsTweaks.IdGameBarShortcut);
            bool x3dPowerNoLegacy = x3dPower != null && !x3dPower.Options.Any(o => o.Value == "high" || o.Value == "ultimate");
            bool x3dGameModeOk = x3dGameMode != null && (x3dGameMode.CurrentValue != "true" || (x3dGameMode.IsLocked && x3dGameMode.LockReasonKey == "LockReasonDualCcd"));
            bool osX3dOk = oldHags?.IsLocked == true && oldHags.LockReasonKey == "LockReasonWin10_2004Only" &&
                           x3dPower?.HelpKey == "TwWinPowerHelpX3D" && x3dPowerNoLegacy &&
                           x3dDvr?.HelpKey == "TwWinGameDvrHelpX3D" &&
                           x3dTips?.HelpKey == "TwWinTipsAdsHelpWin11" &&
                           x3dGameBar?.IsLocked == true &&
                           x3dGameModeOk;
            Check("OsAndX3D.Guards", osX3dOk,
                $"oldHags={oldHags?.IsLocked}:{oldHags?.LockReasonKey} x3dPow={x3dPower?.HelpKey}/noLegacy={x3dPowerNoLegacy} x3dDvr={x3dDvr?.HelpKey} x3dTips={x3dTips?.HelpKey} x3dGm={x3dGameMode?.CurrentValue}:{x3dGameMode?.IsLocked} gbLocked={x3dGameBar?.IsLocked}");

            // The VRR to-do goes away when the driver says no display can do it, and stays when one can
            CheckItem VrrCard(bool displayCanDoIt)
            {
                var sim = new SystemProfile { GpuVendor = GpuVendor.Nvidia, NvapiAvailable = true, GsyncSupported = displayCanDoIt };
                SystemChecker.BuildCheckCards(sim, zh: true);
                return sim.Checks.First(c => c.Id == "vrr");
            }
            Check("Vrr.TodoOnlyIfPossible", VrrCard(false).ActionLabelKey == null && VrrCard(true).ActionLabelKey != null,
                $"unsupported='{VrrCard(false).ValueText}' supported='{VrrCard(true).ValueText}'");

            var simGpuProfile = new SystemProfile { PrimaryMaxHz = 300 };
            string Picked(string first, string second, bool firstWins = false)
            {
                var sim = new SystemProfile();
                SystemChecker.SelectGpu(sim, new[] { first, second }.Select(n => (n, string.Empty, "id of " + n)));
                return sim.GpuDeviceId == "id of " + (firstWins ? first : second) ? $"{sim.GpuVendor} {sim.GpuShortName}" : "wrong device";
            }
            const string amdIgpu = "AMD Radeon(TM) Graphics", intelIgpu = "Intel(R) UHD Graphics 770", rx = "AMD Radeon RX 7800 XT", arc = "Intel(R) Arc(TM) B580 Graphics", rtx = "NVIDIA GeForce RTX 5060 Ti";
            var picks = new[]
            {
                Picked(amdIgpu, rx), Picked(rx, amdIgpu, true), Picked(intelIgpu, arc), Picked(arc, intelIgpu, true), Picked(amdIgpu, arc),
                Picked(amdIgpu, rtx), Picked("Virtual Display Adapter", intelIgpu), Picked("Microsoft Basic Display Adapter", amdIgpu), Picked(intelIgpu, "AMD Radeon VII"),
                Picked(intelIgpu, "Intel(R) Arc(TM) Pro B50 Graphics"), Picked(amdIgpu, "AMD Radeon RX Vega 64"), Picked(amdIgpu, "AMD Radeon Pro W6800")
            };
            Check("Gpu.DiscreteFirst", picks.SequenceEqual(new[]
            {
                "Amd RX 7800 XT", "Amd RX 7800 XT", "Intel Arc B580", "Intel Arc B580", "Intel Arc B580",
                "Nvidia RTX 5060 Ti", "Intel UHD Graphics 770", "Amd Radeon", "Amd Radeon VII", "Intel Arc Pro B50", "Amd RX Vega 64", "Amd Radeon Pro W6800"
            }), string.Join(" | ", picks));
            var radeon8060 = ("AMD Radeon(TM) 8060S", "AMD", "igpu1");
            var rtx4070 = ("NVIDIA GeForce RTX 4070", "NVIDIA", "dgpu1");
            foreach (var cards in new[] { new[] { radeon8060, rtx4070 }, new[] { rtx4070, radeon8060 } })
            {
                var sim = new SystemProfile();
                SystemChecker.SelectGpu(sim, cards);
                Check("Gpu.8060S", !sim.GpuIsIntegrated && sim.GpuShortName == "RTX 4070" && sim.IntegratedGpuName == "Radeon 8060S",
                    $"first={cards[0].Item1}, primary={sim.GpuShortName}, integrated={sim.IntegratedGpuName}");
            }
            Check("Gpu.DiscreteS", Picked(amdIgpu, "AMD Radeon RX 7700S") == "Amd RX 7700S", "RX 7700S");
            foreach (var (name, cpu, expected) in new[] {
                (intelIgpu, "", "UHD Graphics 770"), ("Intel(R) UHD Graphics", "", "UHD Graphics"),
                ("Intel(R) Iris(R) Xe Graphics", "", "Iris Xe Graphics"), ("Intel(R) Arc(TM) 140V GPU (16GB)", "", "Arc 140V"),
                ("AMD Radeon 780M Graphics", "", "Radeon 780M"), ("AMD Radeon(TM) 780M", "", "Radeon 780M"),
                ("AMD Radeon(TM) 8060S Graphics", "", "Radeon 8060S"),
                (amdIgpu, "AMD Ryzen 7 7840HS w/ Radeon 780M Graphics", "Radeon 780M"),
                (amdIgpu, "AMD RYZEN AI MAX+ 395 w/ Radeon 8060S", "Radeon 8060S"), (amdIgpu, "AMD Ryzen 5 5600G with Radeon Graphics", "Radeon"), (amdIgpu, "AMD Ryzen 5 7600 6-Core Processor", "Radeon")
            })
            {
                var sim = new SystemProfile();
                SystemChecker.SelectGpu(sim, new[] { (name, "", "igpu") }, cpu);
                SystemChecker.BuildCheckCards(sim, false);
                bool ok = sim.GpuIsIntegrated && sim.GpuShortName == expected && sim.IntegratedGpuName == expected &&
                    (expected != "Radeon" || sim.Checks.Exists(c => c.Id == "gpu" && c.ValueText == "Radeon integrated graphics"));
                sim = new SystemProfile();
                SystemChecker.SelectGpu(sim, new[] { (rtx, "", "nv"), (name, "", "igpu") }, cpu);
                Check("Gpu.Integrated", ok && !sim.GpuIsIntegrated && sim.IntegratedGpuName == expected, name + " " + cpu + " -> " + sim.IntegratedGpuName);
            }
            var nvSim = new List<TweakDescriptor>
            {
                new TweakDescriptor { Id = GpuTweaks.IdNvGsync, SelectedValue = "off" },
                new TweakDescriptor { Id = GpuTweaks.IdNvVsync, SelectedValue = "app" },
                new TweakDescriptor { Id = GpuTweaks.IdNvMaxFps, SelectedValue = "0" }
            };
            GpuTweaks.UpdateDynamicRecommendations(nvSim, simGpuProfile);
            bool nvOffOk = nvSim[1].RecommendedValue == "app" && nvSim[2].RecommendedValue == "0";
            nvSim[0].SelectedValue = "fullscreen";
            GpuTweaks.UpdateDynamicRecommendations(nvSim, simGpuProfile);
            bool nvOnOk = nvSim[1].RecommendedValue == "on" && nvSim[2].RecommendedValue == "297";
            nvSim[0].SelectedValue = "off";
            GpuTweaks.UpdateDynamicRecommendations(nvSim, simGpuProfile);
            bool nvBackOffOk = nvSim[1].RecommendedValue == "app" && nvSim[2].RecommendedValue == "0";

            var amdSim = new List<TweakDescriptor>
            {
                new TweakDescriptor { Id = GpuTweaks.IdAmdFreeSync, SelectedValue = "true" },
                new TweakDescriptor { Id = GpuTweaks.IdAmdVsync, SelectedValue = "1" },
                new TweakDescriptor { Id = GpuTweaks.IdAmdFrtc, SelectedValue = "0" }
            };
            GpuTweaks.UpdateDynamicRecommendations(amdSim, simGpuProfile);
            bool amdOnOk = amdSim[1].RecommendedValue == "3" && amdSim[2].RecommendedValue == "297";
            amdSim[0].SelectedValue = "false";
            GpuTweaks.UpdateDynamicRecommendations(amdSim, simGpuProfile);
            bool amdOffOk = amdSim[1].RecommendedValue == "1" && amdSim[2].RecommendedValue == "0";
            Check("Gpu.DynamicRecommendations", nvOffOk && nvOnOk && nvBackOffOk && amdOnOk && amdOffOk,
                $"nvOff={nvOffOk} nvOn={nvOnOk} nvBack={nvBackOffOk} amdOn={amdOnOk} amdOff={amdOffOk}");

            var staleGsync = new SystemProfile { NvapiAvailable = true, GsyncConfigured = true, PrimaryMaxHz = 144 };
            SystemChecker.BuildCheckCards(staleGsync, zh: false);
            var withoutSwitch = nvSim.Skip(1).ToList();
            GpuTweaks.UpdateDynamicRecommendations(withoutSwitch, staleGsync);
            bool noSync = staleGsync.Checks.Single(c => c.Id == "vrr").Severity == CheckSeverity.Neutral &&
                nvSim[1].RecommendedValue == "app" && nvSim[2].RecommendedValue == "0";
            staleGsync.GsyncSupported = true;
            GpuTweaks.UpdateDynamicRecommendations(withoutSwitch, staleGsync);
            Check("Gpu.UnsupportedGsync", noSync && nvSim[1].RecommendedValue == "on" && nvSim[2].RecommendedValue == "141",
                "a saved driver preference needs a compatible display");

            nvSim[0].SelectedValue = "fullscreen";
            amdSim[0].SelectedValue = "true";
            bool CapsMatch(int hz, string capValue)
            {
                simGpuProfile.PrimaryMaxHz = hz;
                GpuTweaks.UpdateDynamicRecommendations(nvSim, simGpuProfile);
                GpuTweaks.UpdateDynamicRecommendations(amdSim, simGpuProfile);
                return nvSim[2].RecommendedValue == capValue && amdSim[2].RecommendedValue == capValue;
            }
            Check("Gpu.RefreshRateLimits", CapsMatch(50, "47") && CapsMatch(59, "56") && CapsMatch(33, "30") &&
                CapsMatch(30, "") && CapsMatch(0, "") && CapsMatch(1004, ""), "skip unavailable caps");
            CheckDisplays(Check);
            Check("Instance.Window", IsInstanceWindow("Untweak", "Untweak (1)") &&
                !IsInstanceWindow("Untweak", "Explorer") && !IsInstanceWindow("Other", "Untweak"),
                "allow renamed copies and exclude File Explorer");
            Check("PresentMon.ExitBeforeF11", CheckWorkerExitBeforeF11(), "release F11 and ignore stale failures");
            Check("Gpu.IntelApp", new[] { "Intel® Graphics Software", "Intel® Arc™ Control", "AppUp.IntelGraphicsExperience_8j3eq9eme6ctt!App",
                    @"{6D809377}\Intel\Intel Graphics Software\IntelGraphicsSoftware.exe" }.All(GpuTweaks.IsIntelGraphicsApp) &&
                !new[] { "Intel® Driver & Support Assistant", "IntelliJ IDEA", "Intel® Graphics Performance Analyzers", "NVIDIA App" }.Any(GpuTweaks.IsIntelGraphicsApp),
                $"installed: {GpuTweaks.FindIntelGraphicsApp() ?? "no"}");

            var sbBefore = new System.Text.StringBuilder();
            var sbAfter = new System.Text.StringBuilder();
            sbBefore.AppendLine("Application,SwapChainAddress,MsBetweenPresents,DisplayLatency,MsGPUBusy,MsCPUBusy");
            sbAfter.AppendLine("Application,SwapChainAddress,MsBetweenPresents,MsUntilDisplayed,MsGPUBusy,MsCPUBusy"); // The bundled PresentMon's default name
            // Add decoy smaller swapchain (20 rows) to verify largest swapchain is chosen
            for (int i = 0; i < 20; i++)
            {
                sbBefore.AppendLine("game.exe,0xDECOY,50.0,NA,1.0,1.0");
                sbAfter.AppendLine("game.exe,0xDECOY,50.0,NA,1.0,1.0");
            }
            // Approximately one minute each, with exactly 1% slow frames.
            for (int i = 0; i < 6600; i++)
            {
                double bFt = i < 60 ? 20.0 : 10.0;
                double aFt = i < 66 ? 16.0 : 9.0;
                string bLat = (i % 5 == 0) ? "NA" : "18.0";
                string aLat = (i % 5 == 0) ? "NA" : "15.0";
                if (i < 6000) sbBefore.AppendLine(FormattableString.Invariant($"game.exe,0xMAIN,{bFt:F2},{bLat},6.0,5.0"));
                sbAfter.AppendLine(FormattableString.Invariant($"game.exe,0xMAIN,{aFt:F2},{aLat},6.0,4.5"));
            }
            var mBefore = PresentMonService.ComputeMetricsFromReader(new StringReader(sbBefore.ToString()));
            var mAfter = PresentMonService.ComputeMetricsFromReader(new StringReader(sbAfter.ToString()));
            bool mathOk = false;
            string mathDetail = "null";
            if (mBefore != null && mAfter != null)
            {
                var cmp = PresentMonService.Compare(mBefore, mAfter);
                mathOk = mBefore.FrameCount == 6000 &&
                         Math.Abs(mBefore.OnePercentLowFps - 50.0) < 0.01 &&
                         Math.Abs(mBefore.P99FrameTimeMs - 10.0) < 0.01 &&
                         mBefore.DisplayLatencyMs.HasValue && Math.Abs(mBefore.DisplayLatencyMs.Value - 18.0) < 0.01 &&
                         cmp.GpuFrameTime.IsNoChange &&
                         cmp.DisplayLatency.DeltaPercentRounded < -10 &&
                         cmp.OverallVerdict == VerifyVerdict.Better;
                mathDetail = $"n={mBefore.FrameCount} avgB={mBefore.AvgFps:F1} avgA={mAfter.AvgFps:F1} 1lowB={mBefore.OnePercentLowFps:F1} latB={mBefore.DisplayLatencyMs:F1} overall={cmp.OverallVerdict}:{cmp.OverallDeltaRounded}%";
            }
            Check("PresentMon.CsvMathAndCompare", mathOk, mathDetail);
            var previous = new VerifyStoreState { Before = mBefore, After = mAfter };
            VerifyStoreState ReloadResults() => JsonFile.FromString<VerifyStoreState>(JsonFile.ToSingleLineString(previous))!;
            bool legacyResults = ReloadResults() is { HasResults: true, AfterOutdated: false };
            previous.AfterOutdated = true;
            Check("VerifyStore.AfterOutdated", legacyResults && ReloadResults() is
                { AfterOutdated: true, Before.FrameCount: 6000, After.FrameCount: 6600 },
                "retain both measurements and remember later changes across restarts");
            var bootUtc = DateTime.UtcNow;
            var pending = new VerifyStoreState { PendingRebootBootId = 42, PendingRebootBootUtc = bootUtc.ToString("o") };
            bool sameBoot = VerifyStore.IsSameBoot(pending, 42, bootUtc.AddHours(2));
            bool restarted = !VerifyStore.IsSameBoot(pending, 43, bootUtc);
            pending.PendingRebootBootId = null;
            Check("VerifyStore.BootIdIgnoresClockShift", sameBoot && restarted &&
                VerifyStore.IsSameBoot(pending, 42, bootUtc.AddSeconds(10)) &&
                !VerifyStore.IsSameBoot(pending, 42, bootUtc.AddHours(2)),
                "prefer boot ID over clock changes and use boot time for older files");
            bool SameMetrics(string name, string suffix = "")
            {
                var csv = sbBefore.ToString().Replace("game.exe", name).Replace(",5.0", ",5.0" + suffix);
                var metrics = PresentMonService.ComputeMetricsFromReader(new StringReader(csv));
                return metrics != null && metrics.FrameCount == 6000 &&
                    metrics.AvgFps == mBefore?.AvgFps && metrics.DisplayLatencyMs == mBefore?.DisplayLatencyMs;
            }
            Check("PresentMon.ApplicationName", SameMetrics("\"game,release.exe\"") && SameMetrics("game,release.exe") &&
                SameMetrics("\"game,release.exe\"", ",") && SameMetrics("game,release.exe", ","),
                "quoted and unquoted comma with or without a trailing separator");
            VerifyRunMetrics? Sample(int frames, int ms) => PresentMonService.ComputeMetricsFromReader(
                new StringReader("MsBetweenPresents\n" + string.Concat(Enumerable.Repeat(ms + "\n", frames))));
            Check("PresentMon.Duration", Sample(100, 10) == null && Sample(99, 600) == null &&
                Sample(100, 589) == null && Sample(100, 590) != null && Sample(100, 591) != null,
                "require at least 100 frames covering 59 seconds");
            var missing = PresentMonService.ComputeMetricsFromReader(new StringReader(sbAfter.ToString().Replace(",6.0,4.5", ",NA,NA")));
            var partial = missing != null && mBefore != null ? PresentMonService.Compare(mBefore, missing) : null;
            Check("PresentMon.MissingSamples", partial != null && !partial.CpuFrameTime.Available && !partial.GpuFrameTime.Available &&
                partial.DisplayLatency.Available && partial.AvgFps.Available, "unavailable measurements do not show a 100% drop");
            var damaged = PresentMonService.Compare(
                new VerifyRunMetrics { AvgFps = 0.000001, OnePercentLowFps = 40, DisplayLatencyMs = double.PositiveInfinity },
                new VerifyRunMetrics { AvgFps = 150, OnePercentLowFps = 60, DisplayLatencyMs = 5 });
            Check("PresentMon.InvalidComparison", !damaged.AvgFps.Available && !damaged.DisplayLatency.Available &&
                !damaged.P99FrameTime.Available && damaged.OnePercentLow.DeltaPercentRounded == 50 &&
                damaged.OverallVerdict == VerifyVerdict.InsufficientData, "skip invalid samples without losing valid readings");
            var valid = new VerifyRunMetrics { AvgFps = 100, OnePercentLowFps = 75 };
            var noLow = new VerifyRunMetrics { AvgFps = 125 };
            Check("PresentMon.InsufficientData",
                PresentMonService.Compare(valid, noLow).OverallVerdict == VerifyVerdict.InsufficientData &&
                PresentMonService.Compare(noLow, valid).OverallVerdict == VerifyVerdict.InsufficientData &&
                PresentMonService.Compare(valid, valid).OverallVerdict == VerifyVerdict.NoChange,
                "missing core readings differ from stable results; optional samples can be absent");

            static (string? Line, bool TimedOut, string? Error) ReadOutcome(TextReader reader) =>
                VerifySessionController.ReadLineWithTimeoutAsync(reader, 0).GetAwaiter().GetResult();

            using var input = new StringReader("STARTED");
            var line = ReadOutcome(input);
            var eof = ReadOutcome(input);
            var timeout = ReadOutcome(new SelfCheckReader(new TaskCompletionSource<string?>().Task));
            var failure = ReadOutcome(new SelfCheckReader(Task.FromException<string?>(new IOException("read failed"))));
            Check("PresentMon.ReadLineOutcome",
                line == ("STARTED", false, null) && eof == (null, false, null) &&
                timeout == (null, true, null) && failure.Line == null && !failure.TimedOut &&
                failure.Error?.Contains("read failed") == true,
                $"line={line} eof={eof} timeout={timeout} failure={failure}");

            using (var asked = new ManualResetEventSlim())
            using (var answer = new ManualResetEventSlim())
            {
                bool answered = false; // Stays false if the start does not return before the prompt is answered
                var session = new VerifySessionController(_ =>
                {
                    asked.Set();
                    answered = answer.Wait(5000);
                    return Process.GetCurrentProcess();
                });
                var start = session.StartAndWaitReadyAsync();
                asked.Wait(5000);
                session.Dispose();
                answer.Set();
                bool ended = start.Wait(10000) && start.Result == StartWaitResult.Failed;
                Check("PresentMon.CancelDuringPrompt", answered && ended, $"callerFree={answered} lateYesIgnored={ended}");
            }

            var profile = SystemChecker.RunAll(zh: true);
            // Even with the memory range of this PC's own card
            var integrated = new SystemProfile { GpuVendor = GpuVendor.Amd, GpuIsIntegrated = true, GpuShortName = amdIgpu, GpuDeviceId = profile.GpuDeviceId };
            SystemChecker.DetectRebar(integrated);
            Check("Rebar.OnlyRealCards", !integrated.RebarEnabled && !integrated.RebarCheckSupported &&
                (!profile.RebarCheckSupported || profile.GpuDeviceId.StartsWith("PCI\\")), $"ownCard={profile.RebarEnabled} {profile.GpuDeviceId}");
            var winList = WindowsTweaks.BuildDescriptors(profile);
            var gpuList = GpuTweaks.BuildDescriptors(profile);
            var missingDescKeys = new List<string>();
            void RequireKey(string? key, string ownerId)
            {
                if (!string.IsNullOrEmpty(key) && !zhDict.Contains(key!))
                    missingDescKeys.Add($"{ownerId}:{key}");
            }
            foreach (var d in winList.Concat(gpuList))
            {
                RequireKey(d.GroupKey, d.Id);
                RequireKey(d.TitleKey, d.Id);
                RequireKey(d.HelpKey, d.Id);
                RequireKey(d.DefaultDisplayKey, d.Id);
                RequireKey(d.LockReasonKey, d.Id);
                foreach (var opt in d.Options)
                    RequireKey(opt.LabelKey, d.Id);
            }
            Check("DescriptorKeys.ExistInLocalization", missingDescKeys.Count == 0,
                $"missing=[{string.Join(",", missingDescKeys)}]");

            // Multi-line help strings must preserve line breaks (xml:space="preserve")
            string[] multiLine =
            {
                "ChkDisplayPortGuide", "HomeVrrGuideNvMain", "HomeVrrGuideNv", "HomeVrrGuideAmd", "HomeVrrGuideOther", "HomeRestoreGuide", "TipNvidiaAppGuide", "TwWinGameBarShortcutHelp", "TwNvVsyncHelp",
                "TwNvScalingHelp", "TwNvScalingDeviceHelp", "TwNvTexHelp", "TwNvVkHelp", "VerifyMeasureHelp", "VerifyResultHelpBody"
            };
            int Paragraphs(ResourceDictionary dict, string key) => DisplayText.SplitParagraphs(dict[key]?.ToString()).Count;
            var badBreaks = multiLine.Where(k => Paragraphs(zhDict, k) < 2 || Paragraphs(zhDict, k) != Paragraphs(enDict, k)).ToList();
            Check("HelpPopup.PreservedLineBreaks", badBreaks.Count == 0, $"bad=[{string.Join(",", badBreaks)}]");

            // What the pages do with clicks and with newly read data
            ViewModelChecks.Run(Check);

            lines.Add($"[INFO] OS={profile.OsCaption} Desktop={profile.IsDesktop} Fresh={profile.IsFreshInstall}");
            lines.Add($"[INFO] CPU={profile.CpuShortName} DualCcdX3D={profile.IsAmdDualCcdX3D} IntelHybrid={profile.IsIntelHybrid}");
            lines.Add($"[INFO] Display={profile.PrimaryWidth}x{profile.PrimaryHeight}@{profile.PrimaryCurrentHz}/{profile.PrimaryMaxHz}Hz");
            foreach (var d in profile.Displays)
                lines.Add($"[INFO] Display {d.DeviceName} primary={d.IsPrimary} {d.Name} {d.Width}x{d.Height}@{d.CurrentHz}/{d.MaxHz}Hz adapter={d.AdapterId} VRR={d.VrrSupported?.ToString() ?? "unknown"}");
            lines.Add($"[INFO] RAM={profile.TotalRamGb}GB ({profile.RamModulesCount}x) @{profile.RamSpeedMhz}MT/s");
            lines.Add($"[INFO] GPU={profile.GpuVendor} '{profile.GpuShortName}' NVAPI={profile.NvapiAvailable} ADLX={profile.AdlxAvailable} ADLX_PROBLEM='{profile.AdlxProblem}' GSYNC_SUP={profile.GsyncSupported} GSYNC={profile.GsyncEnabled} ReBAR={profile.RebarEnabled} integrated='{profile.IntegratedGpuName}'");
            lines.Add($"[INFO] GpuItems({gpuList.Count}): " + string.Join(", ", gpuList.Select(g => $"{g.Id}={g.CurrentValue}")));
            // Every card and display on its own, so that an owner of an AMD card can send back proof of what was written
            if (profile.AdlxAvailable)
            {
                using var adlx = AmdAdlx.Open();
                if (adlx == null) Check("Amd.SelfCheckOpen", false, AmdAdlx.OpenProblem);
                else foreach (var t in gpuList.Where(t => GpuTweaks.IsAmdId(t.Id) && !t.IsLocked))
                {
                    string values;
                    try { values = string.Join(" ", GpuTweaks.AmdValues(t.Id, GpuTweaks.Capture(t.Id, null, adlx))); }
                    catch (Exception ex) { Check($"Amd.Read.{t.Id}", false, ex.Message); continue; }
                    lines.Add($"[INFO] {t.Id}: {values}");
                }
            }
            lines.Add($"[INFO] WinItems({winList.Count}): " + string.Join(", ", winList.Select(w => $"{w.Id}={w.CurrentValue}")));

            string report = string.Join(Environment.NewLine, lines) + Environment.NewLine + (allOk ? "SELF_CHECK_OK" : "SELF_CHECK_FAILED");
            if (!string.IsNullOrWhiteSpace(outPath))
            {
                File.WriteAllText(outPath, report, System.Text.Encoding.UTF8);
            }
            else
            {
                try { AttachConsole(-1); } catch { }
                Console.WriteLine(report);
            }
            return allOk ? 0 : 1;
        }
    }
}
