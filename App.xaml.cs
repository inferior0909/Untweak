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

            var settings = UserSettingsStore.Load();
            Loc.Initialize(UserSettingsStore.ResolveInitialLanguage(settings), UserSettingsStore.ResolveInitialDarkTheme(settings));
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

        private sealed class SelfCheckReader(Task<string?> read) : TextReader
        {
            public override Task<string?> ReadLineAsync() => read;
        }

        private static int RunSelfCheck(string? outPath)
        {
            var lines = new List<string>();
            bool allOk = true;
            int amdLine = -1;

            void Check(string name, bool cond, string detail)
            {
                if (!cond) allOk = false;
                // Keep live ADLX failures on the same line as the simulated driver checks.
                if (amdLine >= 0 && (name == "Amd.SelfCheckOpen" || name.StartsWith("Amd.Read.", StringComparison.Ordinal)))
                {
                    string previous = lines[amdLine];
                    lines[amdLine] = previous.StartsWith("[PASS]", StringComparison.Ordinal)
                        ? $"[FAIL] Amd.MixedScalingAndGuards: {name}: {detail}"
                        : $"{previous}, {name}: {detail}";
                    return;
                }
                lines.Add($"[{(cond ? "PASS" : "FAIL")}] {name}: {detail}");
            }

            var bad = new List<string>();
            void Test(string tag, bool ok)
            {
                if (!ok) bad.Add(tag);
            }

            void Group(string name, Action run)
            {
                bad.Clear();
                try { run(); }
                catch (Exception ex) { bad.Add($"{ex.GetType().Name}: {ex.Message}"); }
                Check(name, bad.Count == 0, bad.Count == 0 ? "ok" : $"bad=[{string.Join(", ", bad)}]");
            }

            void FileGroup(string name, Action<string> run) => Group(name, () =>
            {
                string tmpJson = Path.Combine(Path.GetTempPath(), $"untweak_sc_{Guid.NewGuid():N}.json");
                try { run(tmpJson); }
                finally { JsonFile.TryDelete(tmpJson); }
            });

            var profile = SystemChecker.RunAll(zh: true);
            var winList = WindowsTweaks.BuildDescriptors(profile);
            var gpuList = GpuTweaks.BuildDescriptors(profile);
            const string speedId = WindowsTweaks.IdMouseSpeed;
            const string amdIgpu = "AMD Radeon(TM) Graphics", intelIgpu = "Intel(R) UHD Graphics 770";
            const string rx = "AMD Radeon RX 7800 XT", arc = "Intel(R) Arc(TM) B580 Graphics", rtx = "NVIDIA GeForce RTX 5060 Ti";
            var simWin10 = new SystemProfile
            {
                OsBuild = 19045,
                IsIntelHybrid = true,
                ActivePowerPlanGuid = WindowsTweaks.BalancedSchemeGuid
            };
            SystemChecker.BuildCheckCards(simWin10, zh: true);
            var simTweaks = WindowsTweaks.BuildDescriptors(simWin10);
            var simWinOpt = simTweaks.FirstOrDefault(t => t.Id == WindowsTweaks.IdWindowedGameOpt);
            var simHags10 = simTweaks.FirstOrDefault(t => t.Id == WindowsTweaks.IdHags);

            Group("Native.StructAbi", () => {
                Test("NVDRS_SETTING_V1.Size", NvidiaDrs.GetSettingStructSize() == 12320);
                Test("NVDRS_SETTING_VER", NvidiaDrs.NVDRS_SETTING_VER == 0x00013020u);
                Test("NV_GET_VRR_INFO_V1.Size", NvidiaDrs.GetVrrInfoStructSize() == 24);
                Test("STATEMGRSTATUS.Size", Marshal.SizeOf<NativeMethods.STATEMGRSTATUS>() == 12);
                Test("STATEMGRSTATUS.Pack", typeof(NativeMethods.STATEMGRSTATUS).StructLayoutAttribute?.Pack == 1);
            });

            Group("Resources.ParityAndLicenses", () => {
                ResourceDictionary Load(string path) => new() { Source = new Uri($"pack://application:,,,/{path}.xaml") };
                void Parity(string tag, ResourceDictionary left, ResourceDictionary right)
                {
                    var keys = new HashSet<object>(left.Keys.Cast<object>());
                    keys.SymmetricExceptWith(right.Keys.Cast<object>());
                    foreach (var key in keys) bad.Add($"{tag}:{key}");
                }
                var zhDict = Load("Localization/Strings.zh-CN");
                var enDict = Load("Localization/Strings.en-US");
                Parity("language", zhDict, enDict);
                Parity("theme", Load("Themes/Light"), Load("Themes/Dark"));

                bool LicenseContains(string name, params string[] texts)
                {
                    var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
                    if (stream == null) return false;
                    using var reader = new StreamReader(stream);
                    string license = reader.ReadToEnd();
                    return texts.All(license.Contains);
                }
                using var icon = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Icon/Untweak.ico"))?.Stream;
                bool gpl = LicenseContains("Untweak.LICENSE", "GNU GENERAL PUBLIC LICENSE");
                bool mit = LicenseContains("Untweak.Assets.PresentMon-LICENSE.txt", "Intel Corporation",
                    "Permission is hereby granted, free of charge");
                Test("Untweak.ico", icon?.Length > 0);
                Test("GPL", gpl);
                Test("MIT", mit);

                foreach (var d in winList.Concat(gpuList))
                    foreach (var key in new[] { d.GroupKey, d.TitleKey, d.HelpKey, d.DefaultDisplayKey, d.LockReasonKey }
                        .Concat(d.Options.Select(o => o.LabelKey)))
                        if (!string.IsNullOrEmpty(key)) Test($"{d.Id}:{key}", zhDict.Contains(key!));

                string[] multiLine =
                {
                    "ChkDisplayPortGuide", "HomeVrrGuideNvMain", "HomeVrrGuideNv", "HomeVrrGuideAmd", "HomeVrrGuideOther", "HomeRestoreGuide", "TipNvidiaAppGuide", "TwWinGameBarShortcutHelp", "TwNvVsyncHelp",
                    "TwNvScalingHelp", "TwNvScalingDeviceHelp", "TwNvTexHelp", "TwNvVkHelp", "VerifyMeasureHelp", "VerifyResultHelpBody"
                };
                int Paragraphs(ResourceDictionary dict, string key) => DisplayText.SplitParagraphs(dict[key]?.ToString()).Count;
                foreach (string key in multiLine)
                    Test($"paragraphs:{key}", Paragraphs(zhDict, key) >= 2 && Paragraphs(zhDict, key) == Paragraphs(enDict, key));
            });

            Group("Detect.DisplaysAndConnection", () => {
                Test("RefreshRate.Normalize", SystemChecker.NormalizeRefreshRate(0) == 0 &&
                    SystemChecker.NormalizeRefreshRate(1) == 0 && SystemChecker.NormalizeRefreshRate(60) == 60 &&
                    SystemChecker.NormalizeRefreshRate(144) == 144);
                NativeMethods.DISPLAY_DEVICEW Device(string name, string id, bool main = false) =>
                    new NativeMethods.DISPLAY_DEVICEW { DeviceName = name, DeviceID = id, StateFlags = main ? NativeMethods.DISPLAY_DEVICE_PRIMARY_DEVICE : 0 };
                var p = new SystemProfile { GpuVendor = GpuVendor.Nvidia, GsyncSupported = true, GsyncConfigured = true };
                SystemChecker.CollectDisplays(p, new[] {
                    Device("usb", @"USB\hub"), Device("usb", @"USB\hub"), Device("bad", "bad"),
                    Device("remote", @"root\remote"), Device("virtual", @"SWD\virtual"), Device("main", @"ROOT\main", true)
                }, name => name == "bad" ? null : new DisplayInfo { Width = 1920, Height = 1080, CurrentHz = 120, MaxHz = name == "main" ? 240 : 144 });
                Test("Displays.Filter", p.HasSeveralDisplays && p.Displays.Count == 2 && p.Displays[0].IsPrimary &&
                    p.Displays[1].AdapterId == @"USB\hub" && p.PrimaryWidth == 1920 && p.PrimaryHeight == 1080 &&
                    p.PrimaryCurrentHz == 120 && p.PrimaryMaxHz == 240);
                var fallback = new SystemProfile();
                SystemChecker.CollectDisplays(fallback, Array.Empty<NativeMethods.DISPLAY_DEVICEW>(), _ => new DisplayInfo { MaxHz = 75 });
                Test("Displays.Fallback", fallback.Displays.Count == 0 && fallback.PrimaryMaxHz == 75);
                SystemChecker.CollectDisplays(fallback, new[] { Device("main", "a", true), Device("side", "b") },
                    name => name == "side" ? new DisplayInfo { MaxHz = 144 } : null);
                Test("Displays.UnknownMain", fallback.Displays.Count == 2 && fallback.Displays[0].IsPrimary &&
                    fallback.PrimaryMaxHz == 0 && fallback.Displays[1].MaxHz == 144);

                string Caps() => string.Join(",", GpuTweaks.FpsCapOptions(p).Select(o => o.Value));
                p.Displays[1].VrrSupported = true;
                bool unknown = !p.GsyncOnlyOnSecondary && Caps() == "0,237,141";
                p.Displays[0].VrrSupported = false;
                SystemChecker.BuildCheckCards(p, true);
                var cap = new TweakDescriptor { Id = GpuTweaks.IdNvMaxFps };
                GpuTweaks.UpdateDynamicRecommendations(new List<TweakDescriptor> { cap }, p);
                Test("Displays.Secondary", unknown && p.GsyncOnlyOnSecondary && Caps() == "0,141,237" && cap.RecommendedValue == "141" &&
                    p.Checks.Exists(c => c.Id == "vrr" && c.Severity == CheckSeverity.Warn && c.ActionLabelKey == "BtnOpenSettings" && c.HelpKey == "HomeVrrGuideNvMain") &&
                    p.Checks.Exists(c => c.Id == "refresh_rate" && c.Severity == CheckSeverity.Warn));
                p.Displays[0].VrrSupported = true;
                p.Displays.Add(new DisplayInfo { MaxHz = 144 });
                p.Displays.Add(new DisplayInfo { MaxHz = 60 });
                Test("Displays.Four", !p.GsyncOnlyOnSecondary && Caps() == "0,237,141,57");
                p.Displays[2].MaxHz = 165;
                p.Displays.Add(new DisplayInfo { MaxHz = 75 });
                Test("Displays.Five", Caps() == "0,237,141,162,57");
                p.Displays[1].MaxHz = 30;
                p.Displays[2].MaxHz = 1004;
                Test("Displays.Range", Caps() == "0,237,57,72");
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
                Test("Displays.Connection", Port(@"pci\ig") && !Port(@"PCI\IG", false) && !Port(@"PCI\IG", discrete: false) &&
                    !Port(@"PCI\NV") && !Port(@"PCI\AMD") && !Port(@"ROOT\virtual") && !Port(""));
                Test("RefreshRate.Unknown", simWin10.Checks.Exists(c => c.Id == "refresh_rate" &&
                    c.Severity == CheckSeverity.Neutral && c.ValueText == "未能检测" &&
                    c.ActionLabelKey == null && c.HelpKey == null));
            });

            Group("Detect.HardwareAndNetwork", () => {
                void Hardware(int gb, int modules, bool known, bool problem, CheckSeverity ram, CheckSeverity disk)
                {
                    var pc = new SystemProfile {
                        TotalRamGb = gb, RamModulesCount = modules, SystemDriveKnown = known, PagefileKnown = known,
                        SystemDriveLowSpace = problem, PagefileDisabled = problem
                    };
                    bool zh = !problem;
                    SystemChecker.BuildCheckCards(pc, zh);
                    string unknown = zh ? "未能检测" : "Unavailable";
                    Test($"RAM:{gb}/{modules}", pc.Checks.Exists(c => c.Id == "ram" && c.Severity == ram &&
                        c.ValueText == (gb == 0 ? unknown : $"{gb} GB") && c.HelpKey == (ram == CheckSeverity.Warn ? "ChkRamGuide" : null)));
                    foreach (string id in new[] { "system_drive", "pagefile" })
                        Test($"{id}:{known}/{problem}", pc.Checks.Exists(c => c.Id == id && c.Severity == disk &&
                            (known || (c.HelpKey == null && c.ValueText == unknown))));
                }
                Hardware(0, 0, false, false, CheckSeverity.Neutral, CheckSeverity.Neutral);
                Hardware(0, 1, false, true, CheckSeverity.Neutral, CheckSeverity.Neutral);
                Hardware(16, 1, true, false, CheckSeverity.Warn, CheckSeverity.Ok);
                Hardware(32, 2, true, true, CheckSeverity.Ok, CheckSeverity.Danger);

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
                Test("gigabit", gigabit.IsEthernetActive && gigabit.LinkSpeedMbps == 1000 && !gigabit.IsSlowWired);
                Test("slow", slow.IsEthernetActive && slow.LinkSpeedMbps == 100 && slow.IsSlowWired);
                Test("PPP", pppOnly.IsEthernetActive && pppOnly.LinkSpeedMbps == 500);
                Test("WiFi+VPN", wifi.IsWifiActive && !wifi.IsEthernetActive && wifi.LinkSpeedMbps == 866);
                Test("offline", !offline.IsEthernetActive && !offline.IsWifiActive && offline.LinkSpeedMbps == 0);

                foreach (string model in new[] { "9950X3D", "7950X3D", "7945HX3D", "9955HX3D" })
                    Test(model, SystemChecker.IsDualCcdX3D($"AMD Ryzen 9 {model} 16-Core Processor"));
                Test("single CCD", !SystemChecker.IsDualCcdX3D("AMD Ryzen 7 9800X3D 8-Core Processor"));
                foreach (string model in new[] { "i5-12600K", "i5-12450H", "i5-1240P", "Ultra 7 265KF", "7 240H", "i3-1215U" })
                    Test(model, SystemChecker.IsHybridCore("Intel(R) Core(TM) " + model));
                foreach (string model in new[] { "i5-12400F", "i7-10700K", "i3-12100F" })
                    Test(model, !SystemChecker.IsHybridCore("Intel(R) Core(TM) " + model));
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
                foreach (var cpu in cpuNames) Test($"short:{cpu.Key}", SystemChecker.ShortenCpuName(cpu.Key) == cpu.Value);

                foreach (string gpu in new[] { "RTX 5060 Ti", "RTX 3050 Laptop GPU", "NVIDIA RTX A2000", "RX 5700 XT", "RX 9070", "Intel(R) Arc(TM) B580 Graphics", "Intel(R) Arc(TM) A370M Graphics" })
                    Test($"ReBAR:{gpu}", SystemChecker.SupportsRebar(gpu));
                foreach (string gpu in new[] { "GTX 1660", "RTX 2060", "Quadro RTX 4000", "RX 580", "AMD Radeon(TM) Graphics", "Intel(R) UHD Graphics 770", "Intel(R) Arc(TM) 140V GPU", "Intel(R) Arc(TM) B390 GPU", "" })
                    Test($"ReBAR:{gpu}", !SystemChecker.SupportsRebar(gpu));
                var integrated = new SystemProfile { GpuVendor = GpuVendor.Amd, GpuIsIntegrated = true, GpuShortName = amdIgpu, GpuDeviceId = profile.GpuDeviceId };
                SystemChecker.DetectRebar(integrated);
                Test("Rebar.OnlyRealCards", !integrated.RebarEnabled && !integrated.RebarCheckSupported &&
                    (!profile.RebarCheckSupported || profile.GpuDeviceId.StartsWith("PCI\\")));
                const string NtfsOn = "NTFS DisableDeleteNotify = 0  (Enabled)\r\nReFS DisableDeleteNotify = ";
                Test("NTFS-on", SystemChecker.ParseTrimEnabled(NtfsOn + "1") == true);
                Test("NTFS-off", SystemChecker.ParseTrimEnabled("NTFS DisableDeleteNotify = 1\r\nReFS DisableDeleteNotify = 0") == false);
                Test("legacy", SystemChecker.ParseTrimEnabled("DisableDeleteNotify = 1") == false);
                Test("ReFS-only", SystemChecker.ParseTrimEnabled("ReFS DisableDeleteNotify = 0") == null);
                Test("denied", SystemChecker.ParseTrimEnabled("Access is denied.") == null);
            });

            Group("Detect.GpuSelectionAndCaps", () => {
                var simGpuProfile = new SystemProfile { PrimaryMaxHz = 300 };
                string Picked(string first, string second, bool firstWins = false)
                {
                    var sim = new SystemProfile();
                    SystemChecker.SelectGpu(sim, new[] { first, second }.Select(n => (n, string.Empty, "id of " + n)));
                    return sim.GpuDeviceId == "id of " + (firstWins ? first : second) ? $"{sim.GpuVendor} {sim.GpuShortName}" : "wrong device";
                }
                Test("RX", Picked(amdIgpu, rx) == "Amd RX 7800 XT");
                Test("Arc", Picked(arc, intelIgpu, true) == "Intel Arc B580");
                Test("RTX", Picked(amdIgpu, rtx) == "Nvidia RTX 5060 Ti");
                Test("virtual", Picked("Virtual Display Adapter", intelIgpu) == "Intel UHD Graphics 770");
                var radeon8060 = ("AMD Radeon(TM) 8060S", "AMD", "igpu1");
                var rtx4070 = ("NVIDIA GeForce RTX 4070", "NVIDIA", "dgpu1");
                foreach (var cards in new[] { new[] { radeon8060, rtx4070 }, new[] { rtx4070, radeon8060 } })
                {
                    var sim = new SystemProfile();
                    SystemChecker.SelectGpu(sim, cards);
                    Test($"8060S:{cards[0].Item1}", !sim.GpuIsIntegrated && sim.GpuShortName == "RTX 4070" && sim.IntegratedGpuName == "Radeon 8060S");
                }
                Test("Gpu.DiscreteS", Picked(amdIgpu, "AMD Radeon RX 7700S") == "Amd RX 7700S");
                foreach (var (name, cpu, expected) in new[] {
                    (intelIgpu, "", "UHD Graphics 770"), ("Intel(R) Arc(TM) 140V GPU (16GB)", "", "Arc 140V"),
                    ("AMD Radeon 780M Graphics", "", "Radeon 780M"),
                    (amdIgpu, "AMD Ryzen 7 7840HS w/ Radeon 780M Graphics", "Radeon 780M"),
                    (amdIgpu, "AMD RYZEN AI MAX+ 395 w/ Radeon 8060S", "Radeon 8060S"), (amdIgpu, "AMD Ryzen 5 5600G with Radeon Graphics", "Radeon")
                })
                {
                    var sim = new SystemProfile();
                    SystemChecker.SelectGpu(sim, new[] { (name, "", "igpu") }, cpu);
                    SystemChecker.BuildCheckCards(sim, false);
                    bool ok = sim.GpuIsIntegrated && sim.GpuShortName == expected && sim.IntegratedGpuName == expected &&
                        (expected != "Radeon" || sim.Checks.Exists(c => c.Id == "gpu" && c.ValueText == "Radeon integrated graphics"));
                    Test($"integrated:{name} {cpu}", ok);
                }
                Test("Amd.GpuSelection", AmdAdlx.SelectGpus(1, 2, 2, 0).SequenceEqual(new[] { false, true, true, false }) &&
                    AmdAdlx.SelectGpus(1, 1).All(x => x) && AmdAdlx.SelectGpus(0)[0] &&
                    !AmdAdlx.SelectGpus(1, 0).Any(x => x));

                List<TweakDescriptor> Options(string toggle, string sync, string fps, string value) =>
                    new() { new() { Id = toggle }, new() { Id = sync, SelectedValue = value }, new() { Id = fps, SelectedValue = "0" } };
                var nvSim = Options(GpuTweaks.IdNvGsync, GpuTweaks.IdNvVsync, GpuTweaks.IdNvMaxFps, "app");
                var amdSim = Options(GpuTweaks.IdAmdFreeSync, GpuTweaks.IdAmdVsync, GpuTweaks.IdAmdFrtc, "1");
                void Recommend(List<TweakDescriptor> items, string mode, string? sync, string fps)
                {
                    items[0].SelectedValue = mode;
                    GpuTweaks.UpdateDynamicRecommendations(items, simGpuProfile);
                    Test($"{items[0].Id}/{mode}/{simGpuProfile.PrimaryMaxHz}Hz", (sync == null || items[1].RecommendedValue == sync) && items[2].RecommendedValue == fps);
                }
                Recommend(nvSim, "fullscreen", "on", "297");
                Recommend(nvSim, "off", "app", "0");
                Recommend(amdSim, "true", "3", "297");
                Recommend(amdSim, "false", "1", "0");
                var staleGsync = new SystemProfile { NvapiAvailable = true, GsyncConfigured = true, PrimaryMaxHz = 144 };
                SystemChecker.BuildCheckCards(staleGsync, zh: false);
                var withoutSwitch = nvSim.Skip(1).ToList();
                GpuTweaks.UpdateDynamicRecommendations(withoutSwitch, staleGsync);
                bool noSync = staleGsync.Checks.Single(c => c.Id == "vrr").Severity == CheckSeverity.Neutral &&
                    nvSim[1].RecommendedValue == "app" && nvSim[2].RecommendedValue == "0";
                staleGsync.GsyncSupported = true;
                GpuTweaks.UpdateDynamicRecommendations(withoutSwitch, staleGsync);
                Test("Gpu.UnsupportedGsync", noSync && nvSim[1].RecommendedValue == "on" && nvSim[2].RecommendedValue == "141");

                foreach (var (hz, expected) in new[] { (50, "47"), (33, "30"), (30, ""), (0, ""), (1004, "") })
                {
                    simGpuProfile.PrimaryMaxHz = hz;
                    Recommend(nvSim, "fullscreen", null, expected);
                    Recommend(amdSim, "true", null, expected);
                }
            });

            Group("Guards.OsAndX3D", () => {
                var simPow = simWin10.Checks.FirstOrDefault(c => c.Id == "power_plan");
                var simTips10 = simTweaks.FirstOrDefault(t => t.Id == WindowsTweaks.IdTipsAds);
                Test("Win10 power", simPow is { Severity: CheckSeverity.Warn, HelpKey: "ChkPowerPlanHybridWin10Guide" });
                Test("windowed", simWinOpt is { IsLocked: true, LockReasonKey: "LockReasonWin11Only" });
                Test("HAGS", simHags10?.DefaultValue == "false");
                Test("tips", simTips10?.HelpKey == "TwWinTipsAdsHelpWin10");
                var oldHags = WindowsTweaks.BuildDescriptors(new SystemProfile { OsBuild = 18363 })
                    .FirstOrDefault(t => t.Id == WindowsTweaks.IdHags);
                var x3d = WindowsTweaks.BuildDescriptors(new SystemProfile { OsBuild = 26100, IsAmdDualCcdX3D = true });
                TweakDescriptor? Option(string id) => x3d.FirstOrDefault(t => t.Id == id);
                var power = Option(WindowsTweaks.IdPowerMode);
                var mode = Option(WindowsTweaks.IdGameMode);
                Test("old HAGS", oldHags is { IsLocked: true, LockReasonKey: "LockReasonWin10_2004Only" });
                Test("X3D-power", power?.HelpKey == "TwWinPowerHelpX3D" && !power.Options.Any(o => o.Value is "high" or "ultimate"));
                Test("DVR", Option(WindowsTweaks.IdGameDvr)?.HelpKey == "TwWinGameDvrHelpX3D");
                Test("Win11-tips", Option(WindowsTweaks.IdTipsAds)?.HelpKey == "TwWinTipsAdsHelpWin11");
                Test("GameBar", Option(WindowsTweaks.IdGameBarShortcut)?.IsLocked == true);
                Test("GameMode", mode != null && (mode.CurrentValue != "true" || (mode.IsLocked && mode.LockReasonKey == "LockReasonDualCcd")));
                CheckItem VrrCard(bool displayCanDoIt)
                {
                    var sim = new SystemProfile { GpuVendor = GpuVendor.Nvidia, NvapiAvailable = true, GsyncSupported = displayCanDoIt };
                    SystemChecker.BuildCheckCards(sim, zh: true);
                    return sim.Checks.First(c => c.Id == "vrr");
                }
                Test("Vrr.TodoOnlyIfPossible", VrrCard(false).ActionLabelKey == null && VrrCard(true).ActionLabelKey != null);
                Test("Instance.Window", IsInstanceWindow("Untweak", "Untweak (1)") &&
                    !IsInstanceWindow("Untweak", "Explorer") && !IsInstanceWindow("Other", "Untweak"));
            });

            Group("Registry.StrictRead", () => {
                bool denied = false;
                try { RegistryHelper.ReadDwordStrict(() => throw new UnauthorizedAccessException()); }
                catch (UnauthorizedAccessException) { denied = true; }
                Test("denied", denied);
                Test("missing", RegistryHelper.ReadDwordStrict(() => new RegistryBackupEntry()) == null);
            });

            Group("Semicolon.UpsertAndScopedRestore", () => {
                string merged1 = RegistryHelper.UpsertSemicolonSetting("VRROptimizeEnable=1;AutoHDREnable=0;", "SwapEffectUpgradeEnable", "1");
                Test("Semicolon.UpsertPreserve", RegistryHelper.ReadSemicolonSetting(merged1, "VRROptimizeEnable") == "1" &&
                    RegistryHelper.ReadSemicolonSetting(merged1, "AutoHDREnable") == "0" &&
                    RegistryHelper.ReadSemicolonSetting(merged1, "SwapEffectUpgradeEnable") == "1");
                string merged2 = RegistryHelper.UpsertSemicolonSetting("SwapEffectUpgradeEnable=0;VRROptimizeEnable=1;", "SwapEffectUpgradeEnable", "1");
                Test("Semicolon.UpdateExisting", merged2 == "SwapEffectUpgradeEnable=1;VRROptimizeEnable=1;");
                var currentDx = new RegistryBackupEntry { Existed = true, StringValue = merged2 };
                WindowsTweaks.RestoreWindowedOption(new RegistryBackupEntry(), currentDx);
                bool keptVrr = currentDx.Existed && currentDx.StringValue == "VRROptimizeEnable=1;";
                WindowsTweaks.RestoreWindowedOption(new RegistryBackupEntry { Existed = true, StringValue = "SwapEffectUpgradeEnable=0;VRROptimizeEnable=0;" }, currentDx);
                bool putBack = currentDx.StringValue == "VRROptimizeEnable=1;SwapEffectUpgradeEnable=0;";
                currentDx.StringValue = "SwapEffectUpgradeEnable=1;";
                WindowsTweaks.RestoreWindowedOption(new RegistryBackupEntry(), currentDx);
                Test("Restore.WindowedOnly", keptVrr && putBack && !currentDx.Existed);
                Test("Restore.AccessibilityPopupsOnly", WindowsTweaks.RestorePopupFlags(0x23, 0x0c) == 0x2f &&
                    WindowsTweaks.RestorePopupFlags(0x2f, 0) == 0x23);
            });

            FileGroup("Backup.PersistenceAndFormat", tmpJson => {
                bool first = BackupStore.EnsureSaved(speedId, () => new TweakBackupRecord { MouseSpeed = 7 }, tmpJson);
                bool second = BackupStore.EnsureSaved(speedId, () => new TweakBackupRecord { MouseSpeed = 9 }, tmpJson);
                var rec = BackupStore.GetRecord(speedId, tmpJson);
                bool preserved = first && !second && rec?.MouseSpeed == 7;
                BackupStore.RemoveRecord(speedId, tmpJson);
                bool removed = BackupStore.Count(tmpJson) == 0;
                Test("BackupStore.RoundTripAndNoOverwrite", preserved && removed);
                File.WriteAllText(tmpJson, "{\"Records\":{\"win.mouse_speed\":{\"MouseSpeed\":8}}}");
                BackupStore.RemoveRecord(speedId, tmpJson);
                BackupStore.EnsureSaved(speedId, () => new TweakBackupRecord { MouseSpeed = 12 }, tmpJson);
                bool distinct = BackupStore.GetRecord(speedId, tmpJson)?.MouseSpeed == 12 &&
                                BackupStore.GetRecord(speedId, tmpJson, restoreAll: true)?.MouseSpeed == 8;
                BackupStore.RemoveRecord(speedId, tmpJson);
                Test("Restore.BaselineAndIndividual", distinct && BackupStore.LoadStrict(tmpJson).InitialRecords[speedId].MouseSpeed == 8);

                // Saved by a build that still noted "was running" and had no battery power mode
                var saved = JsonFile.FromString<TweakBackupRecord>(
                    "{\"Power\":{\"ActiveSchemeGuid\":\"381b4222-f694-41f0-9685-ff5bb260df2e\",\"OverlaySchemeGuid\":\"ded574b5-45a0-4f42-8737-46345c09c238\"}," +
                    "\"Services\":[{\"DelayedAutoStart\":true,\"ServiceName\":\"WSearch\",\"StartType\":2,\"WasRunning\":false}]}")!;
                Test("Backup.EarlierFormatStillReads", WindowsTweaks.HasOriginal(WindowsTweaks.IdPowerMode, saved) && saved.Power!.BatteryOverlayGuid == null &&
                    WindowsTweaks.HasOriginal(WindowsTweaks.IdWsearch, saved) && saved.Services[0].DelayedAutoStart == true && saved.Services[0].WasRunning == false);
                const string powerId = WindowsTweaks.IdPowerMode;
                BackupStore.EnsureSaved(powerId, () => new TweakBackupRecord { Power = saved.Power }, tmpJson);
                TweakBackupRecord PowerWithBattery(Guid mode) => new TweakBackupRecord { Power = new PowerBackupEntry
                    { ActiveSchemeGuid = WindowsTweaks.HighPerfSchemeGuid.ToString(), OverlaySchemeGuid = Guid.Empty.ToString(), BatteryOverlayGuid = mode } };
                BackupStore.EnsureSaved(powerId, () => PowerWithBattery(Guid.Empty), tmpJson);
                BackupStore.EnsureSaved(powerId, () => PowerWithBattery(WindowsTweaks.BestPerformanceOverlayGuid), tmpJson);
                var power = BackupStore.GetRecord(powerId, tmpJson, restoreAll: true)!.Power!;
                Test("Backup.BatteryModeUpgrade", power.BatteryOverlayGuid == Guid.Empty &&
                    power.ActiveSchemeGuid == saved.Power!.ActiveSchemeGuid && power.OverlaySchemeGuid == saved.Power.OverlaySchemeGuid &&
                    BackupStore.GetRecord(powerId, tmpJson)!.Power!.BatteryOverlayGuid == Guid.Empty);
                File.WriteAllText(tmpJson, """{"Records":{"win.mouse_accel":{"Mouse":{"Threshold1":0,"Threshold2":0,"Speed":0}}}}""");
                Test("Backup.ExplicitZeros", BackupStore.GetRecord(WindowsTweaks.IdMouseAccel, tmpJson)?.Mouse is
                    { Threshold1: 0, Threshold2: 0, Speed: 0 });
            });

            FileGroup("Backup.ValidationGuards", tmpBad => {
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
                Test("damaged", kept);
                Test("foreign", blocked);
                var invalid = WindowsTweaks.Restore(WindowsTweaks.IdPowerMode, true, tmpBad);
                Test("Restore.InvalidPowerPlan", !invalid.Success && BackupStore.GetRecord(WindowsTweaks.IdPowerMode, tmpBad) != null);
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
                Test("Backup.UnrestorableValue", rejected && BackupStore.Count(tmpBad) == 3);
                Test("Restore.EmptyRecord", !WindowsTweaks.Restore(WindowsTweaks.IdMouseSpeed, true, tmpBad).Success &&
                    BackupStore.GetRecord(WindowsTweaks.IdMouseSpeed, tmpBad) != null);
                bool Refused(string json)
                {
                    File.WriteAllText(tmpBad, json);
                    try { BackupStore.LoadStrict(tmpBad); return false; }
                    catch (IOException) { return File.ReadAllText(tmpBad) == json; }
                }
                Test("nullInitial", Refused("{\"InitialRecords\":null,\"Records\":{}}"));
                Test("nullEntry", Refused("""{"Records":{"win.tips_ads":{"RegistryEntries":[null]}}}"""));
                Test("missingExisted", Refused("{\"Records\":{\"win.hags\":{\"RegistryEntries\":[{\"Kind\":\"DWord\",\"DwordValue\":1}]}}}"));
                Test("emptyMouse", Refused("""{"Records":{"win.mouse_accel":{"Mouse":{}}}}"""));
                Test("speed", Refused("""{"Records":{"win.mouse_accel":{"Mouse":{"Threshold1":0,"Threshold2":0}}}}"""));
                Test("popup", Refused("""{"Records":{"win.accessibility_popups":{"Accessibility":{"StickySaved":true,"FilterSaved":true,"ToggleSaved":true}}}}"""));
                Test("Nvidia", Refused("""{"Records":{"nv.max_fps":{"NvSettings":[{"SettingId":277041154}]}}}"""));
                Test("AntiLag", Refused("""{"Records":{"amd.anti_lag":{"AmdGroups":[{"GpuUniqueId":1,"AntiLagSupported":true}]}}}"""));
                Test("FreeSync", Refused("""{"Records":{"amd.freesync":{"AmdDisplays":[{"DisplayUniqueId":1,"FreeSyncSupported":true}]}}}"""));
            });

            FileGroup("Restore.ProviderOnly", tmpJson => {
                var testProfile = new SystemProfile();
                const string deliveryId = WindowsTweaks.IdDeliveryOpt;
                var deliverySnapshot = BackupStore.LoadStrict(tmpJson);
                var provider = new RegistryBackupEntry { Hive = "HKU", SubKey = WindowsTweaks.DoSettingsUsersKey, ValueName = "DownloadMode_ProviderSet" };
                var partialDelivery = new TweakBackupRecord { TweakId = deliveryId, RegistryEntries = { provider } };
                deliverySnapshot.InitialRecords[deliveryId] = partialDelivery;
                deliverySnapshot.Records[deliveryId] = new TweakBackupRecord { TweakId = deliveryId, DeliveryOptMode = 1,
                    RegistryEntries = { provider, new RegistryBackupEntry { Hive = "HKU", SubKey = provider.SubKey, ValueName = "DownloadMode", Existed = true, Kind = "DWord", DwordValue = 1 } } };
                BackupStore.Save(deliverySnapshot, tmpJson);
                BackupStore.EnsureSaved(deliveryId, () => deliverySnapshot.Records[deliveryId], tmpJson);
                var baseline = BackupStore.GetRecord(deliveryId, tmpJson, restoreAll: true)!;
                Test("EnsureSaved", baseline.RegistryEntries.Count == 1 && baseline.RegistryEntries[0].ValueName == provider.ValueName &&
                    baseline.DeliveryOptMode == null);
                Test("HasOriginal", !WindowsTweaks.HasOriginal(deliveryId, baseline));
                Test("NeedsMoreValues", WindowsTweaks.NeedsMoreValues(deliveryId, baseline, testProfile));
                Test("restoreAll", !WindowsTweaks.Restore(deliveryId, true, tmpJson, restoreAll: true).Success);
                var undo = BackupStore.GetRecord(deliveryId, tmpJson);
                Test("keep undo", undo is { RegistryEntries.Count: 2, DeliveryOptMode: 1 } &&
                    undo.RegistryEntries.Any(e => e.ValueName == provider.ValueName) &&
                    undo.RegistryEntries.Any(e => e.ValueName == "DownloadMode" && e.Existed && e.DwordValue == 1));
            });

            FileGroup("Restore.EdgeGuards", tmpJson => {
                var testProfile = new SystemProfile();
                var readErrors = new List<TweakOperationLog>();
                File.WriteAllText(tmpJson, "{\"Records\":{\"win.mouse_speed\":{\"MouseSpeed\":" +
                    WindowsTweaks.ReadCurrentValue(speedId) + "}}}");
                BackupStore.RemoveRecord(speedId, tmpJson);
                Test("Restore.LegacyNoChanges", BackupStore.RestoreAllIds(BackupStore.LoadStrict(tmpJson), testProfile, readErrors).Count == 0 &&
                    readErrors.Count == 0);

                File.Delete(tmpJson);
                var supported = new[] { new TweakDescriptor { Id = speedId }, new TweakDescriptor { Id = "locked", IsLocked = true } };
                BackupStore.SaveInitial(testProfile, supported, tmpJson);
                var initial = BackupStore.LoadStrict(tmpJson);
                bool unchanged = initial.Records.Count == 0 && initial.InitialRecords.Count == 1 &&
                                 BackupStore.RestoreAllIds(initial, testProfile, readErrors).Count == 0;
                if (unchanged)
                {
                    initial.InitialRecords[speedId].MouseSpeed = 99; // Simulate a difference without writing to Windows.
                    BackupStore.Save(initial, tmpJson);
                    BackupStore.SaveInitial(testProfile, supported, tmpJson);
                }
                Test("first launch", unchanged);
                Test("external change",
                    BackupStore.RestoreAllIds(BackupStore.LoadStrict(tmpJson), testProfile, readErrors).SequenceEqual(new[] { speedId }) && readErrors.Count == 0);

                initial.Records[WindowsTweaks.IdMouseAccel] = new TweakBackupRecord();
                var preview = BackupStore.PreviewRestoreAll(initial, testProfile);
                Test("Restore.Preview", preview.TotalCount == 2 && preview.ReadErrors.Count == 0 &&
                    preview.ToolChangedIds.SequenceEqual(new[] { WindowsTweaks.IdMouseAccel }) &&
                    preview.ExternalChangedIds.SequenceEqual(new[] { speedId }));

                var otherCard = new BackupSnapshot { InitialRecords = { [GpuTweaks.IdNvVsync] = new TweakBackupRecord() }, Records = { [GpuTweaks.IdNvVsync] = new TweakBackupRecord() } };
                Test("Restore.OtherBrandSkipped", BackupStore.RestoreAllIds(otherCard, new SystemProfile { GpuVendor = GpuVendor.Amd }, readErrors).Count == 0 && readErrors.Count == 0 &&
                    BackupStore.RestoreAllIds(otherCard, new SystemProfile { GpuVendor = GpuVendor.Nvidia }, readErrors).Count == 1);

                const string tips = WindowsTweaks.IdTipsAds;
                RegistryBackupEntry Tip(string name, int value) => new RegistryBackupEntry
                    { Hive = "HKCU", SubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", ValueName = name, Existed = true, Kind = "DWord", DwordValue = value };
                Test("Backup.ConflictingRegistryValues", !WindowsTweaks.HasOriginal(tips, new TweakBackupRecord
                    { RegistryEntries = { Tip("SoftLandingEnabled", 0), Tip("softlandingenabled", 1) } }));
                BackupStore.EnsureSaved(tips, () => new TweakBackupRecord { RegistryEntries = { Tip("SoftLandingEnabled", 1) } }, tmpJson);
                BackupStore.RemoveRecord(tips, tmpJson);
                BackupStore.EnsureSaved(tips, () => new TweakBackupRecord { RegistryEntries = { Tip("SoftLandingEnabled", 0), Tip("SilentInstalledAppsEnabled", 1) } }, tmpJson);
                var baseline = BackupStore.GetRecord(tips, tmpJson, restoreAll: true)!.RegistryEntries;
                Test("Restore.UpgradeMissingValues", baseline.Count == 2 && baseline.All(r => r.DwordValue == 1) &&
                    BackupStore.GetRecord(tips, tmpJson)!.RegistryEntries[0].DwordValue == 0);
            });

            Group("Apply.Rollback", () => {
                bool reverted = false;
                var failedWrite = WindowsTweaks.WithRollback(speedId, true, steps =>
                {
                    steps.Push(("first", () => reverted = true));
                    return TweakOperationLog.Fail(speedId, "second");
                });
                Test("undo first step", !failedWrite.Success && reverted && failedWrite.Message.Contains("已自动撤回"));
                var failedUndo = WindowsTweaks.WithRollback(speedId, true, steps =>
                {
                    steps.Push(("mouse", () => false));
                    return TweakOperationLog.Fail(speedId, "readback");
                });
                Test("undo verification", !failedUndo.Success && failedUndo.Message.Contains("未能撤回 mouse"));
            });

            Group("Worker.SecurityAndHash", () => {
                const string reqPath = @"C:\Temp\untweak_req_a.json", resPath = @"C:\Temp\untweak_res_b.json";
                Test("Worker.Paths", ElevationWorker.ValidWorkerPaths(reqPath, resPath) &&
                    !ElevationWorker.ValidWorkerPaths(reqPath, @"C:\Temp\other.json") &&
                    !ElevationWorker.ValidWorkerPaths(reqPath, @"C:\Other\untweak_res_b.json") &&
                    ElevationWorker.ValidBackupPath(@"C:\Users\Other\Untweak\backup_snapshot.json") &&
                    ElevationWorker.ValidBackupPath(@"C:\Users\a..b\Untweak\backup_snapshot.json") &&
                    !ElevationWorker.ValidBackupPath(@"C:\Temp\Untweak\..\backup_snapshot.json") &&
                    !ElevationWorker.ValidBackupPath(@"C:\Temp\backup_snapshot.json"));
                string requestFile = Path.Combine(Path.GetTempPath(), $"untweak_req_{Guid.NewGuid():N}.json");
                string responseFile = Path.Combine(Path.GetTempPath(), $"untweak_res_{Guid.NewGuid():N}.json");
                try
                {
                    var request = new WorkerRequest { Action = "apply", Language = "zh-CN", BackupFilePath = @"C:\Temp\Untweak\backup_snapshot.json" };
                    byte[] bytes = JsonFile.ToBytes(request);
                    string hash = ElevationWorker.ComputeSha256Hex(bytes);
                    JsonFile.SaveBytesAtomic(requestFile, bytes);
                    var decoded = JsonFile.FromBytes<WorkerRequest>(bytes);
                    Test("Worker.Hash", decoded?.Action == request.Action && decoded.BackupFilePath == request.BackupFilePath &&
                        ElevationWorker.RunWorkerMain(requestFile, responseFile, hash.ToUpperInvariant()) == 0 &&
                        JsonFile.Read<WorkerResponse>(responseFile)?.Success == true);
                    JsonFile.TryDelete(responseFile);
                    bool Rejected(string value) => ElevationWorker.RunWorkerMain(requestFile, responseFile, value) == 2 &&
                        !File.Exists(responseFile);
                    Test("missing hash", Rejected(""));
                    Test("invalid hash", Rejected(new string('g', 64)));
                    bytes[Array.IndexOf(bytes, (byte)'z')] = (byte)'x';
                    File.WriteAllBytes(requestFile, bytes);
                    Test("Worker.Tampered", Rejected(hash));
                }
                finally
                {
                    JsonFile.TryDelete(requestFile);
                    JsonFile.TryDelete(responseFile);
                }
                var pendingRequest = new WorkerRequest { Action = "restore", Language = "zh-CN" };
                foreach (string token in new[] { "", "different" })
                {
                    var reply = ElevationWorker.ConfirmResponse(pendingRequest, new WorkerResponse { Success = true, RequestId = token });
                    Test(token == "" ? "missing RequestId" : "wrong RequestId", !reply.Success && reply.Logs.Any(log => log.Message.Contains("操作结果未确认")));
                }
            });

            Group("Worker.SplitAndRejection", () => {
                var cap = new TweakDescriptor { ControlKind = TweakControlKind.FpsCap };
                var plan = simTweaks.First(t => t.Id == WindowsTweaks.IdPowerMode);
                Test("locked", !ElevationWorker.Accepts(simWinOpt, "true"));
                Test("unknown item", !ElevationWorker.Accepts(null, "true"));
                Test("invalid toggle", !ElevationWorker.Accepts(simHags10, "treu"));
                Test("plan", ElevationWorker.Accepts(plan, "balanced") && !ElevationWorker.Accepts(plan, "unknown"));
                foreach (string value in new[] { "0", "300", "29", "1001" })
                    Test($"cap:{value}", ElevationWorker.Accepts(cap, value) == (value is "0" or "300"));
                Test("unknown action", !ElevationWorker.ExecuteInProcess(new WorkerRequest { Action = "unknown" }).Success);
                var splitReq = new WorkerRequest
                {
                    Action = "apply",
                    TweakValues = { [WindowsTweaks.IdHags] = "true", [WindowsTweaks.IdMouseAccel] = "false", [GpuTweaks.IdNvVsync] = "on" }
                };
                var adminPart = ElevationWorker.SelectItems(splitReq, needsAdmin: true).TweakValues;
                var userPart = ElevationWorker.SelectItems(splitReq, needsAdmin: false).TweakValues;
                var deadLogs = ElevationWorker.Failed(splitReq, "x").Logs;
                Test("split", adminPart.Count == 2 && userPart.Count == 1 && userPart.ContainsKey(WindowsTweaks.IdMouseAccel));
                Test("failure logs", deadLogs.Count == 3 && deadLogs.All(l => !l.Success));
                splitReq.TweakValues.Remove(GpuTweaks.IdNvVsync);
                var partial = ElevationWorker.ExecuteSplit(splitReq, (WorkerRequest admin, out bool canceled) =>
                {
                    canceled = false;
                    return ElevationWorker.Failed(admin, "write failed");
                }, user => new WorkerResponse { Logs = { TweakOperationLog.Ok(user.TweakValues.Keys.Single(), "") } }, out _);
                Test("single failure", !partial.Success && partial.Logs.Count == 2 &&
                    partial.Logs.Exists(l => !l.Success && l.TweakId == WindowsTweaks.IdHags) &&
                    partial.Logs.Exists(l => l.Success && l.TweakId == WindowsTweaks.IdMouseAccel));
            });

            FileGroup("Nvidia.ApplyAndRestore", tmpJson => {
                Test("Nvidia.InvalidCacheSize", GpuTweaks.Apply(GpuTweaks.IdNvShaderCache, "invalid", false).Message ==
                    "Invalid shader cache size: invalid");
                bool VerifyCap(Func<string> read) => GpuTweaks.VerifyNvidiaSave(GpuTweaks.IdNvMaxFps, "0", false, read).Success;
                Test("save read error", !VerifyCap(() => throw new InvalidOperationException("read failed")));
                Test("save default", VerifyCap(() => "0"));
                Test("save mismatch", !VerifyCap(() => "60"));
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
                Test("restore-read", VerifyRestore(_ => throw new InvalidOperationException("read failed"), false));
                Test("restore-mismatch", VerifyRestore(key => new NvDrsBackupEntry { Found = key == NvidiaDrs.SET_VSYNC_TEAR_CONTROL }, false));
                Test("still-present", VerifyRestore(_ => new NvDrsBackupEntry { Found = true, U32Value = 1 }, false));
                Test("deleted", VerifyRestore(key => nvBackup.NvSettings.First(s => s.SettingId == key), true));
                Test("restore default", VerifyRestore(key => key == NvidiaDrs.SET_VSYNC_MODE
                    ? new NvDrsBackupEntry { Found = true, WasPredefined = true } : nvBackup.NvSettings[1], true));
                Test("valid IDs", GpuTweaks.HasOriginal(GpuTweaks.IdNvVsync, nvBackup));
                nvBackup.NvSettings[1].SettingId = NvidiaDrs.SET_VSYNC_MODE;
                Test("duplicate ID", !GpuTweaks.HasOriginal(GpuTweaks.IdNvVsync, nvBackup));
                Test("wrong IDs", !GpuTweaks.HasOriginal(GpuTweaks.IdNvShaderCache, nvBackup));
                nvBackup.NvSettings.RemoveAt(1);
                Test("missing ID", !GpuTweaks.HasOriginal(GpuTweaks.IdNvVsync, nvBackup));
                Test("Restore.NvidiaMissingSetting", NvidiaDrs.RestoreResult(true, NvidiaDrs.NVAPI_SETTING_NOT_FOUND) != NvidiaDrs.NVAPI_OK &&
                    NvidiaDrs.RestoreResult(false, NvidiaDrs.NVAPI_SETTING_NOT_FOUND) == NvidiaDrs.NVAPI_OK &&
                    NvidiaDrs.RestoreResult(false, -1) == -1);
            });

            Group("Amd.SyncConflictAndRollback", () => {
                var p = new SystemProfile { GpuVendor = GpuVendor.Amd, PrimaryMaxHz = 240, PrimaryCurrentHz = 120 };
                p.Displays.Add(new DisplayInfo { IsPrimary = true, MaxHz = 240, CurrentHz = 120, VrrSupported = true });
                var displays = new List<AmdDisplayBackup>();
                var groups = new List<AmdAdlxGroupBackup> { new AmdAdlxGroupBackup { VsyncSupported = true, FrtcSupported = true } };
                var items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
                var supported = GpuTweaks.BuildAmdDescriptors(p, displays, new List<AmdAdlxGroupBackup>
                    { new AmdAdlxGroupBackup { VsyncSupported = true, EnhancedSyncSupported = true } });
                var request = new WorkerRequest { Action = "apply", TweakValues =
                    { [GpuTweaks.IdAmdVsync] = "1", [GpuTweaks.IdAmdEnhancedSync] = "TRUE" } };
                var blocked = ElevationWorker.PrepareAmdSync(request, supported, request.TweakValues.ToList(), true, out bool saveBlocked);
                bool SkipsPair(List<TweakDescriptor> descriptors) =>
                    ElevationWorker.PrepareAmdSync(request, descriptors, request.TweakValues.ToList(), true, out bool save) == null && !save;
                Test("locked pair", SkipsPair(items));
                request.TweakValues[GpuTweaks.IdAmdVsync] = "invalid";
                Test("invalid VSync", SkipsPair(supported));
                request.TweakValues[GpuTweaks.IdAmdEnhancedSync] = "False";
                Test("invalid before save", SkipsPair(supported));
                request.TweakValues[GpuTweaks.IdAmdVsync] = "1";
                Test("locked before save", SkipsPair(items));
                var changes = request.TweakValues.ToList();
                Test("Amd.SyncConflict", blocked?.Logs.Count == 2 && blocked.Logs.All(l => !l.Success) &&
                    blocked.Logs.Select(l => l.TweakId).Distinct().Count() == 2);
                Test("Amd.SyncPreSave", !saveBlocked &&
                    ElevationWorker.PrepareAmdSync(request, supported, changes, true, out bool savePair) == null && savePair &&
                    changes[0].Key == GpuTweaks.IdAmdEnhancedSync);
                request.TweakValues[WindowsTweaks.IdMouseSpeed] = "10";
                request.TweakValues[GpuTweaks.IdAmdEnhancedSync] = "true";
                bool AllFailed(WorkerResponse response) => !response.Success && response.Logs.Count == 3 &&
                    response.Logs.All(l => !l.Success) && request.TweakValues.Keys.All(id => response.Logs.Exists(l => l.TweakId == id));
                var direct = ElevationWorker.PrepareAmdSync(request, supported, request.TweakValues.ToList(), true, out _);
                Test("Amd.SyncConflict.Elevated", direct?.CancelAll == true && AllFailed(direct));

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
                Test("Amd.SyncConflict.Split", !userRan && AllFailed(split) &&
                    split.Logs.All(l => l.Message == direct?.Logs.FirstOrDefault()?.Message));
                request.TweakValues[GpuTweaks.IdAmdEnhancedSync] = "false";
                var allowed = ElevationWorker.ExecuteSplit(request, RunAdmin, RunUser, out _);
                Test("Amd.SyncConflict.DisableFirst", disabledFirst && userRan && allowed.Success &&
                    allowed.Logs.Exists(l => l.TweakId == WindowsTweaks.IdMouseSpeed));
                int restoredValue = 2;
                var failed = TweakOperationLog.Fail(GpuTweaks.IdAmdScaling, "write failed");
                GpuTweaks.RollbackAmd(failed, false, () => { restoredValue = 1; return true; });
                Test("Amd.Rollback", restoredValue == 1 && !failed.Success && failed.Message == "write failed");
                GpuTweaks.RollbackAmd(failed, false, () => false);
                Test("Amd.RollbackFailed", failed.Message == "write failed Rollback failed. Restore from backup.");
            });

            amdLine = lines.Count;

            Group("Amd.MixedScalingAndGuards", () => {
                var p = new SystemProfile { GpuVendor = GpuVendor.Amd, PrimaryMaxHz = 240, PrimaryCurrentHz = 120 };
                p.Displays.Add(new DisplayInfo { IsPrimary = true, MaxHz = 240, CurrentHz = 120, VrrSupported = true });
                var displays = new List<AmdDisplayBackup> {
                    new AmdDisplayBackup { FreeSyncSupported = true, FreeSyncEnabled = true, ScalingModeSupported = true },
                    new AmdDisplayBackup { FreeSyncSupported = true, FreeSyncEnabled = true, ScalingModeSupported = true, ScalingMode = 1 },
                    new AmdDisplayBackup { FreeSyncSupported = true }, new AmdDisplayBackup { FreeSyncEnabled = true }
                };
                var groups = new List<AmdAdlxGroupBackup> { new AmdAdlxGroupBackup { VsyncSupported = true, FrtcSupported = true } };
                (p.FreeSyncSupportedCount, p.FreeSyncEnabledCount) = AmdAdlx.FreeSyncCounts(displays);
                SystemChecker.BuildCheckCards(p, true);
                var items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
                TweakDescriptor Item(string id) => items.First(t => t.Id == id);
                var sync = Item(GpuTweaks.IdAmdFreeSync);
                var scaling = Item(GpuTweaks.IdAmdScaling);
                Test("Amd.Mixed", sync.CurrentValue == "mixed" && sync.MixedDetail == "2/3" && scaling.CurrentValue == "mixed" &&
                    scaling.MixedDetail == "" && !sync.IsDirty && !ElevationWorker.Accepts(sync, "mixed") && !ElevationWorker.Accepts(scaling, "mixed") &&
                    Item(GpuTweaks.IdAmdVsync).RecommendedValue == "3" && Item(GpuTweaks.IdAmdFrtc).RecommendedValue == "237" &&
                    p.Checks.Exists(c => c.Id == "vrr" && c.ValueText == "FreeSync 部分开启（2/3）" && c.Severity == CheckSeverity.Ok));
                sync.SelectedValue = "false";
                GpuTweaks.UpdateDynamicRecommendations(items, p);
                Test("Amd.Explicit", sync.IsDirty && ElevationWorker.Accepts(sync, "false") && Item(GpuTweaks.IdAmdFrtc).RecommendedValue == "0");
                displays[2].FreeSyncEnabled = true;
                displays[0].ScalingMode = 1;
                items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
                bool uniform = Item(GpuTweaks.IdAmdFreeSync).CurrentValue == "true" && Item(GpuTweaks.IdAmdScaling).CurrentValue == "1";
                displays.ForEach(d => d.FreeSyncEnabled = false);
                items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
                Test("Amd.Uniform", uniform && Item(GpuTweaks.IdAmdFreeSync).CurrentValue == "false");

                displays.RemoveAll(d => !d.ScalingModeSupported);
                displays.ForEach(d => { d.GpuScalingSupported = true; d.GpuScalingEnabled = false; d.ScalingMode = 0; });
                items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
                scaling = Item(GpuTweaks.IdAmdScaling);
                Test("Amd.ScalingOff", scaling.CurrentValue == "off" && scaling.SelectedValue == "off" && !scaling.IsDirty &&
                    !ElevationWorker.Accepts(scaling, "off") &&
                    GpuTweaks.Apply(scaling.Id, "off", false).Message == "Invalid AMD scaling mode: off");
                scaling.SelectedValue = "0";
                Test("Amd.EnableScaling", scaling.IsDirty && ElevationWorker.Accepts(scaling, "0"));
                displays[0].GpuScalingEnabled = true;
                items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
                Test("Amd.ScalingMixed", Item(GpuTweaks.IdAmdScaling).CurrentValue == "mixed");
                displays.Clear();
                Test("Amd.UnsupportedCodes", AmdAdlx.IsUnsupported(6) && AmdAdlx.IsUnsupported(12) &&
                    !AmdAdlx.IsUnsupported(3));
                items = GpuTweaks.BuildAmdDescriptors(p, displays, groups);
                Test("Amd.Locked", Item(GpuTweaks.IdAmdFreeSync).LockReasonKey == "LockReasonNoFreeSyncDisplay" &&
                    Item(GpuTweaks.IdAmdScaling).LockReasonKey == "LockReasonAmdUnsupported" &&
                    items.Where(t => t.Id != GpuTweaks.IdAmdFrtc && t.Id != GpuTweaks.IdAmdVsync).All(t =>
                        t.IsLocked && t.CurrentValue == "" && t.SelectedValue == "" && !t.IsDirty && !t.DiffersFromRecommended &&
                        !ElevationWorker.Accepts(t, "true")));
                items = GpuTweaks.BuildAmdDescriptors(p, displays, groups, displaysFailed: true);
                Test("Amd.PartialReadFailed", Item(GpuTweaks.IdAmdFreeSync).LockReasonKey == "LockReasonAmdReadFailed" &&
                    !Item(GpuTweaks.IdAmdFrtc).IsLocked && Item(GpuTweaks.IdAmdCleanup).LockReasonKey == "LockReasonAmdUnsupported");
                groups.Clear();
                Test("Amd.NoData", GpuTweaks.BuildAmdDescriptors(p, displays, groups).Count == 0);
            });

            FileGroup("Amd.RestoreAndMultiGpu", tmpJson => {
                var p = new SystemProfile { GpuVendor = GpuVendor.Amd };
                var groups = new List<AmdAdlxGroupBackup> { new AmdAdlxGroupBackup { VsyncSupported = true, FrtcSupported = true } };
                var cleanup = new TweakDescriptor { Id = GpuTweaks.IdAmdCleanup };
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
                Test("Amd.CleanupCanTurnOff", noBackup && allOff && unsupported && canRestore && GpuTweaks.CanTurnOffCleanup(cleanup, backup));

                var read = new TweakBackupRecord();
                read.AmdGroups.Add(new AmdAdlxGroupBackup { FrtcSupported = true, FrtcFps = 77 });
                groups[0].FrtcFps = 60;
                bool SameFrtc() => GpuTweaks.AmdValues(GpuTweaks.IdAmdFrtc, saved).SequenceEqual(GpuTweaks.AmdValues(GpuTweaks.IdAmdFrtc, read));
                bool sameWhileOff = SameFrtc();
                bool offMatches = GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdFrtc, saved, read) &&
                    GpuTweaks.AmdMatchesTarget(GpuTweaks.IdAmdFrtc, "0", read);
                groups[0].FrtcEnabled = read.AmdGroups[0].FrtcEnabled = true;
                Test("Amd.FrtcValues", sameWhileOff && !SameFrtc());
                Test("Amd.ReadBackMatch", offMatches && !GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdFrtc, saved, read) &&
                    !GpuTweaks.AmdMatchesTarget(GpuTweaks.IdAmdFrtc, "60", read));
                read.AmdGroups[0].FrtcFps = 60;
                groups.Add(new AmdAdlxGroupBackup { GpuUniqueId = 1, FrtcSupported = true });
                Test("Amd.MissingGpu", !GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdFrtc, saved, read));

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
                Test("Amd.LegacyBoost", boostOff && leavesBoost && otherCard && sameCard && noBoost &&
                    GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdAntiLag, saved, read, checkBoost));
                backup.Records[GpuTweaks.IdAmdAntiLag] = saved;
                backup.Records[GpuTweaks.IdAmdCleanup] = upgrade;
                Test("Amd.RestoreOrder", BackupStore.RestoreAllIds(backup, p, new List<TweakOperationLog>())
                    .SequenceEqual(new[] { GpuTweaks.IdAmdCleanup, GpuTweaks.IdAmdAntiLag }));
                var original = new TweakBackupRecord { TweakId = GpuTweaks.IdAmdCleanup,
                    AmdGroups = { new AmdAdlxGroupBackup { RsrSupported = true, RsrEnabled = true } } };
                Test("Amd.AddMissingFeatures", GpuTweaks.AddMissingDevices(original, upgrade) &&
                    original.AmdGroups.Count == 1 && original.AmdGroups[0] is { RsrSupported: true, RsrEnabled: true,
                        BoostSupported: true, BoostEnabled: true, BoostResolution: 75 } && !GpuTweaks.AddMissingDevices(original, upgrade));
                groups[0].ChillSupported = true;
                Test("Amd.LostChillSupport", !GpuTweaks.AmdRestoreMatches(GpuTweaks.IdAmdAntiLag, saved, read));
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
                Test("Amd.SyncOriginal", KeptSync(false) && KeptSync(true));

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
                Test("Amd.NewGpuGlobals", MatchesCleanup(added.InitialRecords[cleanupId]) && MatchesCleanup(added.Records[cleanupId]));
                var upgraded = Cleanup(Card(2, null, true), Card(1, true, false));
                Test("Amd.NewGlobalSupport", GpuTweaks.AddMissingDevices(upgraded, Cleanup(Card(2, false, false))) &&
                    MatchesCleanup(upgraded));
                added.InitialRecords[cleanupId] = Cleanup(Card(2, true, true), Card(1, false, false));
                added.Records[cleanupId] = Cleanup(Card(2, false, true), Card(1, true, false));
                BackupStore.Save(added, tmpJson);
                var legacyCleanup = BackupStore.LoadStrict(tmpJson);
                Test("Amd.LegacyGlobals", MatchesCleanup(legacyCleanup.InitialRecords[cleanupId]) &&
                    legacyCleanup.Records[cleanupId].AmdGroups.All(g => !g.RsrEnabled && !g.AfmfEnabled) &&
                    GpuTweaks.AmdRestoreMatches(cleanupId, legacyCleanup.Records[cleanupId], Cleanup(Card(2, false, true), Card(1, false, false))));
                restored.AmdGroups[1].BoostResolution = 80;
                Test("Amd.PerGpuBoost", !GpuTweaks.AmdRestoreMatches(cleanupId, legacyCleanup.InitialRecords[cleanupId], restored));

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
                Test("Amd.ScalingInitial", KeptMode(scalingBackup.InitialRecords[scaling]));
                Test("Amd.ScalingUndo", KeptMode(scalingBackup.Records[scaling]));

                const string sync = GpuTweaks.IdAmdFreeSync;
                AmdDisplayBackup Display(ulong id, bool on) => new AmdDisplayBackup
                    { DisplayUniqueId = id, FreeSyncSupported = true, FreeSyncEnabled = on };
                BackupStore.EnsureSaved(sync, () => new TweakBackupRecord
                    { AmdDisplays = new List<AmdDisplayBackup> { Display(1, false) } }, tmpJson);
                BackupStore.EnsureSaved(sync, () => new TweakBackupRecord
                    { AmdDisplays = new List<AmdDisplayBackup> { Display(1, true), Display(2, true) } }, tmpJson);
                bool BothDisplays(bool all) => BackupStore.GetRecord(sync, tmpJson, all)?.AmdDisplays is { Count: 2 } displays &&
                    !displays[0].FreeSyncEnabled && displays[1].DisplayUniqueId == 2 && displays[1].FreeSyncEnabled;
                Test("Restore.NewDisplay", BothDisplays(true) && BothDisplays(false));
                var originalSync = BackupStore.GetRecord(sync, tmpJson, true)!;
                var changedSync = BackupStore.GetRecord(sync, tmpJson)!;
                changedSync.AmdDisplays!.Reverse();
                changedSync.AmdDisplays[0].ScalingMode = 2;
                bool SameSync() => GpuTweaks.AmdValues(sync, originalSync).SequenceEqual(GpuTweaks.AmdValues(sync, changedSync));
                bool sameSync = SameSync();
                changedSync.AmdDisplays[0].FreeSyncEnabled = false;
                Test("Restore.AmdRelevantValues", sameSync && !SameSync());
            });

            FileGroup("PresentMon.SessionAndCleanup", path => {
                Test("PresentMon.SessionOwnership", PresentMonService.BuildSessionName(12) == "Untweak_12" &&
                    !PresentMonService.ShouldCleanupOldSession(12, 12, _ => false) &&
                    !PresentMonService.ShouldCleanupOldSession(11, 12, _ => true) &&
                    !PresentMonService.ShouldCleanupOldSession(11, 12, _ => throw new InvalidOperationException()) &&
                    PresentMonService.ShouldCleanupOldSession(11, 12, _ => false) &&
                    PresentMonService.IsValidSessionName("Untweak") && PresentMonService.IsValidSessionName("Untweak_11") &&
                    !PresentMonService.IsValidSessionName("Untweak_11 --other"));
                Test("PresentMon.CleanupFailure", !PresentMonService.TerminateSession(string.Empty, "Untweak_11"));
                var terminated = new List<string>();
                void Update(int pid, bool starting, bool success = true) =>
                    PresentMonService.UpdateSessionRecords(path, pid, PresentMonService.BuildSessionName(pid), starting,
                        oldPid => oldPid != 11, () => 5000, (name, _) => { terminated.Add(name); return success; });
                bool Has(params string[] names) =>
                    JsonFile.Read<string[][]>(path)?.Select(pair => pair[1]).SequenceEqual(names) == true;
                JsonFile.SaveAtomic(path, new[] { "11", "Untweak" });
                Update(12, true, success: false);
                Test("PresentMon.LegacyRetry", terminated.SequenceEqual(new[] { "Untweak" }) && Has("Untweak", "Untweak_12"));
                Update(12, false);
                Test("PresentMon.PendingAfterExit", Has("Untweak"));
                Update(12, true, success: false);
                Update(13, true);
                Test("PresentMon.RetrySucceeded", terminated.SequenceEqual(new[] { "Untweak", "Untweak", "Untweak" }) &&
                    Has("Untweak_12", "Untweak_13"));
                Update(12, false);
                Test("PresentMon.OlderExitsFirst", Has("Untweak_13"));
                Update(13, false);
                Test("PresentMon.LastExit", !File.Exists(path));

                File.WriteAllText(path, @"[null,42,[""11"",""Untweak_99""],[""12"",""Untweak_12""]]");
                Update(13, true);
                Update(13, true);
                Test("PresentMon.InvalidRecords", Has("Untweak_12", "Untweak_13") && terminated.Count == 3);

                int budget = 5000;
                terminated.Clear();
                PresentMonService.UpdateSessionRecords(path, 14, "Untweak_14", true, _ => false, () => budget,
                    (name, ms) => { terminated.Add(name); budget -= ms; return false; });
                Test("PresentMon.CleanupTimeout", terminated.SequenceEqual(new[] { "Untweak_12" }) &&
                    Has("Untweak_12", "Untweak_13", "Untweak_14"));
                const string missing = "warning: ignoring options\r\nerror: no existing sessions found: Untweak_12\r\n";
                Test("PresentMon.MissingSession", PresentMonService.SessionCleared(7, missing) &&
                    PresentMonService.SessionCleared(7, Encoding.UTF8.GetString(Encoding.Unicode.GetBytes(missing))) &&
                    !PresentMonService.SessionCleared(7, "error: failed to terminate existing session (5)"));
            });

            Group("PresentMon.EmbeddedAndWorker", () => {
                using (var resStream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PresentMonService.EmbeddedResourceName))
                {
                    string actualSha = resStream != null ? PresentMonService.ComputeSha256Hex(resStream) : "MISSING";
                    Test("PresentMon.EmbeddedSha256", string.Equals(actualSha, PresentMonService.ExpectedSha256, StringComparison.OrdinalIgnoreCase));
                }
                Test("PresentMon.ExitBeforeF11", CheckWorkerExitBeforeF11());
                using (var waiting = new VerifySessionController())
                using (var stalled = new SelfCheckReader(new TaskCompletionSource<string?>().Task))
                {
                    string? fault = null;
                    waiting.Faulted += error => fault = error;
                    Test("Verify.ResultDeadline", waiting.ListenForResultAsync(stalled, CancellationToken.None, 10).Wait(1000) &&
                        fault?.Contains("Timed out") == true);
                }
                static (string? Line, bool TimedOut, string? Error) ReadOutcome(TextReader reader) =>
                    VerifySessionController.ReadLineWithTimeoutAsync(reader, 0).GetAwaiter().GetResult();

                using var input = new StringReader("STARTED");
                var line = ReadOutcome(input);
                var eof = ReadOutcome(input);
                var timeout = ReadOutcome(new SelfCheckReader(new TaskCompletionSource<string?>().Task));
                var failure = ReadOutcome(new SelfCheckReader(Task.FromException<string?>(new IOException("read failed"))));
                Test("line", line == ("STARTED", false, null));
                Test("eof", eof == (null, false, null));
                Test("timeout", timeout == (null, true, null));
                Test("failure", failure.Line == null && !failure.TimedOut && failure.Error?.Contains("read failed") == true);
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
                    Test("PresentMon.CancelDuringPrompt", answered && ended);
                }
            });

            Group("PresentMon.CsvAndVerifyStore", () => {
                string Csv(int count, string column, string latency, int slow, int normal, string cpu)
                {
                    var csv = new StringBuilder($"Application,SwapChainAddress,MsBetweenPresents,{column},MsGPUBusy,MsCPUBusy\n");
                    csv.Append(string.Concat(Enumerable.Repeat("other.exe,0xDECOY,50,NA,1,1\n", 20)));
                    for (int i = 0; i < count; i++)
                        csv.AppendLine($"game.exe,0xMAIN,{(i < count / 100 ? slow : normal)},{(i % 5 == 0 ? "NA" : latency)},6.0,{cpu}");
                    return csv.ToString();
                }
                var beforeCsv = Csv(6000, "DisplayLatency", "18", 20, 10, "5.0");
                var afterCsv = Csv(6600, "MsUntilDisplayed", "15", 16, 9, "4.5");
                var mBefore = PresentMonService.ComputeMetricsFromReader(new StringReader(beforeCsv));
                var mAfter = PresentMonService.ComputeMetricsFromReader(new StringReader(afterCsv));
                Test("samples", mBefore != null && mAfter != null);
                if (mBefore != null && mAfter != null)
                {
                    var cmp = PresentMonService.Compare(mBefore, mAfter);
                    Test("frames", mBefore.FrameCount == 6000);
                    Test("low1%", Math.Abs(mBefore.OnePercentLowFps - 50.0) < 0.01);
                    Test("p99", Math.Abs(mBefore.P99FrameTimeMs - 10.0) < 0.01);
                    Test("latency", mBefore.DisplayLatencyMs.HasValue && Math.Abs(mBefore.DisplayLatencyMs.Value - 18.0) < 0.01);
                    Test("gpu", cmp.GpuFrameTime.IsNoChange);
                    Test("delta", cmp.DisplayLatency.DeltaPercentRounded < -10);
                    Test("verdict", cmp.OverallVerdict == VerifyVerdict.Better);
                }
                var previous = new VerifyStoreState { Before = mBefore, After = mAfter };
                VerifyStoreState ReloadResults() => JsonFile.FromString<VerifyStoreState>(JsonFile.ToSingleLineString(previous))!;
                bool legacyResults = ReloadResults() is { HasResults: true, AfterOutdated: false };
                previous.AfterOutdated = true;
                Test("VerifyStore.AfterOutdated", legacyResults && ReloadResults() is
                    { AfterOutdated: true, Before.FrameCount: 6000, After.FrameCount: 6600 });
                var bootUtc = DateTime.UtcNow;
                var pending = new VerifyStoreState { PendingRebootBootId = 42, PendingRebootBootUtc = bootUtc.ToString("o") };
                bool sameBoot = VerifyStore.IsSameBoot(pending, 42, bootUtc.AddHours(2));
                bool restarted = !VerifyStore.IsSameBoot(pending, 43, bootUtc);
                pending.PendingRebootBootId = null;
                Test("VerifyStore.BootIdIgnoresClockShift", sameBoot && restarted &&
                    VerifyStore.IsSameBoot(pending, 42, bootUtc.AddSeconds(10)) &&
                    !VerifyStore.IsSameBoot(pending, 42, bootUtc.AddHours(2)));
                bool SameMetrics(string name, string suffix = "")
                {
                    var csv = beforeCsv.Replace("game.exe", name).Replace(",5.0", ",5.0" + suffix);
                    var metrics = PresentMonService.ComputeMetricsFromReader(new StringReader(csv));
                    return metrics != null && metrics.FrameCount == 6000 && metrics.ProcessName == "game,release.exe" &&
                        metrics.AvgFps == mBefore?.AvgFps && metrics.DisplayLatencyMs == mBefore?.DisplayLatencyMs;
                }
                Test("quoted", SameMetrics("\"game,release.exe\""));
                Test("comma", SameMetrics("game,release.exe", ","));
                VerifyRunMetrics? Sample(int frames, int ms) => PresentMonService.ComputeMetricsFromReader(
                    new StringReader("MsBetweenPresents\n" + string.Concat(Enumerable.Repeat(ms + "\n", frames))));
                Test("PresentMon.Duration", Sample(100, 10) == null && Sample(99, 600) == null &&
                    Sample(100, 589) == null && Sample(100, 590) != null && Sample(100, 591) != null);
                var missing = PresentMonService.ComputeMetricsFromReader(new StringReader(afterCsv.Replace(",6.0,4.5", ",NA,NA")));
                var partial = missing != null && mBefore != null ? PresentMonService.Compare(mBefore, missing) : null;
                Test("PresentMon.MissingSamples", partial != null && !partial.CpuFrameTime.Available && !partial.GpuFrameTime.Available &&
                    partial.DisplayLatency.Available && partial.AvgFps.Available);
                var damaged = PresentMonService.Compare(
                    new VerifyRunMetrics { AvgFps = 0.000001, OnePercentLowFps = 40, DisplayLatencyMs = double.PositiveInfinity },
                    new VerifyRunMetrics { AvgFps = 150, OnePercentLowFps = 60, DisplayLatencyMs = 5 });
                Test("PresentMon.InvalidComparison", !damaged.AvgFps.Available && !damaged.DisplayLatency.Available &&
                    !damaged.P99FrameTime.Available && damaged.OnePercentLow.DeltaPercentRounded == 50 &&
                    damaged.OverallVerdict == VerifyVerdict.InsufficientData);
                var valid = new VerifyRunMetrics { AvgFps = 100, OnePercentLowFps = 75 };
                VerifyVerdict Verdict(double avg, double low) => PresentMonService.Compare(valid,
                    new VerifyRunMetrics { AvgFps = avg, OnePercentLowFps = low }).OverallVerdict;
                Test("PresentMon.Directions", Verdict(103, 75) == VerifyVerdict.Better && Verdict(97, 75) == VerifyVerdict.Worse &&
                    Verdict(140, 72) == VerifyVerdict.Mixed && Verdict(95, 90) == VerifyVerdict.Mixed && Verdict(102.9, 74) == VerifyVerdict.NoChange);
                var first = new VerifyRunMetrics { ProcessName = "game.exe", DisplayWidth = 2560, DisplayHeight = 1440, DisplayHz = 240,
                    AvgFps = 100, OnePercentLowFps = 75, GpuFrameTimeMs = 4, CpuFrameTimeMs = 5 };
                var next = new VerifyRunMetrics { ProcessName = "GAME.exe", DisplayWidth = 2560, DisplayHeight = 1440, DisplayHz = 120,
                    AvgFps = 110, OnePercentLowFps = 75, GpuFrameTimeMs = 6, CpuFrameTimeMs = 7 };
                var changed = PresentMonService.Compare(first, next);
                Test("PresentMon.Display", changed.DisplayMismatch && changed.BeforeDisplaySummary == "2560×1440 @ 240Hz" &&
                    !changed.ProcessMismatch && changed.OverallVerdict == VerifyVerdict.Better);
                Test("PresentMon.Neutral", changed.GpuFrameTime.IsNeutral && !changed.GpuFrameTime.IsWorse &&
                    changed.CpuFrameTime.IsNeutral && !changed.CpuFrameTime.IsWorse);
                next.ProcessName = "other.exe";
                Test("PresentMon.Process", PresentMonService.Compare(first, next) is
                    { ProcessMismatch: true, OverallVerdict: VerifyVerdict.ProcessMismatch });
                var noLow = new VerifyRunMetrics { AvgFps = 125 };
                Test("PresentMon.InsufficientData", PresentMonService.Compare(valid, noLow).OverallVerdict == VerifyVerdict.InsufficientData &&
                    PresentMonService.Compare(noLow, valid).OverallVerdict == VerifyVerdict.InsufficientData &&
                    PresentMonService.Compare(valid, valid).OverallVerdict == VerifyVerdict.NoChange);
            });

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
