using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Untweak.Localization;
using Untweak.Models;
using static Untweak.Models.TweakOperationLog;
using Untweak.SystemCheck;
using Untweak.Tweaks.Gpu;
using Untweak.Tweaks.Windows;

namespace Untweak.Backup
{
    public static class ElevationWorker
    {
        private static bool NeedsAdmin(string id) => GpuTweaks.IsGpuTweakId(id) || WindowsTweaks.RequiresAdmin(id);

        public static WorkerResponse Execute(WorkerRequest req, out bool canceledUac)
        {
            canceledUac = false;
            var logs = new List<TweakOperationLog>();
            if (req.Action == "restore_all")
            {
                try
                {
                    var snapshot = BackupStore.LoadStrict(req.BackupFilePath);
                    req.TweakIds = BackupStore.RestoreAllIds(snapshot, SystemChecker.RunAll(Loc.IsChinese(req.Language)), logs);
                }
                catch (Exception ex) { return Failed(req, ex.Message); }
            }

            if (SystemChecker.IsProcessElevated())
            {
                var response = ExecuteInProcess(req);
                if (logs.Count == 0) return response;
                logs.AddRange(response.Logs);
                return ToResponse(logs);
            }
            if (req.Action != "apply" && req.Action != "restore" && req.Action != "restore_all")
                return RunElevated(req, out canceledUac);

            return ExecuteSplit(req, RunElevated, ExecuteInProcess, out canceledUac, logs);
        }

        internal delegate WorkerResponse AdminRunner(WorkerRequest request, out bool canceledUac);

        internal static WorkerResponse ExecuteSplit(WorkerRequest req, AdminRunner runAdmin,
            Func<WorkerRequest, WorkerResponse> runUser, out bool canceledUac, List<TweakOperationLog>? logs = null)
        {
            canceledUac = false;
            logs ??= new List<TweakOperationLog>();
            // The elevated process may run as another account (a standard user typing an admin's password),
            // so per-user settings stay in this process. Admin items go first: canceling UAC changes nothing.
            var admin = SelectItems(req, needsAdmin: true);
            if (admin.TweakIds.Count + admin.TweakValues.Count > 0)
            {
                var resp = runAdmin(admin, out canceledUac);
                if (canceledUac) return resp;
                if (resp.CancelAll) return Failed(req, resp.Logs.FirstOrDefault()?.Message ?? string.Empty);
                logs.AddRange(resp.Logs);
            }
            logs.AddRange(runUser(SelectItems(req, needsAdmin: false)).Logs);
            return ToResponse(logs);
        }

        internal static WorkerRequest SelectItems(WorkerRequest req, bool needsAdmin) => new WorkerRequest
        {
            Action = req.Action,
            TweakIds = req.TweakIds.Where(id => NeedsAdmin(id) == needsAdmin).ToList(),
            TweakValues = req.TweakValues.Where(kv => NeedsAdmin(kv.Key) == needsAdmin)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase),
            Language = req.Language,
            BackupFilePath = req.BackupFilePath
        };

        internal static string ComputeSha256Hex(byte[] data)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        internal static bool IsValidSha256Hex(string? s) => s is { Length: 64 } && s.All(Uri.IsHexDigit);

        internal static WorkerResponse ConfirmResponse(WorkerRequest req, WorkerResponse? response)
        {
            if (response != null && !string.IsNullOrWhiteSpace(response.RequestId) &&
                string.Equals(req.RequestId, response.RequestId, StringComparison.Ordinal)) return response;
            return Failed(req, Loc.IsChinese(req.Language)
                ? "操作结果未确认，已保留备份。" : "Operation result unconfirmed. Backup kept.");
        }

        private static WorkerResponse RunElevated(WorkerRequest req, out bool canceledUac)
        {
            canceledUac = false;
            string reqPath = Path.Combine(Path.GetTempPath(), $"untweak_req_{Guid.NewGuid():N}.json");
            string resPath = Path.Combine(Path.GetTempPath(), $"untweak_res_{Guid.NewGuid():N}.json");

            try
            {
                byte[] reqBytes = JsonFile.ToBytes(req);
                string reqHash = ComputeSha256Hex(reqBytes);
                JsonFile.SaveBytesAtomic(reqPath, reqBytes);
                string exePath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = $"--worker \"{reqPath}\" \"{resPath}\" \"{reqHash}\"",
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                if (proc == null)
                    return Failed(req, "Failed to start elevated worker.");
                proc.WaitForExit();
                WorkerResponse? response;
                try { response = JsonFile.Read<WorkerResponse>(resPath); }
                catch (Exception) { response = null; }
                var confirmed = ConfirmResponse(req, response);
                if (req.Action is "restore" or "restore_all")
                    foreach (var log in confirmed.Logs)
                        if (log.Success && req.TweakIds.Contains(log.TweakId))
                            BackupStore.RemoveRecord(log.TweakId, req.BackupFilePath);
                return confirmed;
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                canceledUac = true;
                return Failed(req, "UAC canceled.");
            }
            catch (Exception ex)
            {
                return Failed(req, ex.Message);
            }
            finally
            {
                JsonFile.TryDelete(reqPath);
                JsonFile.TryDelete(resPath);
            }
        }

        // The elevated process writes where its command line says, so accept only the files this app names
        internal static bool ValidWorkerPaths(string reqPath, string resPath)
        {
            const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
            bool Matches(string path, string prefix)
            {
                string name = Path.GetFileName(path);
                return name.StartsWith(prefix, cmp) && name.EndsWith(".json", cmp) &&
                    path.IndexOf(':', Path.GetPathRoot(path).Length) < 0;
            }

            return Matches(reqPath, "untweak_req_") && Matches(resPath, "untweak_res_") &&
                string.Equals(Path.GetDirectoryName(reqPath), Path.GetDirectoryName(resPath), cmp);
        }

        // Any profile is fine: the caller's may differ from the elevated account's
        internal static bool ValidBackupPath(string path) =>
            Path.GetFullPath(path).EndsWith(@"\Untweak\backup_snapshot.json", StringComparison.OrdinalIgnoreCase);

        public static int RunWorkerMain(string reqPath, string resPath, string expectedHash)
        {
            try
            {
                reqPath = Path.GetFullPath(reqPath);
                resPath = Path.GetFullPath(resPath);
                if (!ValidWorkerPaths(reqPath, resPath) || !IsValidSha256Hex(expectedHash)) return 2;
                byte[] rawBytes = File.ReadAllBytes(reqPath);
                if (!string.Equals(ComputeSha256Hex(rawBytes), expectedHash, StringComparison.OrdinalIgnoreCase)) return 2;
                // Reopening the file would let a replacement bypass the hash check.
                var req = JsonFile.FromBytes<WorkerRequest>(rawBytes);
                if (req == null || !ValidBackupPath(req.BackupFilePath)) return 2;
                // Restore removes undo records. Work on a copy until the caller confirms the response.
                string? copy = null;
                WorkerResponse resp;
                try
                {
                    if (req.Action is "restore" or "restore_all")
                    {
                        copy = Path.Combine(Path.GetTempPath(), $"untweak_restore_{Guid.NewGuid():N}.json");
                        BackupStore.Save(BackupStore.LoadStrict(req.BackupFilePath), copy);
                        req.BackupFilePath = copy;
                    }
                    resp = ExecuteInProcess(req);
                }
                finally { if (copy != null) JsonFile.TryDelete(copy); }
                resp.RequestId = req.RequestId;
                JsonFile.SaveAtomic(resPath, resp);
                return resp.Success ? 0 : 1;
            }
            catch
            {
                return 3;
            }
        }

        public static WorkerResponse ExecuteInProcess(WorkerRequest req)
        {
            bool zh = Loc.IsChinese(req.Language);
            string? backupPath = string.IsNullOrWhiteSpace(req.BackupFilePath) ? null : req.BackupFilePath;
            var logs = new List<TweakOperationLog>();

            // One item throwing must neither stop the rest nor vanish from the results.
            void Run(string id, Func<TweakOperationLog> action)
            {
                try { logs.Add(action()); }
                catch (Exception ex) { logs.Add(Fail(id, ex.Message)); }
            }

            switch (req.Action)
            {
                case "create_restore_point":
                    logs.Add(RestorePointService.CreateRestorePoint(zh));
                    break;
                case "enable_trim":
                    Run("enable_trim", () => EnableTrim(zh));
                    break;
                case "apply":
                    SystemProfile? profile = null;
                    List<TweakDescriptor>? windows = null, gpu = null;
                    var changes = req.TweakValues.ToList();
                    if (req.TweakValues.ContainsKey(GpuTweaks.IdAmdVsync) && req.TweakValues.ContainsKey(GpuTweaks.IdAmdEnhancedSync))
                    {
                        try
                        {
                            profile = SystemChecker.RunAll(zh);
                            gpu = GpuTweaks.BuildDescriptors(profile);
                            var conflict = PrepareAmdSync(req, gpu, changes, zh, out bool preSavePair);
                            if (conflict != null) return conflict;
                            // VSync's backup also needs the original Enhanced Sync state.
                            if (preSavePair)
                                GpuTweaks.EnsureAmdBackupsSaved(new[] { GpuTweaks.IdAmdEnhancedSync, GpuTweaks.IdAmdVsync }, backupPath);
                        }
                        catch (Exception ex) { return Failed(req, ex.Message); }
                    }
                    foreach (var kv in changes)
                        Run(kv.Key, () =>
                        {
                            profile ??= SystemChecker.RunAll(zh);
                            bool isWindows = WindowsTweaks.IsWindowsTweakId(kv.Key);
                            var items = isWindows ? (windows ??= WindowsTweaks.BuildDescriptors(profile))
                                                  : (gpu ??= GpuTweaks.BuildDescriptors(profile));
                            if (!Accepts(items.Find(t => t.Id == kv.Key), kv.Value))
                                return Fail(kv.Key, zh ? "此设置不可用或所选值无效。" : "Setting unavailable or invalid value.");
                            return isWindows ? WindowsTweaks.Apply(kv.Key, kv.Value, profile, zh, backupPath)
                                             : GpuTweaks.Apply(kv.Key, kv.Value, zh, backupPath);
                        });
                    break;
                case "restore":
                case "restore_all":
                    foreach (var id in req.TweakIds)
                        Run(id, () => WindowsTweaks.IsWindowsTweakId(id)
                            ? WindowsTweaks.Restore(id, zh, backupPath, req.Action == "restore_all")
                            : GpuTweaks.Restore(id, zh, backupPath, req.Action == "restore_all"));
                    break;
                default:
                    return Failed(req, zh ? "无法识别此操作。" : "Unknown action.");
            }
            return ToResponse(logs);
        }

        internal static WorkerResponse? PrepareAmdSync(WorkerRequest req, List<TweakDescriptor> items,
            List<KeyValuePair<string, string>> changes, bool zh, out bool preSavePair)
        {
            preSavePair = false;
            int vsync = changes.FindIndex(kv => kv.Key == GpuTweaks.IdAmdVsync);
            int enhanced = changes.FindIndex(kv => kv.Key == GpuTweaks.IdAmdEnhancedSync);
            if (vsync < 0 || enhanced < 0) return null;

            string value = changes[enhanced].Value?.ToLowerInvariant() ?? "";
            changes[enhanced] = new KeyValuePair<string, string>(GpuTweaks.IdAmdEnhancedSync, value);
            if (!Accepts(items.Find(t => t.Id == GpuTweaks.IdAmdVsync), changes[vsync].Value) ||
                !Accepts(items.Find(t => t.Id == GpuTweaks.IdAmdEnhancedSync), value)) return null;

            if (value == "true")
            {
                var conflict = Failed(req, zh
                    ? "「等待垂直刷新」与「Radeon Enhanced Sync」在 AMD 驱动中互斥，不能在修改「等待垂直刷新」的同时开启 Radeon Enhanced Sync。本次操作已取消，请只改其中一项，或先关闭 Radeon Enhanced Sync。"
                    : "Wait for Vertical Refresh and Radeon Enhanced Sync are mutually exclusive in AMD drivers; you cannot enable Radeon Enhanced Sync while changing Wait for Vertical Refresh. No changes were applied; change only one, or turn off Radeon Enhanced Sync first.");
                conflict.CancelAll = true;
                return conflict;
            }

            preSavePair = value == "false";
            if (enhanced > vsync) (changes[vsync], changes[enhanced]) = (changes[enhanced], changes[vsync]);
            return null;
        }

        internal static bool Accepts(TweakDescriptor? item, string value) =>
            item != null && !item.IsLocked && item.ControlKind switch
            {
                TweakControlKind.Toggle => value is "true" or "false",
                TweakControlKind.Select => item.Options.Exists(o => o.Value == value),
                TweakControlKind.Slider => int.TryParse(value, out var speed) &&
                    speed is >= WindowsTweaks.MinMouseSpeed and <= WindowsTweaks.MaxMouseSpeed,
                TweakControlKind.FpsCap => int.TryParse(value, out var fps) &&
                    fps is 0 or >= GpuTweaks.MinFpsCap and <= GpuTweaks.MaxFpsCap,
                _ => false
            };

        private static WorkerResponse ToResponse(List<TweakOperationLog> logs) =>
            new WorkerResponse { Success = logs.All(l => l.Success), Logs = logs };

        /// <summary>Marks every requested item as failed; without logs the UI would count zero failures.</summary>
        internal static WorkerResponse Failed(WorkerRequest req, string error)
        {
            var ids = req.TweakIds.Concat(req.TweakValues.Keys).DefaultIfEmpty(req.Action);
            return ToResponse(ids.Select(id => Fail(id, error)).ToList());
        }

        private static TweakOperationLog EnableTrim(bool zh) =>
            WindowsTweaks.RunHidden("fsutil.exe", "behavior set disabledeletenotify NTFS 0", out _) == 0
                ? Ok("enable_trim", zh ? "已开启 SSD TRIM。" : "SSD TRIM enabled.")
                : Fail("enable_trim", zh ? "开启 TRIM 失败。" : "Failed to enable TRIM.");
    }
}
