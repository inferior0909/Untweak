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
using Untweak.Views;

namespace Untweak
{
    public partial class App : Application
    {
        private Mutex? _instanceMutex; // Held until the process ends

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

        private static void BringExistingInstanceToFront()
        {
            try
            {
                int currentPid = Process.GetCurrentProcess().Id;
                foreach (var proc in Process.GetProcessesByName("Untweak"))
                {
                    if (proc.Id != currentPid && proc.MainWindowHandle != IntPtr.Zero)
                    {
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

            // BackupStore round-trip + never-overwrite-first-baseline check (in temp dir)
            string tmpJson = Path.Combine(Path.GetTempPath(), $"untweak_sc_{Guid.NewGuid():N}.json");
            try
            {
                bool first = BackupStore.EnsureSaved("test.item", () => new TweakBackupRecord
                {
                    RegistryEntries = { new RegistryBackupEntry { Hive = "HKCU", SubKey = "Software\\Test", ValueName = "V", Existed = true, Kind = "DWord", DwordValue = 7 } }
                }, tmpJson);
                bool second = BackupStore.EnsureSaved("test.item", () => new TweakBackupRecord
                {
                    RegistryEntries = { new RegistryBackupEntry { Hive = "HKCU", SubKey = "Software\\Test", ValueName = "V", Existed = true, Kind = "DWord", DwordValue = 99 } }
                }, tmpJson);
                var rec = BackupStore.GetRecord("test.item", tmpJson);
                bool preserved = first && !second && rec?.RegistryEntries[0].DwordValue == 7;
                BackupStore.RemoveRecord("test.item", tmpJson);
                bool removed = BackupStore.Count(tmpJson) == 0;
                Check("BackupStore.RoundTripAndNoOverwrite", preserved && removed, $"first={first} second={second} val={rec?.RegistryEntries[0].DwordValue} removed={removed}");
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
                BackupStore.EnsureSaved("win.test", () => new TweakBackupRecord
                {
                    RegistryEntries = { new RegistryBackupEntry { Hive = "HKLM", SubKey = "SOFTWARE\\UntweakSelfCheck", ValueName = "HwSchMode", Existed = false } }
                }, tmpBad);
                var foreignLogs = ElevationWorker.ExecuteInProcess(restoreReq).Logs;
                bool blocked = foreignLogs.Count == 1 && !foreignLogs[0].Success && BackupStore.Count(tmpBad) == 1;
                Check("Restore.DamagedOrForeignBackup", kept && blocked, $"kept={kept} blocked={blocked}");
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
            string[] x3dYes = { "AMD Ryzen 9 7950X3D 16-Core Processor", "AMD Ryzen 9 7945HX3D with Radeon Graphics", "AMD Ryzen 9 9955HX3D 16-Core Processor" };
            string[] hybridYes = { "12th Gen Intel(R) Core(TM) i5-12600K", "12th Gen Intel(R) Core(TM) i5-12450H", "12th Gen Intel(R) Core(TM) i5-1240P", "13th Gen Intel(R) Core(TM) i5-13400F", "Intel(R) Core(TM) Ultra 7 265KF" };
            string[] hybridNo = { "12th Gen Intel(R) Core(TM) i5-12400F", "12th Gen Intel(R) Core(TM) i5-12490F", "Intel(R) Core(TM) i7-10700K" };
            var badCpus = x3dYes.Where(n => !SystemChecker.IsDualCcdX3D(n))
                .Concat(new[] { "AMD Ryzen 7 9800X3D 8-Core Processor" }.Where(SystemChecker.IsDualCcdX3D))
                .Concat(hybridYes.Where(n => !SystemChecker.IsHybridCore(n)))
                .Concat(hybridNo.Where(SystemChecker.IsHybridCore)).ToList();
            Check("Cpu.NamePatterns", badCpus.Count == 0, $"bad=[{string.Join(",", badCpus)}]");

            const string NtfsOn = "NTFS DisableDeleteNotify = 0  (Enabled)\r\nReFS DisableDeleteNotify = ";
            Check("Trim.NtfsLineDecides",
                !SystemChecker.IsTrimDisabled(NtfsOn + "1") && !SystemChecker.IsTrimDisabled(NtfsOn + "0") &&
                SystemChecker.IsTrimDisabled("NTFS DisableDeleteNotify = 1\r\nReFS DisableDeleteNotify = 0") &&
                SystemChecker.IsTrimDisabled("DisableDeleteNotify = 1"),
                "ReFS off alone is not a problem");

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

            var simGpuProfile = new SystemProfile { PrimaryMaxHz = 300, GsyncEnabled = false, FreeSyncEnabled = false };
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
            // Add 200 rows: before = 10.0ms (100 FPS) with 2 slow frames of 20ms; after = 9.0ms (111.1 FPS) with 2 slow frames of 16ms
            for (int i = 0; i < 200; i++)
            {
                double bFt = (i == 0 || i == 1) ? 20.0 : 10.0;
                double aFt = (i == 0 || i == 1) ? 16.0 : 9.0;
                string bLat = (i % 5 == 0) ? "NA" : "18.0";
                string aLat = (i % 5 == 0) ? "NA" : "15.0";
                sbBefore.AppendLine(FormattableString.Invariant($"game.exe,0xMAIN,{bFt:F2},{bLat},6.0,5.0"));
                sbAfter.AppendLine(FormattableString.Invariant($"game.exe,0xMAIN,{aFt:F2},{aLat},6.0,4.5"));
            }
            var mBefore = PresentMonService.ComputeMetricsFromReader(new StringReader(sbBefore.ToString()));
            var mAfter = PresentMonService.ComputeMetricsFromReader(new StringReader(sbAfter.ToString()));
            bool mathOk = false;
            string mathDetail = "null";
            if (mBefore != null && mAfter != null)
            {
                var cmp = PresentMonService.Compare(mBefore, mAfter);
                mathOk = mBefore.FrameCount == 200 &&
                         Math.Abs(mBefore.OnePercentLowFps - 50.0) < 0.01 &&
                         Math.Abs(mBefore.P99FrameTimeMs - 10.0) < 0.01 &&
                         mBefore.DisplayLatencyMs.HasValue && Math.Abs(mBefore.DisplayLatencyMs.Value - 18.0) < 0.01 &&
                         cmp.GpuFrameTime.IsNoChange &&
                         cmp.DisplayLatency.DeltaPercentRounded < -10 &&
                         cmp.OverallVerdict == VerifyVerdict.Better;
                mathDetail = $"n={mBefore.FrameCount} avgB={mBefore.AvgFps:F1} avgA={mAfter.AvgFps:F1} 1lowB={mBefore.OnePercentLowFps:F1} latB={mBefore.DisplayLatencyMs:F1} overall={cmp.OverallVerdict}:{cmp.OverallDeltaRounded}%";
            }
            Check("PresentMon.CsvMathAndCompare", mathOk, mathDetail);

            var profile = SystemChecker.RunAll(zh: true);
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
                "HomeVrrGuideNv", "HomeVrrGuideAmd", "HomeRestoreGuide", "TipNvidiaAppGuide", "TwWinGameBarShortcutHelp", "TwNvVsyncHelp",
                "TwNvScalingHelp", "TwNvScalingDeviceHelp", "TwNvTexHelp", "TwNvVkHelp", "VerifyMeasureHelp", "VerifyResultHelpBody"
            };
            int Paragraphs(ResourceDictionary dict, string key) => UiHelpers.SplitParagraphs(dict[key]?.ToString()).Count;
            var badBreaks = multiLine.Where(k => Paragraphs(zhDict, k) < 2 || Paragraphs(zhDict, k) != Paragraphs(enDict, k)).ToList();
            Check("HelpPopup.PreservedLineBreaks", badBreaks.Count == 0, $"bad=[{string.Join(",", badBreaks)}]");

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
