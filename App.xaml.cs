using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using Untweak.Backup;
using Untweak.Localization;
using Untweak.Models;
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
            if (e.Args.Length >= 3 && string.Equals(e.Args[0], "--worker", StringComparison.OrdinalIgnoreCase))
            {
                int exitCode = ElevationWorker.RunWorkerMain(e.Args[1], e.Args[2]);
                Shutdown(exitCode);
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
            try
            {
                int currentPid = Process.GetCurrentProcess().Id;
                // By window title, because either copy may have been renamed, e.g. "Untweak (1).exe".
                // A File Explorer window showing a folder named Untweak has the same title.
                foreach (var proc in Process.GetProcesses())
                {
                    if (proc.Id != currentPid && proc.MainWindowTitle == "Untweak" && proc.ProcessName != "explorer")
                    {
                        if (NativeMethods.IsIconic(proc.MainWindowHandle)) // Restoring a maximized window would shrink it
                            NativeMethods.ShowWindow(proc.MainWindowHandle, NativeMethods.SW_RESTORE);
                        NativeMethods.SetForegroundWindow(proc.MainWindowHandle);
                        break;
                    }
                }
            }
            catch { }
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

            int nvSize = NvidiaDrs.GetSettingStructSize();
            Check("NVDRS_SETTING_V1.Size", nvSize == 12320, $"actual={nvSize} expected=12320 (0x3020)");
            Check("NVDRS_SETTING_VER", NvidiaDrs.NVDRS_SETTING_VER == 0x00013020u, $"0x{NvidiaDrs.NVDRS_SETTING_VER:X8}");
            int vrrSize = NvidiaDrs.GetVrrInfoStructSize();
            Check("NV_GET_VRR_INFO_V1.Size", vrrSize == 24, $"actual={vrrSize} expected=24");
            int srStatSize = Marshal.SizeOf<NativeMethods.STATEMGRSTATUS>();
            Check("STATEMGRSTATUS.Size", srStatSize == 12, $"actual={srStatSize} expected=12 (Pack=1)");

            var zhDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/Localization/Strings.zh-CN.xaml") };
            var enDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/Localization/Strings.en-US.xaml") };
            var zhKeys = zhDict.Keys.Cast<object>().Select(k => k.ToString()!).OrderBy(k => k).ToList();
            var enKeys = enDict.Keys.Cast<object>().Select(k => k.ToString()!).OrderBy(k => k).ToList();
            var missingInEn = zhKeys.Except(enKeys).ToList();
            var missingInZh = enKeys.Except(zhKeys).ToList();
            Check("Localization.KeyParity", missingInEn.Count == 0 && missingInZh.Count == 0,
                $"zh={zhKeys.Count} en={enKeys.Count} missEn=[{string.Join(",", missingInEn)}] missZh=[{string.Join(",", missingInZh)}]");

            var lightDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Light.xaml") };
            var darkDict = new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Dark.xaml") };
            var lKeys = lightDict.Keys.Cast<object>().Select(k => k.ToString()!).OrderBy(k => k).ToList();
            var dKeys = darkDict.Keys.Cast<object>().Select(k => k.ToString()!).OrderBy(k => k).ToList();
            var missDark = lKeys.Except(dKeys).ToList();
            var missLight = dKeys.Except(lKeys).ToList();
            Check("Theme.KeyParity", lKeys.SequenceEqual(dKeys),
                $"light={lKeys.Count} dark={dKeys.Count} missDark=[{string.Join(",", missDark)}] missLight=[{string.Join(",", missLight)}]");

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
                    new NvDrsBackupEntry { SettingId = NvidiaDrs.SET_VSYNC_TEAR_CONTROL } } };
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
            string Picked(params string[] names)
            {
                var sim = new SystemProfile();
                SystemChecker.SelectGpu(sim, names.Select(n => (n, string.Empty, "id of " + n)));
                return sim.GpuDeviceId == "id of " + names.FirstOrDefault(n => n.EndsWith(sim.GpuShortName)) ? $"{sim.GpuVendor} {sim.GpuShortName}" : "wrong device";
            }
            const string amdIgpu = "AMD Radeon(TM) Graphics", intelIgpu = "Intel(R) UHD Graphics 770", rx = "AMD Radeon RX 7800 XT", arc = "Intel(R) Arc(TM) B580 Graphics", rtx = "NVIDIA GeForce RTX 5060 Ti";
            var picks = new[]
            {
                Picked(amdIgpu, rx), Picked(rx, amdIgpu), Picked(intelIgpu, arc), Picked(arc, intelIgpu), Picked(amdIgpu, arc),
                Picked(amdIgpu, rtx), Picked("Virtual Display Adapter", intelIgpu), Picked("Microsoft Basic Display Adapter", amdIgpu), Picked(intelIgpu, "AMD Radeon VII")
            };
            Check("Gpu.DiscreteFirst", picks.SequenceEqual(new[]
            {
                "Amd RX 7800 XT", "Amd RX 7800 XT", "Intel " + arc, "Intel " + arc, "Intel " + arc,
                "Nvidia RTX 5060 Ti", "Intel " + intelIgpu, "Amd " + amdIgpu, "Amd VII"
            }), string.Join(" | ", picks));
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
            var integrated = new SystemProfile { GpuVendor = GpuVendor.Amd, GpuShortName = amdIgpu, GpuDeviceId = profile.GpuDeviceId };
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
                "HomeVrrGuideNv", "HomeVrrGuideAmd", "HomeVrrGuideOther", "HomeRestoreGuide", "TipNvidiaAppGuide", "TwWinGameBarShortcutHelp", "TwNvVsyncHelp",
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
            lines.Add($"[INFO] RAM={profile.TotalRamGb}GB ({profile.RamModulesCount}x) @{profile.RamSpeedMhz}MT/s");
            lines.Add($"[INFO] GPU={profile.GpuVendor} '{profile.GpuShortName}' NVAPI={profile.NvapiAvailable} ADLX={profile.AdlxAvailable} GSYNC_SUP={profile.GsyncSupported} GSYNC={profile.GsyncEnabled} ReBAR={profile.RebarEnabled}");
            lines.Add($"[INFO] GpuItems({gpuList.Count}): " + string.Join(", ", gpuList.Select(g => $"{g.Id}={g.CurrentValue}")));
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
