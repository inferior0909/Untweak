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
        private const int LastSuccessCode = 2; // 0 = ADLX_OK, 1 = ADLX_ALREADY_ENABLED, 2 = ADLX_ALREADY_INITIALIZED

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitDel(ulong version, out IntPtr ppSystem);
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

        public static AmdAdlx? Open()
        {
            try
            {
                IntPtr lib = NativeMethods.LoadLibrary("amdadlx64.dll");
                if (lib == IntPtr.Zero) return null;

                IntPtr pVer = NativeMethods.GetProcAddress(lib, "ADLXQueryFullVersion");
                IntPtr pInit = NativeMethods.GetProcAddress(lib, "ADLXInitialize");
                IntPtr pTerm = NativeMethods.GetProcAddress(lib, "ADLXTerminate");
                if (pVer == IntPtr.Zero || pInit == IntPtr.Zero || pTerm == IntPtr.Zero)
                {
                    NativeMethods.FreeLibrary(lib);
                    return null;
                }

                var queryVer = Marshal.GetDelegateForFunctionPointer<QueryFullVerDel>(pVer);
                var init = Marshal.GetDelegateForFunctionPointer<InitDel>(pInit);
                var term = Marshal.GetDelegateForFunctionPointer<TermDel>(pTerm);

                if (queryVer(out ulong ver) > LastSuccessCode)
                {
                    NativeMethods.FreeLibrary(lib);
                    return null;
                }

                var adlx = new AmdAdlx { _lib = lib, _terminate = term };
                if (init(ver, out adlx._system) > LastSuccessCode || adlx._system == IntPtr.Zero)
                {
                    adlx.Dispose();
                    return null;
                }
                adlx._initialized = true;
                return adlx;
            }
            catch
            {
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
            var result = new List<AmdDisplayBackup>();
            bool complete = ForEachDisplay((dispSvc, disp) =>
            {
                var b = new AmdDisplayBackup();
                // IADLXDisplayVtbl slot 13: UniqueId(pThis, out UIntPtr uniqueId)
                if (GetVtbl<GetUIntPtrDel>(disp, 13)(disp, out UIntPtr uid) > LastSuccessCode) return false;
                b.DisplayUniqueId = uid.ToUInt64();
                if (result.Exists(x => x.DisplayUniqueId == b.DisplayUniqueId)) return false;

                ReadBoolTriplet(dispSvc, 9, disp, out bool fsSup, out bool fsEn);
                b.FreeSyncSupported = fsSup;
                b.FreeSyncEnabled = fsEn;

                ReadBoolTriplet(dispSvc, 11, disp, out bool gsSup, out bool gsEn);
                b.GpuScalingSupported = gsSup;
                b.GpuScalingEnabled = gsEn;

                ReadIntIfSupported(dispSvc, 12, disp, 4, out bool smSup, out int smVal);
                b.ScalingModeSupported = smSup;
                b.ScalingMode = smVal;
                result.Add(b);
                return true;
            });
            if (!complete) result.Clear();
            return result;
        }

        public bool ApplyFreeSync(bool enable)
        {
            return ForEachDisplay((dispSvc, disp) => SetBoolIfSupported(dispSvc, 9, disp, enable), 9);
        }

        public bool ApplyScalingMode(int mode)
        {
            return ForEachDisplay((dispSvc, disp) =>
            {
                // Enable GPU scaling via slot 11 BEFORE setting mode via slot 12
                if (!SetBoolIfSupported(dispSvc, 11, disp, true, optional: true)) return false;
                return SetIntIfSupported(dispSvc, 12, disp, 5, mode);
            }, 12);
        }

        public bool RestoreDisplays(List<AmdDisplayBackup> backups, string tweakId)
        {
            var remaining = backups.FindAll(b => HasSetting(b, tweakId));
            if (remaining.Count == 0) return false;

            return ForEachDisplay((dispSvc, disp) =>
            {
                if (GetVtbl<GetUIntPtrDel>(disp, 13)(disp, out UIntPtr uid) > LastSuccessCode) return false;
                var b = remaining.Find(x => x.DisplayUniqueId == uid.ToUInt64());
                if (b == null) return true; // A newly attached display has no settings to restore.
                remaining.Remove(b);

                bool ok = true;
                if (tweakId == GpuTweaks.IdAmdFreeSync)
                {
                    if (b.FreeSyncSupported) ok &= SetBoolIfSupported(dispSvc, 9, disp, b.FreeSyncEnabled);
                }
                else
                {
                    if (b.GpuScalingSupported && b.GpuScalingEnabled)
                        ok &= SetBoolIfSupported(dispSvc, 11, disp, true);
                    if (b.ScalingModeSupported)
                        ok &= SetIntIfSupported(dispSvc, 12, disp, 5, b.ScalingMode);
                    if (b.GpuScalingSupported && !b.GpuScalingEnabled)
                        ok &= SetBoolIfSupported(dispSvc, 11, disp, false);
                }
                return ok;
            }, tweakId == GpuTweaks.IdAmdFreeSync ? 9 : 12) && remaining.Count == 0;
        }

        public List<AmdAdlxGroupBackup> CaptureAllGpuGroups()
        {
            var result = new List<AmdAdlxGroupBackup>();
            int discrete = 0;
            bool complete = ForEachGpu((s3d, s3d1, gpu) =>
            {
                var b = new AmdAdlxGroupBackup();
                // IADLXGPUVtbl: 18=UniqueId
                if (GetVtbl<GetIntDel>(gpu, 18)(gpu, out int uid) > LastSuccessCode || result.Exists(x => x.GpuUniqueId == uid)) return false;
                b.GpuUniqueId = uid;

                ReadBoolTriplet(s3d, 3, gpu, out bool alSup, out bool alEn);
                b.AntiLagSupported = alSup; b.AntiLagEnabled = alEn;
                ReadChill(s3d, gpu, b);
                ReadBoost(s3d, gpu, b);
                ReadBoolTriplet(s3d, 7, gpu, out bool esSup, out bool esEn);
                b.EnhancedSyncSupported = esSup; b.EnhancedSyncEnabled = esEn;
                ReadIntIfSupported(s3d, 8, gpu, 5, out bool vsSup, out int vsMode);
                b.VsyncSupported = vsSup; b.VsyncMode = vsMode;
                ReadFrtc(s3d, gpu, b);
                ReadBoolTriplet(s3d, 11, gpu, out bool mlSup, out bool mlEn);
                b.MlaaSupported = mlSup; b.MlaaEnabled = mlEn;
                ReadAnisotropic(s3d, gpu, b);
                ReadIntIfSupported(s3d, 13, gpu, 4, out bool tsSup, out int tsMode);
                b.TessSupported = tsSup; b.TessMode = tsMode;
                // IADLX3DSettingsServicesVtbl slot 14: GetRadeonSuperResolution (global, no pGPU)
                ReadBoolTriplet(s3d, 14, IntPtr.Zero, out bool rsrSup, out bool rsrEn);
                b.RsrSupported = rsrSup; b.RsrEnabled = rsrEn;
                // IADLX3DSettingsServices1Vtbl slot 17: GetAMDFluidMotionFrames (global, no pGPU)
                if (s3d1 != IntPtr.Zero)
                {
                    ReadBoolTriplet(s3d1, 17, IntPtr.Zero, out bool afmfSup, out bool afmfEn);
                    b.AfmfSupported = afmfSup; b.AfmfEnabled = afmfEn;
                }
                // The page shows the first card's values, so integrated graphics go last. IADLXGPUVtbl: 5=Type, where 2 is discrete
                bool isDiscrete = GetVtbl<GetIntDel>(gpu, 5)(gpu, out int type) <= LastSuccessCode && type == 2;
                result.Insert(isDiscrete ? discrete++ : result.Count, b);
                return true;
            });
            if (!complete) result.Clear();
            return result;
        }

        public bool ApplyCleanup()
        {
            bool anySupported = false;
            return ForEachGpu((s3d, s3d1, gpu) =>
            {
                bool ok = true;
                ReadBoolTriplet(s3d, 5, gpu, out bool boostSup, out _);
                if (boostSup) { anySupported = true; ok &= SetBoolIfSupported(s3d, 5, gpu, false, setSlot: BoostSetEnabled); }
                ReadBoolTriplet(s3d, 14, IntPtr.Zero, out bool rsrSup, out _);
                if (rsrSup) { anySupported = true; ok &= SetBoolIfSupported(s3d, 14, IntPtr.Zero, false); }
                if (s3d1 != IntPtr.Zero)
                {
                    ReadBoolTriplet(s3d1, 17, IntPtr.Zero, out bool afmfSup, out _);
                    if (afmfSup) { anySupported = true; ok &= SetBoolIfSupported(s3d1, 17, IntPtr.Zero, false); }
                }
                return ok;
            }) && anySupported;
        }

        public bool ApplyAntiLag(bool enable)
        {
            return ForEachGpu((s3d, _, gpu) =>
            {
                if (enable)
                {
                    if (!SetBoolIfSupported(s3d, 4, gpu, false, optional: true, setSlot: ChillSetEnabled)) return false; // Chill Off (mutex)
                    if (!SetBoolIfSupported(s3d, 5, gpu, false, optional: true, setSlot: BoostSetEnabled)) return false; // Boost Off (mutex)
                }
                return SetBoolIfSupported(s3d, 3, gpu, enable);
            }, 3);
        }

        public bool ApplyVsyncMode(int mode)
        {
            return ForEachGpu((s3d, _, gpu) =>
            {
                if (!SetBoolIfSupported(s3d, 7, gpu, false, optional: true)) return false; // EnhancedSync Off (mutex)
                return SetIntIfSupported(s3d, 8, gpu, 6, mode);
            }, 8);
        }

        public bool ApplyFrtc(bool enable, int fps)
        {
            return ForEachGpu((s3d, _, gpu) => SetFrtcIfSupported(s3d, gpu, enable, fps), 9);
        }

        public bool ApplyAnisotropic(bool enable, int level)
        {
            return ForEachGpu((s3d, _, gpu) => SetAnisotropicIfSupported(s3d, gpu, enable, level), 12);
        }

        public bool ApplyMlaa(bool enable)
        {
            return ForEachGpu((s3d, _, gpu) => SetBoolIfSupported(s3d, 11, gpu, enable), 11);
        }

        public bool ApplyTessellationMode(int mode)
        {
            return ForEachGpu((s3d, _, gpu) => SetIntIfSupported(s3d, 13, gpu, 6, mode), 13);
        }

        public bool ApplyEnhancedSync(bool enable)
        {
            return ForEachGpu((s3d, _, gpu) => SetBoolIfSupported(s3d, 7, gpu, enable), 7);
        }

        internal static bool HasSetting(AmdDisplayBackup b, string tweakId) =>
            tweakId == GpuTweaks.IdAmdFreeSync ? b.FreeSyncSupported : b.ScalingModeSupported;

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

        public bool RestoreGroups(List<AmdAdlxGroupBackup> backups, string tweakId)
        {
            if (backups == null) return false;
            var remaining = backups.FindAll(b => HasSetting(b, tweakId));
            if (remaining.Count == 0) return false;

            return ForEachGpu((s3d, s3d1, gpu) =>
            {
                if (GetVtbl<GetIntDel>(gpu, 18)(gpu, out int uid) > LastSuccessCode) return false;
                var b = remaining.Find(x => x.GpuUniqueId == uid);
                if (b == null) return true;
                remaining.Remove(b);
                bool ok = true;

                switch (tweakId)
                {
                    case GpuTweaks.IdAmdAntiLag:
                        if (b.BoostSupported) ok &= SetBoolIfSupported(s3d, 5, gpu, false, setSlot: BoostSetEnabled);
                        if (b.ChillSupported) ok &= SetBoolIfSupported(s3d, 4, gpu, false, setSlot: ChillSetEnabled);
                        if (b.AntiLagSupported) ok &= SetBoolIfSupported(s3d, 3, gpu, false);
                        if (b.AntiLagSupported && b.AntiLagEnabled) ok &= SetBoolIfSupported(s3d, 3, gpu, true);
                        if (b.ChillSupported) ok &= RestoreChill(s3d, gpu, b);
                        if (b.BoostSupported) ok &= RestoreBoost(s3d, gpu, b);
                        break;
                    case GpuTweaks.IdAmdCleanup:
                        if (b.BoostSupported) ok &= RestoreBoost(s3d, gpu, b);
                        if (b.RsrSupported) ok &= SetBoolIfSupported(s3d, 14, IntPtr.Zero, b.RsrEnabled);
                        if (b.AfmfSupported) ok &= s3d1 != IntPtr.Zero && SetBoolIfSupported(s3d1, 17, IntPtr.Zero, b.AfmfEnabled);
                        break;
                    case GpuTweaks.IdAmdVsync:
                        if (b.EnhancedSyncSupported) ok &= SetBoolIfSupported(s3d, 7, gpu, false);
                        if (b.VsyncSupported) ok &= SetIntIfSupported(s3d, 8, gpu, 6, b.VsyncMode);
                        if (b.EnhancedSyncSupported && b.EnhancedSyncEnabled) ok &= SetBoolIfSupported(s3d, 7, gpu, true);
                        break;
                    case GpuTweaks.IdAmdFrtc:
                        if (b.FrtcSupported) ok &= SetFrtcIfSupported(s3d, gpu, b.FrtcEnabled, b.FrtcFps);
                        break;
                    case GpuTweaks.IdAmdEnhancedSync:
                        if (b.EnhancedSyncSupported) ok &= SetBoolIfSupported(s3d, 7, gpu, b.EnhancedSyncEnabled);
                        break;
                    case GpuTweaks.IdAmdAnisotropic:
                        if (b.AfSupported) ok &= SetAnisotropicIfSupported(s3d, gpu, b.AfEnabled, b.AfLevel);
                        break;
                    case GpuTweaks.IdAmdMlaa:
                        if (b.MlaaSupported) ok &= SetBoolIfSupported(s3d, 11, gpu, b.MlaaEnabled);
                        break;
                    case GpuTweaks.IdAmdTessellation:
                        if (b.TessSupported) ok &= SetIntIfSupported(s3d, 13, gpu, 6, b.TessMode);
                        break;
                }
                return ok;
            }) && remaining.Count == 0;
        }

        /// <summary>
        /// Succeeds only if every display accepts <paramref name="action"/>. With a <paramref name="featureSlot"/>,
        /// displays without that feature are left alone instead of counting as failures.
        /// </summary>
        private bool ForEachDisplay(Func<IntPtr, IntPtr, bool> action, int featureSlot = 0)
        {
            IntPtr dispSvc = IntPtr.Zero;
            IntPtr list = IntPtr.Zero;
            try
            {
                if (GetVtbl<GetOutPtrDel>(_system, 3)(_system, out dispSvc) > LastSuccessCode || dispSvc == IntPtr.Zero)
                    return false;
                if (GetVtbl<GetOutPtrDel>(dispSvc, 4)(dispSvc, out list) > LastSuccessCode || list == IntPtr.Zero)
                    return false;

                uint count = GetVtbl<ListSizeDel>(list, 3)(list);
                int processed = 0;
                bool allOk = true;
                for (uint i = 0; i < count; i++)
                {
                    IntPtr disp = IntPtr.Zero;
                    try
                    {
                        if (GetVtbl<ListAtDel>(list, 7)(list, i, out disp) > LastSuccessCode || disp == IntPtr.Zero) return false;
                        if (featureSlot > 0 && !WithFeature(dispSvc, featureSlot, disp, _ => true)) continue;
                        processed++;
                        if (!action(dispSvc, disp)) allOk = false;
                    }
                    finally
                    {
                        SafeRelease(ref disp);
                    }
                }
                return processed > 0 && allOk;
            }
            catch
            {
                return false;
            }
            finally
            {
                SafeRelease(ref list);
                SafeRelease(ref dispSvc);
            }
        }

        /// <summary>Same rules as <see cref="ForEachDisplay"/>, for graphics cards.</summary>
        private bool ForEachGpu(Func<IntPtr, IntPtr, IntPtr, bool> action, int featureSlot = 0)
        {
            IntPtr gpus = IntPtr.Zero;
            IntPtr s3d = IntPtr.Zero;
            IntPtr s3d1 = IntPtr.Zero;
            try
            {
                if (GetVtbl<GetOutPtrDel>(_system, 1)(_system, out gpus) > LastSuccessCode || gpus == IntPtr.Zero) return false;
                if (GetVtbl<GetOutPtrDel>(_system, 7)(_system, out s3d) > LastSuccessCode || s3d == IntPtr.Zero) return false;
                GetVtbl<QueryIfaceDel>(s3d, 2)(s3d, "IADLX3DSettingsServices1", out s3d1);

                uint count = GetVtbl<ListSizeDel>(gpus, 3)(gpus);
                int processed = 0;
                bool allOk = true;
                for (uint i = 0; i < count; i++)
                {
                    IntPtr gpu = IntPtr.Zero;
                    try
                    {
                        if (GetVtbl<ListAtDel>(gpus, 7)(gpus, i, out gpu) > LastSuccessCode || gpu == IntPtr.Zero) return false;
                        if (featureSlot > 0 && !WithFeature(s3d, featureSlot, gpu, _ => true)) continue;
                        processed++;
                        if (!action(s3d, s3d1, gpu)) allOk = false;
                    }
                    finally
                    {
                        SafeRelease(ref gpu);
                    }
                }
                return processed > 0 && allOk;
            }
            catch
            {
                return false;
            }
            finally
            {
                SafeRelease(ref s3d1);
                SafeRelease(ref s3d);
                SafeRelease(ref gpus);
            }
        }

        private static bool WithFeature(IntPtr svc, int slot, IntPtr target, Func<IntPtr, bool> body, bool requireSupported = true, bool optional = false)
        {
            IntPtr obj = IntPtr.Zero;
            try
            {
                int rc = target == IntPtr.Zero
                    ? GetVtbl<GetOutPtrDel>(svc, slot)(svc, out obj)
                    : GetVtbl<GetGpuOutPtrDel>(svc, slot)(svc, target, out obj);
                if (rc > LastSuccessCode || obj == IntPtr.Zero) return optional;
                if (requireSupported && (GetVtbl<GetBoolDel>(obj, 3)(obj, out byte sup) > LastSuccessCode || sup == 0)) return optional;
                return body(obj);
            }
            finally { SafeRelease(ref obj); }
        }

        // A failed getter invalidates the capture. Never save a guessed "off" or zero.
        private static bool ReadEnabled(IntPtr obj) =>
            GetVtbl<GetBoolDel>(obj, 4)(obj, out byte value) <= LastSuccessCode ? value != 0 : throw new InvalidOperationException("ADLX IsEnabled failed.");

        private static int ReadInt(IntPtr obj, int slot) =>
            GetVtbl<GetIntDel>(obj, slot)(obj, out int value) <= LastSuccessCode ? value : throw new InvalidOperationException("ADLX setting read failed.");

        private static void ReadBoolTriplet(IntPtr svc, int slot, IntPtr target, out bool supported, out bool enabled)
        {
            bool en = false;
            supported = WithFeature(svc, slot, target, obj =>
            {
                en = ReadEnabled(obj);
                return true;
            });
            enabled = en;
        }

        // SetEnabled is slot 5 on most features; on Chill and Boost that slot reads a range instead.
        private const int ChillSetEnabled = 8;
        private const int BoostSetEnabled = 7;

        private static bool SetBoolIfSupported(IntPtr svc, int slot, IntPtr target, bool enable, bool optional = false, int setSlot = 5) =>
            WithFeature(svc, slot, target, obj => GetVtbl<SetBoolDel>(obj, setSlot)(obj, (byte)(enable ? 1 : 0)) <= LastSuccessCode, optional: optional);

        private static void ReadIntIfSupported(IntPtr svc, int getterSlot, IntPtr target, int getSlot, out bool supported, out int value)
        {
            int val = 0;
            supported = WithFeature(svc, getterSlot, target, obj =>
            {
                val = ReadInt(obj, getSlot);
                return true;
            });
            value = val;
        }

        private static bool SetIntIfSupported(IntPtr svc, int getterSlot, IntPtr target, int setSlot, int value) =>
            WithFeature(svc, getterSlot, target, obj => GetVtbl<SetIntDel>(obj, setSlot)(obj, value) <= LastSuccessCode);

        private static void ReadChill(IntPtr s3d, IntPtr gpu, AmdAdlxGroupBackup b) =>
            WithFeature(s3d, 4, gpu, obj =>
            {
                b.ChillSupported = true;
                b.ChillEnabled = ReadEnabled(obj);
                b.ChillMinFps = ReadInt(obj, 6);
                b.ChillMaxFps = ReadInt(obj, 7);
                return true;
            });

        private static bool RestoreChill(IntPtr s3d, IntPtr gpu, AmdAdlxGroupBackup b) =>
            WithFeature(s3d, 4, gpu, obj =>
            {
                bool ok = true;
                if (b.ChillMinFps > 0) ok &= GetVtbl<SetIntDel>(obj, 9)(obj, b.ChillMinFps) <= LastSuccessCode;
                if (b.ChillMaxFps > 0) ok &= GetVtbl<SetIntDel>(obj, 10)(obj, b.ChillMaxFps) <= LastSuccessCode;
                ok &= GetVtbl<SetBoolDel>(obj, ChillSetEnabled)(obj, (byte)(b.ChillEnabled ? 1 : 0)) <= LastSuccessCode;
                return ok;
            }, requireSupported: false);

        private static void ReadBoost(IntPtr s3d, IntPtr gpu, AmdAdlxGroupBackup b) =>
            WithFeature(s3d, 5, gpu, obj =>
            {
                b.BoostSupported = true;
                b.BoostEnabled = ReadEnabled(obj);
                b.BoostResolution = ReadInt(obj, 6);
                return true;
            });

        private static bool RestoreBoost(IntPtr s3d, IntPtr gpu, AmdAdlxGroupBackup b) =>
            WithFeature(s3d, 5, gpu, obj =>
            {
                bool ok = true;
                if (b.BoostResolution > 0) ok &= GetVtbl<SetIntDel>(obj, 8)(obj, b.BoostResolution) <= LastSuccessCode;
                ok &= GetVtbl<SetBoolDel>(obj, BoostSetEnabled)(obj, (byte)(b.BoostEnabled ? 1 : 0)) <= LastSuccessCode;
                return ok;
            }, requireSupported: false);

        private static void ReadFrtc(IntPtr s3d, IntPtr gpu, AmdAdlxGroupBackup b) =>
            WithFeature(s3d, 9, gpu, obj =>
            {
                b.FrtcSupported = true;
                b.FrtcEnabled = ReadEnabled(obj);
                b.FrtcFps = ReadInt(obj, 6);
                return true;
            });

        private static bool SetFrtcIfSupported(IntPtr s3d, IntPtr gpu, bool enable, int fps) =>
            WithFeature(s3d, 9, gpu, obj =>
            {
                bool ok = true;
                if (fps > 0) ok &= GetVtbl<SetIntDel>(obj, 8)(obj, fps) <= LastSuccessCode;
                ok &= GetVtbl<SetBoolDel>(obj, 7)(obj, (byte)(enable ? 1 : 0)) <= LastSuccessCode;
                return ok;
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

        private static bool SetAnisotropicIfSupported(IntPtr s3d, IntPtr gpu, bool enable, int level) =>
            WithFeature(s3d, 12, gpu, obj =>
            {
                bool ok = true;
                if (level > 0) ok &= GetVtbl<SetIntDel>(obj, 7)(obj, level) <= LastSuccessCode;
                ok &= GetVtbl<SetBoolDel>(obj, 6)(obj, (byte)(enable ? 1 : 0)) <= LastSuccessCode;
                return ok;
            });

        public void Dispose()
        {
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
