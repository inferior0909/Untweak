using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using Untweak.Backup;
using Untweak.Models;
using static Untweak.Models.TweakOperationLog;
using Untweak.SystemCheck;
using Microsoft.Win32;

namespace Untweak.Tweaks.Windows
{
    /// <summary>
    /// Every toggle means the same thing: "true" = the Windows feature is on, "false" = it is off.
    /// </summary>
    public static class WindowsTweaks
    {
        public static readonly Guid BalancedSchemeGuid = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
        public static readonly Guid HighPerfSchemeGuid = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        public static readonly Guid UltimatePerfSchemeGuid = new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61");
        public static readonly Guid BestPerformanceOverlayGuid = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");
        public static readonly Guid BalancedOverlayGuid = Guid.Empty;

        public const string IdPowerMode = "win.power_mode";
        public const string IdGameMode = "win.game_mode";
        public const string IdGameDvr = "win.gamedvr";
        public const string IdMouseAccel = "win.mouse_accel";
        public const string IdMouseSpeed = "win.mouse_speed";
        public const string IdAccessibilityPopups = "win.accessibility_popups";
        public const string IdAudioDucking = "win.audio_ducking";
        public const string IdWindowedGameOpt = "win.windowed_game_opt";
        public const string IdHags = "win.hags";
        public const string IdDeliveryOpt = "win.delivery_opt";
        public const string IdVisualEffects = "win.visual_effects";
        public const string IdTipsAds = "win.tips_ads";

        public const string IdWsearch = "win.wsearch";
        public const string IdSvcHostMerge = "win.svchost_merge";
        public const string IdPowerThrottling = "win.power_throttling";
        public const string IdGameBarShortcut = "win.gamebar_shortcut";

        private const string GameConfigStoreKey = @"System\GameConfigStore";
        private const string GameDvrKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR";
        private const string GameBarKey = @"SOFTWARE\Microsoft\GameBar";
        private const string AudioKey = @"Software\Microsoft\Multimedia\Audio";
        private const string UserGpuPrefKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
        private const string DirectXGlobalVal = "DirectXUserGlobalSettings";
        private const string GraphicsDriversKey = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
        private const string DoSettingsUsersKey = @"S-1-5-20\Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings";
        private const string DoPolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization";
        private const string DoWmiNamespace = @"\\.\root\Microsoft\Windows\DeliveryOptimization";
        private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private const string ContentDeliveryKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        private const string ControlKey = @"SYSTEM\CurrentControlSet\Control";
        private const string PowerThrottlingKey = @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling";
        private const int DefaultSvcHostThresholdKb = 0x00380000; // 3.5 GB
        private const int HagsMinBuild = 19041; // Windows 10 2004
        private const int WindowedGameOptMinBuild = 22621; // Windows 11 22H2
        private const uint SpiSave = NativeMethods.SPIF_UPDATEINIFILE | NativeMethods.SPIF_SENDCHANGE;

        // The backup file is user-writable but restored with admin rights:
        // only the machine-wide values this app itself saves may be written back.
        private static readonly string[] MachineValues =
        {
            GraphicsDriversKey + @"\HwSchMode",
            ControlKey + @"\SvcHostSplitThresholdInKB",
            PowerThrottlingKey + @"\PowerThrottlingOff",
            DoSettingsUsersKey + @"\DownloadMode",
            DoSettingsUsersKey + @"\DownloadMode_ProviderSet",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Config\DODownloadMode" // Backups made by older versions
        };

        private const string ExplorerAdvancedKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        private const string UserProfileEngagementKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\UserProfileEngagement";
        private const string PrivacyKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Privacy";

        // ShowsState: also decides whether the switch reads as on
        private static readonly (string SubKey, string ValueName, bool Win11Only, bool ShowsState)[] TipTargets =
        {
            (ContentDeliveryKey, "SubscribedContent-310093Enabled", false, true),
            (ContentDeliveryKey, "SubscribedContent-338387Enabled", false, false),
            (ContentDeliveryKey, "SubscribedContent-338388Enabled", false, true),
            (ContentDeliveryKey, "SubscribedContent-338389Enabled", false, true),
            (ContentDeliveryKey, "SubscribedContent-338393Enabled", false, true),
            (ContentDeliveryKey, "SubscribedContent-353694Enabled", false, false),
            (ContentDeliveryKey, "SubscribedContent-353696Enabled", false, false),
            (ContentDeliveryKey, "SoftLandingEnabled", false, false),
            (ContentDeliveryKey, "SystemPaneSuggestionsEnabled", false, false),
            (ContentDeliveryKey, "SilentInstalledAppsEnabled", false, false),
            (ExplorerAdvancedKey, "ShowSyncProviderNotifications", false, true),
            (UserProfileEngagementKey, "ScoobeSystemSettingEnabled", false, true),
            (PrivacyKey, "TailoredExperiencesWithDiagnosticDataEnabled", false, false),
            (ExplorerAdvancedKey, "Start_IrisRecommendations", true, true)
        };

        public static List<TweakDescriptor> BuildDescriptors(SystemProfile profile)
        {
            var snap = BackupStore.Load();
            var list = new List<TweakDescriptor>
            {
                TweakDescriptor.Create(IdPowerMode, TweakControlKind.Select, "GroupWinGeneral", "TwWinPowerTitle",
                    profile.IsAmdDualCcdX3D ? "TwWinPowerHelpX3D" : "TwWinPowerHelp", "balanced_best", "balanced",
                    new SelectOption("balanced_best", "OptPowerBalancedBest"),
                    new SelectOption("balanced", "OptPowerBalanced"),
                    new SelectOption("high", "OptPowerHigh"),
                    new SelectOption("ultimate", "OptPowerUltimate")),
                TweakDescriptor.Create(IdGameMode, TweakControlKind.Toggle, "GroupWinGeneral", "TwWinGameModeTitle", "TwWinGameModeHelp", "true", "true"),
                TweakDescriptor.Create(IdGameDvr, TweakControlKind.Toggle, "GroupWinGeneral", "TwWinGameDvrTitle",
                    profile.IsAmdDualCcdX3D ? "TwWinGameDvrHelpX3D" : "TwWinGameDvrHelp", "false", "false"),

                TweakDescriptor.Create(IdMouseAccel, TweakControlKind.Toggle, "GroupWinInput", "TwWinMouseTitle", "TwWinMouseHelp", "false", "true"),
                TweakDescriptor.Create(IdMouseSpeed, TweakControlKind.Slider, "GroupWinInput", "TwWinMouseSpeedTitle", "TwWinMouseSpeedHelp", "10", "10"),
                TweakDescriptor.Create(IdAccessibilityPopups, TweakControlKind.Toggle, "GroupWinInput", "TwWinAccessTitle", "TwWinAccessHelp", "false", "true"),

                TweakDescriptor.Create(IdAudioDucking, TweakControlKind.Select, "GroupWinMedia", "TwWinAudioDuckTitle", "TwWinAudioDuckHelp", "3", "1",
                    new SelectOption("3", "OptDuckNone"),
                    new SelectOption("2", "OptDuck50"),
                    new SelectOption("1", "OptDuck80"),
                    new SelectOption("0", "OptDuckMute")),
                TweakDescriptor.Create(IdWindowedGameOpt, TweakControlKind.Toggle, "GroupWinMedia", "TwWinWindowedTitle", "TwWinWindowedHelp", "true", "true"),
                TweakDescriptor.Create(IdHags, TweakControlKind.Toggle, "GroupWinMedia", "TwWinHagsTitle", "TwWinHagsHelp", "true", ResolveIsWin11(profile) ? "true" : "false"),

                TweakDescriptor.Create(IdDeliveryOpt, TweakControlKind.Toggle, "GroupWinSystem", "TwWinDoP2pTitle", "TwWinDoP2pHelp", "false", "true"),
                TweakDescriptor.Create(IdVisualEffects, TweakControlKind.Toggle, "GroupWinSystem", "TwWinVisualTitle", "TwWinVisualHelp", string.Empty, "true"),
                TweakDescriptor.Create(IdTipsAds, TweakControlKind.Toggle, "GroupWinSystem", "TwWinTipsAdsTitle",
                    profile.IsWindows11 ? "TwWinTipsAdsHelpWin11" : "TwWinTipsAdsHelpWin10", "false", "true"),

                TweakDescriptor.Create(IdWsearch, TweakControlKind.Toggle, "GroupWinAdvanced", "TwWinWsearchTitle", "TwWinWsearchHelp", "true", "true"),
                TweakDescriptor.Create(IdSvcHostMerge, TweakControlKind.Toggle, "GroupWinAdvanced", "TwWinSvchostTitle", "TwWinSvchostHelp", "false", "false"),
                TweakDescriptor.Create(IdPowerThrottling, TweakControlKind.Toggle, "GroupWinAdvanced", "TwWinThrottleTitle", "TwWinThrottleHelp", "true", "true"),
                TweakDescriptor.Create(IdGameBarShortcut, TweakControlKind.Toggle, "GroupWinAdvanced", "TwWinGameBarShortcutTitle", "TwWinGameBarShortcutHelp", string.Empty, string.Empty)
            };

            TweakDescriptor Item(string id) => list.Find(t => t.Id == id)!;
            void Lock(string id, string? reasonKey)
            {
                Item(id).IsLocked = true;
                Item(id).LockReasonKey = reasonKey;
            }

            Lock(IdGameBarShortcut, null);
            if (IsOlderThan(profile, HagsMinBuild)) Lock(IdHags, "LockReasonWin10_2004Only");
            if (IsOlderThan(profile, WindowedGameOptMinBuild)) Lock(IdWindowedGameOpt, "LockReasonWin11Only");

            foreach (var item in list)
            {
                item.CurrentValue = item.SelectedValue = ReadCurrentValue(item.Id, profile);
                item.RequiresReboot = item.Id is IdHags or IdSvcHostMerge or IdPowerThrottling;
                item.HasBackup = snap.Records.ContainsKey(item.Id);
            }

            var powerItem = Item(IdPowerMode);
            if (profile.IsAmdDualCcdX3D)
            {
                powerItem.Options.RemoveAll(o => o.Value is "high" or "ultimate" && o.Value != powerItem.CurrentValue);
                if (Item(IdGameMode).CurrentValue == "true") Lock(IdGameMode, "LockReasonDualCcd");
            }
            else
            {
                var installedSchemes = EnumeratePowerSchemes();
                if (installedSchemes.Count > 0 && powerItem.CurrentValue != "high" && !installedSchemes.Exists(s => s.Id == HighPerfSchemeGuid))
                    powerItem.Options.RemoveAll(o => o.Value == "high");
            }

            return list;
        }

        public static bool IsWindowsTweakId(string id) => id.StartsWith("win.", StringComparison.OrdinalIgnoreCase);

        public static bool RequiresAdmin(string id, string? targetValue = null) =>
            id == IdHags ||
            id == IdDeliveryOpt ||
            id == IdWsearch ||
            id == IdSvcHostMerge ||
            id == IdPowerThrottling ||
            (id == IdPowerMode && string.Equals(targetValue, "ultimate", StringComparison.OrdinalIgnoreCase));

        public static string ReadCurrentValue(string id, SystemProfile? profile = null)
        {
            try
            {
                switch (id)
                {
                    case IdPowerMode:
                        var active = GetActivePowerSchemeGuid();
                        if (active == HighPerfSchemeGuid) return "high";
                        if (active == UltimatePerfSchemeGuid || IsUltimateName(GetPowerSchemeFriendlyName(active))) return "ultimate";
                        if (active == BalancedSchemeGuid)
                        {
                            var overlay = GetOverlayPowerSchemeGuid();
                            return overlay == BestPerformanceOverlayGuid ? "balanced_best" : "balanced";
                        }
                        return string.Empty; // Power saver or a custom plan: none of the options is selected

                    case IdGameMode:
                        // Windows default is ON (absent key == 1)
                        return (RegistryHelper.ReadDword(RegistryHive.CurrentUser, GameBarKey, "AutoGameModeEnabled") ?? 1) != 0 ? "true" : "false";

                    case IdGameDvr:
                        int? histCap = RegistryHelper.ReadDword(RegistryHive.CurrentUser, GameDvrKey, "HistoricalCaptureEnabled");
                        if (profile?.IsAmdDualCcdX3D == true)
                            return (histCap ?? 0) != 0 ? "true" : "false";
                        int? appCap = RegistryHelper.ReadDword(RegistryHive.CurrentUser, GameDvrKey, "AppCaptureEnabled");
                        int? gcs = RegistryHelper.ReadDword(RegistryHive.CurrentUser, GameConfigStoreKey, "GameDVR_Enabled");
                        return (((appCap ?? 0) != 0 && (gcs ?? 1) != 0) || (histCap ?? 0) != 0) ? "true" : "false";

                    case IdMouseAccel:
                        var mp = new int[3];
                        return (NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETMOUSE, 0, mp, 0) && mp[2] != 0) ? "true" : "false";

                    case IdMouseSpeed:
                        if (NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETMOUSESPEED, 0, out int spd, 0))
                            return ClampMouseSpeed(spd).ToString();
                        return "10";

                    case IdAccessibilityPopups:
                        var accessKeys = AccessKeys.Select(ReadAccessKeys).Where(v => v != null).ToList();
                        return accessKeys.Count == 0 || accessKeys.Exists(v => (v![1] & AccessKeysPopup) != 0) ? "true" : "false";

                    case IdAudioDucking:
                        return (RegistryHelper.ReadDword(RegistryHive.CurrentUser, AudioKey, "UserDuckingPreference") ?? 1).ToString();

                    case IdWindowedGameOpt:
                        var dx = RegistryHelper.ReadString(RegistryHive.CurrentUser, UserGpuPrefKey, DirectXGlobalVal);
                        var sw = RegistryHelper.ReadSemicolonSetting(dx, "SwapEffectUpgradeEnable");
                        if (sw == "0") return "false";
                        if (sw == "1") return "true";
                        return ResolveOsBuild(profile) >= WindowedGameOptMinBuild ? "true" : "false";

                    case IdHags:
                        // Absent value = system default: on for Windows 11, off for Windows 10
                        return (RegistryHelper.ReadDword(RegistryHive.LocalMachine, GraphicsDriversKey, "HwSchMode") ?? (ResolveIsWin11(profile) ? 2 : 1)) == 2 ? "true" : "false";

                    case IdDeliveryOpt:
                        // true = P2P enabled (default LAN=1); false = HTTP only (0)
                        return TryReadDeliveryOptMode(out int doMode)
                            ? (IsDeliveryOptP2pEnabled(doMode) ? "true" : "false")
                            : "true";

                    case IdVisualEffects:
                        bool transpOn = (RegistryHelper.ReadDword(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency") ?? 1) != 0;
                        bool animOn = true;
                        if (NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETCLIENTAREAANIMATION, 0, out int a, 0))
                            animOn = a != 0;
                        return (transpOn || animOn) ? "true" : "false";

                    case IdTipsAds:
                    {
                        bool anyZero = false;
                        foreach (var target in TipTargets)
                        {
                            if (!target.ShowsState || (target.Win11Only && !ResolveIsWin11(profile))) continue;
                            int? val = RegistryHelper.ReadDword(RegistryHive.CurrentUser, target.SubKey, target.ValueName);
                            if (val.HasValue)
                            {
                                if (val.Value != 0) return "true";
                                anyZero = true;
                            }
                        }
                        return anyZero ? "false" : "true";
                    }

                    case IdWsearch:
                        using (var sc = new ServiceController("WSearch"))
                            return sc.StartType != ServiceStartMode.Disabled ? "true" : "false";

                    case IdSvcHostMerge:
                        var th = RegistryHelper.ReadDword(RegistryHive.LocalMachine, ControlKey, "SvcHostSplitThresholdInKB");
                        return (th.HasValue && th.Value > 8_388_608) ? "true" : "false";

                    case IdPowerThrottling:
                        // true = EcoQoS enabled (PowerThrottlingOff absent or 0)
                        return (RegistryHelper.ReadDword(RegistryHive.LocalMachine, PowerThrottlingKey, "PowerThrottlingOff") ?? 0) == 0 ? "true" : "false";

                    case IdGameBarShortcut:
                        return string.Empty;

                    default:
                        return "false";
                }
            }
            catch
            {
                return "false";
            }
        }

        public static TweakOperationLog Apply(string id, string targetValue, SystemProfile profile, bool zh, string? backupPath = null)
        {
            // Saves the original values (once), writes the new ones and reads every one of them back.
            TweakOperationLog WriteDwords(string failed, string done, params (RegistryHive Hive, string SubKey, string ValueName, int Value)[] values)
            {
                BackupStore.EnsureSaved(id, () => new TweakBackupRecord
                {
                    RegistryEntries = values.Select(v => RegistryHelper.Capture(v.Hive, v.SubKey, v.ValueName)).ToList()
                }, backupPath);
                foreach (var v in values)
                    RegistryHelper.SetDword(v.Hive, v.SubKey, v.ValueName, v.Value);
                return values.All(v => RegistryHelper.ReadDword(v.Hive, v.SubKey, v.ValueName) == v.Value) ? Ok(id, done) : Fail(id, failed);
            }

            try
            {
                bool on = string.Equals(targetValue, "true", StringComparison.OrdinalIgnoreCase);

                if (id == IdGameBarShortcut)
                    return Fail(id, zh ? "Windows 原生未提供单独关闭键盘 Win+G 的开关，请按说明气泡中的方法操作。" : "Windows has no native switch to disable Win+G alone. Follow the steps in the help popup.");

                if (id == IdWindowedGameOpt && IsOlderThan(profile, WindowedGameOptMinBuild))
                    return Fail(id, zh ? "此功能仅支持 Windows 11（22H2 及以上版本）。" : "Requires Windows 11 (22H2 or newer).");

                if (id == IdHags && IsOlderThan(profile, HagsMinBuild))
                    return Fail(id, zh ? "此功能需要 Windows 10（2004 及以上版本）或 Windows 11。" : "Requires Windows 10 (2004 or newer) or Windows 11.");

                switch (id)
                {
                    case IdPowerMode:
                        if (profile.IsAmdDualCcdX3D && (targetValue == "high" || targetValue == "ultimate"))
                            return Fail(id, zh ? "检测到 AMD 12/16 核 X3D 处理器，必须使用平衡电源计划，才能让游戏优先调用大缓存核心。" : "AMD 12/16-core X3D requires the Balanced power plan so games stay on the 3D V-Cache cores.");

                        BackupStore.EnsureSaved(id, () => new TweakBackupRecord
                        {
                            Power = new PowerBackupEntry
                            {
                                ActiveSchemeGuid = GetActivePowerSchemeGuid().ToString(),
                                OverlaySchemeGuid = GetOverlayPowerSchemeGuid().ToString()
                            }
                        }, backupPath);
                        if (targetValue == "balanced_best" || targetValue == "balanced")
                        {
                            var bal = BalancedSchemeGuid;
                            uint prc = NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref bal);
                            if (prc != 0)
                                return Fail(id, zh ? $"切换平衡电源计划失败（错误码 {prc}）。" : $"Failed to set Balanced power plan (code {prc}).");
                            uint orc = TrySetOverlayScheme(targetValue == "balanced_best" ? BestPerformanceOverlayGuid : BalancedOverlayGuid);
                            if (targetValue == "balanced_best" && orc != 0)
                                return Fail(id, zh ? $"设置最佳性能电源模式失败（错误码 {orc}）。" : $"Failed to set Best Performance overlay (code {orc}).");
                        }
                        else if (targetValue == "high")
                        {
                            var hp = HighPerfSchemeGuid;
                            if (NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref hp) != 0)
                                return Fail(id, zh ? "当前设备未提供传统「高性能」电源计划（如现代待机笔记本），请改用「平衡 + 最佳性能」。" : "Legacy High Performance plan is not available on this device; use Balanced + Best Performance.");
                        }
                        else if (targetValue == "ultimate")
                        {
                            Guid? ultGuid = FindUltimatePerformanceSchemeGuid();
                            if (!ultGuid.HasValue)
                            {
                                RunHidden("powercfg.exe", $"-duplicatescheme {UltimatePerfSchemeGuid}", out string dupOut);
                                var match = Regex.Match(dupOut, @"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}");
                                if (match.Success && Guid.TryParse(match.Value, out var parsed))
                                    ultGuid = parsed;
                                else
                                    ultGuid = FindUltimatePerformanceSchemeGuid();
                            }
                            if (!ultGuid.HasValue)
                                return Fail(id, zh ? "当前设备无法创建「卓越性能」电源计划，请改用「平衡 + 最佳性能」。" : "Could not create Ultimate Performance plan on this device; use Balanced + Best Performance.");
                            var targetUlt = ultGuid.Value;
                            uint urc = NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref targetUlt);
                            if (urc != 0 || GetActivePowerSchemeGuid() != targetUlt)
                                return Fail(id, zh ? $"激活「卓越性能」电源计划失败（错误码 {urc}）。" : $"Failed to activate Ultimate Performance plan (code {urc}).");
                        }
                        return Ok(id, zh ? "已更新电源计划与电源模式。" : "Power plan updated.");

                    case IdGameMode:
                        if (profile.IsAmdDualCcdX3D && !on)
                            return Fail(id, zh ? "检测到 AMD 12/16 核 X3D 处理器，必须保持「游戏模式」开启，才能让游戏优先调用大缓存核心。" : "AMD 12/16-core X3D requires Game Mode to stay On so games stay on the 3D V-Cache cores.");
                        return WriteDwords(
                            zh ? "游戏模式写入后校验未生效。" : "Game Mode verification failed.",
                            zh ? (on ? "已开启 Windows 游戏模式。" : "已关闭 Windows 游戏模式。") : (on ? "Game Mode enabled." : "Game Mode disabled."),
                            (RegistryHive.CurrentUser, GameBarKey, "AutoGameModeEnabled", on ? 1 : 0),
                            (RegistryHive.CurrentUser, GameBarKey, "AllowAutoGameMode", on ? 1 : 0));

                    case IdGameDvr:
                    {
                        string failed = zh ? "后台录制设置写入后校验未生效。" : "GameDVR verification failed.";
                        var replay = (RegistryHive.CurrentUser, GameDvrKey, "HistoricalCaptureEnabled", on ? 1 : 0);
                        if (profile.IsAmdDualCcdX3D)
                            return WriteDwords(failed,
                                zh ? (on ? "已开启后台游戏录屏。" : "已关闭后台回放缓冲（已保留 Game Bar 识别）。") : (on ? "GameDVR enabled." : "Replay buffer disabled (Game Bar detection kept)."),
                                replay);
                        return WriteDwords(failed,
                            zh ? (on ? "已开启后台游戏录屏。" : "已关闭后台游戏录屏。") : (on ? "GameDVR enabled." : "GameDVR disabled."),
                            (RegistryHive.CurrentUser, GameDvrKey, "AppCaptureEnabled", on ? 1 : 0),
                            replay,
                            (RegistryHive.CurrentUser, GameConfigStoreKey, "GameDVR_Enabled", on ? 1 : 0));
                    }

                    case IdMouseAccel:
                        BackupStore.EnsureSaved(id, () =>
                        {
                            var mp = new int[3];
                            NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETMOUSE, 0, mp, 0);
                            return new TweakBackupRecord
                            {
                                Mouse = new MouseBackupEntry { Threshold1 = mp[0], Threshold2 = mp[1], Speed = mp[2] }
                            };
                        }, backupPath);
                        var targetMp = on ? new[] { 6, 10, 1 } : new[] { 0, 0, 0 };
                        bool okMouse = NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSE, 0, targetMp, SpiSave);
                        if (!okMouse)
                            return Fail(id, $"SPI_SETMOUSE failed (Win32={Marshal.GetLastWin32Error()}).");
                        return Ok(id, zh ? (on ? "已开启提高指针精确度。" : "已关闭提高指针精确度。") : (on ? "Mouse acceleration enabled." : "Mouse acceleration disabled."));

                    case IdMouseSpeed:
                        if (!int.TryParse(targetValue, out int spd)) return Fail(id, "Invalid mouse speed.");
                        spd = ClampMouseSpeed(spd);
                        BackupStore.EnsureSaved(id, () =>
                        {
                            NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETMOUSESPEED, 0, out int curSpd, 0);
                            return new TweakBackupRecord { MouseSpeed = curSpd > 0 ? curSpd : 10 };
                        }, backupPath);
                        bool okSpd = NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSESPEED, 0, new IntPtr(spd), SpiSave);
                        if (!okSpd)
                            return Fail(id, $"SPI_SETMOUSESPEED failed (Win32={Marshal.GetLastWin32Error()}).");
                        return Ok(id, zh ? $"已将鼠标指针速度设为 {spd}。" : $"Mouse speed set to {spd}.");

                    case IdAccessibilityPopups:
                        BackupStore.EnsureSaved(id, CaptureAccessibility, backupPath);
                        if (!SetAccessibilityHotkeys(enable: on, out int accErr))
                            return Fail(id, $"SPI accessibility update failed (Win32={accErr}).");
                        return Ok(id, zh ? (on ? "已恢复无障碍快捷键弹窗。" : "已关闭无障碍快捷键弹窗。") : (on ? "Accessibility popups enabled." : "Accessibility popups disabled."));

                    case IdAudioDucking:
                        if (!int.TryParse(targetValue, out int duck)) return Fail(id, "Invalid audio ducking value.");
                        return WriteDwords(
                            zh ? "音频衰减策略写入后校验未生效。" : "Audio ducking verification failed.",
                            zh ? "已更新通话音频衰减策略。" : "Audio ducking updated.",
                            (RegistryHive.CurrentUser, AudioKey, "UserDuckingPreference", duck));

                    case IdWindowedGameOpt:
                        BackupStore.EnsureSaved(id, () => new TweakBackupRecord
                        {
                            RegistryEntries = { RegistryHelper.Capture(RegistryHive.CurrentUser, UserGpuPrefKey, DirectXGlobalVal) }
                        }, backupPath);
                        var existing = RegistryHelper.ReadString(RegistryHive.CurrentUser, UserGpuPrefKey, DirectXGlobalVal);
                        var updated = RegistryHelper.UpsertSemicolonSetting(existing, "SwapEffectUpgradeEnable", on ? "1" : "0");
                        RegistryHelper.SetString(RegistryHive.CurrentUser, UserGpuPrefKey, DirectXGlobalVal, updated);
                        if (ReadCurrentValue(id, profile) != (on ? "true" : "false"))
                            return Fail(id, zh ? "窗口化游戏优化写入后校验未生效。" : "Windowed game optimizations verification failed.");
                        return Ok(id, zh ? (on ? "已开启窗口化游戏优化。" : "已关闭窗口化游戏优化。") : (on ? "Windowed game optimizations enabled." : "Windowed game optimizations disabled."));

                    case IdHags:
                        return WriteDwords(
                            zh ? "硬件加速 GPU 计划写入后校验未生效。" : "HAGS verification failed.",
                            zh ? "已更新硬件加速 GPU 计划（重启生效）。" : "HAGS updated (reboot required).",
                            (RegistryHive.LocalMachine, GraphicsDriversKey, "HwSchMode", on ? 2 : 1));

                    case IdDeliveryOpt:
                    {
                        int targetMode = on ? 1 : 0;
                        int? policyMode = RegistryHelper.ReadDword(RegistryHive.LocalMachine, DoPolicyKey, "DODownloadMode");
                        if (policyMode.HasValue && IsDeliveryOptP2pEnabled(policyMode.Value) != on)
                            return Fail(id, zh ? "当前传递优化受组策略控制，无法通过普通设置修改。" : "Delivery Optimization is controlled by Group Policy.");

                        BackupStore.EnsureSaved(id, () => new TweakBackupRecord(), backupPath);
                        // Fills a new record, and backups made by older versions that only covered a policy value.
                        var doSnap = BackupStore.LoadStrict(backupPath);
                        var doRec = doSnap.Records[id];
                        if (!doRec.DeliveryOptMode.HasValue && !doRec.RegistryEntries.Exists(r => string.Equals(r.Hive, "HKU", StringComparison.OrdinalIgnoreCase)))
                        {
                            doRec.DeliveryOptMode = TryReadDeliveryOptMode(out int curMode) ? curMode : 1;
                            doRec.RegistryEntries.Add(RegistryHelper.Capture(RegistryHive.Users, DoSettingsUsersKey, "DownloadMode"));
                            doRec.RegistryEntries.Add(RegistryHelper.Capture(RegistryHive.Users, DoSettingsUsersKey, "DownloadMode_ProviderSet"));
                            BackupStore.Save(doSnap, backupPath);
                        }

                        bool wmiOk = TrySetDeliveryOptModeViaWmi(targetMode, out var wmiErr);
                        try
                        {
                            RegistryHelper.SetDword(RegistryHive.Users, DoSettingsUsersKey, "DownloadMode", targetMode);
                        }
                        catch (Exception regEx)
                        {
                            if (!wmiOk)
                                return Fail(id, wmiErr ?? regEx.Message);
                        }

                        if (TryReadDeliveryOptMode(out int verifyMode) && IsDeliveryOptP2pEnabled(verifyMode) != on)
                            return Fail(id, zh ? $"传递优化写入后校验未生效（当前模式={verifyMode}）。" : $"Delivery Optimization verification failed (mode={verifyMode}).");

                        return Ok(id, zh ? (on ? "已允许更新后台互传。" : "已设为仅从微软官方下载更新。") : (on ? "Delivery Optimization P2P enabled." : "Delivery Optimization set to HTTP only."));
                    }

                    case IdVisualEffects:
                        BackupStore.EnsureSaved(id, () =>
                        {
                            NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETCLIENTAREAANIMATION, 0, out int curAnim, 0);
                            return new TweakBackupRecord
                            {
                                RegistryEntries = { RegistryHelper.Capture(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency") },
                                ClientAreaAnimation = curAnim != 0
                            };
                        }, backupPath);
                        RegistryHelper.SetDword(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency", on ? 1 : 0);
                        BroadcastThemeChange();
                        bool okAnim = NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETCLIENTAREAANIMATION, 0, new IntPtr(on ? 1 : 0), SpiSave);
                        if (!okAnim)
                            return Fail(id, $"SPI_SETCLIENTAREAANIMATION failed (Win32={Marshal.GetLastWin32Error()}).");
                        if (RegistryHelper.ReadDword(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency") != (on ? 1 : 0))
                            return Fail(id, zh ? "透明效果写入后校验未生效。" : "Transparency verification failed.");
                        return Ok(id, zh ? (on ? "已开启窗口动画与透明效果。" : "已关闭窗口动画与透明效果。") : (on ? "Animations and transparency enabled." : "Animations and transparency disabled."));

                    case IdTipsAds:
                    {
                        bool win11 = ResolveIsWin11(profile);
                        var targets = TipTargets.Where(t => win11 || !t.Win11Only).ToList();
                        BackupStore.EnsureSaved(id, () => new TweakBackupRecord(), backupPath);
                        // Also adds values to backups made by older versions that covered fewer of them.
                        var snap = BackupStore.LoadStrict(backupPath);
                        var saved = snap.Records[id].RegistryEntries;
                        foreach (var t in targets)
                        {
                            if (!saved.Exists(r => string.Equals(r.SubKey, t.SubKey, StringComparison.OrdinalIgnoreCase) &&
                                                   string.Equals(r.ValueName, t.ValueName, StringComparison.OrdinalIgnoreCase)))
                                saved.Add(RegistryHelper.Capture(RegistryHive.CurrentUser, t.SubKey, t.ValueName));
                        }
                        BackupStore.Save(snap, backupPath);
                        return WriteDwords(
                            zh ? "系统推荐与提示写入后校验未生效。" : "System suggestions verification failed.",
                            zh ? (on ? "已开启系统推荐与提示。" : "已关闭系统推荐与提示。") : (on ? "System suggestions enabled." : "System suggestions disabled."),
                            targets.Select(t => (RegistryHive.CurrentUser, t.SubKey, t.ValueName, on ? 1 : 0)).ToArray());
                    }

                    case IdWsearch:
                        BackupStore.EnsureSaved(id, () => new TweakBackupRecord { Services = { CaptureService("WSearch") } }, backupPath);
                        if (on)
                        {
                            int scRc = SetServiceStartType("WSearch", "delayed-auto", stopNow: false);
                            if (scRc != 0)
                                return Fail(id, zh ? $"配置 WSearch 服务失败（sc 返回码 {scRc}）。" : $"Failed to configure WSearch (sc exit {scRc}).");
                            TryStartService("WSearch");
                            if (ReadCurrentValue(id, profile) != "true")
                                return Fail(id, zh ? "WSearch 启动类型校验未生效。" : "WSearch start type verification failed.");
                            return Ok(id, zh ? "已开启 Windows 搜索索引。" : "Windows Search enabled.");
                        }
                        int scOffRc = SetServiceStartType("WSearch", "disabled", stopNow: true);
                        if (scOffRc != 0)
                            return Fail(id, zh ? $"禁用 WSearch 服务失败（sc 返回码 {scOffRc}）。" : $"Failed to disable WSearch (sc exit {scOffRc}).");
                        if (ReadCurrentValue(id, profile) != "false")
                            return Fail(id, zh ? "WSearch 启动类型校验未生效。" : "WSearch start type verification failed.");
                        return Ok(id, zh ? "已关闭 Windows 搜索索引。" : "Windows Search disabled.");

                    case IdSvcHostMerge:
                        long ramKb = Math.Max(profile.TotalRamGb, 32) * 1024L * 1024L + 1024L * 1024L;
                        return WriteDwords(
                            zh ? "SvcHost 阈值写入后校验未生效。" : "SvcHost threshold verification failed.",
                            zh ? "已更新服务进程合并设置（重启生效）。" : "Service host setting updated (reboot required).",
                            (RegistryHive.LocalMachine, ControlKey, "SvcHostSplitThresholdInKB", on ? (int)Math.Min(ramKb, int.MaxValue) : DefaultSvcHostThresholdKb));

                    case IdPowerThrottling:
                        return WriteDwords(
                            zh ? "后台电源节流写入后校验未生效。" : "EcoQoS verification failed.",
                            zh ? (on ? "已开启后台电源节流（重启生效）。" : "已关闭后台电源节流（重启生效）。") : (on ? "EcoQoS throttling enabled (reboot required)." : "EcoQoS throttling disabled (reboot required)."),
                            (RegistryHive.LocalMachine, PowerThrottlingKey, "PowerThrottlingOff", on ? 0 : 1));

                    default:
                        return Fail(id, "Unknown tweak ID: " + id);
                }
            }
            catch (Exception ex)
            {
                return Fail(id, ex.Message);
            }
        }

        public static TweakOperationLog Restore(string id, bool zh, string? backupPath = null)
        {
            try
            {
                var rec = BackupStore.GetRecord(id, backupPath);
                if (rec == null)
                    return Ok(id, zh ? "无原始快照，已跳过。" : "No snapshot found; skipped.");

                bool ok = true;

                // WMI only knows modes 0/1/3, so it goes first and the exact registry values have the last word.
                if (rec.DeliveryOptMode.HasValue)
                    TrySetDeliveryOptModeViaWmi(rec.DeliveryOptMode.Value, out _);

                foreach (var reg in rec.RegistryEntries)
                {
                    string path = reg.SubKey + @"\" + reg.ValueName;
                    if (RegistryHelper.ParseHive(reg.Hive) != RegistryHive.CurrentUser && !MachineValues.Contains(path, StringComparer.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Unexpected registry value in backup: " + path);
                    RegistryHelper.Restore(reg);
                }

                if (rec.Mouse != null)
                {
                    var mp = new[] { rec.Mouse.Threshold1, rec.Mouse.Threshold2, rec.Mouse.Speed };
                    ok &= NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSE, 0, mp, SpiSave);
                }
                if (rec.MouseSpeed.HasValue)
                    ok &= NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSESPEED, 0, new IntPtr(rec.MouseSpeed.Value), SpiSave);
                if (rec.ClientAreaAnimation.HasValue)
                    ok &= NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETCLIENTAREAANIMATION, 0, new IntPtr(rec.ClientAreaAnimation.Value ? 1 : 0), SpiSave);
                if (string.Equals(id, IdVisualEffects, StringComparison.OrdinalIgnoreCase))
                    BroadcastThemeChange();
                if (rec.Accessibility != null)
                    ok &= RestoreAccessibility(rec.Accessibility);

                if (rec.Power != null)
                {
                    if (Guid.TryParse(rec.Power.ActiveSchemeGuid, out var scheme) && scheme != Guid.Empty)
                        ok &= NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref scheme) == 0;
                    // The overlay only exists on top of Balanced; elsewhere a refusal does not matter.
                    if (Guid.TryParse(rec.Power.OverlaySchemeGuid, out var overlay))
                        ok &= TrySetOverlayScheme(overlay) == 0 || overlay == BalancedOverlayGuid || scheme != BalancedSchemeGuid;
                }

                foreach (var svc in rec.Services)
                    ok &= RestoreService(svc);

                if (!ok)
                    return Fail(id, zh ? "没有完全还原成功，原始备份已保留，可以再试一次。" : "Not fully restored. The original backup was kept, so you can try again.");
                BackupStore.RemoveRecord(id, backupPath);
                return Ok(id, zh ? "已精确还原至原始状态。" : "Restored to original state.");
            }
            catch (Exception ex)
            {
                return Fail(id, ex.Message);
            }
        }

        public static Guid GetActivePowerSchemeGuid()
        {
            if (NativeMethods.PowerGetActiveScheme(IntPtr.Zero, out var pGuid) == 0 && pGuid != IntPtr.Zero)
            {
                try { return Marshal.PtrToStructure<Guid>(pGuid); }
                finally { NativeMethods.LocalFree(pGuid); }
            }
            return Guid.Empty;
        }

        public static Guid GetOverlayPowerSchemeGuid()
        {
            try { return NativeMethods.PowerGetEffectiveOverlayScheme(out var g) == 0 ? g : Guid.Empty; }
            catch { return Guid.Empty; }
        }

        private static uint TrySetOverlayScheme(Guid overlay)
        {
            try { return NativeMethods.PowerSetActiveOverlayScheme(ref overlay); }
            catch { return 1; }
        }

        private static void BroadcastThemeChange()
        {
            try
            {
                NativeMethods.SendMessageTimeoutW(
                    NativeMethods.HWND_BROADCAST,
                    NativeMethods.WM_SETTINGCHANGE,
                    UIntPtr.Zero,
                    "ImmersiveColorSet",
                    NativeMethods.SMTO_ABORTIFHUNG,
                    1000,
                    out _);
            }
            catch { }
        }

        internal static int GetCurrentOsBuild() =>
            RegistryHelper.ReadDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber") ?? Environment.OSVersion.Version.Build;

        private static int ResolveOsBuild(SystemProfile? profile) => profile?.OsBuild > 0 ? profile.OsBuild : GetCurrentOsBuild();

        private static bool ResolveIsWin11(SystemProfile? profile) => ResolveOsBuild(profile) >= SystemProfile.Windows11Build;

        private static bool IsOlderThan(SystemProfile profile, int minBuild) => profile.OsBuild > 0 && profile.OsBuild < minBuild;

        private static int ClampMouseSpeed(int speed) => Math.Max(1, Math.Min(20, speed));

        internal static string GetPowerSchemeFriendlyName(Guid schemeGuid)
        {
            try
            {
                uint size = 0;
                NativeMethods.PowerReadFriendlyName(IntPtr.Zero, ref schemeGuid, IntPtr.Zero, IntPtr.Zero, null, ref size);
                if (size == 0) return string.Empty;
                var buf = new byte[size];
                if (NativeMethods.PowerReadFriendlyName(IntPtr.Zero, ref schemeGuid, IntPtr.Zero, IntPtr.Zero, buf, ref size) == 0)
                    return System.Text.Encoding.Unicode.GetString(buf, 0, (int)size).TrimEnd('\0');
            }
            catch { }
            return string.Empty;
        }

        private static List<(Guid Id, string Name)> EnumeratePowerSchemes()
        {
            var list = new List<(Guid Id, string Name)>();
            try
            {
                var buf = new byte[16];
                for (uint i = 0; i < 64; i++)
                {
                    uint size = 16;
                    uint rc = NativeMethods.PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, NativeMethods.ACCESS_SCHEME, i, buf, ref size);
                    if (rc == NativeMethods.ERROR_NO_MORE_ITEMS) break;
                    if (rc != 0 || size != 16) break;
                    var guid = new Guid(buf);
                    list.Add((guid, GetPowerSchemeFriendlyName(guid)));
                }
            }
            catch { }
            return list;
        }

        private static bool IsUltimateName(string name) =>
            !string.IsNullOrEmpty(name) &&
            (name.IndexOf("Ultimate Performance", StringComparison.OrdinalIgnoreCase) >= 0 || name.Contains("卓越性能"));

        private static Guid? FindUltimatePerformanceSchemeGuid()
        {
            var schemes = EnumeratePowerSchemes();
            var exact = schemes.Find(s => s.Id == UltimatePerfSchemeGuid);
            if (exact.Id != Guid.Empty) return exact.Id;
            var byName = schemes.Find(s => IsUltimateName(s.Name));
            return byName.Id != Guid.Empty ? byName.Id : (Guid?)null;
        }

        // Sticky, Filter and Toggle Keys are all read and written as: size, flags, then (Filter Keys only) wait, delay, repeat and bounce times.
        private static readonly (uint Get, uint Set, int Length)[] AccessKeys =
        {
            (NativeMethods.SPI_GETSTICKYKEYS, NativeMethods.SPI_SETSTICKYKEYS, 2),
            (NativeMethods.SPI_GETFILTERKEYS, NativeMethods.SPI_SETFILTERKEYS, 6),
            (NativeMethods.SPI_GETTOGGLEKEYS, NativeMethods.SPI_SETTOGGLEKEYS, 2)
        };
        private const uint AccessKeysPopup = NativeMethods.ACCESSKEYS_HOTKEYACTIVE | NativeMethods.ACCESSKEYS_CONFIRMHOTKEY;

        private static uint[]? ReadAccessKeys((uint Get, uint Set, int Length) keys)
        {
            var v = new uint[keys.Length];
            v[0] = (uint)(v.Length * sizeof(uint));
            return NativeMethods.SystemParametersInfo(keys.Get, v[0], v, 0) ? v : null;
        }

        private static bool WriteAccessKeys((uint Get, uint Set, int Length) keys, params uint[] flagsAndTimes)
        {
            var v = new[] { (uint)(keys.Length * sizeof(uint)) }.Concat(flagsAndTimes).ToArray();
            return NativeMethods.SystemParametersInfo(keys.Set, v[0], v, SpiSave);
        }

        private static TweakBackupRecord CaptureAccessibility()
        {
            var a = new AccessibilityBackupEntry();
            if (ReadAccessKeys(AccessKeys[0]) is { } sticky)
            { a.StickySaved = true; a.StickyFlags = sticky[1]; }
            if (ReadAccessKeys(AccessKeys[1]) is { } filter)
            { a.FilterSaved = true; a.FilterFlags = filter[1]; a.FilterWaitMSec = filter[2]; a.FilterDelayMSec = filter[3]; a.FilterRepeatMSec = filter[4]; a.FilterBounceMSec = filter[5]; }
            if (ReadAccessKeys(AccessKeys[2]) is { } toggle)
            { a.ToggleSaved = true; a.ToggleFlags = toggle[1]; }
            return new TweakBackupRecord { Accessibility = a };
        }

        private static bool SetAccessibilityHotkeys(bool enable, out int win32Err)
        {
            win32Err = 0;
            foreach (var keys in AccessKeys)
            {
                var v = ReadAccessKeys(keys);
                // Someone who has the feature itself turned on keeps its hotkey
                if (v == null || (!enable && (v[1] & NativeMethods.ACCESSKEYS_ON) != 0)) continue;
                v[1] = enable ? v[1] | AccessKeysPopup : v[1] & ~AccessKeysPopup;
                if (!WriteAccessKeys(keys, v.Skip(1).ToArray()))
                {
                    win32Err = Marshal.GetLastWin32Error();
                    return false;
                }
            }
            return true;
        }

        private static bool RestoreAccessibility(AccessibilityBackupEntry a)
        {
            bool ok = true;
            if (a.StickySaved) ok &= WriteAccessKeys(AccessKeys[0], a.StickyFlags);
            if (a.FilterSaved) ok &= WriteAccessKeys(AccessKeys[1], a.FilterFlags, a.FilterWaitMSec, a.FilterDelayMSec, a.FilterRepeatMSec, a.FilterBounceMSec);
            if (a.ToggleSaved) ok &= WriteAccessKeys(AccessKeys[2], a.ToggleFlags);
            return ok;
        }

        private static ServiceBackupEntry CaptureService(string name)
        {
            using var sc = new ServiceController(name);
            int startType = RegistryHelper.ReadDword(RegistryHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{name}", "Start") ?? 2;
            return new ServiceBackupEntry { ServiceName = name, StartType = startType, WasRunning = sc.Status == ServiceControllerStatus.Running };
        }

        private static int SetServiceStartType(string name, string scMode, bool stopNow)
        {
            int rc = RunHidden("sc.exe", $"config \"{name}\" start= {scMode}", out _);
            if (stopNow)
            {
                try { using var sc = new ServiceController(name); if (sc.Status == ServiceControllerStatus.Running) { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8)); } }
                catch { }
            }
            return rc;
        }

        private static void TryStartService(string name)
        {
            try { using var sc = new ServiceController(name); if (sc.Status != ServiceControllerStatus.Running) { sc.Start(); sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(8)); } }
            catch { }
        }

        private static bool RestoreService(ServiceBackupEntry svc)
        {
            if (svc.ServiceName != "WSearch")
                throw new InvalidOperationException("Unexpected service in backup: " + svc.ServiceName);
            string mode = svc.StartType switch { 2 => "auto", 3 => "demand", 4 => "disabled", _ => "demand" };
            RegistryHelper.SetDword(RegistryHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{svc.ServiceName}", "Start", svc.StartType);
            if (svc.StartType == 2 && RegistryHelper.ReadDword(RegistryHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{svc.ServiceName}", "DelayedAutostart") == 1)
                mode = "delayed-auto";
            bool ok = RunHidden("sc.exe", $"config \"{svc.ServiceName}\" start= {mode}", out _) == 0;
            if (svc.WasRunning) TryStartService(svc.ServiceName);
            return ok;
        }

        internal static int RunHidden(string file, string args, out string stdout)
        {
            stdout = string.Empty;
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = file,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            if (p == null) return -1;
            stdout = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode;
        }

        private static bool IsDeliveryOptP2pEnabled(int mode) => mode != 0 && mode != 99 && mode != 100;

        private static bool TryReadDeliveryOptMode(out int mode)
        {
            int? policyMode = RegistryHelper.ReadDword(RegistryHive.LocalMachine, DoPolicyKey, "DODownloadMode");
            if (policyMode.HasValue)
            {
                mode = policyMode.Value;
                return true;
            }

            try
            {
                var scope = new ManagementScope(DoWmiNamespace);
                scope.Connect();
                using var searcher = new ManagementObjectSearcher(scope,
                    new ObjectQuery("SELECT DownloadMode FROM MSFT_DeliveryOptimizationConfig"));
                using var results = searcher.Get();
                foreach (ManagementObject obj in results)
                {
                    var val = obj["DownloadMode"];
                    if (val != null)
                    {
                        mode = Convert.ToInt32(val);
                        return true;
                    }
                }
            }
            catch { }

            int? settingsMode = RegistryHelper.ReadDword(RegistryHive.Users, DoSettingsUsersKey, "DownloadMode");
            if (settingsMode.HasValue)
            {
                mode = settingsMode.Value;
                return true;
            }

            mode = 1;
            return false;
        }

        private static bool TrySetDeliveryOptModeViaWmi(int mode, out string? error)
        {
            error = null;
            byte settable = mode == 0 ? (byte)0 : (mode == 3 ? (byte)3 : (byte)1);
            try
            {
                var scope = new ManagementScope(DoWmiNamespace);
                scope.Connect();
                using var mc = new ManagementClass(scope, new ManagementPath("MSFT_DeliveryOptimizationConfig"), null);
                using var inParams = mc.GetMethodParameters("SetDownloadMode");
                inParams["downloadMode"] = settable;
                using var outParams = mc.InvokeMethod("SetDownloadMode", inParams, null);
                if (outParams != null && outParams["ReturnValue"] != null)
                {
                    uint rv = Convert.ToUInt32(outParams["ReturnValue"]);
                    if (rv != 0)
                    {
                        error = $"SetDownloadMode returned {rv}.";
                        return false;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
