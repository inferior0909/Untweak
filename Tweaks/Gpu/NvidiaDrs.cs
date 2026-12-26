using System;
using System.Runtime.InteropServices;
using Untweak.Models;
using Untweak.SystemCheck;

namespace Untweak.Tweaks.Gpu
{
    /// <summary>
    /// Pure 64-bit P/Invoke wrapper over driver-provided nvapi64.dll DRS (Driver Settings) API.
    /// Zero third-party binaries shipped. Exact struct layout verified against NVIDIA/nvapi nvapi.h.
    /// </summary>
    public sealed class NvidiaDrs : IDisposable
    {
        public const int NVAPI_OK = 0;
        public const int NVAPI_SETTING_NOT_FOUND = -160;

        // Verified nvapi_QueryInterface hash IDs
        private const uint ID_NvAPI_Initialize = 0x0150E828;
        private const uint ID_NvAPI_Unload = 0xD22BDD7E;
        private const uint ID_NvAPI_DRS_CreateSession = 0x0694D52E;
        private const uint ID_NvAPI_DRS_DestroySession = 0xDAD9CFF8;
        private const uint ID_NvAPI_DRS_LoadSettings = 0x375DBD6B;
        private const uint ID_NvAPI_DRS_SaveSettings = 0xFCBC7E14;
        private const uint ID_NvAPI_DRS_GetBaseProfile = 0xDA8466A0;
        private const uint ID_NvAPI_DRS_GetSetting = 0x73BF8338;
        private const uint ID_NvAPI_DRS_SetSetting = 0x577DD202;
        private const uint ID_NvAPI_DRS_RestoreProfileDefaultSetting = 0x53F0381E;
        private const uint ID_NvAPI_DRS_DeleteProfileSetting = 0xE4A26362;
        private const uint ID_NvAPI_DISP_GetDisplayIdByDisplayName = 0xAE457190;
        private const uint ID_NvAPI_Disp_GetVRRInfo = 0xDF8FDA57;

        // Verified DRS Setting IDs
        public const uint SET_SHADER_CACHE_ENABLE = 0x00198FFF;
        public const uint SET_SHADER_CACHE_MAX_SIZE = 0x00AC8497;
        public const uint SET_PRERENDER_LIMIT = 0x007BA09E;
        public const uint SET_ULL_CPL_STATE = 0x0005F543;
        public const uint SET_ULL_ENABLED = 0x10835000;
        public const uint SET_POWER_MGMT_MODE = 0x1057EB71;
        public const uint SET_VSYNC_MODE = 0x00A879CF;
        public const uint SET_VSYNC_TEAR_CONTROL = 0x005A375C;
        public const uint SET_MAX_FRAME_RATE = 0x10835002;
        public const uint SET_VRR_MODE = 0x1194F158;
        public const uint SET_GSYNC_GLOBAL_FEATURE = 0x1094F157;
        public const uint SET_GSYNC_APP_MODE = 0x1094F1F7;
        public const uint SET_AF_MODE = 0x10D2BB16;
        public const uint SET_AF_LEVEL = 0x101E61A9;
        public const uint SET_FXAA = 0x1074C972;
        public const uint SET_TEXTURE_QUALITY = 0x00CE2691;
        public const uint SET_THREADED_OPT = 0x20C1221E;
        public const uint SET_REFRESH_RATE_OVERRIDE = 0x0064B541;
        public const uint SET_VULKAN_PRESENT = 0x20D690F8;

        // Verified Setting Values (from NVIDIA/nvapi NvApiDriverSettings.h)
        public const uint VAL_SHADER_CACHE_DISABLED = 0x00000000;
        public const uint VAL_SHADER_CACHE_128MB = 0x00000080;
        public const uint VAL_SHADER_CACHE_256MB = 0x00000100;
        public const uint VAL_SHADER_CACHE_512MB = 0x00000200;
        public const uint VAL_SHADER_CACHE_1GB = 0x00000400;
        public const uint VAL_SHADER_CACHE_5GB = 0x00001400;
        public const uint VAL_SHADER_CACHE_10GB = 0x00002800;
        public const uint VAL_SHADER_CACHE_100GB = 0x00019000;
        public const uint VAL_SHADER_CACHE_UNLIMITED = 0xFFFFFFFF;
        public const uint VAL_POWER_ADAPTIVE = 0x00000000;
        public const uint VAL_POWER_MAX_PERF = 0x00000001;
        public const uint VAL_POWER_OPTIMAL = 0x00000005;
        public const uint VAL_VSYNC_PASSIVE = 0x60925292;
        public const uint VAL_VSYNC_FORCE_OFF = 0x08416747;
        public const uint VAL_VSYNC_FORCE_ON = 0x47814940;
        public const uint VAL_VSYNC_FLIPINTERVAL2 = 0x32610244;
        public const uint VAL_VSYNC_FAST = 0x18888888;
        public const uint VAL_VSYNC_TEAR_STANDARD = 0x96861077;
        public const uint VAL_VSYNC_TEAR_ADAPTIVE = 0x99941284;
        public const uint VAL_TEX_QUALITY_HIGH_QUALITY = 0xFFFFFFF6;
        public const uint VAL_TEX_QUALITY_QUALITY = 0x00000000;
        public const uint VAL_TEX_QUALITY_PERF = 0x0000000A;
        public const uint VAL_TEX_QUALITY_HIGH_PERF = 0x00000014;
        public const uint VAL_THREADED_OPT_ENABLE = 0x00000001;
        public const uint VAL_THREADED_OPT_DISABLE = 0x00000002;
        public const uint VAL_REFRESH_RATE_APP = 0x00000000;
        public const uint VAL_REFRESH_RATE_HIGHEST = 0x00000001;
        public const uint VAL_VK_PRESENT_NATIVE = 0x00000000;
        public const uint VAL_VK_PRESENT_DXGI = 0x00000001;
        public const uint VAL_VK_PRESENT_AUTO = 0x00000002;

        public const uint NVDRS_DWORD_TYPE = 0;

        // NVDRS_SETTING_V1: 4 + 4096 + 4*5 + 4100 + 4100 = 12320 (0x3020)
        // MAKE_NVAPI_VERSION(NVDRS_SETTING_V1, 1) = 0x00013020
        public const uint NVDRS_SETTING_VER = (1u << 16) | 12320u;

        // NV_GET_VRR_INFO_V1: 4 + 4 + 16 = 24
        public const uint NV_GET_VRR_INFO_VER = (1u << 16) | 24u;

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        public struct NVDRS_SETTING_V1
        {
            public uint version;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4096)]
            public byte[] settingName; // NvAPI_UnicodeString (2048 wchar_t)
            public uint settingId;
            public uint settingType;
            public uint settingLocation;
            public uint isCurrentPredefined;
            public uint isPredefinedValid;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4100)]
            public byte[] predefinedValue; // max(4, 4+4096, 4096, 8, 4) = 4100
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4100)]
            public byte[] currentValue;

            public static NVDRS_SETTING_V1 Create(uint id = 0) => new NVDRS_SETTING_V1
            {
                version = NVDRS_SETTING_VER,
                settingName = new byte[4096],
                settingId = id,
                settingType = NVDRS_DWORD_TYPE,
                predefinedValue = new byte[4100],
                currentValue = new byte[4100]
            };

            public uint CurrentDword
            {
                get => BitConverter.ToUInt32(currentValue, 0);
                set => Array.Copy(BitConverter.GetBytes(value), 0, currentValue, 0, 4);
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        public struct NV_GET_VRR_INFO_V1
        {
            public uint version;
            public uint flags; // bit0=bIsVRREnabled, bit1=bIsVRRPossible, bit2=bIsVRRRequested, bit3=bIsVRRIndicatorEnabled, bit4=bIsDisplayInVRRMode
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
            public uint[] reservedEx;

            public bool IsVRRPossible => (flags & 0x02u) != 0;
            public static NV_GET_VRR_INFO_V1 Create() => new NV_GET_VRR_INFO_V1 { version = NV_GET_VRR_INFO_VER, reservedEx = new uint[4] };
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr QueryInterfaceDel(uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitDel();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int UnloadDel();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CreateSessionDel(out IntPtr hSession);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DestroySessionDel(IntPtr hSession);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int LoadSettingsDel(IntPtr hSession);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SaveSettingsDel(IntPtr hSession);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetBaseProfileDel(IntPtr hSession, out IntPtr hProfile);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetSettingDel(IntPtr hSession, IntPtr hProfile, uint settingId, ref NVDRS_SETTING_V1 setting);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetSettingDel(IntPtr hSession, IntPtr hProfile, ref NVDRS_SETTING_V1 setting);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int RestoreDefaultDel(IntPtr hSession, IntPtr hProfile, uint settingId);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeleteSettingDel(IntPtr hSession, IntPtr hProfile, uint settingId);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetDisplayIdByNameDel([MarshalAs(UnmanagedType.LPStr)] string displayName, out uint displayId);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetVrrInfoDel(uint displayId, ref NV_GET_VRR_INFO_V1 vrrInfo);

        private IntPtr _lib;
        private IntPtr _session;
        private IntPtr _baseProfile;
        private bool _initialized;

        private UnloadDel? _unload;
        private DestroySessionDel? _destroySession;
        private SaveSettingsDel? _saveSettings;
        private GetSettingDel _getSetting = null!;
        private SetSettingDel _setSetting = null!;
        private RestoreDefaultDel? _restoreDefault;
        private DeleteSettingDel? _deleteSetting;
        private GetDisplayIdByNameDel? _getDisplayIdByName;
        private GetVrrInfoDel? _getVrrInfo;

        public static int GetSettingStructSize() => Marshal.SizeOf<NVDRS_SETTING_V1>();

        public static int GetVrrInfoStructSize() => Marshal.SizeOf<NV_GET_VRR_INFO_V1>();

        public static NvidiaDrs? Open()
        {
            try
            {
                IntPtr lib = NativeMethods.LoadLibrary("nvapi64.dll");
                if (lib == IntPtr.Zero) return null;

                IntPtr pQi = NativeMethods.GetProcAddress(lib, "nvapi_QueryInterface");
                if (pQi == IntPtr.Zero)
                {
                    NativeMethods.FreeLibrary(lib);
                    return null;
                }

                var qi = Marshal.GetDelegateForFunctionPointer<QueryInterfaceDel>(pQi);
                T? Bind<T>(uint id) where T : class
                {
                    IntPtr p = qi(id);
                    return p == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(p);
                }

                var init = Bind<InitDel>(ID_NvAPI_Initialize);
                var unload = Bind<UnloadDel>(ID_NvAPI_Unload);
                var createSess = Bind<CreateSessionDel>(ID_NvAPI_DRS_CreateSession);
                var destroySess = Bind<DestroySessionDel>(ID_NvAPI_DRS_DestroySession);
                var load = Bind<LoadSettingsDel>(ID_NvAPI_DRS_LoadSettings);
                var save = Bind<SaveSettingsDel>(ID_NvAPI_DRS_SaveSettings);
                var getBase = Bind<GetBaseProfileDel>(ID_NvAPI_DRS_GetBaseProfile);
                var getSet = Bind<GetSettingDel>(ID_NvAPI_DRS_GetSetting);
                var setSet = Bind<SetSettingDel>(ID_NvAPI_DRS_SetSetting);
                var restoreDef = Bind<RestoreDefaultDel>(ID_NvAPI_DRS_RestoreProfileDefaultSetting);
                var delSet = Bind<DeleteSettingDel>(ID_NvAPI_DRS_DeleteProfileSetting);
                var getDispId = Bind<GetDisplayIdByNameDel>(ID_NvAPI_DISP_GetDisplayIdByDisplayName);
                var getVrrInfo = Bind<GetVrrInfoDel>(ID_NvAPI_Disp_GetVRRInfo);

                if (init == null || createSess == null || load == null || getBase == null || getSet == null || setSet == null)
                {
                    NativeMethods.FreeLibrary(lib);
                    return null;
                }

                var drs = new NvidiaDrs
                {
                    _lib = lib,
                    _unload = unload,
                    _destroySession = destroySess,
                    _saveSettings = save,
                    _getSetting = getSet,
                    _setSetting = setSet,
                    _restoreDefault = restoreDef,
                    _deleteSetting = delSet,
                    _getDisplayIdByName = getDispId,
                    _getVrrInfo = getVrrInfo
                };

                if (init() != NVAPI_OK) { drs.Dispose(); return null; }
                drs._initialized = true;

                if (createSess(out drs._session) != NVAPI_OK) { drs.Dispose(); return null; }
                if (load(drs._session) != NVAPI_OK) { drs.Dispose(); return null; }
                if (getBase(drs._session, out drs._baseProfile) != NVAPI_OK) { drs.Dispose(); return null; }

                return drs;
            }
            catch
            {
                return null;
            }
        }

        public NvDrsBackupEntry CaptureSetting(uint settingId)
        {
            var entry = new NvDrsBackupEntry { SettingId = settingId };
            entry.Found = TryReadDword(settingId, out uint value, out bool predefined);
            entry.WasPredefined = predefined;
            entry.U32Value = value;
            return entry;
        }

        public bool TryReadDword(uint settingId, out uint value, out bool isPredefined)
        {
            value = 0;
            isPredefined = false;
            var s = NVDRS_SETTING_V1.Create(settingId);
            if (_getSetting(_session, _baseProfile, settingId, ref s) != NVAPI_OK) return false;
            value = s.CurrentDword;
            isPredefined = s.isCurrentPredefined != 0;
            return true;
        }

        public int SetDword(uint settingId, uint value)
        {
            var s = NVDRS_SETTING_V1.Create(settingId);
            s.CurrentDword = value;
            return _setSetting(_session, _baseProfile, ref s);
        }

        /// <summary>
        /// Checks whether the current driver accepts writes to a DRS setting ID in-memory.
        /// Caller must only use this on a read-only session that is never saved.
        /// </summary>
        public bool ProbeSettingWritableInMemory(uint settingId) => SetDword(settingId, 0) == NVAPI_OK;

        public int DeleteOrRestoreDefault(uint settingId) =>
            _deleteSetting?.Invoke(_session, _baseProfile, settingId)
                ?? _restoreDefault?.Invoke(_session, _baseProfile, settingId) ?? -1;

        public int RestoreSetting(NvDrsBackupEntry entry)
        {
            // Setting was not explicitly set originally -> delete override (never write 0!)
            int rc = !entry.Found ? DeleteOrRestoreDefault(entry.SettingId)
                : entry.WasPredefined ? _restoreDefault?.Invoke(_session, _baseProfile, entry.SettingId) ?? -1
                : SetDword(entry.SettingId, entry.U32Value);
            // No override left to remove, or a newer driver dropped the setting: nothing to restore.
            return rc == NVAPI_SETTING_NOT_FOUND ? NVAPI_OK : rc;
        }

        public int Save() => _saveSettings?.Invoke(_session) ?? -1;

        public bool IsAnyVrrSupported()
        {
            if (!_initialized || _getDisplayIdByName == null || _getVrrInfo == null) return false;
            try
            {
                uint cb = (uint)Marshal.SizeOf<NativeMethods.DISPLAY_DEVICEW>();
                for (uint i = 0; ; i++)
                {
                    var dd = new NativeMethods.DISPLAY_DEVICEW { cb = cb };
                    if (!NativeMethods.EnumDisplayDevicesW(null, i, ref dd, 0))
                        break;
                    if ((dd.StateFlags & NativeMethods.DISPLAY_DEVICE_ACTIVE) == 0)
                        continue;
                    if (string.IsNullOrEmpty(dd.DeviceName))
                        continue;

                    if (_getDisplayIdByName(dd.DeviceName, out uint did) != NVAPI_OK)
                        continue;

                    var info = NV_GET_VRR_INFO_V1.Create();
                    if (_getVrrInfo(did, ref info) == NVAPI_OK && info.IsVRRPossible)
                        return true;
                }
            }
            catch
            {
                return false;
            }
            return false;
        }

        public bool IsGsyncEnabled()
        {
            if (TryReadDword(SET_VRR_MODE, out var vrr, out _) && vrr > 0) return true;
            if (TryReadDword(SET_GSYNC_GLOBAL_FEATURE, out var gsync, out _) && gsync > 0) return true;
            if (TryReadDword(SET_GSYNC_APP_MODE, out var appMode, out _) && appMode > 0) return true;
            return false;
        }

        public void Dispose()
        {
            if (_session != IntPtr.Zero)
            {
                try { _destroySession?.Invoke(_session); } catch { }
                _session = IntPtr.Zero;
            }
            _baseProfile = IntPtr.Zero;
            if (_initialized)
            {
                try { _unload?.Invoke(); } catch { }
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
