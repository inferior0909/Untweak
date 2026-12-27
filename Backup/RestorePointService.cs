using System;
using Untweak.Models;
using static Untweak.Models.TweakOperationLog;
using Untweak.SystemCheck;
using Untweak.Tweaks.Windows;
using Microsoft.Win32;

namespace Untweak.Backup
{
    public static class RestorePointService
    {
        private const string SystemRestoreKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
        private const string FrequencyValue = "SystemRestorePointCreationFrequency";

        /// <summary>
        /// Creates a Windows System Restore Point (must run elevated).
        /// Temporarily overrides SystemRestorePointCreationFrequency=0 to avoid silent 24h throttling,
        /// and strictly restores the original registry state in finally.
        /// </summary>
        public static TweakOperationLog CreateRestorePoint(bool zh)
        {
            RegistryBackupEntry? oldFreq = null;
            TweakOperationLog? result = null;

            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var key = hklm.OpenSubKey(SystemRestoreKey, writable: false))
                {
                    if (key != null)
                    {
                        oldFreq = RegistryHelper.Capture(RegistryHive.LocalMachine, SystemRestoreKey, FrequencyValue);
                        RegistryHelper.SetDword(RegistryHive.LocalMachine, SystemRestoreKey, FrequencyValue, 0);
                    }
                }

                var info = new NativeMethods.RESTOREPOINTINFOW
                {
                    dwEventType = NativeMethods.BEGIN_SYSTEM_CHANGE,
                    dwRestorePtType = NativeMethods.MODIFY_SETTINGS,
                    llSequenceNumber = 0,
                    szDescription = "Untweak Backup"
                };

                if (!NativeMethods.SRSetRestorePointW(ref info, out var status) || status.nStatus != 0)
                {
                    string msg = status.nStatus == 1058
                        ? (zh ? "系统保护服务已禁用。请先点击「系统保护」为 C 盘启用保护。"
                              : "System Protection service is disabled. Open System Protection and enable it for C: first.")
                        : (zh ? $"创建还原点失败（错误码 {status.nStatus}）。请确认 C 盘已开启系统保护。"
                              : $"Failed to create restore point (code {status.nStatus}). Ensure System Protection is enabled for C:.");
                    result = Fail("restore_point", msg);
                }
                else
                {
                    long seq = status.llSequenceNumber;
                    info.dwEventType = NativeMethods.END_SYSTEM_CHANGE;
                    info.llSequenceNumber = seq;
                    info.szDescription = string.Empty;
                    result = NativeMethods.SRSetRestorePointW(ref info, out status) && status.nStatus == 0
                        ? Ok("restore_point", zh ? $"已创建系统还原点（编号 #{seq}）" : $"System Restore Point created (#{seq})")
                        : Fail("restore_point", zh ? $"无法完成还原点创建（错误码 {status.nStatus}）。" : $"Could not finalize restore point (code {status.nStatus}).");
                }
            }
            catch (Exception ex)
            {
                result = Fail("restore_point", (zh ? "创建还原点异常：" : "Restore point error: ") + ex.Message);
            }
            finally
            {
                if (oldFreq != null)
                {
                    try { RegistryHelper.Restore(oldFreq); }
                    catch (Exception ex)
                    {
                        result = Fail("restore_point", result?.Message + Environment.NewLine +
                            (zh ? "未能恢复还原点创建频率：" : "Could not restore the original creation frequency: ") + ex.Message);
                    }
                }
            }
            return result;
        }
    }
}
