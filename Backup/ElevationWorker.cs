using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Untweak.Models;
using static Untweak.Models.TweakOperationLog;
using Untweak.SystemCheck;
using Untweak.Tweaks.Gpu;
using Untweak.Tweaks.Windows;

namespace Untweak.Backup
{
    public static class ElevationWorker
    {
        private static bool NeedsAdmin(string id, string? value = null) =>
            GpuTweaks.IsGpuTweakId(id) || WindowsTweaks.RequiresAdmin(id, value);

        public static WorkerResponse Execute(WorkerRequest req, out bool canceledUac)
        {
            canceledUac = false;
            if (req.Action == "restore_all")
            {
                try { req.TweakIds = BackupStore.LoadStrict(req.BackupFilePath).Records.Keys.ToList(); }
                catch (Exception ex) { return Failed(req, ex.Message); }
                req.Action = "restore";
            }

            if (SystemChecker.IsProcessElevated())
                return ExecuteInProcess(req);
            if (req.Action != "apply" && req.Action != "restore")
                return RunElevated(req, out canceledUac);

            // The elevated process may run as another account (a standard user typing an admin's password),
            // so per-user settings stay in this process. Admin items go first: canceling UAC changes nothing.
            var admin = SelectItems(req, needsAdmin: true);
            var logs = new List<TweakOperationLog>();
            if (admin.TweakIds.Count + admin.TweakValues.Count > 0)
            {
                var resp = RunElevated(admin, out canceledUac);
                if (canceledUac) return resp;
                logs.AddRange(resp.Logs);
            }
            logs.AddRange(ExecuteInProcess(SelectItems(req, needsAdmin: false)).Logs);
            return ToResponse(logs);
        }

        internal static WorkerRequest SelectItems(WorkerRequest req, bool needsAdmin) => new WorkerRequest
        {
            Action = req.Action,
            TweakIds = req.TweakIds.Where(id => NeedsAdmin(id) == needsAdmin).ToList(),
            TweakValues = req.TweakValues.Where(kv => NeedsAdmin(kv.Key, kv.Value) == needsAdmin)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase),
            Language = req.Language,
            BackupFilePath = req.BackupFilePath
        };

        private static WorkerResponse RunElevated(WorkerRequest req, out bool canceledUac)
        {
            canceledUac = false;
            string reqPath = Path.Combine(Path.GetTempPath(), $"untweak_req_{Guid.NewGuid():N}.json");
            string resPath = Path.Combine(Path.GetTempPath(), $"untweak_res_{Guid.NewGuid():N}.json");

            try
            {
                JsonFile.SaveAtomic(reqPath, req);
                string exePath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = $"--worker \"{reqPath}\" \"{resPath}\"",
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                if (proc == null)
                    return Failed(req, "Failed to start elevated worker.");
                proc.WaitForExit();
                return JsonFile.Read<WorkerResponse>(resPath) ?? Failed(req, $"Worker exited with code {proc.ExitCode}.");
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

        public static int RunWorkerMain(string reqPath, string resPath)
        {
            try
            {
                var req = JsonFile.Read<WorkerRequest>(reqPath);
                if (req == null) return 2;
                var resp = ExecuteInProcess(req);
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
            bool zh = req.Language != "en-US";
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
                    foreach (var kv in req.TweakValues)
                        Run(kv.Key, () => WindowsTweaks.IsWindowsTweakId(kv.Key)
                            ? WindowsTweaks.Apply(kv.Key, kv.Value, profile ??= SystemChecker.RunAll(zh), zh, backupPath)
                            : GpuTweaks.Apply(kv.Key, kv.Value, zh, backupPath));
                    break;
                case "restore":
                    foreach (var id in req.TweakIds)
                        Run(id, () => WindowsTweaks.IsWindowsTweakId(id)
                            ? WindowsTweaks.Restore(id, zh, backupPath)
                            : GpuTweaks.Restore(id, zh, backupPath));
                    break;
            }
            return ToResponse(logs);
        }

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
