using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Untweak.Models;
using Untweak.SystemCheck;

namespace Untweak.Tweaks.Gpu
{
    /// <summary>
    /// Pure 64-bit C ABI vtable wrapper over driver-provided amdadlx64.dll (AMD ADLX SDK).
    /// Zero C++ bridge DLLs; strictly releases every interface pointer before ADLXTerminate().
    /// Exact vtable slots verified directly from GPUOpen-LibrariesAndSDKs/ADLX headers.
    /// </summary>
    public sealed class AmdAdlx : IDisposable
    {
        private static bool IsOk(int rc) => rc is 0 or 1 or 2;
        internal static bool IsUnsupported(int rc) => rc is 6 or 12; // ADLX_UNKNOWN_INTERFACE or ADLX_NOT_SUPPORTED

        [StructLayout(LayoutKind.Sequential)]
        private struct AdlxIntRange { public int MinValue, MaxValue, Step; }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetRangeDel(IntPtr obj, out AdlxIntRange range);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitDel(ulong version, out IntPtr ppSystem);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Init2Del(ulong version, out IntPtr ppSystem, out IntPtr ppAdlMapping);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int TermDel();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int QueryFullVerDel(out ulong version);

        // Common IADLXInterface slots: 0=Acquire, 1=Release, 2=QueryInterface
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ReleaseDel(IntPtr pThis);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int QueryIfaceDel(IntPtr pThis, [MarshalAs(UnmanagedType.LPWStr)] string iid, out IntPtr ppIface);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetOutPtrDel(IntPtr pThis, out IntPtr ppOut);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetGpuOutPtrDel(IntPtr pThis, IntPtr pGpu, out IntPtr ppOut);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetBoolDel(IntPtr pThis, out byte val);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetBoolDel(IntPtr pThis, byte val);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetIntDel(IntPtr pThis, out int val);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetIntDel(IntPtr pThis, int val);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetUIntPtrDel(IntPtr pThis, out UIntPtr val);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint ListSizeDel(IntPtr pThis);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ListAtDel(IntPtr pThis, uint index, out IntPtr ppItem);

        // At_GPUList and At_DisplayList. The general At in slot 7 answers ADLX_UNKNOWN_INTERFACE (6) on a real card.
        private const int ListAt = 11;

        private IntPtr _lib;
        private IntPtr _system;
        private TermDel? _terminate;
        private bool _initialized;

        private static T GetVtbl<T>(IntPtr obj, int slot) where T : class
        {
            IntPtr vtbl = Marshal.ReadIntPtr(obj);
            IntPtr fn = Marshal.ReadIntPtr(vtbl, slot * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer<T>(fn);
        }

        private static void SafeRelease(ref IntPtr obj)
        {
            if (obj == IntPtr.Zero) return;
            try { GetVtbl<ReleaseDel>(obj, 1)(obj); } catch { }
            obj = IntPtr.Zero;
        }

        internal const string DllMissing = "amdadlx64.dll not found";

        /// <summary>What went wrong since the last <see cref="Open"/>, or empty. Error codes are ADLX_RESULT values.</summary>
        internal static string OpenProblem { get; private set; } = string.Empty;
        internal string LastProblem { get; private set; } = string.Empty;

        private void Note(string problem) => LastProblem = LastProblem.Length == 0 ? problem : LastProblem + "; " + problem;

        private bool Check(int rc, string call)
        {
            if (IsOk(rc)) return true;
            Note($"{call}={rc}");
            return false;
        }

        private bool Failed(int rc, IntPtr result, string call)
        {
            if (IsOk(rc) && result != IntPtr.Zero) return false;
            Note($"{call}={rc}");
            return true;
        }

        public static AmdAdlx? Open()
        {
            OpenProblem = string.Empty;
            try
            {
                IntPtr lib = NativeMethods.LoadLibrary("amdadlx64.dll");
                if (lib == IntPtr.Zero)
                {
                    OpenProblem = DllMissing;
                    return null;
                }

                IntPtr pVer = NativeMethods.GetProcAddress(lib, "ADLXQueryFullVersion");
                IntPtr pInit = NativeMethods.GetProcAddress(lib, "ADLXInitialize");
                IntPtr pInit2 = NativeMethods.GetProcAddress(lib, "ADLXInitialize2");
                IntPtr pTerm = NativeMethods.GetProcAddress(lib, "ADLXTerminate");
                if (pVer == IntPtr.Zero || (pInit == IntPtr.Zero && pInit2 == IntPtr.Zero) || pTerm == IntPtr.Zero)
                {
                    OpenProblem = "amdadlx64.dll has no ADLX functions";
                    NativeMethods.FreeLibrary(lib);
                    return null;
                }

                var queryVer = Marshal.GetDelegateForFunctionPointer<QueryFullVerDel>(pVer);
                var term = Marshal.GetDelegateForFunctionPointer<TermDel>(pTerm);

                int verRc = queryVer(out ulong ver);
                if (!IsOk(verRc))
                {
                    OpenProblem = $"ADLXQueryFullVersion={verRc}";
                    NativeMethods.FreeLibrary(lib);
                    return null;
                }

                var adlx = new AmdAdlx { _lib = lib, _terminate = term };
                // Same order as AMD's own ADLXHelper; drivers from before ADLX 2 only have the first version.
                if ((pInit2 == IntPtr.Zero || adlx.Failed(Marshal.GetDelegateForFunctionPointer<Init2Del>(pInit2)(ver, out adlx._system, out _), adlx._system, "ADLXInitialize2")) &&
                    (pInit == IntPtr.Zero || adlx.Failed(Marshal.GetDelegateForFunctionPointer<InitDel>(pInit)(ver, out adlx._system), adlx._system, "ADLXInitialize")))
                {
                    OpenProblem = adlx.LastProblem;
                    adlx.Dispose();
                    return null;
                }
                adlx.LastProblem = string.Empty;
                adlx._initialized = true;
                return adlx;
            }
            catch (Exception ex)
            {
                OpenProblem = ex.Message;
                return null;
            }
        }

        internal static (int Supported, int Enabled) FreeSyncCounts(List<AmdDisplayBackup> displays)
        {
            int supported = 0, enabled = 0;
            foreach (var d in displays)
            {
                if (!d.FreeSyncSupported) continue;
                supported++;
                if (d.FreeSyncEnabled) enabled++;
            }
            return (supported, enabled);
        }

        // IADLXSystemVtbl verified slots: 1=GetGPUs, 3=GetDisplaysServices, 7=Get3DSettingsServices
        public List<AmdDisplayBackup> CaptureAllDisplayBackups()
        {
            LastProblem = string.Empty;
            var result = new List<AmdDisplayBackup>();
            bool complete = ForEachDisplay((dispSvc, disp) =>
            {
                var b = new AmdDisplayBackup();
                // IADLXDisplayVtbl slot 13: UniqueId(pThis, out UIntPtr uniqueId)
                if (!Check(GetVtbl<GetUIntPtrDel>(disp, 13)(disp, out UIntPtr uid), "disp UniqueId")) return false;
                b.DisplayUniqueId = uid.ToUInt64();
                if (result.Exists(x => x.DisplayUniqueId == b.DisplayUniqueId)) return false;

                ReadFeature(dispSvc, 9, disp, ReadEnabled, out bool fsSup, out bool fsEn);
                b.FreeSyncSupported = fsSup;
                b.FreeSyncEnabled = fsEn;

                ReadFeature(dispSvc, 11, disp, ReadEnabled, out bool gsSup, out bool gsEn);
                b.GpuScalingSupported = gsSup;
                b.GpuScalingEnabled = gsEn;

                ReadFeature(dispSvc, 12, disp, obj => ReadInt(obj, 4), out bool smSup, out int smVal);
                b.ScalingModeSupported = smSup;
                b.ScalingMode = smVal;
                result.Add(b);
                return true;
            }, allowEmpty: true);
            if (!complete) result.Clear();
            return result;
        }

        public bool ApplyFreeSync(bool enable)
        {
            LastProblem = string.Empty;
            return ForEachDisplay((dispSvc, disp) => SetBoolIfSupported(dispSvc, 9, disp, enable), 9);
        }

        public bool ApplyScalingMode(int mode)
        {
            LastProblem = string.Empty;
            return ForEachDisplay((dispSvc, disp) =>
            {
                // Enable GPU scaling via slot 11 BEFORE setting mode via slot 12
                if (!SetBoolIfSupported(dispSvc, 11, disp, true, optional: true)) return false;
                return SetIntIfSupported(dispSvc, 12, disp, 5, mode);
            }, 12);
        }

        public bool RestoreDisplays(List<AmdDisplayBackup> backups, string tweakId)
        {
            LastProblem = string.Empty;
            var remaining = backups.FindAll(b => HasSetting(b, tweakId));
            if (remaining.Count == 0) return false;

            return ForEachDisplay((dispSvc, disp) =>
            {
                if (!Check(GetVtbl<GetUIntPtrDel>(disp, 13)(disp, out UIntPtr uid), "disp UniqueId")) return false;
                var b = remaining.Find(x => x.DisplayUniqueId == uid.ToUInt64());
                if (b == null) return true; // A newly attached display has no settings to restore.
                remaining.Remove(b);

                bool ok = true;
                if (tweakId == GpuTweaks.IdAmdFreeSync)
                {
                    ok &= SetBoolIfSupported(dispSvc, 9, disp, b.FreeSyncEnabled);
                }
                else
                {
                    if (b.GpuScalingSupported && b.GpuScalingEnabled)
                        ok &= SetBoolIfSupported(dispSvc, 11, disp, true);
                    ok &= SetIntIfSupported(dispSvc, 12, disp, 5, b.ScalingMode);
                    if (b.GpuScalingSupported && !b.GpuScalingEnabled)
                        ok &= SetBoolIfSupported(dispSvc, 11, disp, false);
                }
                return ok;
            }, tweakId == GpuTweaks.IdAmdFreeSync ? 9 : 12) && remaining.Count == 0;
        }

        public List<AmdAdlxGroupBackup> CaptureAllGpuGroups(bool includeAll = false)
        {
            LastProblem = string.Empty;
            var result = new List<AmdAdlxGroupBackup>();
            bool complete = ForEachGpu((s3d, s3d1, gpu) =>
            {
                var b = new AmdAdlxGroupBackup();
                // IADLXGPUVtbl: 18=UniqueId
                if (!Check(GetVtbl<GetIntDel>(gpu, 18)(gpu, out int uid), "gpu UniqueId") || result.Exists(x => x.GpuUniqueId == uid)) return false;
                b.GpuUniqueId = uid;

                ReadFeature(s3d, 3, gpu, ReadEnabled, out bool alSup, out bool alEn);
                b.AntiLagSupported = alSup; b.AntiLagEnabled = alEn;
                ReadChill(s3d, gpu, b);
                ReadBoost(s3d, gpu, b);
                ReadFeature(s3d, 7, gpu, ReadEnabled, out bool esSup, out bool esEn);
                b.EnhancedSyncSupported = esSup; b.EnhancedSyncEnabled = esEn;
                ReadFeature(s3d, 8, gpu, obj => ReadInt(obj, 5), out bool vsSup, out int vsMode);
                b.VsyncSupported = vsSup; b.VsyncMode = vsMode;
                ReadFrtc(s3d, gpu, b);
                ReadFeature(s3d, 11, gpu, ReadEnabled, out bool mlSup, out bool mlEn);
                b.MlaaSupported = mlSup; b.MlaaEnabled = mlEn;
                ReadAnisotropic(s3d, gpu, b);
                ReadFeature(s3d, 13, gpu, obj => ReadInt(obj, 4), out bool tsSup, out int tsMode);
                b.TessSupported = tsSup; b.TessMode = tsMode;
                // IADLX3DSettingsServicesVtbl slot 14: GetRadeonSuperResolution (global, no pGPU)
                ReadFeature(s3d, 14, IntPtr.Zero, ReadEnabled, out bool rsrSup, out bool rsrEn);
                b.RsrSupported = rsrSup; b.RsrEnabled = rsrEn;
                // IADLX3DSettingsServices1Vtbl slot 17: GetAMDFluidMotionFrames (global, no pGPU)
                if (s3d1 != IntPtr.Zero)
                {
                    ReadFeature(s3d1, 17, IntPtr.Zero, ReadEnabled, out bool afmfSup, out bool afmfEn);
                    b.AfmfSupported = afmfSup; b.AfmfEnabled = afmfEn;
                }
                result.Add(b);
                return true;
            }, includeAll: includeAll);
            if (!complete) result.Clear();
            return result;
        }

        public bool ApplyCleanup()
        {
            LastProblem = string.Empty;
            bool anySupported = false;
            bool Disable(IntPtr svc, int slot, IntPtr target, int setSlot = 5) =>
                WithFeature(svc, slot, target, obj =>
                {
                    anySupported = true;
                    return SetEnabled(obj, setSlot, false, $"setting {slot}");
                }, optional: true);

            bool globalsDone = false;
            return ForEachGpu((s3d, s3d1, gpu) =>
            {
                if (!Disable(s3d, 5, gpu, BoostSetEnabled)) return false;
                if (globalsDone) return true;
                globalsDone = true;
                return Disable(s3d, 14, IntPtr.Zero) && (s3d1 == IntPtr.Zero || Disable(s3d1, 17, IntPtr.Zero));
            }) && anySupported;
        }

        public bool ApplyAntiLag(bool enable)
        {
            LastProblem = string.Empty;
            return ForEachGpu((s3d, _, gpu) =>
            {
                if (enable)
                {
                    if (!SetBoolIfSupported(s3d, 4, gpu, false, optional: true, setSlot: ChillSetEnabled)) return false; // Chill Off (mutex)
                }
                return SetBoolIfSupported(s3d, 3, gpu, enable);
            }, 3);
        }

        public bool ApplyVsyncMode(int mode)
        {
            LastProblem = string.Empty;
            return ForEachGpu((s3d, _, gpu) =>
            {
                ReadFeature(s3d, 7, gpu, ReadEnabled, out bool supported, out bool enabled);
                return (!supported || !enabled || SetBoolIfSupported(s3d, 7, gpu, false))
                    && SetIntIfSupported(s3d, 8, gpu, 6, mode);
            }, 8);
        }

        public bool ApplyFrtc(bool enable, int fps)
        {
            LastProblem = string.Empty;
            return ForEachGpu((s3d, _, gpu) => SetFrtcIfSupported(s3d, gpu, enable, fps), 9);
        }

        public bool ApplyAnisotropic(bool enable, int level)
        {
            LastProblem = string.Empty;
            return ForEachGpu((s3d, _, gpu) => SetAnisotropicIfSupported(s3d, gpu, enable, level), 12);
        }

        public bool ApplyMlaa(bool enable)
        {
            LastProblem = string.Empty;
            return ForEachGpu((s3d, _, gpu) => SetBoolIfSupported(s3d, 11, gpu, enable), 11);
        }

        public bool ApplyTessellationMode(int mode)
        {
            LastProblem = string.Empty;
            return ForEachGpu((s3d, _, gpu) => SetIntIfSupported(s3d, 13, gpu, 6, mode), 13);
        }

        public bool ApplyEnhancedSync(bool enable)
        {
            LastProblem = string.Empty;
            return ForEachGpu((s3d, _, gpu) => SetBoolIfSupported(s3d, 7, gpu, enable), 7);
        }

        internal static bool HasSetting(AmdDisplayBackup b, string tweakId) =>
            tweakId == GpuTweaks.IdAmdFreeSync ? b.FreeSyncSupported : b.ScalingModeSupported;

        internal static (bool? Rsr, bool? Afmf) CleanupGlobals(List<AmdAdlxGroupBackup> groups) =>
            (groups.Find(g => g.RsrSupported)?.RsrEnabled, groups.Find(g => g.AfmfSupported)?.AfmfEnabled);

        internal static bool HasSetting(AmdAdlxGroupBackup b, string tweakId) =>
            tweakId switch
            {
                GpuTweaks.IdAmdAntiLag => b.AntiLagSupported,
                GpuTweaks.IdAmdCleanup => b.BoostSupported || b.RsrSupported || b.AfmfSupported,
                GpuTweaks.IdAmdVsync => b.VsyncSupported,
                GpuTweaks.IdAmdFrtc => b.FrtcSupported,
                GpuTweaks.IdAmdEnhancedSync => b.EnhancedSyncSupported,
                GpuTweaks.IdAmdAnisotropic => b.AfSupported,
                GpuTweaks.IdAmdMlaa => b.MlaaSupported,
                GpuTweaks.IdAmdTessellation => b.TessSupported,
                _ => false
            };

        public bool RestoreGroups(List<AmdAdlxGroupBackup> backups, string tweakId, List<int>? restoreBoost = null)
        {
            LastProblem = string.Empty;
            if (backups == null) return false;
            var remaining = backups.FindAll(b => HasSetting(b, tweakId));
            if (remaining.Count == 0) return false;

            return ForEachGpu((s3d, s3d1, gpu) =>
            {
                if (!Check(GetVtbl<GetIntDel>(gpu, 18)(gpu, out int uid), "gpu UniqueId")) return false;
                var b = remaining.Find(x => x.GpuUniqueId == uid);
                if (b == null) return true;
                remaining.Remove(b);
                bool ok = true;

                switch (tweakId)
                {
                    case GpuTweaks.IdAmdAntiLag:
                        if (b.AntiLagEnabled && b.ChillSupported) ok &= RestoreChill(s3d, gpu, b);
                        ok &= SetBoolIfSupported(s3d, 3, gpu, b.AntiLagEnabled);
                        if (!b.AntiLagEnabled && b.ChillSupported) ok &= RestoreChill(s3d, gpu, b);
                        if (restoreBoost?.Contains(uid) == true) ok &= RestoreBoost(s3d, gpu, b);
                        break;
                    case GpuTweaks.IdAmdCleanup:
                        if (b.BoostSupported) ok &= RestoreBoost(s3d, gpu, b);
                        if (b.RsrSupported) ok &= SetBoolIfSupported(s3d, 14, IntPtr.Zero, b.RsrEnabled);
                        if (b.AfmfSupported) ok &= s3d1 != IntPtr.Zero && SetBoolIfSupported(s3d1, 17, IntPtr.Zero, b.AfmfEnabled);
                        break;
                    case GpuTweaks.IdAmdVsync:
                        if (b.EnhancedSyncSupported) ok &= SetBoolIfSupported(s3d, 7, gpu, false);
                        ok &= SetIntIfSupported(s3d, 8, gpu, 6, b.VsyncMode);
                        if (b.EnhancedSyncSupported && b.EnhancedSyncEnabled) ok &= SetBoolIfSupported(s3d, 7, gpu, true);
                        break;
                    case GpuTweaks.IdAmdFrtc:
                        return SetFrtcIfSupported(s3d, gpu, b.FrtcEnabled, b.FrtcFps);
                    case GpuTweaks.IdAmdEnhancedSync:
                        return SetBoolIfSupported(s3d, 7, gpu, b.EnhancedSyncEnabled);
                    case GpuTweaks.IdAmdAnisotropic:
                        return SetAnisotropicIfSupported(s3d, gpu, b.AfEnabled, b.AfLevel);
                    case GpuTweaks.IdAmdMlaa:
                        return SetBoolIfSupported(s3d, 11, gpu, b.MlaaEnabled);
                    case GpuTweaks.IdAmdTessellation:
                        return SetIntIfSupported(s3d, 13, gpu, 6, b.TessMode);
                }
                return ok;
            }, includeAll: true) && remaining.Count == 0;
        }

        internal static bool[] SelectGpus(params int[] types)
        {
            // ADLX: 1 = integrated, 2 = discrete. Games use the discrete card, so integrated graphics beside it are left alone.
            bool all = types.Length == 1 || Array.TrueForAll(types, t => t == 1);
            return Array.ConvertAll(types, t => all || t == 2);
        }

        /// <summary>
        /// Succeeds only if every display accepts <paramref name="action"/>. With a <paramref name="featureSlot"/>,
        /// displays without that feature are left alone instead of counting as failures.
        /// </summary>
        private bool ForEachDisplay(Func<IntPtr, IntPtr, bool> action, int featureSlot = 0, bool allowEmpty = false)
        {
            IntPtr dispSvc = IntPtr.Zero;
            IntPtr list = IntPtr.Zero;
            try
            {
                if (Failed(GetVtbl<GetOutPtrDel>(_system, 3)(_system, out dispSvc), dispSvc, "GetDisplaysServices")) return false;
                if (Failed(GetVtbl<GetOutPtrDel>(dispSvc, 4)(dispSvc, out list), list, "GetDisplays")) return false;

                uint count = GetVtbl<ListSizeDel>(list, 3)(list);
                if (count == 0 && allowEmpty) return true;
                if (count == 0) Note("no displays");
                int processed = 0;
                bool allOk = true;
                for (uint i = 0; i < count; i++)
                {
                    IntPtr disp = IntPtr.Zero;
                    try
                    {
                        if (Failed(GetVtbl<ListAtDel>(list, ListAt)(list, i, out disp), disp, "display")) return false;
                        if (featureSlot > 0 && !WithFeature(dispSvc, featureSlot, disp, _ => true)) continue;
                        processed++;
                        if (!action(dispSvc, disp))
                        {
                            Note($"display {i} failed");
                            allOk = false;
                        }
                    }
                    finally
                    {
                        SafeRelease(ref disp);
                    }
                }
                return processed > 0 && allOk;
            }
            catch (Exception ex)
            {
                Note("display: " + ex.Message);
                return false;
            }
            finally
            {
                SafeRelease(ref list);
                SafeRelease(ref dispSvc);
            }
        }

        /// <summary>Same rules as <see cref="ForEachDisplay"/>, for graphics cards.</summary>
        private bool ForEachGpu(Func<IntPtr, IntPtr, IntPtr, bool> action, int featureSlot = 0, bool includeAll = false)
        {
            IntPtr gpus = IntPtr.Zero;
            IntPtr s3d = IntPtr.Zero;
            IntPtr s3d1 = IntPtr.Zero;
            try
            {
                if (Failed(GetVtbl<GetOutPtrDel>(_system, 1)(_system, out gpus), gpus, "GetGPUs")) return false;
                if (Failed(GetVtbl<GetOutPtrDel>(_system, 7)(_system, out s3d), s3d, "Get3DSettingsServices")) return false;
                int rc = GetVtbl<QueryIfaceDel>(s3d, 2)(s3d, "IADLX3DSettingsServices1", out s3d1);
                if (!IsUnsupported(rc) && Failed(rc, s3d1, "IADLX3DSettingsServices1")) return false;

                uint count = GetVtbl<ListSizeDel>(gpus, 3)(gpus);
                if (count == 0) Note("no graphics cards");
                bool[]? selected = null;
                if (!includeAll && count > 1)
                {
                    var types = new int[count];
                    for (uint i = 0; i < count; i++)
                    {
                        IntPtr gpu = IntPtr.Zero;
                        try
                        {
                            if (Failed(GetVtbl<ListAtDel>(gpus, ListAt)(gpus, i, out gpu), gpu, "graphics card")) return false;
                            if (IsOk(GetVtbl<GetIntDel>(gpu, 5)(gpu, out int type))) types[i] = type;
                        }
                        finally { SafeRelease(ref gpu); }
                    }
                    selected = SelectGpus(types);
                    if (!Array.Exists(selected, x => x)) { Note("cannot determine GPU types"); return false; }
                }
                int processed = 0;
                bool allOk = true;
                for (uint i = 0; i < count; i++)
                {
                    if (selected != null && !selected[i]) continue;
                    IntPtr gpu = IntPtr.Zero;
                    try
                    {
                        if (Failed(GetVtbl<ListAtDel>(gpus, ListAt)(gpus, i, out gpu), gpu, "graphics card")) return false;
                        if (featureSlot > 0 && !WithFeature(s3d, featureSlot, gpu, _ => true)) continue;
                        processed++;
                        if (!action(s3d, s3d1, gpu))
                        {
                            Note($"graphics card {i} failed");
                            allOk = false;
                        }
                    }
                    finally
                    {
                        SafeRelease(ref gpu);
                    }
                }
                return processed > 0 && allOk;
            }
            catch (Exception ex)
            {
                Note("graphics card: " + ex.Message);
                return false;
            }
            finally
            {
                SafeRelease(ref s3d1);
                SafeRelease(ref s3d);
                SafeRelease(ref gpus);
            }
        }

        private static bool WithFeature(IntPtr svc, int slot, IntPtr target, Func<IntPtr, bool> body, bool optional = false)
        {
            IntPtr obj = IntPtr.Zero;
            try
            {
                int rc = target == IntPtr.Zero
                    ? GetVtbl<GetOutPtrDel>(svc, slot)(svc, out obj)
                    : GetVtbl<GetGpuOutPtrDel>(svc, slot)(svc, target, out obj);
                if (IsUnsupported(rc)) return optional;
                if (!IsOk(rc) || obj == IntPtr.Zero) throw new InvalidOperationException($"get={rc}");
                rc = GetVtbl<GetBoolDel>(obj, 3)(obj, out byte sup);
                if (IsUnsupported(rc)) return optional;
                if (!IsOk(rc)) throw new InvalidOperationException($"IsSupported={rc}");
                if (sup == 0) return optional;
                return body(obj);
            }
            catch (InvalidOperationException ex) { throw new InvalidOperationException($"setting {slot}: {ex.Message}"); }
            finally { SafeRelease(ref obj); }
        }

        // A failed getter invalidates the capture. Never save a guessed "off" or zero.
        private static bool ReadEnabled(IntPtr obj)
        {
            int rc = GetVtbl<GetBoolDel>(obj, 4)(obj, out byte value);
            return IsOk(rc) ? value != 0 : throw new InvalidOperationException($"IsEnabled={rc}");
        }

        private static int ReadInt(IntPtr obj, int slot)
        {
            int rc = GetVtbl<GetIntDel>(obj, slot)(obj, out int value);
            return IsOk(rc) ? value : throw new InvalidOperationException($"read {slot}={rc}");
        }

        private static void ReadFeature<T>(IntPtr svc, int slot, IntPtr target, Func<IntPtr, T> read, out bool supported, out T value) where T : struct
        {
            T result = default;
            supported = WithFeature(svc, slot, target, obj =>
            {
                result = read(obj);
                return true;
            });
            value = result;
        }

        private const int ChillSetEnabled = 8;
        private const int BoostSetEnabled = 7;

        private bool SetEnabled(IntPtr obj, int slot, bool enable, string name) =>
            Check(GetVtbl<SetBoolDel>(obj, slot)(obj, (byte)(enable ? 1 : 0)), $"{name} SetEnabled({enable})");

        private bool SetNumber(IntPtr obj, int slot, int value, string call) =>
            Check(GetVtbl<SetIntDel>(obj, slot)(obj, value), $"{call}({value})");

        private bool WriteFeature(IntPtr svc, int slot, IntPtr target, Func<IntPtr, bool> write, bool optional = false)
        {
            try { return WithFeature(svc, slot, target, write, optional); }
            catch (InvalidOperationException ex) { Note(ex.Message); return false; }
        }

        private bool SetBoolIfSupported(IntPtr svc, int slot, IntPtr target, bool enable, bool optional = false, int setSlot = 5) =>
            WriteFeature(svc, slot, target, obj => SetEnabled(obj, setSlot, enable, $"setting {slot}"), optional);

        private bool SetIntIfSupported(IntPtr svc, int slot, IntPtr target, int setSlot, int value) =>
            WriteFeature(svc, slot, target, obj => SetNumber(obj, setSlot, value, $"setting {slot} SetValue"));

        private static void ReadChill(IntPtr s3d, IntPtr gpu, AmdAdlxGroupBackup b) =>
            WithFeature(s3d, 4, gpu, obj =>
            {
                b.ChillSupported = true;
                b.ChillEnabled = ReadEnabled(obj);
                b.ChillMinFps = ReadInt(obj, 6);
                b.ChillMaxFps = ReadInt(obj, 7);
                return true;
            });

        private bool RestoreChill(IntPtr s3d, IntPtr gpu, AmdAdlxGroupBackup b) =>
            WriteFeature(s3d, 4, gpu, obj =>
                SetEnabled(obj, ChillSetEnabled, b.ChillEnabled, "Chill") &&
                (!b.ChillEnabled || ((b.ChillMinFps <= 0 || SetNumber(obj, 9, b.ChillMinFps, "Chill SetMinFPS")) &&
                                     (b.ChillMaxFps <= 0 || SetNumber(obj, 10, b.ChillMaxFps, "Chill SetMaxFPS")))));

        private static void ReadBoost(IntPtr s3d, IntPtr gpu, AmdAdlxGroupBackup b) =>
            WithFeature(s3d, 5, gpu, obj =>
            {
                b.BoostSupported = true;
                b.BoostEnabled = ReadEnabled(obj);
                b.BoostResolution = ReadInt(obj, 6);
                return true;
            });

        private bool RestoreBoost(IntPtr s3d, IntPtr gpu, AmdAdlxGroupBackup b) =>
            WriteFeature(s3d, 5, gpu, obj =>
                SetEnabled(obj, BoostSetEnabled, b.BoostEnabled, "Boost") &&
                (!b.BoostEnabled || b.BoostResolution <= 0 || SetNumber(obj, 8, b.BoostResolution, "Boost SetResolution")));

        private static void ReadFrtc(IntPtr s3d, IntPtr gpu, AmdAdlxGroupBackup b) =>
            WithFeature(s3d, 9, gpu, obj =>
            {
                b.FrtcSupported = true;
                b.FrtcEnabled = ReadEnabled(obj);
                b.FrtcFps = ReadInt(obj, 6);
                return true;
            });

        private bool SetFrtcIfSupported(IntPtr s3d, IntPtr gpu, bool enable, int fps) =>
            WithFeature(s3d, 9, gpu, obj =>
            {
                if (!enable) return SetEnabled(obj, 7, false, "FRTC");
                int rc = GetVtbl<GetRangeDel>(obj, 5)(obj, out var range);
                if (!Check(rc, "FRTC GetFPSRange")) return false;
                if (range.MinValue > 0 && range.MaxValue >= range.MinValue &&
                    (fps < range.MinValue || fps > range.MaxValue || (range.Step > 1 && (fps - range.MinValue) % range.Step != 0)))
                {
                    Note($"FRTC {fps} outside {range.MinValue}..{range.MaxValue} step {range.Step}");
                    return false;
                }
                return SetEnabled(obj, 7, true, "FRTC") && SetNumber(obj, 8, fps, "FRTC SetFPS");
            });

        // IADLX3DSettingsServicesVtbl slot 12: GetAnisotropicFiltering
        // IADLX3DAnisotropicFilteringVtbl: 3=IsSupported, 4=IsEnabled, 5=GetLevel, 6=SetEnabled, 7=SetLevel
        private static void ReadAnisotropic(IntPtr s3d, IntPtr gpu, AmdAdlxGroupBackup b) =>
            WithFeature(s3d, 12, gpu, obj =>
            {
                b.AfSupported = true;
                b.AfEnabled = ReadEnabled(obj);
                b.AfLevel = ReadInt(obj, 5);
                return true;
            });

        private bool SetAnisotropicIfSupported(IntPtr s3d, IntPtr gpu, bool enable, int level) =>
            WithFeature(s3d, 12, gpu, obj =>
                SetEnabled(obj, 6, enable, "AF") && (!enable || SetNumber(obj, 7, level, "AF SetLevel")));

        public void Dispose()
        {
            LastProblem = string.Empty;
            // ADLXTerminate must only be called after every interface pointer has been released
            _system = IntPtr.Zero;
            if (_initialized)
            {
                try { _terminate?.Invoke(); } catch { }
                _initialized = false;
            }
            if (_lib != IntPtr.Zero)
            {
                try { NativeMethods.FreeLibrary(_lib); } catch { }
                _lib = IntPtr.Zero;
            }
        }
    }
}
