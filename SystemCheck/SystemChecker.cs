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
            DetectCpuAndPower(p);
            p.MouseAccelEnabled = WindowsTweaks.ReadCurrentValue(WindowsTweaks.IdMouseAccel) == "true";
            DetectStorageAndPagefile(p);
            DetectGpuAndVrr(p);
            DetectRebar(p);
            DetectNetwork(p);
            DetectSecurity(p);

            BuildCheckCards(p, zh);
            return p;
        }

        private static void DetectOs(SystemProfile p)
        {
            p.OsBuild = WindowsTweaks.GetCurrentOsBuild();
            var prod = RegistryHelper.ReadString(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName") ?? "Windows";
            if (p.IsWindows11 && prod.Contains("Windows 10"))
                prod = prod.Replace("Windows 10", "Windows 11");
            p.OsCaption = $"{prod} (Build {p.OsBuild})";
        }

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
            int dailySignals = 0;

            try
            {
                using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var setup = hklm.OpenSubKey(@"SYSTEM\Setup", false);
                bool hasSourceOs = setup != null && setup.GetSubKeyNames().Any(n => n.StartsWith("Source OS", StringComparison.OrdinalIgnoreCase));
                if (hasSourceOs) dailySignals++;

                int? installEpoch = RegistryHelper.ReadDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "InstallDate");
                if (installEpoch.HasValue && installEpoch.Value > 0)
                {
                    var dt = DateTimeOffset.FromUnixTimeSeconds(installEpoch.Value).LocalDateTime;
                    if ((DateTime.Now - dt).TotalDays > 7) dailySignals++;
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
                        fileCount += Directory.EnumerateFiles(path).Take(25).Count();
                }
                if (fileCount >= 10) dailySignals++;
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
                }
                if (appCount >= 35) dailySignals++;
            }
            catch { }

            p.IsFreshInstall = dailySignals == 0;
        }

        private static void DetectDisplayRefresh(SystemProfile p)
        {
            var cur = new NativeMethods.DEVMODEW { dmSize = (ushort)Marshal.SizeOf<NativeMethods.DEVMODEW>() };
            if (NativeMethods.EnumDisplaySettingsExW(null, NativeMethods.ENUM_CURRENT_SETTINGS, ref cur, 0))
            {
                p.PrimaryCurrentHz = (int)cur.dmDisplayFrequency;
                p.PrimaryWidth = (int)cur.dmPelsWidth;
                p.PrimaryHeight = (int)cur.dmPelsHeight;
            }

            int maxHz = p.PrimaryCurrentHz;
            var mode = new NativeMethods.DEVMODEW { dmSize = (ushort)Marshal.SizeOf<NativeMethods.DEVMODEW>() };
            for (int i = 0; NativeMethods.EnumDisplaySettingsExW(null, i, ref mode, 0); i++)
            {
                if (mode.dmPelsWidth == cur.dmPelsWidth && mode.dmPelsHeight == cur.dmPelsHeight &&
                    mode.dmBitsPerPel == cur.dmBitsPerPel && mode.dmDisplayFrequency > maxHz)
                {
                    maxHz = (int)mode.dmDisplayFrequency;
                }
            }
            p.PrimaryMaxHz = maxHz;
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
            }
            catch { }

            p.RamModulesCount = modules;
            p.TotalRamGb = (int)Math.Round(totalMb / 1024.0);
            p.RamSpeedMhz = maxSpeed;
        }

        private static void DetectCpuAndPower(SystemProfile p)
        {
            string cpuName = (RegistryHelper.ReadString(RegistryHive.LocalMachine, @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString") ?? "Unknown CPU").Trim();
            p.CpuShortName = ShortenCpuName(cpuName);
            p.IsAmdDualCcdX3D = IsDualCcdX3D(cpuName);
            p.IsIntelHybrid = IsHybridCore(cpuName);

            p.ActivePowerPlanGuid = WindowsTweaks.GetActivePowerSchemeGuid();
            p.ActivePowerPlanName = WindowsTweaks.GetPowerSchemeFriendlyName(p.ActivePowerPlanGuid);
        }

        // 7945HX3D / 9955HX3D are the laptop versions
        internal static bool IsDualCcdX3D(string cpuName) =>
            Regex.IsMatch(cpuName, @"\b(7900|7950|7945H|9900|9950|9955H)X3D\b", RegexOptions.IgnoreCase);

        // Desktop i5-12400/12490/12500/12600 have no efficiency cores, unlike their K and H versions
        internal static bool IsHybridCore(string cpuName) =>
            Regex.IsMatch(cpuName, @"Core\(TM\)\s+Ultra|(?!i5-12(4[09]0|500|600)(?![HK]))i[579]-1[234]\d{2,3}", RegexOptions.IgnoreCase);

        private static string ShortenCpuName(string raw) =>
            raw.Replace("Intel(R) Core(TM) ", "")
               .Replace("AMD Ryzen ", "Ryzen ")
               .Replace(" Processor", "")
               .Trim();

        private static string ShortenGpuName(string raw) =>
            raw.Replace("NVIDIA GeForce ", "")
               .Replace("AMD Radeon ", "")
               .Trim();

        private static void DetectStorageAndPagefile(SystemProfile p)
        {
            try
            {
                var sysDrive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
                double totalGb = sysDrive.TotalSize / (1024.0 * 1024.0 * 1024.0);
                p.SystemDriveFreeGb = sysDrive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                double pct = totalGb > 0 ? p.SystemDriveFreeGb / totalGb : 1.0;
                p.SystemDriveLowSpace = p.SystemDriveFreeGb < 20.0 || pct < 0.15;
            }
            catch { }

            try
            {
                var pi = new NativeMethods.PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<NativeMethods.PERFORMANCE_INFORMATION>() };
                if (NativeMethods.GetPerformanceInfo(out pi, pi.cb))
                {
                    ulong commit = pi.CommitLimit.ToUInt64();
                    ulong phys = pi.PhysicalTotal.ToUInt64();
                    p.PagefileDisabled = phys > 0 && commit <= phys;
                }
            }
            catch { }

            try
            {
                WindowsTweaks.RunHidden("fsutil.exe", "behavior query disabledeletenotify", out string outText);
                p.TrimEnabled = !IsTrimDisabled(outText);
            }
            catch { }
        }

        // The ReFS line is skipped: only NTFS matters here, and it is the one the "enable" button turns on.
        internal static bool IsTrimDisabled(string fsutilOutput) =>
            Regex.IsMatch(fsutilOutput, @"(?<!ReFS\s+)DisableDeleteNotify\s*=\s*1", RegexOptions.IgnoreCase);

        private static void DetectGpuAndVrr(SystemProfile p)
        {
            p.HagsMode = RegistryHelper.ReadDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode") ?? -1;

            var dxGlobal = RegistryHelper.ReadString(RegistryHive.CurrentUser, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings");
            p.VrrWindowsEnabled = RegistryHelper.ReadSemicolonSetting(dxGlobal, "VRROptimizeEnable") == "1";

            try
            {
                using var s = new ManagementObjectSearcher("SELECT Name, AdapterCompatibility FROM Win32_VideoController");
                foreach (ManagementObject mo in s.Get())
                {
                    string name = (mo["Name"]?.ToString() ?? string.Empty).Trim();
                    string vendor = (mo["AdapterCompatibility"]?.ToString() ?? string.Empty).Trim();
                    if (name.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                    if (vendor.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("GeForce", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        p.GpuVendor = GpuVendor.Nvidia;
                        p.GpuShortName = ShortenGpuName(name);
                        break;
                    }
                    if (vendor.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (p.GpuVendor != GpuVendor.Amd)
                        {
                            p.GpuVendor = GpuVendor.Amd;
                            p.GpuShortName = ShortenGpuName(name);
                        }
                        // Note: distinguishes discrete AMD GPUs from integrated graphics by the "RX xxxx" naming pattern.
                        if (Regex.IsMatch(name, @"\bRX \d{3,4}", RegexOptions.IgnoreCase)) break;
                        continue; // Integrated graphics: an NVIDIA card may still follow
                    }
                    if (p.GpuVendor == GpuVendor.Unknown)
                    {
                        p.GpuVendor = name.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0 ? GpuVendor.Intel : GpuVendor.Unknown;
                        p.GpuShortName = ShortenGpuName(name);
                    }
                }
            }
            catch { }

            if (p.GpuVendor == GpuVendor.Nvidia)
            {
                using var drs = NvidiaDrs.Open();
                if (drs != null)
                {
                    p.NvapiAvailable = true;
                    p.GsyncEnabled = drs.IsGsyncEnabled();
                    p.GsyncSupported = drs.IsAnyVrrSupported();
                }
            }
            else if (p.GpuVendor == GpuVendor.Amd)
            {
                using var adlx = AmdAdlx.Open();
                if (adlx != null)
                {
                    p.AdlxAvailable = true;
                    var displays = adlx.CaptureAllDisplayBackups();
                    p.FreeSyncSupported = displays.Exists(d => d.FreeSyncSupported);
                    p.FreeSyncEnabled = displays.Exists(d => d.FreeSyncEnabled);
                }
            }
        }

        private static void DetectRebar(SystemProfile p)
        {
            try
            {
                const string displayGuid = "{4d36e968-e325-11ce-bfc1-08002be10318}";
                uint flags = NativeMethods.CM_GETIDLIST_FILTER_CLASS | NativeMethods.CM_GETIDLIST_FILTER_PRESENT;
                if (NativeMethods.CM_Get_Device_ID_List_SizeW(out uint len, displayGuid, flags) != 0 || len == 0) return;

                var buf = new char[len];
                if (NativeMethods.CM_Get_Device_ID_ListW(displayGuid, buf, len, flags) != 0) return;

                var ids = new string(buf).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                const ulong threshold256Mb = 256UL * 1024UL * 1024UL;

                foreach (var devId in ids)
                {
                    if (!devId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) continue;
                    p.RebarCheckSupported = true;
                    if (NativeMethods.CM_Locate_DevNodeW(out uint devInst, devId, 0) != 0) continue;
                    if (NativeMethods.CM_Get_First_Log_Conf(out IntPtr logConf, devInst, NativeMethods.ALLOC_LOG_CONF) != 0) continue;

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
                                            p.RebarEnabled = true;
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
                    if (p.RebarEnabled) break;
                }
            }
            catch { p.RebarCheckSupported = false; }
        }

        private static void DetectNetwork(SystemProfile p)
        {
            try
            {
                long ethMbps = 0;
                long wifiMbps = 0;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (ni.GetIPProperties().GatewayAddresses.Count == 0) continue;

                    long mbps = ni.Speed / 1_000_000L;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet || ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet)
                    {
                        p.IsEthernetActive = true;
                        ethMbps = Math.Max(ethMbps, mbps);
                    }
                    else if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                    {
                        p.IsWifiActive = true;
                        wifiMbps = Math.Max(wifiMbps, mbps);
                    }
                }
                p.LinkSpeedMbps = p.IsEthernetActive ? ethMbps : wifiMbps;
            }
            catch { }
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

            p.Checks.Add(new CheckItem
            {
                Id = "freshness",
                TitleKey = "ChkFreshness",
                Severity = p.IsFreshInstall ? CheckSeverity.Ok : CheckSeverity.Warn,
                ActionLabelKey = p.IsFreshInstall ? null : "BtnCreateRestorePointShort",
                HelpKey = p.IsFreshInstall ? null : "HomeRestoreGuide"
            });

            bool hzOk = p.PrimaryMaxHz == 0 || p.PrimaryCurrentHz >= p.PrimaryMaxHz;
            p.Checks.Add(new CheckItem
            {
                Id = "refresh_rate",
                TitleKey = "ChkRefreshRate",
                Severity = hzOk ? CheckSeverity.Ok : CheckSeverity.Warn,
                ActionLabelKey = hzOk ? null : "BtnOpenSettings",
                HelpKey = hzOk ? null : "ChkRefreshRateGuide"
            });

            bool vrrAny = p.GsyncEnabled || p.FreeSyncEnabled || p.VrrWindowsEnabled;
            // The driver reports no display that can do it, so there is nothing to ask the user for.
            bool vrrImpossible = !vrrAny && ((p.NvapiAvailable && !p.GsyncSupported) || (p.AdlxAvailable && !p.FreeSyncSupported));
            p.Checks.Add(new CheckItem
            {
                Id = "vrr",
                TitleKey = "ChkVrr",
                Severity = vrrAny ? CheckSeverity.Ok : CheckSeverity.Neutral,
                ValueText = p.GsyncEnabled ? (zh ? "G-SYNC 已开启" : "G-SYNC On") : (p.FreeSyncEnabled ? (zh ? "FreeSync 已开启" : "FreeSync On") : (p.VrrWindowsEnabled ? (zh ? "系统 VRR 已开启" : "Windows VRR On") : vrrImpossible ? (zh ? "显示器不支持或未打开" : "Unsupported or off on display") : (zh ? "未开启" : "Off"))),
                ActionLabelKey = vrrAny || vrrImpossible ? null : "BtnViewSettings",
                HelpKey = vrrAny || vrrImpossible ? null : (p.GpuVendor == GpuVendor.Amd ? "HomeVrrGuideAmd" : "HomeVrrGuideNv")
            });

            p.Checks.Add(new CheckItem
            {
                Id = "rebar",
                TitleKey = "ChkRebar",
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

            bool ramWarn = p.RamModulesCount == 1;
            p.Checks.Add(new CheckItem
            {
                Id = "ram",
                TitleKey = "ChkRam",
                Severity = ramWarn ? CheckSeverity.Warn : CheckSeverity.Ok,
                ValueText = p.TotalRamGb > 0 ? $"{p.TotalRamGb} GB" : (zh ? "未知" : "Unknown"),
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
                TitleKey = "ChkCpu",
                Severity = CheckSeverity.Ok,
                ValueText = p.CpuShortName
            });

            p.Checks.Add(new CheckItem
            {
                Id = "gpu",
                TitleKey = "ChkGpu",
                Severity = CheckSeverity.Ok,
                ValueText = string.IsNullOrWhiteSpace(p.GpuShortName) ? (zh ? "未检测到" : "None") : p.GpuShortName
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
                TitleKey = "ChkTrim",
                Severity = p.TrimEnabled ? CheckSeverity.Ok : CheckSeverity.Danger,
                ValueText = p.TrimEnabled ? (zh ? "已开启" : "Enabled") : (zh ? "已禁用" : "Disabled"),
                ActionLabelKey = p.TrimEnabled ? null : "BtnEnableTrim",
                HelpKey = p.TrimEnabled ? null : "ChkTrimGuide"
            });

            p.Checks.Add(new CheckItem
            {
                Id = "system_drive",
                TitleKey = "ChkSystemDrive",
                Severity = p.SystemDriveLowSpace ? CheckSeverity.Danger : CheckSeverity.Ok,
                HelpKey = p.SystemDriveLowSpace ? "ChkSystemDriveGuide" : null
            });

            p.Checks.Add(new CheckItem
            {
                Id = "pagefile",
                TitleKey = "ChkPagefile",
                Severity = p.PagefileDisabled ? CheckSeverity.Danger : CheckSeverity.Ok,
                ValueText = p.PagefileDisabled ? (zh ? "已关闭" : "Disabled") : (zh ? "正常" : "Normal"),
                HelpKey = p.PagefileDisabled ? "ChkPagefileGuide" : null
            });

            p.Checks.Add(new CheckItem
            {
                Id = "network",
                TitleKey = "ChkNetwork",
                Severity = (p.IsSlowWired || (p.IsWifiActive && !p.IsEthernetActive)) ? CheckSeverity.Warn : CheckSeverity.Ok,
                ValueText = p.IsEthernetActive
                    ? $"{(zh ? "有线" : "Ethernet")} {FormatLinkSpeed(p.LinkSpeedMbps)}"
                    : (p.IsWifiActive ? $"Wi-Fi {FormatLinkSpeed(p.LinkSpeedMbps)}" : (zh ? "未连接" : "Offline")),
                HelpKey = p.IsSlowWired
                    ? "ChkNetworkSlowLanGuide"
                    : ((p.IsWifiActive && !p.IsEthernetActive) ? "ChkNetworkWifiGuide" : null)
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
            if (guid == Guid.Empty) return "Unknown";
            return string.IsNullOrWhiteSpace(name) ? guid.ToString() : name;
        }
    }
}
