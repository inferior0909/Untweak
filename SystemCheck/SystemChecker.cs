using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Untweak.Models;
using Untweak.Tweaks.Gpu;
using Untweak.Tweaks.Windows;
using Microsoft.Win32;

namespace Untweak.SystemCheck
{
    public static class SystemChecker
    {
        private static readonly Guid PowerSaverSchemeGuid = new Guid("a1841308-3541-4fab-bc81-f71556f20b4a");

        public static bool IsProcessElevated()
        {
            try
            {
                using var id = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        public static SystemProfile RunAll(bool zh)
        {
            var p = new SystemProfile();

            DetectOs(p);
            DetectFormFactor(p);
            DetectFreshInstall(p);
            DetectDisplayRefresh(p);
            DetectRam(p);
            string cpuName = DetectCpuAndPower(p);
            p.MouseAccelEnabled = WindowsTweaks.ReadCurrentValue(WindowsTweaks.IdMouseAccel) == "true";
            DetectStorageAndPagefile(p);
            DetectGpuAndVrr(p, cpuName);
            DetectRebar(p);
            DetectNetwork(p);
            DetectSecurity(p);

            BuildCheckCards(p, zh);
            return p;
        }

        private static void DetectOs(SystemProfile p)
        {
            p.OsBuild = WindowsTweaks.GetCurrentOsBuild();
            var prod = RegistryHelper.ReadString(RegistryHive.LocalMachine, WindowsTweaks.WindowsVersionKey, "ProductName") ?? "Windows";
            if (p.IsWindows11 && prod.Contains("Windows 10"))
                prod = prod.Replace("Windows 10", "Windows 11");
            p.OsCaption = $"{prod} (Build {p.OsBuild})";
        }

        // ponytail: any battery counts as a laptop, so a desktop with a USB UPS does too. If that matters, ask GetPwrCapabilities (BatteriesAreShortTerm).
        private static void DetectFormFactor(SystemProfile p)
        {
            if (NativeMethods.GetSystemPowerStatus(out var sps) && sps.BatteryFlag != 255)
            {
                p.IsDesktop = (sps.BatteryFlag & 128) != 0;
                return;
            }

            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT DeviceID FROM Win32_Battery");
                using var results = searcher.Get();
                p.IsDesktop = results.Count == 0;
            }
            catch
            {
                p.IsDesktop = true;
            }
        }

        private static void DetectFreshInstall(SystemProfile p)
        {
            p.IsFreshInstall = false;

            try
            {
                using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var setup = hklm.OpenSubKey(@"SYSTEM\Setup", false);
                bool hasSourceOs = setup != null && setup.GetSubKeyNames().Any(n => n.StartsWith("Source OS", StringComparison.OrdinalIgnoreCase));
                if (hasSourceOs) return;

                int? installEpoch = RegistryHelper.ReadDword(RegistryHive.LocalMachine, WindowsTweaks.WindowsVersionKey, "InstallDate");
                if (installEpoch.HasValue && installEpoch.Value > 0)
                {
                    var dt = DateTimeOffset.FromUnixTimeSeconds(installEpoch.Value).LocalDateTime;
                    if ((DateTime.Now - dt).TotalDays > 7) return;
                }
            }
            catch { }

            try
            {
                int fileCount = 0;
                foreach (var folder in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments })
                {
                    var path = Environment.GetFolderPath(folder);
                    if (Directory.Exists(path))
                        fileCount += Directory.EnumerateFiles(path).Take(10 - fileCount).Count();
                    if (fileCount >= 10) return;
                }
            }
            catch { }

            try
            {
                int appCount = 0;
                foreach (var keyPath in new[]
                {
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                    @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
                })
                {
                    using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                    using var u = hklm.OpenSubKey(keyPath, false);
                    if (u != null) appCount += u.SubKeyCount;
                    if (appCount >= 35) return;
                }
            }
            catch { }

            p.IsFreshInstall = true;
        }

        private static Dictionary<string, string> DisplayNames()
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            const uint flags = NativeMethods.QDC_ONLY_ACTIVE_PATHS;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (NativeMethods.GetDisplayConfigBufferSizes(flags, out uint count, out uint modes) != 0) break;
                var paths = new NativeMethods.DisplayPath[count];
                int result = NativeMethods.QueryDisplayConfig(flags, ref count, paths, ref modes, new NativeMethods.DisplayMode[modes], IntPtr.Zero);
                if (result == 122) continue; // A hotplug can change the required buffer sizes.
                if (result != 0) break;
                for (int i = 0; i < count; i++)
                {
                    var path = paths[i];
                    var source = new NativeMethods.SourceName { Header = new NativeMethods.DeviceHeader
                        { Type = 1, Size = (uint)Marshal.SizeOf<NativeMethods.SourceName>(), Adapter = path.SourceAdapter, Id = path.SourceId } };
                    var target = new NativeMethods.TargetName { Header = new NativeMethods.DeviceHeader
                        { Type = 2, Size = (uint)Marshal.SizeOf<NativeMethods.TargetName>(), Adapter = path.TargetAdapter, Id = path.TargetId } };
                    if (NativeMethods.DisplayConfigGetDeviceInfo(ref source) == 0 && !names.ContainsKey(source.DeviceName) &&
                        NativeMethods.DisplayConfigGetDeviceInfo(ref target) == 0 && (target.Flags & 1) != 0)
                        names[source.DeviceName] = target.FriendlyName.Trim();
                }
                break;
            }
            return names;
        }

        private static IEnumerable<NativeMethods.DISPLAY_DEVICEW> ActiveDisplays()
        {
            for (uint i = 0; ; i++)
            {
                var device = new NativeMethods.DISPLAY_DEVICEW { cb = (uint)Marshal.SizeOf<NativeMethods.DISPLAY_DEVICEW>() };
                if (!NativeMethods.EnumDisplayDevicesW(null, i, ref device, 0)) yield break;
                if ((device.StateFlags & NativeMethods.DISPLAY_DEVICE_ACTIVE) != 0) yield return device;
            }
        }

        private static bool VirtualAdapter(string id) => id.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase);

        private static void DetectDisplayRefresh(SystemProfile p)
        {
            var names = DisplayNames();
            CollectDisplays(p, ActiveDisplays(), ReadMode);
            foreach (var display in p.Displays)
                if (names.TryGetValue(display.DeviceName, out var name)) display.Name = name;
        }

        internal static void CollectDisplays(SystemProfile p, IEnumerable<NativeMethods.DISPLAY_DEVICEW> devices, Func<string?, DisplayInfo?> read)
        {
            // Cloned outputs share one Windows desktop source.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var device in devices)
            {
                bool primary = (device.StateFlags & NativeMethods.DISPLAY_DEVICE_PRIMARY_DEVICE) != 0;
                if (string.IsNullOrEmpty(device.DeviceName) || (!primary && VirtualAdapter(device.DeviceID)) || !seen.Add(device.DeviceName)) continue;
                var display = read(device.DeviceName) ?? (primary ? read(null) ?? new DisplayInfo() : null);
                if (display == null) continue;
                display.DeviceName = device.DeviceName;
                display.AdapterId = device.DeviceID;
                display.IsPrimary = primary;
                if (primary) p.Displays.Insert(0, display);
                else p.Displays.Add(display);
            }

            var main = p.Displays.Find(d => d.IsPrimary) ?? read(null) ?? new DisplayInfo();
            if (!main.IsPrimary && p.Displays.Count > 0)
            {
                main.IsPrimary = true;
                p.Displays.Insert(0, main);
            }
            p.PrimaryWidth = main.Width;
            p.PrimaryHeight = main.Height;
            p.PrimaryCurrentHz = main.CurrentHz;
            p.PrimaryMaxHz = main.MaxHz;
        }

        internal static int NormalizeRefreshRate(int hz) => hz <= 1 ? 0 : hz;

        private static DisplayInfo? ReadMode(string? deviceName)
        {
            var cur = new NativeMethods.DEVMODEW { dmSize = (ushort)Marshal.SizeOf<NativeMethods.DEVMODEW>() };
            if (!NativeMethods.EnumDisplaySettingsExW(deviceName, NativeMethods.ENUM_CURRENT_SETTINGS, ref cur, 0)) return null;
            int currentHz = NormalizeRefreshRate((int)cur.dmDisplayFrequency);
            int maxHz = currentHz;
            var mode = new NativeMethods.DEVMODEW { dmSize = cur.dmSize };
            for (int i = 0; NativeMethods.EnumDisplaySettingsExW(deviceName, i, ref mode, 0); i++)
            {
                if (mode.dmPelsWidth == cur.dmPelsWidth && mode.dmPelsHeight == cur.dmPelsHeight &&
                    mode.dmBitsPerPel == cur.dmBitsPerPel)
                    maxHz = Math.Max(maxHz, NormalizeRefreshRate((int)mode.dmDisplayFrequency));
            }
            return new DisplayInfo { Width = (int)cur.dmPelsWidth, Height = (int)cur.dmPelsHeight,
                CurrentHz = currentHz, MaxHz = maxHz };
        }

        private static void DetectRam(SystemProfile p)
        {
            int modules = 0;
            long totalMb = 0;
            int maxSpeed = 0;

            try
            {
                using var s = new ManagementObjectSearcher("SELECT Capacity, Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory");
                foreach (ManagementObject mo in s.Get())
                {
                    modules++;
                    totalMb += Convert.ToInt64(mo["Capacity"] ?? 0) / (1024 * 1024);
                    int sp = Convert.ToInt32(mo["ConfiguredClockSpeed"] ?? 0);
                    if (sp == 0 || sp == 0xFFFF) sp = Convert.ToInt32(mo["Speed"] ?? 0); // not reported
                    if (sp > maxSpeed && sp < 20000) maxSpeed = sp;
                }
                p.RamModulesCount = modules;
                p.TotalRamGb = (int)Math.Round(totalMb / 1024.0);
                p.RamSpeedMhz = maxSpeed;
            }
            catch { }
        }

        private static string DetectCpuAndPower(SystemProfile p)
        {
            string cpuName = (RegistryHelper.ReadString(RegistryHive.LocalMachine, @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString") ?? "Unknown CPU").Trim();
            p.CpuShortName = ShortenCpuName(cpuName);
            p.IsAmdDualCcdX3D = IsDualCcdX3D(cpuName);
            p.IsIntelHybrid = IsHybridCore(cpuName);

            p.ActivePowerPlanGuid = WindowsTweaks.GetActivePowerSchemeGuid();
            p.ActivePowerPlanName = WindowsTweaks.GetPowerSchemeFriendlyName(p.ActivePowerPlanGuid);
            return cpuName;
        }

        // 7945HX3D / 9955HX3D are the laptop versions
        internal static bool IsDualCcdX3D(string cpuName) =>
            Regex.IsMatch(cpuName, @"\b(7900|7950|7945H|9900|9950|9955H)X3D\b", RegexOptions.IgnoreCase);

        // Desktop i5-12400/12490/12500/12600 have no efficiency cores, unlike their K and H versions
        internal static bool IsHybridCore(string cpuName) =>
            Regex.IsMatch(cpuName, @"Core\(TM\)\s+(Ultra|[3579] \d{3}[HU])|i3-1[23]\d\d[UP]|(?!i5-12(4[09]0|500|600)(?![HK]))i[579]-1[234]\d{2,3}", RegexOptions.IgnoreCase);

        // For display only; what needs protecting is decided from the full name.
        // AMD: just the model, "AMD Ryzen 9 9950X3D 16-Core Processor" -> "Ryzen 9 9950X3D"
        internal static string ShortenCpuName(string raw) =>
            raw.StartsWith("AMD ", StringComparison.OrdinalIgnoreCase)
                ? Regex.Replace(raw.Substring(4), @"\(TM\)|( \w+[- ]Cores?)?( Processor)?( (with|w/) .*| Radeon .*)?$", "", RegexOptions.IgnoreCase).Trim()
                : raw.Replace("Intel(R) Core(TM) ", "").Replace(" Processor", "").Trim();

        private const string DiscreteArc = @"\bArc\b.*\b(A[3-7]|B[5-7])\d{1,2}(?!\d)";

        private static string ShortenGpuName(string raw, string cpuName)
        {
            string name = Regex.Replace(raw, @"\((R|TM)\)", "", RegexOptions.IgnoreCase).Trim();
            name = Regex.Replace(name, @"^(NVIDIA\s+|Intel\s+|AMD\s+)?(GeForce\s+|Radeon\s+(?=RX\b))?", "", RegexOptions.IgnoreCase);
            name = Regex.Replace(name, @"\s+(Laptop\s+)?GPU(\s+\(.*\))?$", "", RegexOptions.IgnoreCase);
            if (Regex.IsMatch(name, @"^(Arc|Radeon)\b", RegexOptions.IgnoreCase))
                name = Regex.Replace(name, @"\s+Graphics$", "", RegexOptions.IgnoreCase);
            if (name == "Radeon")
            {
                var model = Regex.Match(cpuName, @"\bRadeon\s+\d{3,4}[MS]\b", RegexOptions.IgnoreCase);
                if (model.Success) return model.Value;
            }
            return name;
        }

        private static void DetectStorageAndPagefile(SystemProfile p)
        {
            try
            {
                var sysDrive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
                p.SystemDriveFreeGb = sysDrive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                p.SystemDriveLowSpace = p.SystemDriveFreeGb < 20.0;
                p.SystemDriveKnown = true;
            }
            catch { }

            try
            {
                var pi = new NativeMethods.PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<NativeMethods.PERFORMANCE_INFORMATION>() };
                if (NativeMethods.GetPerformanceInfo(out pi, pi.cb))
                {
                    ulong commit = pi.CommitLimit.ToUInt64();
                    ulong phys = pi.PhysicalTotal.ToUInt64();
                    if (phys > 0)
                    {
                        p.PagefileDisabled = commit <= phys;
                        p.PagefileKnown = true;
                    }
                }
            }
            catch { }

            try
            {
                if (WindowsTweaks.RunHidden("fsutil.exe", "behavior query disabledeletenotify", out string outText) == 0)
                    p.TrimEnabled = ParseTrimEnabled(outText);
            }
            catch { }
        }

        // The ReFS line is skipped: only NTFS matters here, and it is the one the "enable" button turns on.
        internal static bool? ParseTrimEnabled(string fsutilOutput)
        {
            var match = Regex.Match(fsutilOutput, @"^[ \t]*(?:NTFS[ \t]+)?DisableDeleteNotify\s*=\s*([01])\b",
                RegexOptions.IgnoreCase | RegexOptions.Multiline);
            return match.Success ? match.Groups[1].Value == "0" : null;
        }

        private static void DetectGpuAndVrr(SystemProfile p, string cpuName)
        {
            p.HagsMode = RegistryHelper.ReadDword(RegistryHive.LocalMachine, WindowsTweaks.GraphicsDriversKey, WindowsTweaks.HagsVal) ?? -1;

            var dxGlobal = RegistryHelper.ReadString(RegistryHive.CurrentUser, WindowsTweaks.UserGpuPrefKey, WindowsTweaks.DirectXGlobalVal);
            p.VrrWindowsEnabled = RegistryHelper.ReadSemicolonSetting(dxGlobal, "VRROptimizeEnable") == "1";

            try
            {
                using var s = new ManagementObjectSearcher("SELECT Name, AdapterCompatibility, PNPDeviceID FROM Win32_VideoController");
                SelectGpu(p, s.Get().Cast<ManagementObject>().Select(mo =>
                    (mo["Name"]?.ToString() ?? string.Empty, mo["AdapterCompatibility"]?.ToString() ?? string.Empty, mo["PNPDeviceID"]?.ToString() ?? string.Empty)), cpuName);
            }
            catch { }

            if (p.GpuVendor == GpuVendor.Nvidia)
            {
                using var drs = NvidiaDrs.Open();
                if (drs != null)
                {
                    p.NvapiAvailable = true;
                    p.GsyncConfigured = GpuTweaks.ReadNvidiaValue(drs, GpuTweaks.IdNvGsync) != "off";
                    foreach (var display in p.Displays)
                        display.VrrSupported = drs.IsVrrSupported(display.DeviceName);
                    p.GsyncSupported = p.Displays.Exists(d => d.VrrSupported == true);
                }
            }
            else if (p.GpuVendor == GpuVendor.Amd)
            {
                using var adlx = AmdAdlx.Open();
                if (adlx != null)
                {
                    p.AdlxAvailable = true;
                    (p.FreeSyncSupportedCount, p.FreeSyncEnabledCount) = AmdAdlx.FreeSyncCounts(adlx.CaptureAllDisplayBackups());
                }
                p.AdlxProblem = adlx?.LastProblem ?? AmdAdlx.OpenProblem;
            }
        }

        /// <summary>Picks the discrete card if there is one: integrated graphics often come first in the list.</summary>
        internal static void SelectGpu(SystemProfile p, IEnumerable<(string Name, string Maker, string DeviceId)> adapters, string cpuName = "")
        {
            int best = -1;
            foreach (var (name, maker, deviceId) in adapters)
            {
                bool Named(string word) => name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
                bool MadeBy(string word) => maker.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
                if (Named("Basic Display")) continue;

                var vendor = MadeBy("NVIDIA") || Named("NVIDIA") || Named("GeForce") ? GpuVendor.Nvidia
                    : MadeBy("AMD") || Named("Radeon") ? GpuVendor.Amd
                    : MadeBy("Intel") || Named("Intel") ? GpuVendor.Intel : GpuVendor.Unknown;
                bool integrated = vendor == GpuVendor.Intel ? !Regex.IsMatch(name, DiscreteArc, RegexOptions.IgnoreCase)
                    : vendor == GpuVendor.Amd && Regex.IsMatch(name.Trim(), @"(Graphics|\b\d{3}M|\b80[4-6]0S)$", RegexOptions.IgnoreCase);
                string shortName = ShortenGpuName(name, cpuName);
                if (integrated)
                {
                    string adapter = p.Displays.FirstOrDefault()?.AdapterId ?? string.Empty;
                    bool connected = adapter.Length > 0 && !VirtualAdapter(adapter) && deviceId.StartsWith(adapter, StringComparison.OrdinalIgnoreCase);
                    p.PrimaryOnIntegrated |= connected;
                    if (p.IntegratedGpuName.Length == 0 || connected) p.IntegratedGpuName = shortName;
                }
                int rank = vendor == GpuVendor.Unknown ? 0 : !integrated ? 3 : vendor == GpuVendor.Amd ? 2 : 1;
                if (rank <= best) continue;

                best = rank;
                p.GpuVendor = vendor;
                p.GpuIsIntegrated = integrated;
                p.GpuShortName = shortName;
                p.GpuDeviceId = deviceId;
            }
        }

        // RTX 30, RX 5000 and discrete Arc or newer. Older cards and integrated graphics have nothing to turn on in the BIOS
        internal static bool SupportsRebar(string gpuName) =>
            Regex.IsMatch(gpuName, @"(?<!Quadro )\bRTX (PRO|A\d|[3-9]\d{3})|\bRX [5-9]\d{3}|" + DiscreteArc, RegexOptions.IgnoreCase);

        internal static void DetectRebar(SystemProfile p)
        {
            // Resizable BAR opens a discrete card's own memory to the CPU. Integrated graphics use the PC's memory, so the range they
            // map says nothing. NVIDIA has none of those, and its older cards can get the feature from a modified BIOS.
            if (p.GpuIsIntegrated) return;
            bool expected = SupportsRebar(p.GpuShortName);
            if (!expected && p.GpuVendor != GpuVendor.Nvidia) return;
            if (!p.GpuDeviceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) return; // A virtual display: no BIOS setting to point to
            try
            {
                const ulong threshold256Mb = 256UL * 1024UL * 1024UL;
                if (NativeMethods.CM_Locate_DevNodeW(out uint devInst, p.GpuDeviceId, 0) != 0 ||
                    NativeMethods.CM_Get_First_Log_Conf(out IntPtr logConf, devInst, NativeMethods.ALLOC_LOG_CONF) != 0) return;
                p.RebarCheckSupported = expected;

                try
                {
                    IntPtr prev = logConf;
                    while (NativeMethods.CM_Get_Next_Res_Des(out IntPtr rd, prev, NativeMethods.ResType_MemLarge, out _, 0) == 0)
                    {
                        if (prev != logConf) NativeMethods.CM_Free_Res_Des_Handle(prev);
                        prev = rd;
                        if (NativeMethods.CM_Get_Res_Des_Data_Size(out uint sz, rd, 0) == 0 && sz >= Marshal.SizeOf<NativeMethods.MEM_LARGE_DES>())
                        {
                            var data = new byte[sz];
                            if (NativeMethods.CM_Get_Res_Des_Data(rd, data, sz, 0) == 0)
                            {
                                var h = GCHandle.Alloc(data, GCHandleType.Pinned);
                                try
                                {
                                    var mld = Marshal.PtrToStructure<NativeMethods.MEM_LARGE_DES>(h.AddrOfPinnedObject());
                                    if (mld.MLD_Alloc_End > mld.MLD_Alloc_Base && (mld.MLD_Alloc_End - mld.MLD_Alloc_Base + 1) > threshold256Mb)
                                    {
                                        p.RebarEnabled = p.RebarCheckSupported = true;
                                        break;
                                    }
                                }
                                finally { h.Free(); }
                            }
                        }
                    }
                    if (prev != logConf) NativeMethods.CM_Free_Res_Des_Handle(prev);
                }
                finally { NativeMethods.CM_Free_Log_Conf_Handle(logConf); }
            }
            catch { p.RebarCheckSupported = false; }
        }

        private static void DetectNetwork(SystemProfile p)
        {
            try
            {
                SelectNetwork(p, NetworkInterface.GetAllNetworkInterfaces().Select(ni =>
                    (ni.NetworkInterfaceType, ni.OperationalStatus == OperationalStatus.Up,
                     ni.GetIPProperties().GatewayAddresses.Count > 0, ni.Speed)));
            }
            catch { }
        }

        internal static void SelectNetwork(SystemProfile p,
            IEnumerable<(NetworkInterfaceType Type, bool Up, bool HasGateway, long SpeedBps)> interfaces)
        {
            long ethMbps = 0, ethUpMbps = 0, wifiMbps = 0, pppMbps = 0;
            bool pppActive = false;
            foreach (var (type, up, hasGateway, speedBps) in interfaces)
            {
                if (!up || type == NetworkInterfaceType.Loopback || type == NetworkInterfaceType.Tunnel) continue;
                long mbps = speedBps > 0 ? speedBps / 1_000_000L : 0;
                if (type == NetworkInterfaceType.Ethernet || type == NetworkInterfaceType.GigabitEthernet)
                {
                    ethUpMbps = Math.Max(ethUpMbps, mbps);
                    if (!hasGateway) continue;
                    p.IsEthernetActive = true;
                    ethMbps = Math.Max(ethMbps, mbps);
                }
                else if (hasGateway && type == NetworkInterfaceType.Wireless80211)
                {
                    p.IsWifiActive = true;
                    wifiMbps = Math.Max(wifiMbps, mbps);
                }
                else if (hasGateway && type == NetworkInterfaceType.Ppp)
                {
                    pppActive = true;
                    pppMbps = Math.Max(pppMbps, mbps);
                }
            }

            // PPP may be a VPN over another gateway, and PPPoE can underreport the physical link speed.
            if (!p.IsEthernetActive && !p.IsWifiActive && pppActive)
            {
                p.IsEthernetActive = true;
                ethMbps = ethUpMbps > 0 ? ethUpMbps : pppMbps;
            }
            p.LinkSpeedMbps = p.IsEthernetActive ? ethMbps : wifiMbps;
        }

        private static void DetectSecurity(SystemProfile p)
        {
            p.SecureBootEnabled = RegistryHelper.ReadDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") == 1;
            p.HvciEnabled = RegistryHelper.ReadDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled") == 1;
        }

        internal static void BuildCheckCards(SystemProfile p, bool zh)
        {
            p.Checks.Clear();

            p.Checks.Add(new CheckItem
            {
                Id = "form_factor",
                TitleKey = "ChkFormFactor",
                Severity = CheckSeverity.Ok,
                ValueText = p.IsDesktop ? (zh ? "台式机" : "Desktop") : (zh ? "笔记本" : "Laptop")
            });

            // First, because a wrong cable costs more than anything below and the list keeps this order
            if (p.IsDesktop && p.GpuVendor != GpuVendor.Unknown && !p.GpuIsIntegrated && p.PrimaryOnIntegrated)
                p.Checks.Add(new CheckItem { Id = "display_port", TitleKey = "ChkDisplayPort", Severity = CheckSeverity.Warn, HelpKey = "ChkDisplayPortGuide" });

            p.Checks.Add(new CheckItem
            {
                Id = "freshness",
                TitleKey = "ChkFreshness",
                Severity = p.IsFreshInstall ? CheckSeverity.Ok : CheckSeverity.Warn,
                ActionLabelKey = p.IsFreshInstall ? null : "BtnCreateRestorePointShort",
                HelpKey = "HomeRestoreGuide"
            });

            bool hzKnown = p.PrimaryCurrentHz > 0 && p.PrimaryMaxHz > 0;
            bool hzOk = hzKnown && p.PrimaryCurrentHz >= p.PrimaryMaxHz - 1; // Windows lists 59.94 Hz as both 59 and 60
            p.Checks.Add(new CheckItem
            {
                Id = "refresh_rate",
                TitleKey = "ChkRefreshRate",
                Severity = !hzKnown ? CheckSeverity.Neutral : hzOk ? CheckSeverity.Ok : CheckSeverity.Warn,
                ValueText = hzKnown ? string.Empty : zh ? "未能检测" : "Unavailable",
                ActionLabelKey = hzKnown && !hzOk ? "BtnOpenSettings" : null,
                HelpKey = hzKnown && !hzOk ? "ChkRefreshRateGuide" : null
            });

            bool secondary = p.GsyncOnlyOnSecondary;
            bool vrrAny = p.GsyncEnabled || p.FreeSyncEnabled || p.VrrWindowsEnabled;
            // The driver reports no display that can do it, so there is nothing to ask the user for.
            bool vrrImpossible = !vrrAny && ((p.NvapiAvailable && !p.GsyncSupported) || (p.AdlxAvailable && !p.FreeSyncSupported));
            p.Checks.Add(new CheckItem
            {
                Id = "vrr",
                TitleKey = "HomeVrrTitle",
                Severity = secondary ? CheckSeverity.Warn : vrrAny ? CheckSeverity.Ok : CheckSeverity.Neutral,
                ValueText = secondary ? (zh ? "仅副屏支持 G-SYNC" : "G-SYNC on secondary display only")
                    : p.GsyncEnabled ? (zh ? "G-SYNC 已开启" : "G-SYNC On")
                    : p.FreeSyncEnabled && p.FreeSyncEnabledCount < p.FreeSyncSupportedCount
                        ? (zh ? $"FreeSync 部分开启（{p.FreeSyncEnabledCount}/{p.FreeSyncSupportedCount}）" : $"FreeSync on for {p.FreeSyncEnabledCount}/{p.FreeSyncSupportedCount}")
                    : p.FreeSyncEnabled ? (zh ? "FreeSync 已开启" : "FreeSync On")
                    : p.VrrWindowsEnabled ? (zh ? "系统 VRR 已开启" : "Windows VRR On")
                    : vrrImpossible ? (zh ? "显示器不支持或未打开" : "Unsupported or off on display") : (zh ? "未开启" : "Off"),
                ActionLabelKey = secondary ? "BtnOpenSettings" : vrrAny || vrrImpossible ? null : "BtnViewSettings",
                HelpKey = secondary ? "HomeVrrGuideNvMain" : vrrAny || vrrImpossible ? null : p.GpuVendor switch { GpuVendor.Amd => "HomeVrrGuideAmd", GpuVendor.Nvidia => "HomeVrrGuideNv", _ => "HomeVrrGuideOther" }
            });

            p.Checks.Add(new CheckItem
            {
                Id = "rebar",
                TitleKey = "HomeDetailRebar",
                Severity = !p.RebarCheckSupported ? CheckSeverity.Neutral : (p.RebarEnabled ? CheckSeverity.Ok : CheckSeverity.Warn),
                ValueText = !p.RebarCheckSupported ? (zh ? "不适用" : "N/A") : (p.RebarEnabled ? (zh ? "已开启" : "Enabled") : (zh ? "未开启（需在 BIOS 开启）" : "Disabled (enable in BIOS)")),
                HelpKey = (p.RebarCheckSupported && !p.RebarEnabled) ? "ChkRebarGuide" : null
            });

            p.Checks.Add(new CheckItem
            {
                Id = "hags",
                TitleKey = "ChkHags",
                Severity = p.HagsMode == 2 ? CheckSeverity.Ok : CheckSeverity.Neutral,
                ValueText = p.HagsMode == 2 ? (zh ? "已开启" : "Enabled") : (p.HagsMode == 1 ? (zh ? "已关闭" : "Disabled") : (zh ? "系统默认" : "Default"))
            });

            bool ramKnown = p.TotalRamGb > 0;
            bool ramWarn = ramKnown && p.RamModulesCount == 1;
            p.Checks.Add(new CheckItem
            {
                Id = "ram",
                TitleKey = "ChkRam",
                Severity = !ramKnown ? CheckSeverity.Neutral : ramWarn ? CheckSeverity.Warn : CheckSeverity.Ok,
                ValueText = ramKnown ? $"{p.TotalRamGb} GB" : (zh ? "未能检测" : "Unavailable"),
                HelpKey = ramWarn ? "ChkRamGuide" : null
            });

            bool isBalanced = p.ActivePowerPlanGuid == WindowsTweaks.BalancedSchemeGuid;
            bool hybridWin10 = p.IsIntelHybrid && !p.IsWindows11;
            p.Checks.Add(new CheckItem
            {
                Id = "power_plan",
                TitleKey = "ChkPowerPlan",
                Severity = (isBalanced && !hybridWin10) ? CheckSeverity.Ok : CheckSeverity.Warn,
                ValueText = (isBalanced && hybridWin10)
                    ? (zh ? "平衡（大小核建议升级 Win11）" : "Balanced (Win11 rec. for Hybrid CPU)")
                    : LocalizePowerPlan(p.ActivePowerPlanGuid, p.ActivePowerPlanName, zh),
                ActionLabelKey = isBalanced ? null : "BtnGoAdjust",
                HelpKey = isBalanced ? (hybridWin10 ? "ChkPowerPlanHybridWin10Guide" : null) : "HomePowerGuide"
            });

            p.Checks.Add(new CheckItem
            {
                Id = "cpu",
                Severity = CheckSeverity.Ok,
                ValueText = p.CpuShortName
            });

            p.Checks.Add(new CheckItem
            {
                Id = "gpu",
                Severity = CheckSeverity.Ok,
                ValueText = p.GpuIsIntegrated && p.GpuShortName == "Radeon" ? (zh ? "Radeon 核显" : "Radeon integrated graphics")
                    : string.IsNullOrWhiteSpace(p.GpuShortName) ? (zh ? "未检测到" : "None") : p.GpuShortName
            });

            p.Checks.Add(new CheckItem
            {
                Id = "mouse",
                TitleKey = "ChkMouse",
                Severity = p.MouseAccelEnabled ? CheckSeverity.Warn : CheckSeverity.Ok,
                ValueText = p.MouseAccelEnabled ? (zh ? "已开启" : "On") : (zh ? "已关闭" : "Off"),
                ActionLabelKey = p.MouseAccelEnabled ? "BtnGoAdjust" : null,
                HelpKey = p.MouseAccelEnabled ? "ChkMouseGuide" : null
            });

            p.Checks.Add(new CheckItem
            {
                Id = "trim",
                TitleKey = "HomeDetailTrim",
                Severity = p.TrimEnabled switch { true => CheckSeverity.Ok, false => CheckSeverity.Danger, null => CheckSeverity.Neutral },
                ValueText = p.TrimEnabled switch
                {
                    true => zh ? "已开启" : "Enabled",
                    false => zh ? "已禁用" : "Disabled",
                    null => zh ? "无法检测" : "Unknown"
                },
                ActionLabelKey = p.TrimEnabled == false ? "HomeActionEnableTrim" : null,
                HelpKey = p.TrimEnabled == false ? "ChkTrimGuide" : null
            });

            p.Checks.Add(new CheckItem
            {
                Id = "system_drive",
                TitleKey = "ChkSystemDrive",
                Severity = !p.SystemDriveKnown ? CheckSeverity.Neutral : p.SystemDriveLowSpace ? CheckSeverity.Danger : CheckSeverity.Ok,
                ValueText = p.SystemDriveKnown ? string.Empty : (zh ? "未能检测" : "Unavailable"),
                HelpKey = p.SystemDriveKnown && p.SystemDriveLowSpace ? "ChkSystemDriveGuide" : null
            });

            p.Checks.Add(new CheckItem
            {
                Id = "pagefile",
                TitleKey = "ChkPagefile",
                Severity = !p.PagefileKnown ? CheckSeverity.Neutral : p.PagefileDisabled ? CheckSeverity.Danger : CheckSeverity.Ok,
                ValueText = !p.PagefileKnown ? (zh ? "未能检测" : "Unavailable") :
                    p.PagefileDisabled ? (zh ? "已关闭" : "Disabled") : (zh ? "正常" : "Normal"),
                HelpKey = p.PagefileKnown && p.PagefileDisabled ? "ChkPagefileGuide" : null
            });

            p.Checks.Add(new CheckItem
            {
                Id = "network",
                TitleKey = "ChkNetwork",
                Severity = (p.IsSlowWired || p.IsWifiOnly) ? CheckSeverity.Warn : CheckSeverity.Ok,
                ValueText = p.IsEthernetActive
                    ? $"{(zh ? "有线" : "Ethernet")} {FormatLinkSpeed(p.LinkSpeedMbps)}"
                    : (p.IsWifiActive ? $"Wi-Fi {FormatLinkSpeed(p.LinkSpeedMbps)}" : (zh ? "未连接" : "Offline")),
                HelpKey = p.IsSlowWired
                    ? "ChkNetworkSlowLanGuide"
                    : (p.IsWifiOnly ? "ChkNetworkWifiGuide" : null)
            });

            p.Checks.Add(new CheckItem
            {
                Id = "security",
                TitleKey = "ChkSecurity",
                Severity = (p.SecureBootEnabled && p.HvciEnabled) ? CheckSeverity.Ok : CheckSeverity.Neutral
            });
        }

        internal static string FormatLinkSpeed(long mbps) =>
            mbps >= 1000 ? $"{mbps / 1000.0:0.#} Gbps" : $"{mbps} Mbps";

        private static string LocalizePowerPlan(Guid guid, string name, bool zh)
        {
            if (guid == WindowsTweaks.BalancedSchemeGuid) return zh ? "平衡" : "Balanced";
            if (guid == WindowsTweaks.HighPerfSchemeGuid) return zh ? "高性能" : "High Performance";
            if (guid == WindowsTweaks.UltimatePerfSchemeGuid) return zh ? "卓越性能" : "Ultimate Performance";
            if (guid == PowerSaverSchemeGuid) return zh ? "节能" : "Power Saver";
            if (guid == Guid.Empty) return zh ? "未知" : "Unknown";
            return string.IsNullOrWhiteSpace(name) ? guid.ToString() : name;
        }
    }
}
