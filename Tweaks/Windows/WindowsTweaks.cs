using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.ServiceProcess;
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
        internal const string UserGpuPrefKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
        internal const string DirectXGlobalVal = "DirectXUserGlobalSettings";
        private const string WindowedGameOptName = "SwapEffectUpgradeEnable";
        internal const string GraphicsDriversKey = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
        internal const string HagsVal = "HwSchMode";
        internal const string WindowsVersionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        internal const string DoSettingsUsersKey = @"S-1-5-20\Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization\Settings";
        private const string DoPolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization";
        private const string DoWmiNamespace = @"\\.\root\Microsoft\Windows\DeliveryOptimization";
        internal const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private const string ContentDeliveryKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        private const string ControlKey = @"SYSTEM\CurrentControlSet\Control";
        private const string PowerThrottlingKey = @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling";
        private const string PowerSchemesKey = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
        private const int DefaultSvcHostThresholdKb = 0x00380000; // 3.5 GB
        internal const int MinMouseSpeed = 1;
        internal const int MaxMouseSpeed = 20;
        private const int HagsMinBuild = 19041; // Windows 10 2004
        private const int WindowedGameOptMinBuild = 22621; // Windows 11 22H2
        private const uint SpiSave = NativeMethods.SPIF_UPDATEINIFILE | NativeMethods.SPIF_SENDCHANGE;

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
                if (item.Id == IdWsearch && item.CurrentValue.Length == 0) Lock(IdWsearch, "LockReasonNoWsearch");
                item.RequiresReboot = item.Id is IdHags or IdSvcHostMerge or IdPowerThrottling;
            }

            var powerItem = Item(IdPowerMode);
            if (profile.IsAmdDualCcdX3D)
            {
                powerItem.Options.RemoveAll(o => o.Value is "high" or "ultimate");
                if (Item(IdGameMode).CurrentValue == "true") Lock(IdGameMode, "LockReasonDualCcd");
            }
            else
            {
                // Only plans this PC has are offered
                var installed = EnumeratePowerSchemes();
                if (installed.Count > 0)
                    powerItem.Options.RemoveAll(o => o.Value != powerItem.CurrentValue &&
                        (o.Value == "high" && !installed.Exists(s => s.Id == HighPerfSchemeGuid) ||
                         o.Value == "ultimate" && FindUltimatePerformanceSchemeGuid(installed) == null));
            }

            return list;
        }

        public static bool IsWindowsTweakId(string id) => id.StartsWith("win.", StringComparison.OrdinalIgnoreCase);

        public static bool RequiresAdmin(string id) =>
            id is IdHags or IdDeliveryOpt or IdWsearch or IdSvcHostMerge or IdPowerThrottling;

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
                        return accessKeys.Count == 0 || accessKeys.Exists(v => (v![1] & NativeMethods.ACCESSKEYS_ON) == 0 && (v[1] & AccessKeysPopup) == AccessKeysPopup) ? "true" : "false";

                    case IdAudioDucking:
                        return (RegistryHelper.ReadDword(RegistryHive.CurrentUser, AudioKey, "UserDuckingPreference") ?? 1).ToString();

                    case IdWindowedGameOpt:
                        var dx = RegistryHelper.ReadString(RegistryHive.CurrentUser, UserGpuPrefKey, DirectXGlobalVal);
                        var sw = RegistryHelper.ReadSemicolonSetting(dx, WindowedGameOptName);
                        if (sw == "0") return "false";
                        if (sw == "1") return "true";
                        return ResolveOsBuild(profile) >= WindowedGameOptMinBuild ? "true" : "false";

                    case IdHags:
                        // Absent value = system default: on for Windows 11, off for Windows 10
                        return (RegistryHelper.ReadDword(RegistryHive.LocalMachine, GraphicsDriversKey, HagsVal) ?? (ResolveIsWin11(profile) ? 2 : 1)) == 2 ? "true" : "false";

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
                        // Windows treats an absent value as on
                        return TipTargets.Any(t => t.ShowsState && (!t.Win11Only || ResolveIsWin11(profile)) &&
                            (RegistryHelper.ReadDword(RegistryHive.CurrentUser, t.SubKey, t.ValueName) ?? 1) != 0) ? "true" : "false";

                    case IdWsearch:
                        return CaptureService("WSearch", strict: false).StartType != (int)ServiceStartMode.Disabled ? "true" : "false";

                    case IdSvcHostMerge:
                        var th = RegistryHelper.ReadDword(RegistryHive.LocalMachine, ControlKey, "SvcHostSplitThresholdInKB");
                        return (th.HasValue && (uint)th.Value > 8_388_608) ? "true" : "false";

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
                return id == IdWsearch ? string.Empty : "false";
            }
        }

        private static (RegistryHive Hive, string SubKey, string ValueName)[] DwordTargets(string id, SystemProfile? profile) =>
            id switch
            {
                IdGameMode => new[] { (RegistryHive.CurrentUser, GameBarKey, "AutoGameModeEnabled"), (RegistryHive.CurrentUser, GameBarKey, "AllowAutoGameMode") },
                IdGameDvr when profile?.IsAmdDualCcdX3D == true => new[] { (RegistryHive.CurrentUser, GameDvrKey, "HistoricalCaptureEnabled") },
                IdGameDvr => new[] { (RegistryHive.CurrentUser, GameDvrKey, "AppCaptureEnabled"), (RegistryHive.CurrentUser, GameDvrKey, "HistoricalCaptureEnabled"),
                    (RegistryHive.CurrentUser, GameConfigStoreKey, "GameDVR_Enabled") },
                IdAudioDucking => new[] { (RegistryHive.CurrentUser, AudioKey, "UserDuckingPreference") },
                IdHags => new[] { (RegistryHive.LocalMachine, GraphicsDriversKey, HagsVal) },
                IdTipsAds => TipTargets.Where(t => profile == null || ResolveIsWin11(profile) || !t.Win11Only)
                    .Select(t => (RegistryHive.CurrentUser, t.SubKey, t.ValueName)).ToArray(),
                IdSvcHostMerge => new[] { (RegistryHive.LocalMachine, ControlKey, "SvcHostSplitThresholdInKB") },
                IdPowerThrottling => new[] { (RegistryHive.LocalMachine, PowerThrottlingKey, "PowerThrottlingOff") },
                _ => throw new ArgumentException("Unknown tweak: " + id)
            };

        internal static bool NeedsMoreValues(string id, TweakBackupRecord saved, SystemProfile profile) =>
            id switch
            {
                IdPowerMode => saved.Power is { BatteryOverlayGuid: null },
                IdTipsAds or IdGameDvr => DwordTargets(id, profile).Any(t => !saved.RegistryEntries.Exists(r => r.IsAt("HKCU", t.SubKey, t.ValueName))),
                IdDeliveryOpt => MissingDeliveryValues(saved),
                _ => false
            };

        internal static TweakBackupRecord Capture(string id, SystemProfile profile)
        {
            var record = new TweakBackupRecord();
            switch (id)
            {
                case IdPowerMode:
                    var scheme = GetActivePowerSchemeGuid();
                    if (scheme == Guid.Empty) throw new InvalidOperationException("Cannot read the active power plan.");
                    record.Power = new PowerBackupEntry
                    {
                        ActiveSchemeGuid = scheme.ToString(),
                        OverlaySchemeGuid = ReadPowerMode(battery: false).ToString(),
                        BatteryOverlayGuid = ReadPowerMode(battery: true)
                    };
                    break;
                case IdMouseAccel:
                    var mp = new int[3];
                    if (!NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETMOUSE, 0, mp, 0))
                        throw new InvalidOperationException("SPI_GETMOUSE failed.");
                    record.Mouse = new MouseBackupEntry { Threshold1 = mp[0], Threshold2 = mp[1], Speed = mp[2] };
                    break;
                case IdMouseSpeed:
                    if (!NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETMOUSESPEED, 0, out int speed, 0) || speed <= 0)
                        throw new InvalidOperationException("SPI_GETMOUSESPEED failed.");
                    record.MouseSpeed = speed;
                    break;
                case IdAccessibilityPopups:
                    return CaptureAccessibility();
                case IdWindowedGameOpt:
                    record.RegistryEntries.Add(CaptureDirectXSettings());
                    break;
                case IdDeliveryOpt:
                    if (TryReadDeliveryOptMode(out int mode)) record.DeliveryOptMode = mode;
                    try
                    {
                        record.RegistryEntries.Add(RegistryHelper.Capture(RegistryHive.Users, DoSettingsUsersKey, "DownloadMode"));
                        record.RegistryEntries.Add(RegistryHelper.Capture(RegistryHive.Users, DoSettingsUsersKey, "DownloadMode_ProviderSet"));
                    }
                    catch (Exception ex) when (record.DeliveryOptMode.HasValue && ex is System.Security.SecurityException or UnauthorizedAccessException)
                    {
                        // Standard users can read the effective mode but not the service account's registry.
                        record.RegistryEntries.Clear();
                    }
                    break;
                case IdVisualEffects:
                    if (!NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETCLIENTAREAANIMATION, 0, out int anim, 0))
                        throw new InvalidOperationException("SPI_GETCLIENTAREAANIMATION failed.");
                    record.ClientAreaAnimation = anim != 0;
                    record.RegistryEntries.Add(RegistryHelper.Capture(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency"));
                    break;
                case IdWsearch:
                    record.Services.Add(CaptureService("WSearch"));
                    break;
                default:
                    foreach (var v in DwordTargets(id, profile))
                        record.RegistryEntries.Add(RegistryHelper.Capture(v.Hive, v.SubKey, v.ValueName));
                    break;
            }
            return record;
        }

        private static bool SetAnimation(bool enabled) =>
            NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETCLIENTAREAANIMATION, 0, new IntPtr(enabled ? 1 : 0), SpiSave) &&
            NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETCLIENTAREAANIMATION, 0, out int actual, 0) && (actual != 0) == enabled;

        internal static TweakOperationLog WithRollback(string id, bool zh,
            Func<Stack<(string Name, Func<bool> Undo)>, TweakOperationLog> write)
        {
            var steps = new Stack<(string Name, Func<bool> Undo)>();
            TweakOperationLog result;
            try { result = write(steps); }
            catch (Exception ex) { result = Fail(id, ex.Message); }
            if (result.Success) return result;

            var failed = new List<string>();
            foreach (var step in steps)
            {
                try { if (step.Undo()) continue; }
                catch (Exception) { /* Continue with independent steps. */ }
                failed.Add(step.Name);
            }
            if (failed.Count == 0)
                result.Message += zh ? " 已自动撤回本次更改，原始备份已保留。" : " Changes were rolled back automatically and the original backup was kept.";
            else
                result.Message += (zh ? " 已保留备份，未能撤回 " : " Backup kept. Could not undo ") + string.Join(", ", failed);
            return result;
        }

        public static TweakOperationLog Apply(string id, string targetValue, SystemProfile profile, bool zh, string? backupPath = null)
        {
            TweakBackupRecord SaveOriginal()
            {
                var before = Capture(id, profile);
                BackupStore.EnsureSaved(id, () => before, backupPath);
                return before;
            }

            TweakOperationLog WriteWithUndo(Func<TweakOperationLog> write) =>
                WithRollback(id, zh, steps =>
                {
                    var before = SaveOriginal();
                    steps.Push((id, () => RestoreValues(id, before, restoreAll: false)));
                    return write();
                });

            // Saves the original values (once), writes the new ones and reads every one of them back.
            TweakOperationLog WriteDwords(string failed, string done, int value)
            {
                return WithRollback(id, zh, steps =>
                {
                    foreach (var v in SaveOriginal().RegistryEntries)
                    {
                        var hive = RegistryHelper.ParseHive(v.Hive);
                        steps.Push((v.SubKey + "\\" + v.ValueName, () => RestoreRegistry(v)));
                        RegistryHelper.SetDword(hive, v.SubKey, v.ValueName, value);
                        if (RegistryHelper.ReadDword(hive, v.SubKey, v.ValueName) != value) return Fail(id, failed);
                    }
                    return Ok(id, done);
                });
            }

            try
            {
                bool on = string.Equals(targetValue, "true", StringComparison.OrdinalIgnoreCase);

                switch (id)
                {
                    case IdPowerMode:
                        return WithRollback(id, zh, steps =>
                        {
                            var before = SaveOriginal();
                            steps.Push((zh ? "电源计划" : "power plan", () =>
                            {
                                var scheme = Guid.Parse(before.Power!.ActiveSchemeGuid);
                                return NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref scheme) == 0 && GetActivePowerSchemeGuid() == scheme;
                            }));
                            if (targetValue == "balanced_best" || targetValue == "balanced")
                            {
                                var bal = BalancedSchemeGuid;
                                uint prc = NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref bal);
                                if (prc != 0)
                                    return Fail(id, zh ? $"切换平衡电源计划失败（错误码 {prc}）。" : $"Failed to set Balanced power plan (code {prc}).");
                                if (GetActivePowerSchemeGuid() != BalancedSchemeGuid)
                                    return Fail(id, zh ? "平衡电源计划未生效。" : "Balanced power plan verification failed.");
                                steps.Push((zh ? "电源模式" : "power mode", () =>
                                    RestorePowerModes(Guid.Parse(before.Power!.OverlaySchemeGuid), before.Power.BatteryOverlayGuid)));
                                uint orc = TrySetOverlayScheme(targetValue == "balanced_best" ? BestPerformanceOverlayGuid : BalancedOverlayGuid);
                                if (orc != 0)
                                    return Fail(id, zh ? $"设置电源模式失败（错误码 {orc}）。" : $"Failed to set power mode (code {orc}).");
                                if (ReadCurrentValue(IdPowerMode, profile) != targetValue)
                                    return Fail(id, zh ? "电源模式未生效。" : "Power mode verification failed.");
                            }
                            else if (targetValue is "high" or "ultimate")
                            {
                                var plan = targetValue == "high" ? HighPerfSchemeGuid : FindUltimatePerformanceSchemeGuid() ?? UltimatePerfSchemeGuid;
                                uint rc = NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref plan);
                                if (rc != 0 || GetActivePowerSchemeGuid() != plan)
                                    return Fail(id, zh ? $"这台设备用不了这个电源计划，请改用「平衡 + 最佳性能」（错误码 {rc}）。" : $"This power plan is not available on this device; use Balanced + Best Performance (code {rc}).");
                            }
                            return Ok(id, zh ? "已更新电源计划与电源模式。" : "Power plan updated.");
                        });

                    case IdGameMode:
                        return WriteDwords(
                            zh ? "游戏模式写入后校验未生效。" : "Game Mode verification failed.",
                            zh ? (on ? "已开启 Windows 游戏模式。" : "已关闭 Windows 游戏模式。") : (on ? "Game Mode enabled." : "Game Mode disabled."),
                            on ? 1 : 0);

                    case IdGameDvr:
                    {
                        string failed = zh ? "后台录制设置写入后校验未生效。" : "GameDVR verification failed.";
                        string done = on ? (zh ? "已开启后台游戏录屏。" : "GameDVR enabled.")
                            : profile.IsAmdDualCcdX3D ? (zh ? "已关闭后台回放缓冲（已保留 Game Bar 识别）。" : "Replay buffer disabled (Game Bar detection kept).")
                            : (zh ? "已关闭后台游戏录屏。" : "GameDVR disabled.");
                        return WriteDwords(failed, done, on ? 1 : 0);
                    }

                    case IdMouseAccel:
                        return WriteWithUndo(() =>
                        {
                            var targetMp = on ? new[] { 6, 10, 1 } : new[] { 0, 0, 0 };
                            bool okMouse = NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSE, 0, targetMp, SpiSave);
                            if (!okMouse)
                                return Fail(id, $"SPI_SETMOUSE failed (Win32={Marshal.GetLastWin32Error()}).");
                            var actualMouse = new int[3];
                            if (!NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETMOUSE, 0, actualMouse, 0) || !targetMp.SequenceEqual(actualMouse))
                                return Fail(id, zh ? "鼠标加速设置未生效。" : "Mouse acceleration verification failed.");
                            return Ok(id, zh ? (on ? "已开启提高指针精确度。" : "已关闭提高指针精确度。") : (on ? "Mouse acceleration enabled." : "Mouse acceleration disabled."));
                        });

                    case IdMouseSpeed:
                        if (!int.TryParse(targetValue, out int spd)) return Fail(id, "Invalid mouse speed.");
                        spd = ClampMouseSpeed(spd);
                        return WriteWithUndo(() =>
                        {
                            bool okSpd = NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSESPEED, 0, new IntPtr(spd), SpiSave);
                            if (!okSpd)
                                return Fail(id, $"SPI_SETMOUSESPEED failed (Win32={Marshal.GetLastWin32Error()}).");
                            if (!NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETMOUSESPEED, 0, out int speed, 0) || speed != spd)
                                return Fail(id, zh ? "鼠标速度设置未生效。" : "Mouse speed verification failed.");
                            return Ok(id, zh ? $"已将鼠标指针速度设为 {spd}。" : $"Mouse speed set to {spd}.");
                        });

                    case IdAccessibilityPopups:
                        return WriteWithUndo(() =>
                        {
                            if (!SetAccessibilityHotkeys(enable: on, out int accErr))
                                return Fail(id, $"SPI accessibility update failed (Win32={accErr}).");
                            return Ok(id, zh ? (on ? "已恢复无障碍快捷键弹窗。" : "已关闭无障碍快捷键弹窗。") : (on ? "Accessibility popups enabled." : "Accessibility popups disabled."));
                        });

                    case IdAudioDucking:
                        if (!int.TryParse(targetValue, out int duck)) return Fail(id, "Invalid audio ducking value.");
                        return WriteDwords(
                            zh ? "音频衰减策略写入后校验未生效。" : "Audio ducking verification failed.",
                            zh ? "已更新通话音频衰减策略。" : "Audio ducking updated.",
                            duck);

                    case IdWindowedGameOpt:
                        return WriteWithUndo(() =>
                        {
                            var existing = CaptureDirectXSettings().StringValue;
                            var updated = RegistryHelper.UpsertSemicolonSetting(existing, WindowedGameOptName, on ? "1" : "0");
                            RegistryHelper.SetString(RegistryHive.CurrentUser, UserGpuPrefKey, DirectXGlobalVal, updated);
                            if (RegistryHelper.ReadSemicolonSetting(CaptureDirectXSettings().StringValue, WindowedGameOptName) != (on ? "1" : "0"))
                                return Fail(id, zh ? "窗口化游戏优化写入后校验未生效。" : "Windowed game optimizations verification failed.");
                            return Ok(id, zh ? (on ? "已开启窗口化游戏优化。" : "已关闭窗口化游戏优化。") : (on ? "Windowed game optimizations enabled." : "Windowed game optimizations disabled."));
                        });

                    case IdHags:
                        return WriteDwords(
                            zh ? "硬件加速 GPU 计划写入后校验未生效。" : "HAGS verification failed.",
                            zh ? "已更新硬件加速 GPU 计划（重启生效）。" : "HAGS updated (reboot required).",
                            on ? 2 : 1);

                    case IdDeliveryOpt:
                    {
                        int targetMode = on ? 1 : 0;
                        int? policyMode = RegistryHelper.ReadDword(RegistryHive.LocalMachine, DoPolicyKey, "DODownloadMode");
                        if (policyMode.HasValue && IsDeliveryOptP2pEnabled(policyMode.Value) != on)
                            return Fail(id, zh ? "当前传递优化受组策略控制，无法通过普通设置修改。" : "Delivery Optimization is controlled by Group Policy.");

                        return WriteWithUndo(() =>
                        {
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

                            if (!TryReadDeliveryOptMode(out int verifyMode))
                                return Fail(id, zh ? "传递优化写入后无法读取当前模式。" : "Could not read the current Delivery Optimization mode after saving.");
                            if (verifyMode != targetMode)
                                return Fail(id, zh ? $"传递优化写入后校验未生效（当前模式={verifyMode}）。" : $"Delivery Optimization verification failed (mode={verifyMode}).");

                            return Ok(id, zh ? (on ? "已允许更新后台互传。" : "已设为仅从微软官方下载更新。") : (on ? "Delivery Optimization P2P enabled." : "Delivery Optimization set to HTTP only."));
                        });
                    }

                    case IdVisualEffects:
                        return WithRollback(id, zh, steps =>
                        {
                            var before = SaveOriginal();
                            steps.Push(("EnableTransparency", () =>
                            {
                                bool restored = RestoreRegistry(before.RegistryEntries[0]);
                                BroadcastThemeChange();
                                return restored;
                            }));
                            RegistryHelper.SetDword(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency", on ? 1 : 0);
                            BroadcastThemeChange();
                            steps.Push((zh ? "窗口动画" : "animation", () => SetAnimation(before.ClientAreaAnimation!.Value)));
                            bool okAnim = SetAnimation(on);
                            if (!okAnim)
                                return Fail(id, $"SPI_SETCLIENTAREAANIMATION failed (Win32={Marshal.GetLastWin32Error()}).");
                            if (RegistryHelper.ReadDword(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency") != (on ? 1 : 0))
                                return Fail(id, zh ? "透明效果写入后校验未生效。" : "Transparency verification failed.");
                            return Ok(id, zh ? (on ? "已开启窗口动画与透明效果。" : "已关闭窗口动画与透明效果。") : (on ? "Animations and transparency enabled." : "Animations and transparency disabled."));
                        });

                    case IdTipsAds:
                        return WriteDwords(
                            zh ? "系统推荐与提示写入后校验未生效。" : "System suggestions verification failed.",
                            zh ? (on ? "已开启系统推荐与提示。" : "已关闭系统推荐与提示。") : (on ? "System suggestions enabled." : "System suggestions disabled."),
                            on ? 1 : 0);
                    case IdWsearch:
                        return WithRollback(id, zh, steps =>
                        {
                            var before = SaveOriginal();
                            steps.Push(("WSearch", () => RestoreService(before.Services[0])));
                            int scRc = SetServiceStartType("WSearch", on ? "delayed-auto" : "disabled", running: on);
                            if (scRc != 0)
                                return Fail(id, on
                                    ? (zh ? $"配置 WSearch 服务失败（sc 返回码 {scRc}）。" : $"Failed to configure WSearch (sc exit {scRc}).")
                                    : (zh ? $"禁用 WSearch 服务失败（sc 返回码 {scRc}）。" : $"Failed to disable WSearch (sc exit {scRc})."));
                            if (ReadCurrentValue(id, profile) != (on ? "true" : "false"))
                                return Fail(id, zh ? "WSearch 启动类型校验未生效。" : "WSearch start type verification failed.");
                            return Ok(id, zh ? (on ? "已开启 Windows 搜索索引。" : "已关闭 Windows 搜索索引。")
                                             : (on ? "Windows Search enabled." : "Windows Search disabled."));
                        });

                    case IdSvcHostMerge:
                        long ramKb = Math.Max(profile.TotalRamGb, 32) * 1024L * 1024L + 1024L * 1024L;
                        return WriteDwords(
                            zh ? "SvcHost 阈值写入后校验未生效。" : "SvcHost threshold verification failed.",
                            zh ? "已更新服务进程合并设置（重启生效）。" : "Service host setting updated (reboot required).",
                            on ? (int)Math.Min(ramKb, int.MaxValue) : DefaultSvcHostThresholdKb);

                    case IdPowerThrottling:
                        return WriteDwords(
                            zh ? "后台电源节流写入后校验未生效。" : "EcoQoS verification failed.",
                            zh ? (on ? "已开启后台电源节流（重启生效）。" : "已关闭后台电源节流（重启生效）。") : (on ? "EcoQoS throttling enabled (reboot required)." : "EcoQoS throttling disabled (reboot required)."),
                            on ? 0 : 1);

                    default:
                        return Fail(id, "Unknown tweak ID: " + id);
                }
            }
            catch (Exception ex)
            {
                return Fail(id, ex.Message);
            }
        }

        // Backups are user-editable. Verify all destinations before writing any of them.
        private static bool IsExpectedValue(string id, RegistryBackupEntry r) =>
            id switch
            {
                IdWindowedGameOpt => r.IsAt("HKCU", UserGpuPrefKey, DirectXGlobalVal),
                IdVisualEffects => r.IsAt("HKCU", PersonalizeKey, "EnableTransparency"),
                IdDeliveryOpt => r.IsAt("HKU", DoSettingsUsersKey, "DownloadMode") ||
                    r.IsAt("HKU", DoSettingsUsersKey, "DownloadMode_ProviderSet"),
                IdGameMode or IdGameDvr or IdTipsAds or IdAudioDucking or IdHags or IdSvcHostMerge or IdPowerThrottling =>
                    DwordTargets(id, null).Any(t => r.IsAt(RegistryHelper.HiveToString(t.Hive), t.SubKey, t.ValueName)),
                _ => false
            };

        internal static bool HasOriginal(string id, TweakBackupRecord rec)
        {
            if (rec == null) return false;
            rec.RegistryEntries ??= new List<RegistryBackupEntry>();
            rec.Services ??= new List<ServiceBackupEntry>();
            for (int i = 0; i < rec.RegistryEntries.Count; i++)
            {
                var entry = rec.RegistryEntries[i];
                if (!RegistryHelper.IsComplete(entry) || !IsExpectedValue(id, entry)) return false;
                // Two originals for the same value would silently make the last one win.
                if (rec.RegistryEntries.FindIndex(0, i, r => r.IsAt(entry.Hive, entry.SubKey, entry.ValueName)) >= 0)
                    return false;
            }
            return id switch
            {
                IdPowerMode => rec.Power != null && Guid.TryParse(rec.Power.ActiveSchemeGuid, out var scheme) &&
                    scheme != Guid.Empty && Guid.TryParse(rec.Power.OverlaySchemeGuid, out _),
                IdMouseAccel => rec.Mouse != null,
                IdMouseSpeed => rec.MouseSpeed is >= MinMouseSpeed and <= MaxMouseSpeed,
                IdAccessibilityPopups => rec.Accessibility is { StickySaved: true, FilterSaved: true, ToggleSaved: true },
                IdVisualEffects => rec.ClientAreaAnimation.HasValue && rec.RegistryEntries.Count == 1,
                IdWsearch => rec.Services.Count == 1 && rec.Services[0] is { ServiceName: "WSearch", StartType: 2 or 3 or 4 },
                IdDeliveryOpt => rec.DeliveryOptMode.HasValue || DeliveryValue(rec) != null,
                IdGameMode => rec.RegistryEntries.Count == 2,
                IdGameDvr or IdTipsAds => rec.RegistryEntries.Count > 0,
                IdAudioDucking or IdWindowedGameOpt or IdHags or IdSvcHostMerge or IdPowerThrottling => rec.RegistryEntries.Count == 1,
                _ => false
            };
        }

        private static RegistryBackupEntry? DeliveryValue(TweakBackupRecord record) =>
            record.RegistryEntries.Find(r => r.IsAt("HKU", DoSettingsUsersKey, "DownloadMode"));

        private static bool MissingDeliveryValues(TweakBackupRecord record) =>
            DeliveryValue(record) == null || !record.RegistryEntries.Exists(r => r.IsAt("HKU", DoSettingsUsersKey, "DownloadMode_ProviderSet"));

        internal static int? DeliveryMode(TweakBackupRecord record) =>
            record.DeliveryOptMode ?? (DeliveryValue(record) is { Existed: true, Kind: "DWord" } value ? value.DwordValue : null);

        public static TweakOperationLog Restore(string id, bool zh, string? backupPath = null, bool restoreAll = false)
        {
            try
            {
                var rec = BackupStore.GetRecord(id, backupPath, restoreAll);
                if (rec == null)
                    return Fail(id, zh ? "找不到原始快照。" : "No snapshot found.");
                bool valid = HasOriginal(id, rec);
                if (id == IdDeliveryOpt && restoreAll && (!valid || MissingDeliveryValues(rec)))
                {
                    int? originalMode = valid ? DeliveryMode(rec) : null;
                    var saved = BackupStore.GetRecord(id, backupPath);
                    if (saved != null && HasOriginal(id, saved) && !MissingDeliveryValues(saved) &&
                        originalMode.HasValue && DeliveryMode(saved) == originalMode &&
                        rec.RegistryEntries.All(old => saved.RegistryEntries.Exists(v =>
                            v.IsAt(old.Hive, old.SubKey, old.ValueName) && RegistryHelper.SameValue(old, v))))
                        rec = saved;
                    else if (!originalMode.HasValue)
                        return Fail(id, zh ? "无法确认原始下载模式，已保留备份。" : "Original download mode unknown. Backups kept.");
                }
                if (!valid)
                    return Fail(id, zh ? "备份不完整，已停止还原并保留备份。" : "Incomplete backup. Restore stopped and backup kept.");

                if (!RestoreValues(id, rec, restoreAll))
                    return Fail(id, zh ? "没有完全还原成功，原始备份已保留，可以再试一次。" : "Not fully restored. The original backup was kept, so you can try again.");
                BackupStore.RemoveRecord(id, backupPath);
                return Ok(id, zh ? "已精确还原至原始状态。" : "Restored to original state.");
            }
            catch (Exception ex)
            {
                return Fail(id, ex.Message);
            }
        }

        private static bool RestoreRegistry(RegistryBackupEntry reg)
        {
            RegistryHelper.Restore(reg);
            return true;
        }

        private static bool RestoreValues(string id, TweakBackupRecord rec, bool restoreAll)
        {
            bool ok = true;
            if (id == IdPowerMode)
            {
                var scheme = Guid.Parse(rec.Power!.ActiveSchemeGuid);
                ok = RestorePowerModes(Guid.Parse(rec.Power.OverlaySchemeGuid), rec.Power.BatteryOverlayGuid) &
                     (NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref scheme) == 0 && GetActivePowerSchemeGuid() == scheme);
            }

            int? expectedMode = id == IdDeliveryOpt ? DeliveryMode(rec) : null;
            if (id == IdDeliveryOpt)
            {
                // Apply the effective mode first, then restore exact registry values.
                if (expectedMode is 0 or 1 or 3) TrySetDeliveryOptModeViaWmi(expectedMode.Value, out _);
            }

            foreach (var reg in rec.RegistryEntries)
            {
                if (!restoreAll && id == IdWindowedGameOpt)
                {
                    var current = CaptureDirectXSettings();
                    RestoreWindowedOption(reg, current);
                    RegistryHelper.Restore(current, WindowedGameOptName);
                    ok &= RegistryHelper.ReadSemicolonSetting(CaptureDirectXSettings().StringValue, WindowedGameOptName) ==
                          RegistryHelper.ReadSemicolonSetting(reg.StringValue, WindowedGameOptName);
                }
                else
                    ok &= RestoreRegistry(reg);
            }

            if (expectedMode.HasValue &&
                (!TryReadDeliveryOptMode(out int actual) || actual != expectedMode.Value))
                ok = false;

            if (id == IdMouseAccel && rec.Mouse != null)
            {
                var mp = new[] { rec.Mouse.Threshold1, rec.Mouse.Threshold2, rec.Mouse.Speed };
                var actualMouse = new int[3];
                ok &= NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSE, 0, mp, SpiSave) &&
                      NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETMOUSE, 0, actualMouse, 0) && mp.SequenceEqual(actualMouse);
            }
            if (id == IdMouseSpeed && rec.MouseSpeed.HasValue)
                ok &= NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETMOUSESPEED, 0, new IntPtr(rec.MouseSpeed.Value), SpiSave) &&
                      NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETMOUSESPEED, 0, out int speed, 0) && speed == rec.MouseSpeed.Value;
            if (id == IdVisualEffects && rec.ClientAreaAnimation.HasValue)
            {
                ok &= SetAnimation(rec.ClientAreaAnimation.Value);
                BroadcastThemeChange();
            }
            if (id == IdAccessibilityPopups && rec.Accessibility != null)
                ok &= RestoreAccessibility(rec.Accessibility, restoreAll);

            if (id == IdWsearch)
                ok &= RestoreService(rec.Services[0]);
            return ok;
        }

        private static RegistryBackupEntry CaptureDirectXSettings()
        {
            var entry = RegistryHelper.Capture(RegistryHive.CurrentUser, UserGpuPrefKey, DirectXGlobalVal);
            if (entry.Existed && entry.Kind != nameof(RegistryValueKind.String))
                throw new InvalidOperationException("Invalid DirectX settings.");
            return entry;
        }

        internal static void RestoreWindowedOption(RegistryBackupEntry original, RegistryBackupEntry current)
        {
            if ((current.Existed && current.StringValue == null) || (original.Existed && original.StringValue == null))
                throw new InvalidOperationException("Invalid DirectX settings.");
            var value = RegistryHelper.ReadSemicolonSetting(original.StringValue, WindowedGameOptName);
            current.StringValue = RegistryHelper.UpsertSemicolonSetting(current.StringValue, WindowedGameOptName, value);
            current.Existed = current.StringValue.Length > 0 || original.StringValue == "";
            current.Kind = nameof(RegistryValueKind.String);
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

        // Kept apart from the power plan, and readable whichever plan is active. No value = Balanced (all zeros).
        private static Guid ReadPowerMode(bool battery)
        {
            var entry = RegistryHelper.Capture(RegistryHive.LocalMachine, PowerSchemesKey,
                battery ? "ActiveOverlayDcPowerScheme" : "ActiveOverlayAcPowerScheme");
            if (!entry.Existed) return Guid.Empty;
            if (Guid.TryParse(entry.StringValue, out var mode)) return mode;
            throw new InvalidOperationException("无法读取电源模式 / Invalid power mode: " + entry.ValueName);
        }

        private static bool RestorePowerModes(Guid pluggedIn, Guid? battery)
        {
            try
            {
                NativeMethods.PowerSetUserConfiguredACPowerMode(ref pluggedIn);
                if (battery is Guid dc) NativeMethods.PowerSetUserConfiguredDCPowerMode(ref dc);
            }
            catch (EntryPointNotFoundException)
            {
                // Windows 10 only sets the mode of the power source in use. If the other one differs too,
                // the check below fails and the backup stays for a second try on that power source.
                bool onBattery = NativeMethods.GetSystemPowerStatus(out var power) && power.ACLineStatus == 0;
                if (!onBattery) TrySetOverlayScheme(pluggedIn);
                else if (battery.HasValue) TrySetOverlayScheme(battery.Value);
            }
            return ReadPowerMode(battery: false) == pluggedIn && (!battery.HasValue || ReadPowerMode(battery: true) == battery);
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
            RegistryHelper.ReadDword(RegistryHive.LocalMachine, WindowsVersionKey, "CurrentBuildNumber") ?? Environment.OSVersion.Version.Build;

        private static int ResolveOsBuild(SystemProfile? profile) => profile?.OsBuild > 0 ? profile.OsBuild : GetCurrentOsBuild();

        private static bool ResolveIsWin11(SystemProfile? profile) => ResolveOsBuild(profile) >= SystemProfile.Windows11Build;

        private static bool IsOlderThan(SystemProfile profile, int minBuild) => profile.OsBuild > 0 && profile.OsBuild < minBuild;

        private static int ClampMouseSpeed(int speed) => Math.Max(MinMouseSpeed, Math.Min(MaxMouseSpeed, speed));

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

        private static Guid? FindUltimatePerformanceSchemeGuid(List<(Guid Id, string Name)>? schemes = null)
        {
            schemes ??= EnumeratePowerSchemes();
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
            return NativeMethods.SystemParametersInfo(keys.Set, v[0], v, SpiSave) &&
                   ReadAccessKeys(keys) is { } actual && actual.Skip(1).SequenceEqual(flagsAndTimes);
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
            if (!a.StickySaved || !a.FilterSaved || !a.ToggleSaved)
                throw new InvalidOperationException("Cannot read all accessibility hotkeys.");
            return new TweakBackupRecord { Accessibility = a };
        }

        private static bool SetAccessibilityHotkeys(bool enable, out int win32Err, uint[]? saved = null)
        {
            win32Err = 0;
            bool ok = true;
            for (int i = 0; i < AccessKeys.Length; i++)
            {
                var keys = AccessKeys[i];
                var v = ReadAccessKeys(keys);
                if (v == null)
                {
                    win32Err = Marshal.GetLastWin32Error();
                    if (saved == null) return false;
                    ok = false;
                    continue;
                }
                // Someone who has the feature itself turned on keeps its hotkey.
                if (saved == null && !enable && (v[1] & NativeMethods.ACCESSKEYS_ON) != 0) continue;
                uint merged = RestorePopupFlags(v[1], saved?[i] ?? (enable ? AccessKeysPopup : 0));
                if (merged == v[1]) continue;
                v[1] = merged;
                if (!WriteAccessKeys(keys, v.Skip(1).ToArray()))
                {
                    win32Err = Marshal.GetLastWin32Error();
                    if (saved == null) return false;
                    ok = false;
                    continue;
                }
            }
            return ok;
        }

        internal static uint RestorePopupFlags(uint current, uint saved) =>
            (current & ~AccessKeysPopup) | (saved & AccessKeysPopup);

        private static bool RestoreAccessibility(AccessibilityBackupEntry a, bool restoreAll)
        {
            if (!restoreAll)
                return SetAccessibilityHotkeys(false, out _, new[] { a.StickyFlags, a.FilterFlags, a.ToggleFlags });
            bool ok = true;
            if (a.StickySaved) ok &= WriteAccessKeys(AccessKeys[0], a.StickyFlags);
            if (a.FilterSaved) ok &= WriteAccessKeys(AccessKeys[1], a.FilterFlags, a.FilterWaitMSec, a.FilterDelayMSec, a.FilterRepeatMSec, a.FilterBounceMSec);
            if (a.ToggleSaved) ok &= WriteAccessKeys(AccessKeys[2], a.ToggleFlags);
            return ok;
        }

        private static ServiceBackupEntry CaptureService(string name, bool strict = true)
        {
            using var sc = new ServiceController(name);
            var status = sc.Status;
            if (status is not (ServiceControllerStatus.Running or ServiceControllerStatus.Stopped))
                throw new InvalidOperationException($"无法备份当前服务状态 / Cannot back up {name}: {status}");
            return new ServiceBackupEntry
            {
                ServiceName = name,
                WasRunning = status == ServiceControllerStatus.Running,
                StartType = (int)sc.StartType,
                DelayedAutoStart = (strict
                    ? RegistryHelper.ReadDwordStrict(() => RegistryHelper.Capture(RegistryHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{name}", "DelayedAutostart"))
                    : RegistryHelper.ReadDword(RegistryHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\{name}", "DelayedAutostart")) == 1
            };
        }

        private static int SetServiceStartType(string name, string scMode, bool running)
        {
            int rc = RunHidden("sc.exe", $"config \"{name}\" start= {scMode}", out _);
            if (rc != 0) return rc;
            using var sc = new ServiceController(name);
            if (running && sc.Status == ServiceControllerStatus.Stopped) sc.Start();
            if (!running && sc.Status == ServiceControllerStatus.Running) sc.Stop();
            sc.WaitForStatus(running ? ServiceControllerStatus.Running : ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            return 0;
        }

        private static bool RestoreService(ServiceBackupEntry svc)
        {
            if (svc.ServiceName != "WSearch")
                throw new InvalidOperationException("Unexpected service in backup: " + svc.ServiceName);
            string mode = svc.StartType switch
            {
                2 => svc.DelayedAutoStart == true ? "delayed-auto" : "auto", 3 => "demand", 4 => "disabled",
                _ => throw new InvalidOperationException("Invalid service start type.")
            };
            bool running = svc.WasRunning ?? mode != "disabled";
            // A service can be disabled while still running. Start it before disabling future starts.
            if (running && mode == "disabled" && SetServiceStartType(svc.ServiceName, "demand", true) != 0) return false;
            if (SetServiceStartType(svc.ServiceName, mode, running) != 0) return false;
            var actual = CaptureService(svc.ServiceName);
            return actual.StartType == svc.StartType && actual.WasRunning == running &&
                (svc.StartType != 2 || actual.DelayedAutoStart == (svc.DelayedAutoStart ?? false));
        }

        internal static int RunHidden(string file, string args, out string stdout)
        {
            stdout = string.Empty;
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, file),
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            if (p == null) return -1;
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(15000))
            {
                try { p.Kill(); }
                catch (Exception ex) { stdout = "Kill failed: " + ex.Message; }
                return -1;
            }
            if (!output.Wait(1000)) return -1;
            stdout = output.Result;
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
