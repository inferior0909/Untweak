using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Untweak.Backup;
using Untweak.Models;
using static Untweak.Models.TweakOperationLog;

namespace Untweak.Tweaks.Gpu
{
    public static class GpuTweaks
    {
        public const string IdNvLowLatency = "nv.low_latency";
        public const string IdNvPowerMode = "nv.power_mode";
        public const string IdNvShaderCache = "nv.shader_cache";
        public const string IdNvGsync = "nv.gsync";
        public const string IdNvVsync = "nv.vsync";
        public const string IdNvMaxFps = "nv.max_fps";
        public const string IdNvPreferredRefresh = "nv.preferred_refresh";
        public const string IdNvScaling = "nv.scaling";
        public const string IdNvScalingDevice = "nv.scaling_device";
        public const string IdNvAnisotropic = "nv.anisotropic";
        public const string IdNvTextureQuality = "nv.texture_quality";
        public const string IdNvFxaa = "nv.fxaa";
        public const string IdNvThreadedOpt = "nv.threaded_opt";
        public const string IdNvVulkanPresent = "nv.vulkan_present";

        public const string IdAmdAntiLag = "amd.anti_lag";
        public const string IdAmdCleanup = "amd.cleanup";
        public const string IdAmdFreeSync = "amd.freesync";
        public const string IdAmdVsync = "amd.vsync";
        public const string IdAmdFrtc = "amd.frtc";
        public const string IdAmdEnhancedSync = "amd.enhanced_sync";
        public const string IdAmdScaling = "amd.scaling";
        public const string IdAmdAnisotropic = "amd.anisotropic";
        public const string IdAmdMlaa = "amd.mlaa";
        public const string IdAmdTessellation = "amd.tessellation";

        public static bool IsGpuTweakId(string id) => IsNvidiaId(id) || IsAmdId(id);
        internal static bool IsNvidiaId(string id) => id.StartsWith("nv.", StringComparison.OrdinalIgnoreCase);
        internal static bool IsAmdId(string id) => id.StartsWith("amd.", StringComparison.OrdinalIgnoreCase);
        // The other AMD items belong to the graphics card, not to a display.
        private static bool IsAmdDisplayId(string id) => id is IdAmdFreeSync or IdAmdScaling;
        // Switching these changes the recommended values of other items.
        internal static bool IsVrrSwitch(string id) => id is IdNvGsync or IdAmdFreeSync;

        public const int MinFpsCap = 30;
        public const int MaxFpsCap = 1000;

        private static bool IsAnisotropicLevel(long level) => level is 2 or 4 or 8 or 16;

        // Used on the id as well as the name, because the name is translated on a Chinese Windows
        internal static bool IsIntelGraphicsApp(string nameOrId) =>
            Regex.IsMatch(nameOrId, @"Intel(®|\(R\))?\s?(Graphics(?! Performance)|Arc)");

        /// <summary>Something the shell can open, or null. Intel documents no install folder, so this searches the Start menu's apps, which takes about 0.3 s.</summary>
        public static string? FindIntelGraphicsApp()
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                foreach (dynamic app in shell.NameSpace("shell:AppsFolder").Items())
                    if (IsIntelGraphicsApp((string)app.Name) || IsIntelGraphicsApp((string)app.Path))
                        return @"shell:AppsFolder\" + (string)app.Path;
            }
            catch { }
            return null;
        }

        public static string? FindNvidiaAppExePath()
        {
            try
            {
                string path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "NVIDIA Corporation", "NVIDIA App", "CEF", "NVIDIA App.exe");
                return File.Exists(path) ? path : null;
            }
            catch
            {
                return null;
            }
        }

        internal static string Cap(int hz) => hz is >= MinFpsCap + 3 and <= MaxFpsCap + 3
            ? (hz - 3).ToString() : string.Empty;

        private static string ComputeAutoCap(SystemProfile profile) =>
            Cap((profile.GsyncSecondary ?? profile.Displays.FirstOrDefault())?.MaxHz ?? profile.PrimaryMaxHz);

        internal static SelectOption[] FpsCapOptions(SystemProfile profile) =>
            new[] { new SelectOption("0", "OptOffShort") }
                .Concat(new[] { ComputeAutoCap(profile) }.Concat(profile.Displays.Select(d => Cap(d.MaxHz)))
                    .Where(v => v.Length != 0).Distinct().Take(4).Select(v => new SelectOption(v, string.Empty)))
                .ToArray();

        public static List<TweakDescriptor> BuildDescriptors(SystemProfile profile)
        {
            var list = new List<TweakDescriptor>();
            TweakDescriptor Item(string id) => list.Find(t => t.Id == id)!;

            if (profile.GpuVendor == GpuVendor.Nvidia && profile.NvapiAvailable)
            {
                list.Add(TweakDescriptor.Create(IdNvLowLatency, TweakControlKind.Select, "GroupGpuCore", "TwNvLlmTitle", "TwNvLlmHelp",
                    "on", "off",
                    new SelectOption("off", "OptOffShort"),
                    new SelectOption("on", "OptOn"),
                    new SelectOption("ultra", "OptUltra")));

                list.Add(TweakDescriptor.Create(IdNvPowerMode, TweakControlKind.Select, "GroupGpuCore", "TwNvPowerTitle", "TwNvPowerHelp",
                    profile.IsDesktop ? "max" : "normal", "normal",
                    new SelectOption("normal", "OptNvPowerNormal"),
                    new SelectOption("max", "OptNvPowerMax"),
                    new SelectOption("adaptive", "OptNvPowerAdaptive")));

                var cacheItem = TweakDescriptor.Create(IdNvShaderCache, TweakControlKind.Select, "GroupGpuCore", "TwNvCacheTitle", "TwNvCacheHelp",
                    profile.SystemDriveFreeGb >= 50.0 ? "unlimited" : "default", "default",
                    new SelectOption("default", "OptNvCacheDefault"),
                    new SelectOption("10g", "OptNvCache10g"),
                    new SelectOption("100g", "OptNvCache100g"),
                    new SelectOption("unlimited", "OptNvCacheUnlimited"));
                cacheItem.DefaultDisplayKey = "OptNvCacheDefaultApprox";
                list.Add(cacheItem);

                if (profile.GsyncSupported)
                {
                    list.Add(TweakDescriptor.Create(IdNvGsync, TweakControlKind.Select, "GroupGpuSync", "TwNvGsyncTitle", "TwNvGsyncHelp",
                        "fullscreen", "",
                        new SelectOption("off", "OptOffShort"),
                        new SelectOption("fullscreen", "OptGsyncFullscreen"),
                        new SelectOption("windowed", "OptGsyncWindowed")));
                }

                list.Add(TweakDescriptor.Create(IdNvVsync, TweakControlKind.Select, "GroupGpuSync", "TwNvVsyncTitle", "TwNvVsyncHelp",
                    string.Empty, "app",
                    new SelectOption("app", "OptNvVsyncApp"),
                    new SelectOption("off", "OptOffShort"),
                    new SelectOption("on", "OptOn"),
                    new SelectOption("fast", "OptNvVsyncFast"),
                    new SelectOption("adaptive", "OptNvVsyncAdaptive"),
                    new SelectOption("adaptive_half", "OptNvVsyncAdaptiveHalf")));

                list.Add(TweakDescriptor.Create(IdNvMaxFps, TweakControlKind.FpsCap, "GroupGpuSync", "TwNvMaxFpsTitle", "TwNvMaxFpsHelp",
                    string.Empty, "0", FpsCapOptions(profile)));

                list.Add(TweakDescriptor.Create(IdNvPreferredRefresh, TweakControlKind.Select, "GroupGpuSync", "TwNvPrefHzTitle", "TwNvPrefHzHelp",
                    "highest", "app",
                    new SelectOption("app", "OptAppControlled"),
                    new SelectOption("highest", "OptNvHzHighest")));

                list.Add(TweakDescriptor.Create(IdNvScaling, TweakControlKind.Select, "GroupGpuQuality", "TwNvScalingTitle", "TwNvScalingHelp",
                    "", "",
                    new SelectOption("aspect", "OptNvScalingAspect"),
                    new SelectOption("none", "OptNvScalingNone"),
                    new SelectOption("fullscreen", "OptNvScalingFull"),
                    new SelectOption("integer", "OptNvScalingInteger")));

                list.Add(TweakDescriptor.Create(IdNvScalingDevice, TweakControlKind.Select, "GroupGpuQuality",
                    "TwNvScalingDeviceTitle", "TwNvScalingDeviceHelp",
                    "gpu", "",
                    new SelectOption("gpu", "OptNvScalingDevGpu"),
                    new SelectOption("display", "OptNvScalingDevDisplay")));
                foreach (string id in new[] { IdNvScaling, IdNvScalingDevice })
                {
                    Item(id).IsLocked = true;
                    Item(id).LockReasonKey = "LockReasonNvScalingDriver";
                }

                list.Add(TweakDescriptor.Create(IdNvAnisotropic, TweakControlKind.Select, "GroupGpuQuality", "TwNvAnisoTitle", "TwNvAnisoHelp",
                    "app", "app",
                    new SelectOption("app", "OptAppControlled"),
                    new SelectOption("off", "OptOffShort"),
                    new SelectOption("2", "", "2x"),
                    new SelectOption("4", "", "4x"),
                    new SelectOption("8", "", "8x"),
                    new SelectOption("16", "", "16x")));

                list.Add(TweakDescriptor.Create(IdNvTextureQuality, TweakControlKind.Select, "GroupGpuQuality", "TwNvTexTitle", "TwNvTexHelp",
                    "quality", "quality",
                    new SelectOption("hq", "OptNvTexHq"),
                    new SelectOption("quality", "OptNvTexQuality"),
                    new SelectOption("perf", "OptNvTexPerf"),
                    new SelectOption("hperf", "OptNvTexHperf")));

                list.Add(TweakDescriptor.Create(IdNvFxaa, TweakControlKind.Toggle, "GroupGpuQuality", "TwNvFxaaTitle", "TwNvFxaaHelp",
                    "false", "false"));

                list.Add(TweakDescriptor.Create(IdNvThreadedOpt, TweakControlKind.Select, "GroupGpuCompat", "TwNvThreadTitle", "TwNvThreadHelp",
                    "auto", "auto",
                    new SelectOption("auto", "OptAuto"),
                    new SelectOption("on", "OptOn"),
                    new SelectOption("off", "OptOffShort")));

                list.Add(TweakDescriptor.Create(IdNvVulkanPresent, TweakControlKind.Select, "GroupGpuCompat", "TwNvVkTitle", "TwNvVkHelp",
                    "auto", "auto",
                    new SelectOption("auto", "OptAuto"),
                    new SelectOption("native", "OptNvVkNative"),
                    new SelectOption("dxgi", "OptNvVkDxgi")));

                using var drs = NvidiaDrs.Open();
                if (drs == null) list.Clear();
                else
                {
                    foreach (var item in list)
                        item.CurrentValue = item.SelectedValue = ReadNvidiaValue(drs, item.Id);

                    if (Item(IdNvPowerMode).CurrentValue != "adaptive")
                        Item(IdNvPowerMode).Options.RemoveAll(o => o.Value == "adaptive");

                    // Sizes the page does not offer are only listed while one of them is in use.
                    var shaderCache = Item(IdNvShaderCache);
                    SelectOption? extraCacheOpt = shaderCache.CurrentValue switch
                    {
                        "disabled" => new SelectOption("disabled", "OptNvCacheDisabled"),
                        "128m" => new SelectOption("128m", "", "128 MB"),
                        "256m" => new SelectOption("256m", "", "256 MB"),
                        "512m" => new SelectOption("512m", "", "512 MB"),
                        "1g" => new SelectOption("1g", "", "1 GB"),
                        "5g" => new SelectOption("5g", "", "5 GB"),
                        _ => null
                    };
                    if (extraCacheOpt != null)
                        shaderCache.Options.Insert(extraCacheOpt.Value == "disabled" ? 0 : 1, extraCacheOpt);

                    // Safe in-memory probes: this session is disposed without calling Save().
                    bool cplSupported = drs.ProbeSettingWritableInMemory(NvidiaDrs.SET_ULL_CPL_STATE);
                    bool ullSupported = drs.ProbeSettingWritableInMemory(NvidiaDrs.SET_ULL_ENABLED);
                    var llItem = Item(IdNvLowLatency);
                    if (!cplSupported)
                    {
                        llItem.IsLocked = true;
                        llItem.LockReasonKey = "LockReasonNvLlmDriver";
                        llItem.CurrentValue = llItem.SelectedValue = string.Empty;
                    }
                    else if (!ullSupported && llItem.CurrentValue != "ultra")
                    {
                        llItem.Options.RemoveAll(o => o.Value == "ultra");
                    }

                    if (list.Exists(t => t.Id == IdNvGsync) &&
                        (!drs.ProbeSettingWritableInMemory(NvidiaDrs.SET_VRR_MODE) ||
                         !drs.ProbeSettingWritableInMemory(NvidiaDrs.SET_GSYNC_GLOBAL_FEATURE) ||
                         !drs.ProbeSettingWritableInMemory(NvidiaDrs.SET_GSYNC_APP_MODE)))
                    {
                        list.RemoveAll(t => t.Id == IdNvGsync);
                    }

                    if (!drs.ProbeSettingWritableInMemory(NvidiaDrs.SET_AF_MODE) ||
                        !drs.ProbeSettingWritableInMemory(NvidiaDrs.SET_AF_LEVEL))
                    {
                        list.RemoveAll(t => t.Id == IdNvAnisotropic);
                    }

                    if (!drs.ProbeSettingWritableInMemory(NvidiaDrs.SET_FXAA))
                    {
                        list.RemoveAll(t => t.Id == IdNvFxaa);
                    }
                }
            }
            else if (profile.GpuVendor == GpuVendor.Amd && profile.AdlxAvailable)
            {
                using var adlx = AmdAdlx.Open();
                if (adlx != null)
                    return BuildAmdDescriptors(profile, adlx.CaptureAllDisplayBackups(), adlx.CaptureAllGpuGroups());
            }

            UpdateDynamicRecommendations(list, profile);
            return list;
        }

        internal static List<TweakDescriptor> BuildAmdDescriptors(SystemProfile profile,
            List<AmdDisplayBackup> displays, List<AmdAdlxGroupBackup> gpus)
        {
            var list = new List<TweakDescriptor>();
            if (displays.Count == 0 && gpus.Count == 0) return list;

            list.Add(TweakDescriptor.Create(IdAmdAntiLag, TweakControlKind.Toggle, "GroupGpuCore", "TwAmdAntiLagTitle", "TwAmdAntiLagHelp",
                "", "false"));
            list.Add(TweakDescriptor.Create(IdAmdCleanup, TweakControlKind.Toggle, "GroupGpuCore", "TwAmdCleanupTitle", "TwAmdCleanupHelp",
                "true", ""));

            list.Add(TweakDescriptor.Create(IdAmdFreeSync, TweakControlKind.Toggle, "GroupGpuSync", "TwAmdFreeSyncTitle", "TwAmdFreeSyncHelp",
                "true", ""));

            list.Add(TweakDescriptor.Create(IdAmdVsync, TweakControlKind.Select, "GroupGpuSync", "TwAmdVsyncTitle", "TwAmdVsyncHelp",
                string.Empty, "1",
                new SelectOption("0", "OptAmdVsyncAlwaysOff"),
                new SelectOption("1", "OptAmdVsyncOffUnless"),
                new SelectOption("2", "OptAmdVsyncOnUnless"),
                new SelectOption("3", "OptAmdVsyncAlwaysOn")));

            list.Add(TweakDescriptor.Create(IdAmdFrtc, TweakControlKind.FpsCap, "GroupGpuSync", "TwAmdFrtcTitle", "TwAmdFrtcHelp",
                string.Empty, "0", FpsCapOptions(profile)));

            list.Add(TweakDescriptor.Create(IdAmdEnhancedSync, TweakControlKind.Toggle, "GroupGpuSync", "TwAmdEnhancedSyncTitle", "TwAmdEnhancedSyncHelp",
                "false", "false"));

            list.Add(TweakDescriptor.Create(IdAmdScaling, TweakControlKind.Select, "GroupGpuQuality", "TwAmdScalingTitle", "TwAmdScalingHelp",
                "", "",
                new SelectOption("0", "OptAmdScalingAspect"),
                new SelectOption("1", "OptAmdScalingFull"),
                new SelectOption("2", "OptAmdScalingCenter")));

            list.Add(TweakDescriptor.Create(IdAmdAnisotropic, TweakControlKind.Select, "GroupGpuQuality", "TwAmdAnisoTitle", "TwAmdAnisoHelp",
                "app", "app",
                new SelectOption("app", "OptUseApp"),
                new SelectOption("2", "", "2x"),
                new SelectOption("4", "", "4x"),
                new SelectOption("8", "", "8x"),
                new SelectOption("16", "", "16x")));

            list.Add(TweakDescriptor.Create(IdAmdMlaa, TweakControlKind.Toggle, "GroupGpuQuality", "TwAmdMlaaTitle", "TwAmdMlaaHelp",
                "false", "false"));

            list.Add(TweakDescriptor.Create(IdAmdTessellation, TweakControlKind.Select, "GroupGpuQuality", "TwAmdTessTitle", "TwAmdTessHelp",
                "0", "0",
                new SelectOption("0", "OptAmdTessOptimized"),
                new SelectOption("1", "OptUseApp"),
                new SelectOption("2", "OptAmdTessOverride")));

            void SetOrLock(string id, string? value)
            {
                var item = list.Find(t => t.Id == id)!;
                if (value != null) item.CurrentValue = item.SelectedValue = value.ToLowerInvariant();
                else
                {
                    item.IsLocked = true;
                    item.RecommendedValue = string.Empty;
                    item.LockReasonKey = id == IdAmdFreeSync ? "LockReasonNoFreeSyncDisplay" : "LockReasonAmdUnsupported";
                }
            }

            var (supported, enabled) = AmdAdlx.FreeSyncCounts(displays);
            SetOrLock(IdAmdFreeSync, supported == 0 ? null : enabled == 0 ? "false" : enabled == supported ? "true" : "mixed");
            if (enabled > 0 && enabled < supported)
                list.Find(t => t.Id == IdAmdFreeSync)!.MixedDetail = $"{enabled}/{supported}";
            var scaling = displays.Where(d => d.ScalingModeSupported).Select(d => d.ScalingMode).Distinct().ToList();
            SetOrLock(IdAmdScaling, scaling.Count == 0 ? null : scaling.Count == 1 ? scaling[0].ToString() : "mixed");

            var cleanup = gpus.FindAll(g => g.BoostSupported || g.RsrSupported || g.AfmfSupported);
            var frtc = gpus.Find(g => g.FrtcSupported);
            var af = gpus.Find(g => g.AfSupported);
            SetOrLock(IdAmdAntiLag, gpus.Find(g => g.AntiLagSupported)?.AntiLagEnabled.ToString());
            SetOrLock(IdAmdCleanup, cleanup.Count == 0 ? null : cleanup.TrueForAll(g => !g.BoostEnabled && !g.RsrEnabled && !g.AfmfEnabled).ToString());
            SetOrLock(IdAmdVsync, gpus.Find(g => g.VsyncSupported)?.VsyncMode.ToString());
            SetOrLock(IdAmdFrtc, frtc?.FrtcEnabled == false ? "0" : frtc?.FrtcFps.ToString());
            SetOrLock(IdAmdEnhancedSync, gpus.Find(g => g.EnhancedSyncSupported)?.EnhancedSyncEnabled.ToString());
            SetOrLock(IdAmdAnisotropic, af == null ? null
                : af.AfEnabled && IsAnisotropicLevel(af.AfLevel) ? af.AfLevel.ToString() : "app");
            SetOrLock(IdAmdMlaa, gpus.Find(g => g.MlaaSupported)?.MlaaEnabled.ToString());
            SetOrLock(IdAmdTessellation, gpus.Find(g => g.TessSupported)?.TessMode.ToString());

            UpdateDynamicRecommendations(list, profile);
            return list;
        }

        public static void UpdateDynamicRecommendations(List<TweakDescriptor> gpuTweaks, SystemProfile profile)
        {
            string autoCap = ComputeAutoCap(profile);
            TweakDescriptor? Find(string id) => gpuTweaks.Find(t => t.Id == id);
            void Recommend(string id, string value) { if (Find(id) is { IsLocked: false } item) item.RecommendedValue = value; }

            bool nvVrrOn = Find(IdNvGsync) is { } gsync ? gsync.SelectedValue is "fullscreen" or "windowed" : profile.GsyncEnabled;
            Recommend(IdNvVsync, nvVrrOn ? "on" : "app");
            Recommend(IdNvMaxFps, nvVrrOn ? autoCap : "0");

            bool amdVrrOn = Find(IdAmdFreeSync) is { } freeSync ? freeSync.SelectedValue is "true" or "mixed" : profile.FreeSyncEnabled;
            Recommend(IdAmdVsync, amdVrrOn ? "3" : "1");
            Recommend(IdAmdFrtc, amdVrrOn ? autoCap : "0");
        }

        // Settings kept in a single driver value. The first option is the default: values and options not listed count as it.
        private static readonly Dictionary<string, (uint Setting, (string Option, uint Value)[] Options)> NvSimpleSettings =
            new Dictionary<string, (uint, (string, uint)[])>
            {
                [IdNvPowerMode] = (NvidiaDrs.SET_POWER_MGMT_MODE, new[]
                    { ("normal", NvidiaDrs.VAL_POWER_OPTIMAL), ("max", NvidiaDrs.VAL_POWER_MAX_PERF), ("adaptive", NvidiaDrs.VAL_POWER_ADAPTIVE) }),
                [IdNvPreferredRefresh] = (NvidiaDrs.SET_REFRESH_RATE_OVERRIDE, new[]
                    { ("app", NvidiaDrs.VAL_REFRESH_RATE_APP), ("highest", NvidiaDrs.VAL_REFRESH_RATE_HIGHEST) }),
                [IdNvTextureQuality] = (NvidiaDrs.SET_TEXTURE_QUALITY, new[]
                    { ("quality", NvidiaDrs.VAL_TEX_QUALITY_QUALITY), ("hq", NvidiaDrs.VAL_TEX_QUALITY_HIGH_QUALITY), ("perf", NvidiaDrs.VAL_TEX_QUALITY_PERF), ("hperf", NvidiaDrs.VAL_TEX_QUALITY_HIGH_PERF) }),
                [IdNvFxaa] = (NvidiaDrs.SET_FXAA, new[] { ("false", 0u), ("true", 1u) }),
                [IdNvVulkanPresent] = (NvidiaDrs.SET_VULKAN_PRESENT, new[]
                    { ("auto", NvidiaDrs.VAL_VK_PRESENT_AUTO), ("native", NvidiaDrs.VAL_VK_PRESENT_NATIVE), ("dxgi", NvidiaDrs.VAL_VK_PRESENT_DXGI) })
            };

        private static readonly (string Option, uint Value)[] ShaderCacheSizes =
        {
            ("disabled", NvidiaDrs.VAL_SHADER_CACHE_DISABLED),
            ("128m", NvidiaDrs.VAL_SHADER_CACHE_128MB),
            ("256m", NvidiaDrs.VAL_SHADER_CACHE_256MB),
            ("512m", NvidiaDrs.VAL_SHADER_CACHE_512MB),
            ("1g", NvidiaDrs.VAL_SHADER_CACHE_1GB),
            ("5g", NvidiaDrs.VAL_SHADER_CACHE_5GB),
            ("10g", NvidiaDrs.VAL_SHADER_CACHE_10GB),
            ("100g", NvidiaDrs.VAL_SHADER_CACHE_100GB),
            ("unlimited", NvidiaDrs.VAL_SHADER_CACHE_UNLIMITED)
        };

        // "app" is last: it is what every other combination counts as.
        private static readonly (string Option, uint Mode, uint Tear)[] VsyncModes =
        {
            ("off", NvidiaDrs.VAL_VSYNC_FORCE_OFF, NvidiaDrs.VAL_VSYNC_TEAR_STANDARD),
            ("adaptive", NvidiaDrs.VAL_VSYNC_FORCE_ON, NvidiaDrs.VAL_VSYNC_TEAR_ADAPTIVE),
            ("adaptive_half", NvidiaDrs.VAL_VSYNC_FLIPINTERVAL2, NvidiaDrs.VAL_VSYNC_TEAR_ADAPTIVE),
            ("on", NvidiaDrs.VAL_VSYNC_FORCE_ON, NvidiaDrs.VAL_VSYNC_TEAR_STANDARD),
            ("fast", NvidiaDrs.VAL_VSYNC_FAST, NvidiaDrs.VAL_VSYNC_TEAR_STANDARD),
            ("app", NvidiaDrs.VAL_VSYNC_PASSIVE, NvidiaDrs.VAL_VSYNC_TEAR_STANDARD)
        };

        internal static string ReadNvidiaValue(NvidiaDrs drs, string id)
        {
            if (NvSimpleSettings.TryGetValue(id, out var simple))
            {
                int known = drs.TryReadDword(simple.Setting, out var raw, out _) ? Array.FindIndex(simple.Options, o => o.Value == raw) : 0;
                return simple.Options[Math.Max(0, known)].Option;
            }

            switch (id)
            {
                case IdNvLowLatency:
                    if (drs.TryReadDword(NvidiaDrs.SET_ULL_ENABLED, out var ullOn, out _) && ullOn != 0)
                        return "ultra";
                    if (drs.TryReadDword(NvidiaDrs.SET_ULL_CPL_STATE, out var ll, out _))
                        return ll == 2 ? "ultra" : (ll == 1 ? "on" : "off");
                    if (drs.TryReadDword(NvidiaDrs.SET_PRERENDER_LIMIT, out var pr, out _))
                        return pr == 1 ? "on" : "off";
                    return "off";
                case IdNvShaderCache:
                    if (drs.TryReadDword(NvidiaDrs.SET_SHADER_CACHE_ENABLE, out var scEn, out var scEnDef) && !scEnDef && scEn == 0)
                        return "disabled";
                    if (!drs.TryReadDword(NvidiaDrs.SET_SHADER_CACHE_MAX_SIZE, out var sc, out var isDef) || isDef)
                        return "default";
                    return Array.Find(ShaderCacheSizes, s => s.Value == sc).Option ?? "default";
                case IdNvGsync:
                    // A value that cannot be read counts as 0
                    drs.TryReadDword(NvidiaDrs.SET_VRR_MODE, out var vrrMode, out _);
                    drs.TryReadDword(NvidiaDrs.SET_GSYNC_GLOBAL_FEATURE, out var gsyncFeat, out _);
                    drs.TryReadDword(NvidiaDrs.SET_GSYNC_APP_MODE, out var appMode, out _);
                    if (vrrMode == 2 || appMode == 2) return "windowed";
                    return vrrMode > 0 || gsyncFeat > 0 || appMode > 0 ? "fullscreen" : "off";
                case IdNvVsync:
                {
                    bool isAdaptive = drs.TryReadDword(NvidiaDrs.SET_VSYNC_TEAR_CONTROL, out var tear, out _) &&
                        tear == NvidiaDrs.VAL_VSYNC_TEAR_ADAPTIVE;
                    if (!drs.TryReadDword(NvidiaDrs.SET_VSYNC_MODE, out var vs, out _)) return "app";
                    return Array.Find(VsyncModes, m => m.Mode == vs && (isAdaptive || m.Tear == NvidiaDrs.VAL_VSYNC_TEAR_STANDARD)).Option ?? "app";
                }
                case IdNvMaxFps:
                    if (drs.TryReadDword(NvidiaDrs.SET_MAX_FRAME_RATE, out var cap, out _) && cap > 0)
                        return cap.ToString();
                    return "0";
                case IdNvAnisotropic:
                    if (drs.TryReadDword(NvidiaDrs.SET_AF_MODE, out var afMode, out _) && afMode == 1 &&
                        drs.TryReadDword(NvidiaDrs.SET_AF_LEVEL, out var afLevel, out _))
                    {
                        if (afLevel <= 1) return "off";
                        if (IsAnisotropicLevel(afLevel))
                            return afLevel.ToString();
                    }
                    return "app";
                case IdNvThreadedOpt:
                    if (drs.TryReadDword(NvidiaDrs.SET_THREADED_OPT, out var th, out var thDef) && !thDef)
                    {
                        if (th == NvidiaDrs.VAL_THREADED_OPT_ENABLE) return "on";
                        if (th == NvidiaDrs.VAL_THREADED_OPT_DISABLE) return "off";
                    }
                    return "auto";
                default:
                    return string.Empty;
            }
        }

        public static TweakOperationLog Apply(string id, string targetValue, bool zh, string? backupPath = null)
        {
            if (string.Equals(targetValue, "mixed", StringComparison.OrdinalIgnoreCase))
                return Fail(id, "Mixed values cannot be applied.");
            if (IsNvidiaId(id))
                return ApplyNvidia(id, targetValue, zh, backupPath);
            if (IsAmdId(id))
                return ApplyAmd(id, targetValue, zh, backupPath);
            return Fail(id, "Unknown GPU tweak: " + id);
        }

        public static TweakOperationLog Restore(string id, bool zh, string? backupPath = null, bool restoreAll = false)
        {
            var rec = BackupStore.GetRecord(id, backupPath, restoreAll);
            if (rec == null)
                return Fail(id, zh ? "找不到原始快照。" : "No snapshot found.");

            if (IsNvidiaId(id))
            {
                if (!HasOriginal(id, rec))
                    return Fail(id, zh ? "NVIDIA 备份不完整或与设置不符。" : "Incomplete or mismatched NVIDIA backup.");
                using var drs = NvidiaDrs.Open();
                if (drs == null)
                    return Fail(id, "Failed to open nvapi64.dll.");
                int rc = rec.NvSettings.ConvertAll(drs.RestoreSetting).Find(r => r != NvidiaDrs.NVAPI_OK);
                if (rc == NvidiaDrs.NVAPI_OK) rc = drs.Save();
                if (rc != NvidiaDrs.NVAPI_OK)
                    return Fail(id, zh ? $"还原 NVIDIA 设置失败（错误码 {rc}），原始备份已保留。" : $"NVIDIA restore failed (code {rc}); the original backup was kept.");
                BackupStore.RemoveRecord(id, backupPath);
                return Ok(id, zh ? "已还原 NVIDIA 设置。" : "NVIDIA setting restored.");
            }

            if (IsAmdId(id))
            {
                using var adlx = AmdAdlx.Open();
                if (adlx == null)
                    return Fail(id, "Failed to open amdadlx64.dll.");

                bool ok = IsAmdDisplayId(id)
                    ? adlx.RestoreDisplays(rec.AmdDisplays ?? new List<AmdDisplayBackup>(), id)
                    : adlx.RestoreGroups(rec.AmdGroups, id);
                if (!ok)
                    return Fail(id, "ADLX restore failed.");
                BackupStore.RemoveRecord(id, backupPath);
                return Ok(id, zh ? "已还原 AMD 设置。" : "AMD setting restored.");
            }

            return Fail(id, "Unknown GPU tweak: " + id);
        }

        internal static TweakBackupRecord Capture(string id, NvidiaDrs? drs, AmdAdlx? adlx)
        {
            if (IsAmdId(id))
            {
                if (adlx == null) throw new InvalidOperationException("AMD driver unavailable.");
                if (IsAmdDisplayId(id))
                {
                    var displays = adlx.CaptureAllDisplayBackups();
                    if (!displays.Exists(d => AmdAdlx.HasSetting(d, id)))
                        throw new InvalidOperationException("Cannot read AMD display settings.");
                    return new TweakBackupRecord { AmdDisplays = displays };
                }
                var groups = adlx.CaptureAllGpuGroups();
                if (!groups.Exists(g => AmdAdlx.HasSetting(g, id))) throw new InvalidOperationException("Cannot read AMD graphics settings.");
                return new TweakBackupRecord { AmdGroups = groups };
            }

            if (drs == null) throw new InvalidOperationException("NVIDIA driver unavailable.");
            var backupIds = NvidiaSettingIds(id);
            if (backupIds.Length == 0)
                throw new ArgumentException("Unknown NVIDIA tweak: " + id);
            var rec = new TweakBackupRecord();
            foreach (var sid in backupIds)
                rec.NvSettings.Add(drs.CaptureSetting(sid));
            return rec;
        }

        private static uint[] NvidiaSettingIds(string id) =>
            id switch
            {
                IdNvLowLatency => new[] { NvidiaDrs.SET_PRERENDER_LIMIT, NvidiaDrs.SET_ULL_CPL_STATE, NvidiaDrs.SET_ULL_ENABLED },
                IdNvShaderCache => new[] { NvidiaDrs.SET_SHADER_CACHE_ENABLE, NvidiaDrs.SET_SHADER_CACHE_MAX_SIZE },
                IdNvGsync => new[] { NvidiaDrs.SET_VRR_MODE, NvidiaDrs.SET_GSYNC_GLOBAL_FEATURE, NvidiaDrs.SET_GSYNC_APP_MODE },
                IdNvVsync => new[] { NvidiaDrs.SET_VSYNC_MODE, NvidiaDrs.SET_VSYNC_TEAR_CONTROL },
                IdNvMaxFps => new[] { NvidiaDrs.SET_MAX_FRAME_RATE },
                IdNvAnisotropic => new[] { NvidiaDrs.SET_AF_MODE, NvidiaDrs.SET_AF_LEVEL },
                IdNvThreadedOpt => new[] { NvidiaDrs.SET_THREADED_OPT },
                _ => NvSimpleSettings.TryGetValue(id, out var s) ? new[] { s.Setting } : Array.Empty<uint>()
            };

        // Each AMD snapshot contains every setting. Compare only the fields this item restores.
        internal static IEnumerable<object> AmdValues(string id, TweakBackupRecord record)
        {
            if (IsAmdDisplayId(id))
            {
                if (record.AmdDisplays == null) yield break;
                foreach (var d in record.AmdDisplays.Where(d => AmdAdlx.HasSetting(d, id)).OrderBy(d => d.DisplayUniqueId))
                {
                    if (id == IdAmdFreeSync)
                        yield return (d.DisplayUniqueId, d.FreeSyncEnabled);
                    else
                        yield return (d.DisplayUniqueId, d.ScalingMode, d.GpuScalingSupported, d.GpuScalingEnabled);
                }
                yield break;
            }

            foreach (var g in record.AmdGroups.Where(g => AmdAdlx.HasSetting(g, id)).OrderBy(g => g.GpuUniqueId))
            {
                yield return g.GpuUniqueId;
                yield return id switch
                {
                    IdAmdAntiLag => (g.AntiLagEnabled, g.ChillEnabled, g.ChillMinFps, g.ChillMaxFps, g.BoostEnabled, g.BoostResolution),
                    IdAmdCleanup => (g.BoostEnabled, g.BoostResolution, g.RsrEnabled, g.AfmfEnabled),
                    IdAmdVsync => (g.VsyncMode, g.EnhancedSyncEnabled),
                    IdAmdFrtc => (g.FrtcEnabled, g.FrtcFps),
                    IdAmdEnhancedSync => g.EnhancedSyncEnabled,
                    IdAmdAnisotropic => (g.AfEnabled, g.AfLevel),
                    IdAmdMlaa => g.MlaaEnabled,
                    IdAmdTessellation => g.TessMode,
                    _ => throw new ArgumentException("Unknown AMD tweak: " + id)
                };
            }
        }

        internal static bool AddMissingDevices(TweakBackupRecord saved, TweakBackupRecord current)
        {
            string id = current.TweakId;
            bool changed = false;
            if (IsAmdDisplayId(id))
            {
                saved.AmdDisplays ??= new List<AmdDisplayBackup>();
                foreach (var d in current.AmdDisplays!.FindAll(d => AmdAdlx.HasSetting(d, id)))
                {
                    if (saved.AmdDisplays.Exists(s => s.DisplayUniqueId == d.DisplayUniqueId && AmdAdlx.HasSetting(s, id))) continue;
                    saved.AmdDisplays.RemoveAll(s => s.DisplayUniqueId == d.DisplayUniqueId);
                    saved.AmdDisplays.Add(d);
                    changed = true;
                }
            }
            else
            {
                foreach (var g in current.AmdGroups)
                {
                    if (!AmdAdlx.HasSetting(g, id) || saved.AmdGroups.Exists(s => s.GpuUniqueId == g.GpuUniqueId && AmdAdlx.HasSetting(s, id))) continue;
                    saved.AmdGroups.RemoveAll(s => s.GpuUniqueId == g.GpuUniqueId);
                    saved.AmdGroups.Add(g);
                    changed = true;
                }
            }
            return changed;
        }

        internal static bool HasOriginal(string id, TweakBackupRecord rec)
        {
            if (IsAmdId(id))
                return IsAmdDisplayId(id)
                    ? rec.AmdDisplays?.Exists(d => AmdAdlx.HasSetting(d, id)) == true
                    : rec.AmdGroups?.Exists(g => AmdAdlx.HasSetting(g, id)) == true;

            var ids = NvidiaSettingIds(id);
            return ids.Length > 0 && rec.NvSettings?.Count == ids.Length &&
                Array.TrueForAll(ids, sid => rec.NvSettings.Exists(s => s != null && s.SettingId == sid));
        }

        private static TweakOperationLog ApplyNvidia(string id, string targetValue, bool zh, string? backupPath)
        {
            using var drs = NvidiaDrs.Open();
            if (drs == null)
                return Fail(id, "Failed to initialize nvapi64.dll.");
            BackupStore.EnsureSaved(id, () => Capture(id, drs, null), backupPath);

            int rc = NvidiaDrs.NVAPI_OK;
            switch (id)
            {
                case IdNvLowLatency:
                {
                    uint cplVal, preVal, ullVal;
                    if (targetValue == "off") { preVal = 0; cplVal = 0; ullVal = 0; }
                    else if (targetValue == "on") { preVal = 1; cplVal = 1; ullVal = 0; }
                    else if (targetValue == "ultra") { preVal = 1; cplVal = 2; ullVal = 1; }
                    else return Fail(id, "Invalid low latency mode: " + targetValue);

                    int cplRc = drs.SetDword(NvidiaDrs.SET_ULL_CPL_STATE, cplVal);
                    if (cplRc != NvidiaDrs.NVAPI_OK)
                    {
                        rc = cplRc;
                        break;
                    }

                    rc = drs.SetDword(NvidiaDrs.SET_PRERENDER_LIMIT, preVal);
                    if (rc == NvidiaDrs.NVAPI_OK)
                    {
                        int ullRc = drs.SetDword(NvidiaDrs.SET_ULL_ENABLED, ullVal);
                        if (targetValue == "ultra" || ullRc != NvidiaDrs.NVAPI_SETTING_NOT_FOUND)
                            rc = ullRc;
                    }
                    break;
                }
                case IdNvShaderCache:
                    if (targetValue == "disabled")
                    {
                        rc = drs.SetDword(NvidiaDrs.SET_SHADER_CACHE_ENABLE, 0u);
                        if (rc == NvidiaDrs.NVAPI_OK)
                            rc = drs.SetDword(NvidiaDrs.SET_SHADER_CACHE_MAX_SIZE, NvidiaDrs.VAL_SHADER_CACHE_DISABLED);
                    }
                    else if (targetValue == "default")
                    {
                        rc = drs.DeleteOrRestoreDefault(NvidiaDrs.SET_SHADER_CACHE_ENABLE);
                        if (rc == NvidiaDrs.NVAPI_OK) rc = drs.DeleteOrRestoreDefault(NvidiaDrs.SET_SHADER_CACHE_MAX_SIZE);
                    }
                    else
                    {
                        rc = drs.DeleteOrRestoreDefault(NvidiaDrs.SET_SHADER_CACHE_ENABLE);
                        if (rc != NvidiaDrs.NVAPI_OK) break;
                        int size = Array.FindIndex(ShaderCacheSizes, s => s.Option == targetValue);
                        if (size < 0) return Fail(id, "Invalid shader cache size: " + targetValue);
                        rc = drs.SetDword(NvidiaDrs.SET_SHADER_CACHE_MAX_SIZE, ShaderCacheSizes[size].Value);
                    }
                    break;
                case IdNvGsync:
                    uint vrrVal, globalVal, appVal;
                    if (targetValue == "off") { vrrVal = 0; globalVal = 0; appVal = 0; }
                    else if (targetValue == "fullscreen") { vrrVal = 1; globalVal = 1; appVal = 1; }
                    else if (targetValue == "windowed") { vrrVal = 2; globalVal = 1; appVal = 2; }
                    else
                    {
                        return Fail(id, "Invalid G-SYNC mode: " + targetValue);
                    }
                    rc = drs.SetDword(NvidiaDrs.SET_VRR_MODE, vrrVal);
                    if (rc == NvidiaDrs.NVAPI_OK) rc = drs.SetDword(NvidiaDrs.SET_GSYNC_GLOBAL_FEATURE, globalVal);
                    if (rc == NvidiaDrs.NVAPI_OK) rc = drs.SetDword(NvidiaDrs.SET_GSYNC_APP_MODE, appVal);
                    break;
                case IdNvVsync:
                {
                    int known = Array.FindIndex(VsyncModes, m => m.Option == targetValue);
                    var vsync = VsyncModes[known >= 0 ? known : VsyncModes.Length - 1];
                    rc = drs.SetDword(NvidiaDrs.SET_VSYNC_MODE, vsync.Mode);
                    if (rc == NvidiaDrs.NVAPI_OK)
                        rc = drs.SetDword(NvidiaDrs.SET_VSYNC_TEAR_CONTROL, vsync.Tear);
                    break;
                }
                case IdNvMaxFps:
                    rc = drs.SetDword(NvidiaDrs.SET_MAX_FRAME_RATE, uint.Parse(targetValue)); // 0 = no cap
                    break;
                case IdNvAnisotropic:
                    if (targetValue == "app")
                    {
                        rc = drs.SetDword(NvidiaDrs.SET_AF_MODE, 0);
                        if (rc == NvidiaDrs.NVAPI_OK) rc = drs.DeleteOrRestoreDefault(NvidiaDrs.SET_AF_LEVEL);
                    }
                    else if (targetValue == "off")
                    {
                        rc = drs.SetDword(NvidiaDrs.SET_AF_MODE, 1);
                        if (rc == NvidiaDrs.NVAPI_OK)
                            rc = drs.SetDword(NvidiaDrs.SET_AF_LEVEL, 1);
                    }
                    else if (uint.TryParse(targetValue, out uint afLevel) && IsAnisotropicLevel(afLevel))
                    {
                        rc = drs.SetDword(NvidiaDrs.SET_AF_MODE, 1);
                        if (rc == NvidiaDrs.NVAPI_OK)
                            rc = drs.SetDword(NvidiaDrs.SET_AF_LEVEL, afLevel);
                    }
                    else
                    {
                        return Fail(id, "Invalid anisotropic filtering level: " + targetValue);
                    }
                    break;
                case IdNvThreadedOpt:
                    if (targetValue == "auto") rc = drs.DeleteOrRestoreDefault(NvidiaDrs.SET_THREADED_OPT);
                    else rc = drs.SetDword(NvidiaDrs.SET_THREADED_OPT, targetValue == "on" ? NvidiaDrs.VAL_THREADED_OPT_ENABLE : NvidiaDrs.VAL_THREADED_OPT_DISABLE);
                    break;
                default:
                    var simple = NvSimpleSettings[id];
                    rc = drs.SetDword(simple.Setting, simple.Options[Math.Max(0, Array.FindIndex(simple.Options, o => string.Equals(o.Option, targetValue, StringComparison.OrdinalIgnoreCase)))].Value);
                    break;
            }

            if (rc != NvidiaDrs.NVAPI_OK)
                return Fail(id, $"NvAPI_DRS_SetSetting failed ({rc}).");

            int saveRc = drs.Save();
            if (saveRc != NvidiaDrs.NVAPI_OK)
                return Fail(id, $"NvAPI_DRS_SaveSettings failed ({saveRc}).");

            using (var verifyDrs = NvidiaDrs.Open())
            {
                if (verifyDrs == null) return Fail(id, zh ? "无法重新读取 NVIDIA 设置。" : "Cannot verify NVIDIA settings.");
                string readBack = ReadNvidiaValue(verifyDrs, id);
                if (!string.Equals(readBack, targetValue, StringComparison.OrdinalIgnoreCase))
                    return Fail(id, zh
                        ? "NVIDIA 驱动保存后校验未生效，请在 NVIDIA App 或 NVIDIA 控制面板中确认。"
                        : "NVIDIA setting did not persist after save; check NVIDIA App or NVIDIA Control Panel.");
            }

            return Ok(id, zh ? "已保存到 NVIDIA 驱动配置。" : "Saved to NVIDIA driver settings.");
        }

        private static TweakOperationLog ApplyAmd(string id, string targetValue, bool zh, string? backupPath)
        {
            if (id == IdAmdCleanup && !string.Equals(targetValue, "true", StringComparison.OrdinalIgnoreCase))
            {
                // "Off" puts back what was on before, so it needs the original backup.
                return BackupStore.GetRecord(id, backupPath) != null
                    ? Restore(id, zh, backupPath)
                    : Fail(id, zh ? "没有原始备份，不知道之前开了哪些功能，请在 AMD Software 中手动开启。" : "No original backup to go back to; turn the features on in AMD Software.");
            }

            using var adlx = AmdAdlx.Open();
            if (adlx == null)
                return Fail(id, "Failed to initialize amdadlx64.dll.");

            BackupStore.EnsureSaved(id, () => Capture(id, null, adlx), backupPath);
            bool on = string.Equals(targetValue, "true", StringComparison.OrdinalIgnoreCase);
            bool isNumber = int.TryParse(targetValue, out int number) && number >= 0;
            bool ok = id switch
            {
                IdAmdFreeSync => adlx.ApplyFreeSync(on),
                IdAmdScaling => isNumber && number <= 2 && adlx.ApplyScalingMode(number),
                IdAmdAntiLag => adlx.ApplyAntiLag(on),
                IdAmdCleanup => adlx.ApplyCleanup(),
                IdAmdVsync => isNumber && adlx.ApplyVsyncMode(number),
                IdAmdFrtc => isNumber && adlx.ApplyFrtc(number > 0, number),
                IdAmdEnhancedSync => adlx.ApplyEnhancedSync(on),
                IdAmdAnisotropic => targetValue == "app" ? adlx.ApplyAnisotropic(false, 0) : IsAnisotropicLevel(number) && adlx.ApplyAnisotropic(true, number),
                IdAmdMlaa => adlx.ApplyMlaa(on),
                IdAmdTessellation => isNumber && adlx.ApplyTessellationMode(number),
                _ => false
            };

            return ok
                ? Ok(id, zh ? "已应用 AMD 驱动设置。" : "AMD setting applied.")
                : Fail(id, zh ? "AMD 设置应用失败。" : "AMD apply failed.");
        }
    }
}
