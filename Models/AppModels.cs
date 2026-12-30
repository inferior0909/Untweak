using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Untweak.Tweaks.Gpu;

namespace Untweak.Models
{
    public enum CheckSeverity
    {
        Ok,
        Warn,
        Danger,
        Neutral
    }

    public enum GpuVendor
    {
        Unknown,
        Nvidia,
        Amd,
        Intel
    }

    public enum TweakScope
    {
        Windows,
        Nvidia,
        Amd
    }

    public enum TweakControlKind
    {
        Toggle,
        Select,
        Slider,
        FpsCap
    }

    public sealed class SelectOption
    {
        public string Value { get; }
        public string LabelKey { get; }
        public string? LiteralLabel { get; }

        public SelectOption(string value, string labelKey, string? literalLabel = null)
        {
            Value = value;
            LabelKey = labelKey;
            LiteralLabel = literalLabel;
        }
    }

    public sealed class CheckItem
    {
        public string Id { get; set; } = string.Empty;
        public string TitleKey { get; set; } = string.Empty;
        public string ValueText { get; set; } = string.Empty;
        public CheckSeverity Severity { get; set; }
        public string? ActionLabelKey { get; set; }
        public string? HelpKey { get; set; }
    }

    public sealed class DisplayInfo
    {
        public bool IsPrimary { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Width { get; set; }
        public int Height { get; set; }
        public int CurrentHz { get; set; }
        public int MaxHz { get; set; }
        public string AdapterId { get; set; } = string.Empty;
        public bool? VrrSupported { get; set; }
        internal string DeviceName { get; set; } = string.Empty;
    }

    public sealed class SystemProfile
    {
        public bool IsDesktop { get; set; } = true;
        public bool IsFreshInstall { get; set; }

        public const int Windows11Build = 22000;
        public bool IsWindows11 => OsBuild >= Windows11Build;
        public int OsBuild { get; set; }
        public string OsCaption { get; set; } = string.Empty;

        public string CpuShortName { get; set; } = string.Empty;
        public bool IsAmdDualCcdX3D { get; set; }
        public bool IsIntelHybrid { get; set; }

        public int PrimaryCurrentHz { get; set; }
        public int PrimaryMaxHz { get; set; }
        public int PrimaryWidth { get; set; }
        public int PrimaryHeight { get; set; }

        public int TotalRamGb { get; set; }
        public int RamModulesCount { get; set; }
        public int RamSpeedMhz { get; set; }

        public bool SystemDriveKnown { get; set; }
        public double SystemDriveFreeGb { get; set; }
        public bool SystemDriveLowSpace { get; set; }
        public bool PagefileKnown { get; set; }
        public bool PagefileDisabled { get; set; }

        public bool? TrimEnabled { get; set; }
        public bool RebarEnabled { get; set; }
        public bool RebarCheckSupported { get; set; }
        public bool VrrWindowsEnabled { get; set; }
        public int HagsMode { get; set; } = -1;

        public string ActivePowerPlanName { get; set; } = string.Empty;
        public Guid ActivePowerPlanGuid { get; set; }
        public bool MouseAccelEnabled { get; set; }

        public bool IsEthernetActive { get; set; }
        public bool IsWifiActive { get; set; }
        public long LinkSpeedMbps { get; set; }
        public bool IsSlowWired => IsEthernetActive && LinkSpeedMbps > 0 && LinkSpeedMbps <= 100;
        public bool IsWifiOnly => IsWifiActive && !IsEthernetActive;

        public bool SecureBootEnabled { get; set; }
        public bool HvciEnabled { get; set; }

        public List<DisplayInfo> Displays { get; set; } = new List<DisplayInfo>();
        public bool HasSeveralDisplays => Displays.Count > 1;
        internal DisplayInfo? GsyncSecondary => GpuVendor == GpuVendor.Nvidia && HasSeveralDisplays && Displays[0].VrrSupported == false
            ? Displays.Find(d => d.VrrSupported == true) : null;
        public bool GsyncOnlyOnSecondary => GsyncSecondary != null;
        public bool GpuIsIntegrated { get; set; }
        public string IntegratedGpuName { get; set; } = string.Empty;
        internal bool PrimaryOnIntegrated { get; set; }
        public GpuVendor GpuVendor { get; set; } = GpuVendor.Unknown;
        public string GpuShortName { get; set; } = string.Empty;
        public string GpuDeviceId { get; set; } = string.Empty;
        public bool GsyncConfigured { get; set; }
        public bool GsyncSupported { get; set; }
        public bool GsyncEnabled => GsyncSupported && GsyncConfigured;
        public int FreeSyncSupportedCount { get; set; }
        public int FreeSyncEnabledCount { get; set; }
        public bool FreeSyncEnabled => FreeSyncEnabledCount > 0;
        public bool FreeSyncSupported => FreeSyncSupportedCount > 0;
        public bool NvapiAvailable { get; set; }
        public bool AdlxAvailable { get; set; }
        public string AdlxProblem { get; set; } = string.Empty;

        public List<CheckItem> Checks { get; set; } = new List<CheckItem>();
    }

    public sealed class TweakDescriptor
    {
        public string Id { get; set; } = string.Empty;
        public TweakScope Scope =>
            GpuTweaks.IsNvidiaId(Id) ? TweakScope.Nvidia
            : GpuTweaks.IsAmdId(Id) ? TweakScope.Amd
            : TweakScope.Windows;
        public string GroupKey { get; set; } = string.Empty;
        public string TitleKey { get; set; } = string.Empty;
        public string HelpKey { get; set; } = string.Empty;
        public TweakControlKind ControlKind { get; set; } = TweakControlKind.Toggle;
        public List<SelectOption> Options { get; set; } = new List<SelectOption>();

        public string MixedDetail { get; set; } = string.Empty;
        public string CurrentValue { get; set; } = string.Empty;
        public string SelectedValue { get; set; } = string.Empty;
        public string RecommendedValue { get; set; } = string.Empty;
        public string DefaultValue { get; set; } = string.Empty;
        public string? DefaultDisplayKey { get; set; }

        public bool RequiresReboot { get; set; }
        public bool CanTurnOff { get; set; } = true;
        public bool IsLocked { get; set; }
        public string? LockReasonKey { get; set; }
        public bool HasBackup { get; set; }

        public bool IsDirty =>
            !IsLocked && SelectedValue != "mixed" && !string.Equals(SelectedValue, CurrentValue, StringComparison.OrdinalIgnoreCase);

        public bool DiffersFromRecommended =>
            !IsLocked && !string.IsNullOrEmpty(RecommendedValue) &&
            !string.Equals(SelectedValue, RecommendedValue, StringComparison.OrdinalIgnoreCase);

        public static TweakDescriptor Create(string id, TweakControlKind kind, string groupKey, string titleKey, string helpKey,
            string recommended, string defaultValue, params SelectOption[] options) =>
            new TweakDescriptor
            {
                Id = id,
                ControlKind = kind,
                GroupKey = groupKey,
                TitleKey = titleKey,
                HelpKey = helpKey,
                RecommendedValue = recommended,
                DefaultValue = defaultValue,
                Options = new List<SelectOption>(options)
            };
    }

    [DataContract]
    public sealed class RegistryBackupEntry
    {
        [DataMember] public string Hive { get; set; } = string.Empty;
        [DataMember] public string SubKey { get; set; } = string.Empty;
        [DataMember] public string ValueName { get; set; } = string.Empty;
        [DataMember(IsRequired = true)] public bool Existed { get; set; }
        [DataMember] public string Kind { get; set; } = string.Empty;
        [DataMember] public string? StringValue { get; set; }
        [DataMember] public int? DwordValue { get; set; }
        [DataMember] public long? QwordValue { get; set; }
        [DataMember] public byte[]? BinaryValue { get; set; }
        [DataMember] public string[]? MultiStringValue { get; set; }

        internal bool IsAt(string hive, string subKey, string valueName) => Hive == hive &&
            string.Equals(SubKey, subKey, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(ValueName, valueName, StringComparison.OrdinalIgnoreCase);
    }

    [DataContract]
    public sealed class AccessibilityBackupEntry
    {
        [DataMember(IsRequired = true)] public uint StickyFlags { get; set; }
        [DataMember(IsRequired = true)] public bool StickySaved { get; set; }
        [DataMember(IsRequired = true)] public uint FilterFlags { get; set; }
        [DataMember(IsRequired = true)] public uint FilterWaitMSec { get; set; }
        [DataMember(IsRequired = true)] public uint FilterDelayMSec { get; set; }
        [DataMember(IsRequired = true)] public uint FilterRepeatMSec { get; set; }
        [DataMember(IsRequired = true)] public uint FilterBounceMSec { get; set; }
        [DataMember(IsRequired = true)] public bool FilterSaved { get; set; }
        [DataMember(IsRequired = true)] public uint ToggleFlags { get; set; }
        [DataMember(IsRequired = true)] public bool ToggleSaved { get; set; }
    }

    [DataContract]
    public sealed class MouseBackupEntry
    {
        [DataMember(IsRequired = true)] public int Threshold1 { get; set; }
        [DataMember(IsRequired = true)] public int Threshold2 { get; set; }
        [DataMember(IsRequired = true)] public int Speed { get; set; }
    }

    [DataContract]
    public sealed class PowerBackupEntry
    {
        [DataMember] public string ActiveSchemeGuid { get; set; } = string.Empty;
        [DataMember] public string OverlaySchemeGuid { get; set; } = string.Empty; // Plugged in
        [DataMember(EmitDefaultValue = false)] public Guid? BatteryOverlayGuid { get; set; }
    }

    [DataContract]
    public sealed class ServiceBackupEntry
    {
        [DataMember] public string ServiceName { get; set; } = string.Empty;
        [DataMember] public int StartType { get; set; }
        [DataMember] public bool? DelayedAutoStart { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool? WasRunning { get; set; }
    }

    [DataContract]
    public sealed class NvDrsBackupEntry
    {
        [DataMember(IsRequired = true)] public uint SettingId { get; set; }
        [DataMember(IsRequired = true)] public bool Found { get; set; }
        [DataMember(IsRequired = true)] public bool WasPredefined { get; set; }
        [DataMember(IsRequired = true)] public uint U32Value { get; set; }
    }

    [DataContract]
    public sealed class AmdAdlxGroupBackup
    {
        [DataMember(IsRequired = true)] public int GpuUniqueId { get; set; }
        [DataMember(IsRequired = true)] public bool AntiLagSupported { get; set; }
        [DataMember(IsRequired = true)] public bool AntiLagEnabled { get; set; }
        [DataMember(IsRequired = true)] public bool ChillSupported { get; set; }
        [DataMember(IsRequired = true)] public bool ChillEnabled { get; set; }
        [DataMember(IsRequired = true)] public int ChillMinFps { get; set; }
        [DataMember(IsRequired = true)] public int ChillMaxFps { get; set; }
        [DataMember(IsRequired = true)] public bool BoostSupported { get; set; }
        [DataMember(IsRequired = true)] public bool BoostEnabled { get; set; }
        [DataMember(IsRequired = true)] public int BoostResolution { get; set; }
        [DataMember(IsRequired = true)] public bool EnhancedSyncSupported { get; set; }
        [DataMember(IsRequired = true)] public bool EnhancedSyncEnabled { get; set; }
        [DataMember(IsRequired = true)] public bool VsyncSupported { get; set; }
        [DataMember(IsRequired = true)] public int VsyncMode { get; set; }
        [DataMember(IsRequired = true)] public bool FrtcSupported { get; set; }
        [DataMember(IsRequired = true)] public bool FrtcEnabled { get; set; }
        [DataMember(IsRequired = true)] public int FrtcFps { get; set; }
        [DataMember(IsRequired = true)] public bool MlaaSupported { get; set; }
        [DataMember(IsRequired = true)] public bool MlaaEnabled { get; set; }
        [DataMember(IsRequired = true)] public bool RsrSupported { get; set; }
        [DataMember(IsRequired = true)] public bool RsrEnabled { get; set; }
        [DataMember(IsRequired = true)] public bool AfmfSupported { get; set; }
        [DataMember(IsRequired = true)] public bool AfmfEnabled { get; set; }
        [DataMember(IsRequired = true)] public bool TessSupported { get; set; }
        [DataMember(IsRequired = true)] public int TessMode { get; set; }
        [DataMember(IsRequired = true)] public bool AfSupported { get; set; }
        [DataMember(IsRequired = true)] public bool AfEnabled { get; set; }
        [DataMember(IsRequired = true)] public int AfLevel { get; set; }
    }

    [DataContract]
    public sealed class AmdDisplayBackup
    {
        [DataMember(IsRequired = true)] public ulong DisplayUniqueId { get; set; }
        [DataMember(IsRequired = true)] public bool FreeSyncSupported { get; set; }
        [DataMember(IsRequired = true)] public bool FreeSyncEnabled { get; set; }
        [DataMember(IsRequired = true)] public bool GpuScalingSupported { get; set; }
        [DataMember(IsRequired = true)] public bool GpuScalingEnabled { get; set; }
        [DataMember(IsRequired = true)] public bool ScalingModeSupported { get; set; }
        [DataMember(IsRequired = true)] public int ScalingMode { get; set; }
    }

    [DataContract]
    public sealed class TweakBackupRecord
    {
        [DataMember] public string TweakId { get; set; } = string.Empty;
        [DataMember] public string SavedAtUtc { get; set; } = string.Empty;
        [DataMember] public List<RegistryBackupEntry> RegistryEntries { get; set; } = new List<RegistryBackupEntry>();
        [DataMember] public AccessibilityBackupEntry? Accessibility { get; set; }
        [DataMember] public MouseBackupEntry? Mouse { get; set; }
        [DataMember] public int? MouseSpeed { get; set; }
        [DataMember] public bool? ClientAreaAnimation { get; set; }
        [DataMember] public int? DeliveryOptMode { get; set; }
        [DataMember] public PowerBackupEntry? Power { get; set; }
        [DataMember] public List<ServiceBackupEntry> Services { get; set; } = new List<ServiceBackupEntry>();
        [DataMember] public List<NvDrsBackupEntry> NvSettings { get; set; } = new List<NvDrsBackupEntry>();
        [DataMember(EmitDefaultValue = false)] public bool AntiLagLeavesBoost { get; set; }
        [DataMember] public List<AmdAdlxGroupBackup> AmdGroups { get; set; } = new List<AmdAdlxGroupBackup>();
        [DataMember] public List<AmdDisplayBackup>? AmdDisplays { get; set; }
    }

    [DataContract]
    public sealed class BackupSnapshot
    {
        // Older files omit InitialRecords. An explicit null still indicates a damaged file.
        [OnDeserializing]
        private void BeforeRead(StreamingContext context) =>
            InitialRecords = new Dictionary<string, TweakBackupRecord>(StringComparer.OrdinalIgnoreCase);

        // Restore All keeps this baseline even after individual changes have been undone.
        [DataMember] public Dictionary<string, TweakBackupRecord> InitialRecords { get; set; } =
            new Dictionary<string, TweakBackupRecord>(StringComparer.OrdinalIgnoreCase);
        [DataMember] public Dictionary<string, TweakBackupRecord> Records { get; set; } =
            new Dictionary<string, TweakBackupRecord>(StringComparer.OrdinalIgnoreCase);
    }

    [DataContract]
    public sealed class TweakOperationLog
    {
        [DataMember] public string TweakId { get; set; } = string.Empty;
        [DataMember] public bool Success { get; set; }
        [DataMember] public string Message { get; set; } = string.Empty;

        public static TweakOperationLog Ok(string id, string msg) => new TweakOperationLog { TweakId = id, Success = true, Message = msg };
        public static TweakOperationLog Fail(string id, string msg) => new TweakOperationLog { TweakId = id, Success = false, Message = msg };
    }

    [DataContract]
    public sealed class WorkerRequest
    {
        [DataMember] public string RequestId { get; set; } = Guid.NewGuid().ToString("N");
        [DataMember] public string Action { get; set; } = string.Empty; // apply | restore | restore_all | create_restore_point | enable_trim
        [DataMember] public List<string> TweakIds { get; set; } = new List<string>();
        [DataMember] public Dictionary<string, string> TweakValues { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        [DataMember] public string Language { get; set; } = "zh-CN";
        [DataMember] public string BackupFilePath { get; set; } = string.Empty;
    }

    [DataContract]
    public sealed class WorkerResponse
    {
        [DataMember] public string RequestId { get; set; } = string.Empty;
        [DataMember] public bool Success { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool CancelAll { get; set; }
        [DataMember] public List<TweakOperationLog> Logs { get; set; } = new List<TweakOperationLog>();
    }

    [DataContract]
    public sealed class VerifyRunMetrics
    {
        [DataMember(EmitDefaultValue = false)] public string? ProcessName { get; set; }
        [DataMember(EmitDefaultValue = false)] public int? DisplayWidth { get; set; }
        [DataMember(EmitDefaultValue = false)] public int? DisplayHeight { get; set; }
        [DataMember(EmitDefaultValue = false)] public int? DisplayHz { get; set; }
        [DataMember] public double AvgFps { get; set; }
        [DataMember] public double OnePercentLowFps { get; set; }
        [DataMember] public double P99FrameTimeMs { get; set; }
        [DataMember] public double? DisplayLatencyMs { get; set; }
        [DataMember] public double? GpuFrameTimeMs { get; set; }
        [DataMember] public double? CpuFrameTimeMs { get; set; }
        [DataMember] public int FrameCount { get; set; }
    }

    [DataContract]
    public sealed class VerifyStoreState
    {
        [DataMember] public VerifyRunMetrics? Before { get; set; }
        [DataMember] public VerifyRunMetrics? After { get; set; }
        [DataMember(EmitDefaultValue = false)] public bool AfterOutdated { get; set; }
        [DataMember] public string? PendingRebootBootUtc { get; set; }
        [DataMember(EmitDefaultValue = false)] public int? PendingRebootBootId { get; set; }

        public bool HasResults => Before != null && After != null;
    }

    public sealed class RestoreAllPreview
    {
        public List<string> ToolChangedIds { get; } = new List<string>();
        public List<string> ExternalChangedIds { get; } = new List<string>();
        public List<TweakOperationLog> ReadErrors { get; } = new List<TweakOperationLog>();
        public int TotalCount => ToolChangedIds.Count + ExternalChangedIds.Count;
    }

    public enum VerifyVerdict
    {
        Better,
        Worse,
        Mixed,
        NoChange,
        ProcessMismatch,
        InsufficientData
    }

    public sealed class VerifyMetricDiff
    {
        public double Before { get; set; }
        public double After { get; set; }
        public double DeltaPercentExact { get; set; }
        public int DeltaPercentRounded { get; set; }
        public bool IsNoChange { get; set; }
        public bool IsNeutral { get; set; }
        public bool IsWorse { get; set; }
        public bool HigherIsBetter { get; set; }
        public bool Available { get; set; } = true;
    }

    public sealed class VerifyComparison
    {
        public bool ProcessMismatch { get; set; }
        public string? BeforeProcess { get; set; }
        public string? AfterProcess { get; set; }
        public bool DisplayMismatch { get; set; }
        public string? BeforeDisplaySummary { get; set; }
        public string? AfterDisplaySummary { get; set; }
        public VerifyMetricDiff AvgFps { get; set; } = new VerifyMetricDiff();
        public VerifyMetricDiff OnePercentLow { get; set; } = new VerifyMetricDiff();
        public VerifyMetricDiff P99FrameTime { get; set; } = new VerifyMetricDiff();
        public VerifyMetricDiff DisplayLatency { get; set; } = new VerifyMetricDiff();
        public VerifyMetricDiff GpuFrameTime { get; set; } = new VerifyMetricDiff();
        public VerifyMetricDiff CpuFrameTime { get; set; } = new VerifyMetricDiff();
        public VerifyVerdict OverallVerdict { get; set; }
    }
}
