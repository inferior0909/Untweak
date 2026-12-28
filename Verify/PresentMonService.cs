using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Untweak.Backup;
using Untweak.Models;
using Untweak.SystemCheck;

namespace Untweak.Verify
{
    public enum StartWaitResult
    {
        Ready,
        UacCanceled,
        Failed
    }

    public static class PresentMonService
    {
        public const string EmbeddedResourceName = "Untweak.Assets.PresentMon-2.6.1-x64.exe";
        public const string ExpectedSha256 = "809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a";
        public const int CaptureDurationSeconds = 60;
        public const int MinimumFramesRequired = 100;
        internal static string BuildSessionName(int pid) => $"Untweak_{pid}";

        internal static bool IsValidSessionName(string? name) => name != null &&
            System.Text.RegularExpressions.Regex.IsMatch(name, @"\AUntweak(?:_[0-9]+)?\z");

        internal static bool ShouldCleanupOldSession(int oldPid, int currentPid, Func<int, bool> isAlive)
        {
            if (oldPid <= 0 || oldPid == currentPid) return false;
            try { return !isAlive(oldPid); }
            catch { return false; }
        }

        private sealed class SwapChainGroup
        {
            public readonly List<double> FrameTimes = new List<double>();
            public readonly List<double> Latency = new List<double>();
            public readonly List<double> GpuBusy = new List<double>();
            public readonly List<double> CpuBusy = new List<double>();
        }

        public static VerifyRunMetrics? ComputeMetricsFromCsv(string csvPath)
        {
            using var fs = new FileStream(csvPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return ComputeMetricsFromReader(reader);
        }

        public static VerifyRunMetrics? ComputeMetricsFromReader(TextReader reader)
        {
            string? headerLine = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(headerLine))
                return null;

            var headers = headerLine!.Split(',');
            bool appFirst = headers[0].Trim('\uFEFF', '"', ' ').Equals("Application", StringComparison.OrdinalIgnoreCase);
            int msIdx = -1;
            int swapIdx = -1;
            int latencyIdx = -1;
            int gpuIdx = -1;
            int cpuIdx = -1;

            for (int i = 0; i < headers.Length; i++)
            {
                string col = headers[i].Trim().Trim('\uFEFF').Trim('"').Trim();
                if (col.Equals("MsBetweenPresents", StringComparison.OrdinalIgnoreCase)) msIdx = i;
                else if (col.Equals("SwapChainAddress", StringComparison.OrdinalIgnoreCase)) swapIdx = i;
                // PresentMon calls it MsUntilDisplayed by default, DisplayLatency with --v2_metrics
                else if (col.Equals("MsUntilDisplayed", StringComparison.OrdinalIgnoreCase) || col.Equals("DisplayLatency", StringComparison.OrdinalIgnoreCase)) latencyIdx = i;
                else if (col.Equals("MsGPUBusy", StringComparison.OrdinalIgnoreCase)) gpuIdx = i;
                else if (col.Equals("MsCPUBusy", StringComparison.OrdinalIgnoreCase)) cpuIdx = i;
            }

            if (msIdx < 0)
                return null;

            var groups = new Dictionary<string, SwapChainGroup>(StringComparer.OrdinalIgnoreCase);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                var fields = line.Split(',');
                // Only the application name can span extra columns in PresentMon output.
                if (appFirst && fields.Length > headers.Length)
                {
                    int extra = fields.Length - headers.Length;
                    while (extra > 0 && !fields[extra].EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                           !(fields[0].StartsWith("\"", StringComparison.Ordinal) && fields[extra].EndsWith("\"", StringComparison.Ordinal)))
                        extra--;
                    if (extra > 0) Array.Copy(fields, extra, fields, 0, headers.Length);
                }
                if (msIdx >= fields.Length)
                    continue;

                if (!TryParseFiniteDouble(fields[msIdx], out double msBetween) || msBetween <= 0.0)
                    continue;

                string key = "default";
                if (swapIdx >= 0 && swapIdx < fields.Length)
                {
                    string rawKey = fields[swapIdx].Trim();
                    if (rawKey.Length > 0)
                        key = rawKey;
                }

                if (!groups.TryGetValue(key, out var group))
                {
                    group = new SwapChainGroup();
                    groups[key] = group;
                }

                group.FrameTimes.Add(msBetween);

                void AddField(List<double> to, int idx)
                {
                    if (idx >= 0 && idx < fields.Length && TryParseFiniteDouble(fields[idx], out double value)) to.Add(value);
                }
                AddField(group.Latency, latencyIdx);
                AddField(group.GpuBusy, gpuIdx);
                AddField(group.CpuBusy, cpuIdx);
            }

            // The first and last presents need not land exactly on the capture boundaries.
            var best = groups.Values.Where(g => g.FrameTimes.Count >= MinimumFramesRequired &&
                g.FrameTimes.Sum() >= (CaptureDurationSeconds - 1) * 1000)
                .OrderByDescending(g => g.FrameTimes.Count).FirstOrDefault();
            if (best == null)
                return null;

            int n = best.FrameTimes.Count;
            var sortedAsc = best.FrameTimes.OrderBy(v => v).ToList();
            int slowest = (int)Math.Ceiling(n * 0.01);

            return new VerifyRunMetrics
            {
                AvgFps = 1000.0 / best.FrameTimes.Average(),
                OnePercentLowFps = 1000.0 / sortedAsc.Skip(n - slowest).Average(),
                P99FrameTimeMs = sortedAsc[(int)Math.Ceiling(0.99 * n) - 1],
                DisplayLatencyMs = best.Latency.Average(v => (double?)v), // null when there is no reading
                GpuFrameTimeMs = best.GpuBusy.Average(v => (double?)v),
                CpuFrameTimeMs = best.CpuBusy.Average(v => (double?)v),
                FrameCount = n
            };
        }

        private static bool IsNoChange(int roundedPercent) => Math.Abs(roundedPercent) < 3;

        public static VerifyComparison Compare(VerifyRunMetrics before, VerifyRunMetrics after)
        {
            var cmp = new VerifyComparison
            {
                AvgFps = BuildDiff(before.AvgFps, after.AvgFps, higherIsBetter: true),
                OnePercentLow = BuildDiff(before.OnePercentLowFps, after.OnePercentLowFps, higherIsBetter: true),
                P99FrameTime = BuildDiff(before.P99FrameTimeMs, after.P99FrameTimeMs, higherIsBetter: false),
                DisplayLatency = BuildDiff(before.DisplayLatencyMs, after.DisplayLatencyMs, higherIsBetter: false),
                GpuFrameTime = BuildDiff(before.GpuFrameTimeMs, after.GpuFrameTimeMs, higherIsBetter: false),
                CpuFrameTime = BuildDiff(before.CpuFrameTimeMs, after.CpuFrameTimeMs, higherIsBetter: false)
            };

            if (!cmp.AvgFps.Available || !cmp.OnePercentLow.Available)
            {
                cmp.OverallVerdict = VerifyVerdict.InsufficientData;
                return cmp;
            }
            double overallExact = (cmp.AvgFps.DeltaPercentExact + cmp.OnePercentLow.DeltaPercentExact) / 2.0;
            int overallRounded = (int)Math.Round(overallExact, MidpointRounding.AwayFromZero);
            cmp.OverallDeltaRounded = overallRounded;
            cmp.OverallVerdict = IsNoChange(overallRounded)
                ? VerifyVerdict.NoChange
                : (overallRounded > 0 ? VerifyVerdict.Better : VerifyVerdict.Worse);

            return cmp;
        }

        private static VerifyMetricDiff BuildDiff(double? before, double? after, bool higherIsBetter)
        {
            // Older reports used zero for missing samples. Damaged reports can overflow the displayed percentage.
            double b = before ?? 0, a = after ?? 0;
            double exactPct = b > 0 && a > 0 ? (a / b - 1.0) * 100.0 : double.NaN;
            bool available = !double.IsInfinity(b) && exactPct is >= -100 and <= int.MaxValue;
            if (!available) exactPct = 0;
            int rounded = (int)Math.Round(exactPct, MidpointRounding.AwayFromZero);
            bool isNoChange = !available || IsNoChange(rounded);
            bool isWorse = !isNoChange && (higherIsBetter ? rounded < 0 : rounded > 0);

            return new VerifyMetricDiff
            {
                Before = b,
                After = a,
                DeltaPercentExact = exactPct,
                DeltaPercentRounded = rounded,
                IsNoChange = isNoChange,
                IsWorse = isWorse,
                HigherIsBetter = higherIsBetter,
                Available = available
            };
        }

        public static string ComputeSha256Hex(Stream stream)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
        }

        public static string ComputeFileSha256Hex(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return ComputeSha256Hex(fs);
        }

        public static string ExtractAndVerifyPresentMon()
        {
            string baseDir = GetAdminBaseDirectory();
            string binDir = Path.Combine(baseDir, "bin");

            EnsureProtectedDirectory(baseDir, allowUsersReadExecute: true);
            EnsureProtectedDirectory(binDir, allowUsersReadExecute: true);

            string exePath = Path.Combine(binDir, "PresentMon-2.6.1-x64.exe");
            EnsureNotReparsePointIfExists(exePath);

            if (File.Exists(exePath) && string.Equals(ComputeFileSha256Hex(exePath), ExpectedSha256, StringComparison.Ordinal))
            {
                return exePath;
            }

            string tmpPath = Path.Combine(binDir, $".presentmon_{Guid.NewGuid():N}.tmp");
            try
            {
                using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedResourceName))
                {
                    if (resource == null)
                        throw new FileNotFoundException($"Embedded resource not found: {EmbeddedResourceName}");

                    using var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    resource.CopyTo(fs);
                    fs.Flush();
                }

                string tmpHash = ComputeFileSha256Hex(tmpPath);
                if (!string.Equals(tmpHash, ExpectedSha256, StringComparison.Ordinal))
                {
                    throw new SecurityException($"PresentMon SHA-256 mismatch (got {tmpHash}).");
                }

                EnsureNotReparsePointIfExists(exePath);
                if (File.Exists(exePath))
                    File.Delete(exePath);
                File.Move(tmpPath, exePath);
            }
            catch
            {
                JsonFile.TryDelete(tmpPath);
                throw;
            }

            EnsureNotReparsePointIfExists(exePath);
            string finalHash = ComputeFileSha256Hex(exePath);
            if (!string.Equals(finalHash, ExpectedSha256, StringComparison.Ordinal))
                throw new SecurityException($"PresentMon final SHA-256 verification failed (got {finalHash}).");

            return exePath;
        }

        public static int RunElevatedVerifySession(string pipeName)
        {
            if (string.IsNullOrWhiteSpace(pipeName))
                return 2;

            try
            {
                using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                pipe.Connect(15000);

                using var reader = new StreamReader(pipe, JsonFile.Utf8NoBom, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
                using var writer = new StreamWriter(pipe, JsonFile.Utf8NoBom, bufferSize: 4096, leaveOpen: true) { AutoFlush = true };

                string exePath;
                try
                {
                    exePath = ExtractAndVerifyPresentMon();
                }
                catch (Exception ex)
                {
                    SafeWriteLine(writer, "ERROR:" + SanitizeSingleLine(ex.Message));
                    return 2;
                }

                writer.WriteLine("READY");

                string? command = reader.ReadLine();
                if (command == null || command.Equals("CANCEL", StringComparison.Ordinal))
                    return 0;

                if (!command.StartsWith("PID:", StringComparison.Ordinal)
                    || !uint.TryParse(command.Substring(4), NumberStyles.None, CultureInfo.InvariantCulture, out uint pid)
                    || pid == 0)
                {
                    SafeWriteLine(writer, "ERROR:Invalid target PID.");
                    return 2;
                }

                string baseDir = GetAdminBaseDirectory();
                string tmpDir = Path.Combine(baseDir, "tmp");
                EnsureNotReparsePointIfExists(baseDir);
                EnsureProtectedDirectory(tmpDir, allowUsersReadExecute: false);

                string csvPath = Path.Combine(tmpDir, $"verify_{Guid.NewGuid():N}.csv");
                EnsureNotReparsePointIfExists(csvPath);
                using var worker = Process.GetCurrentProcess();
                int workerPid = worker.Id;
                string sessionName = BuildSessionName(workerPid);
                string sessionPath = Path.Combine(baseDir, "last_verify_session.txt");
                Process? proc = null;
                bool deleteSessionRecord = true;

                try
                {
                    UpdateSessionFile(sessionPath, exePath, workerPid, sessionName, starting: true);
                    string args = $"--process_id {pid} --timed {CaptureDurationSeconds} --terminate_after_timed --output_file \"{csvPath}\" --no_console_stats --session_name {sessionName} --stop_existing_session";
                    proc = Process.Start(new ProcessStartInfo
                    {
                        FileName = exePath,
                        Arguments = args,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    });

                    if (proc == null)
                    {
                        SafeWriteLine(writer, "ERROR:Failed to start PresentMon.");
                        return 2;
                    }

                    SafeWriteLine(writer, "STARTED"); // If the app is already gone, the read below ends at once and stops PresentMon

                    Task<string?> pipeTask = reader.ReadLineAsync();
                    _ = pipeTask.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                    Task procExitTask = Task.Run(() => proc.WaitForExit());

                    Task timeout = Task.Delay(TimeSpan.FromSeconds(CaptureDurationSeconds + 15));
                    Task finished = Task.WhenAny(pipeTask, procExitTask, timeout).GetAwaiter().GetResult();
                    if (finished != procExitTask)
                    {
                        deleteSessionRecord = StopPresentMonProcess(proc, exePath, sessionName);
                        if (finished == timeout)
                        {
                            SafeWriteLine(writer, "ERROR:PresentMon capture timed out.");
                            return 3;
                        }
                        return 0;
                    }

                    if (proc.ExitCode != 0)
                    {
                        deleteSessionRecord = TerminateSession(exePath, sessionName);
                        SafeWriteLine(writer, $"ERROR:PresentMon exited with code {proc.ExitCode}.");
                        return 3;
                    }

                    VerifyRunMetrics? metrics;
                    try
                    {
                        metrics = File.Exists(csvPath) ? ComputeMetricsFromCsv(csvPath) : null;
                    }
                    catch (IOException)
                    {
                        Thread.Sleep(100);
                        metrics = File.Exists(csvPath) ? ComputeMetricsFromCsv(csvPath) : null;
                    }

                    if (metrics == null)
                    {
                        SafeWriteLine(writer, "RESULT:NODATA");
                    }
                    else
                    {
                        string json = JsonFile.ToSingleLineString(metrics);
                        SafeWriteLine(writer, "RESULT:" + json);
                    }

                    return 0;
                }
                catch (Exception ex)
                {
                    deleteSessionRecord = proc != null ? StopPresentMonProcess(proc, exePath, sessionName)
                                                       : TerminateSession(exePath, sessionName);
                    SafeWriteLine(writer, "ERROR:" + SanitizeSingleLine(ex.Message));
                    return 3;
                }
                finally
                {
                    proc?.Dispose();
                    JsonFile.TryDelete(csvPath);
                    try { if (deleteSessionRecord) UpdateSessionFile(sessionPath, exePath, workerPid, sessionName, starting: false); }
                    catch { }
                }
            }
            catch
            {
                return 1;
            }
        }

        private static void UpdateSessionFile(string path, string exePath, int pid, string sessionName, bool starting)
        {
            // Keep the ownership check and replacement/deletion together across workers.
            using var gate = new Mutex(false, @"Global\Untweak_VerifySessionFile");
            try
            {
                if (!gate.WaitOne(10000)) throw new TimeoutException("Verify session file is busy.");
            }
            catch (AbandonedMutexException) { }
            try
            {
                EnsureNotReparsePointIfExists(path);
                string[]? previous = null;
                try { previous = JsonFile.Read<string[]>(path); }
                catch (System.Runtime.Serialization.SerializationException) { }
                if (previous?.Length == 2 && int.TryParse(previous[0], NumberStyles.None, CultureInfo.InvariantCulture, out int oldPid))
                {
                    if (!starting && oldPid == pid)
                        JsonFile.TryDelete(path);
                    if (starting && IsValidSessionName(previous[1]) &&
                        (previous[1] == "Untweak" || previous[1] == BuildSessionName(oldPid)) &&
                        ShouldCleanupOldSession(oldPid, pid, IsAlive))
                        TerminateSession(exePath, previous[1]);
                }
                if (starting)
                {
                    EnsureNotReparsePointIfExists(path);
                    JsonFile.SaveAtomic(path, new[] { pid.ToString(CultureInfo.InvariantCulture), sessionName });
                }
            }
            finally { gate.ReleaseMutex(); }
        }

        private static bool IsAlive(int pid)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                return !process.HasExited;
            }
            catch (ArgumentException) { return false; }
        }

        private static bool StopPresentMonProcess(Process proc, string exePath, string sessionName)
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill();
                    proc.WaitForExit(3000);
                }
            }
            catch { }
            return TerminateSession(exePath, sessionName);
        }

        internal static bool TerminateSession(string exePath, string sessionName)
        {
            try
            {
                using var cleanup = Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = $"--terminate_existing_session --session_name {sessionName}",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                if (cleanup == null) return false;
                if (cleanup.WaitForExit(5000)) return cleanup.ExitCode == 0;
                cleanup.Kill();
            }
            catch { }
            return false;
        }

        internal static string GetAdminBaseDirectory() =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Untweak");

        private static void EnsureNotReparsePointIfExists(string path)
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                    throw new SecurityException($"Refusing to use reparse point path: {path}");
            }
        }

        internal static void EnsureProtectedDirectory(string dirPath, bool allowUsersReadExecute)
        {
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            EnsureNotReparsePointIfExists(dirPath);
            if (Directory.Exists(dirPath) && !admins.Equals(Directory.GetAccessControl(dirPath).GetOwner(typeof(SecurityIdentifier))))
                throw new SecurityException($"目录所有者不是管理员组，已停止验证 / Directory is not owned by Administrators: {dirPath}");

            var security = new DirectorySecurity();
            security.SetOwner(admins);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl,
                inherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                admins,
                FileSystemRights.FullControl,
                inherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            if (allowUsersReadExecute)
            {
                security.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                    FileSystemRights.ReadAndExecute,
                    inherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
            }

            Directory.CreateDirectory(dirPath, security);
            EnsureNotReparsePointIfExists(dirPath);
            Directory.SetAccessControl(dirPath, security);
        }

        private static bool TryParseFiniteDouble(string raw, out double value) =>
            double.TryParse(raw.Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value);

        private static string SanitizeSingleLine(string text) =>
            (text ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();

        private static void SafeWriteLine(StreamWriter writer, string line)
        {
            try { writer.WriteLine(line); } catch { }
        }
    }

    public sealed class VerifySessionController : IDisposable
    {
        private static readonly object InProcessGate = new object();
        private readonly object _sync = new object();
        private NamedPipeServerStream? _pipe;
        private StreamReader? _reader;
        private StreamWriter? _writer;
        private Process? _workerProcess;
        private Task<int>? _inProcessTask;
        private CancellationTokenSource? _cts;
        private bool _canceledOrDisposed;
        private bool _terminalRaised;
        private readonly Func<ProcessStartInfo, Process?>? _startWorker;

        public string LastError { get; private set; } = string.Empty;

        public event Action<VerifyRunMetrics?>? Completed;
        public event Action<string>? Faulted;

        /// <param name="startWorker">Only for the self-check, to stand in for the UAC prompt.</param>
        public VerifySessionController(Func<ProcessStartInfo, Process?>? startWorker = null) => _startWorker = startWorker;

        public async Task<StartWaitResult> StartAndWaitReadyAsync()
        {
            string pipeName = $"Untweak_Verify_{Guid.NewGuid():N}";
            var pipeSecurity = new PipeSecurity();

            using (var identity = WindowsIdentity.GetCurrent())
            {
                if (identity.User != null)
                {
                    pipeSecurity.AddAccessRule(new PipeAccessRule(
                        identity.User,
                        PipeAccessRights.FullControl,
                        AccessControlType.Allow));
                }
            }
            pipeSecurity.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                PipeAccessRights.ReadWrite,
                AccessControlType.Allow));
            pipeSecurity.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                PipeAccessRights.ReadWrite,
                AccessControlType.Allow));

            NamedPipeServerStream pipe;
            CancellationTokenSource cts;
            lock (_sync)
            {
                if (_canceledOrDisposed)
                {
                    LastError = "Session already canceled.";
                    return StartWaitResult.Failed;
                }

                pipe = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.InOut,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    0,
                    0,
                    pipeSecurity);
                cts = new CancellationTokenSource();
                _pipe = pipe;
                _cts = cts;
            }

            Task connectTask = pipe.WaitForConnectionAsync(cts.Token);

            try
            {
                if (_startWorker == null && SystemChecker.IsProcessElevated())
                {
                    _inProcessTask = Task.Factory.StartNew(() =>
                    {
                        // Closing the app must not cut this off before PresentMon is stopped and its file deleted.
                        Thread.CurrentThread.IsBackground = false;
                        // Elevated in-process workers share a PID and therefore a session name.
                        lock (InProcessGate) return PresentMonService.RunElevatedVerifySession(pipeName);
                    }, TaskCreationOptions.LongRunning);
                }
                else
                {
                    string exePath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
                    var info = new ProcessStartInfo
                    {
                        FileName = exePath,
                        Arguments = $"--verify-worker \"{pipeName}\"",
                        Verb = "runas",
                        UseShellExecute = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                    // Returns only once the UAC prompt is answered, so it must not hold up the UI thread
                    var proc = await Task.Run(() => (_startWorker ?? Process.Start)(info), cts.Token).ConfigureAwait(false);
                    if (proc == null)
                    {
                        LastError = "Failed to start elevated verify worker.";
                        CancelAndCleanup();
                        return StartWaitResult.Failed;
                    }
                    lock (_sync)
                    {
                        if (_canceledOrDisposed)
                        {
                            // Canceled before the prompt was answered. The worker finds no pipe and ends by itself.
                            proc.Dispose();
                            return StartWaitResult.Failed;
                        }
                        _workerProcess = proc;
                    }
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                LastError = "UAC canceled.";
                CancelAndCleanup();
                return StartWaitResult.UacCanceled;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                CancelAndCleanup();
                return StartWaitResult.Failed;
            }

            if (!await WaitForConnectionOrExitAsync(connectTask).ConfigureAwait(false))
            {
                CancelAndCleanup();
                return StartWaitResult.Failed;
            }

            StreamReader reader;
            StreamWriter writer;
            lock (_sync)
            {
                if (_canceledOrDisposed || _pipe == null)
                {
                    LastError = "Session canceled.";
                    return StartWaitResult.Failed;
                }
                reader = new StreamReader(_pipe, JsonFile.Utf8NoBom, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
                writer = new StreamWriter(_pipe, JsonFile.Utf8NoBom, bufferSize: 4096, leaveOpen: true) { AutoFlush = true };
                _reader = reader;
                _writer = writer;
            }

            return await ExpectAsync(reader, "READY", 20).ConfigureAwait(false)
                ? StartWaitResult.Ready : StartWaitResult.Failed;
        }

        private async Task<bool> ExpectAsync(TextReader reader, string expected, int seconds)
        {
            var result = await ReadLineWithTimeoutAsync(reader, seconds * 1000).ConfigureAwait(false);
            if (result.Line == expected) return true;

            if (result.TimedOut)
                LastError = $"Verify worker timed out waiting for {expected} ({seconds}s).";
            else if (result.Error != null)
                LastError = $"Failed reading from verify worker: {result.Error}";
            else if (result.Line == null)
                LastError = $"Verify worker disconnected before {expected}.";
            else if (result.Line.StartsWith("ERROR:", StringComparison.Ordinal))
                LastError = result.Line.Substring(6);
            else
                LastError = $"Unexpected worker {(expected == "READY" ? "message" : "response")}: {result.Line}";

            CancelAndCleanup();
            return false;
        }

        /// <summary>Waits for whichever comes first: the worker connects (or canceling ends the wait), the worker ends, or 20 seconds pass.</summary>
        private async Task<bool> WaitForConnectionOrExitAsync(Task connectTask)
        {
            Process? proc;
            lock (_sync) proc = _workerProcess;
            Task<int> worker = _inProcessTask ?? Task.Run(() =>
            {
                proc!.WaitForExit();
                return proc.ExitCode;
            });

            await Task.WhenAny(connectTask, worker, Task.Delay(20000)).ConfigureAwait(false);
            if (connectTask.Status == TaskStatus.RanToCompletion)
                return true;

            LastError = connectTask.IsCompleted ? connectTask.Exception?.GetBaseException().Message ?? "Session canceled."
                : worker.IsCompleted ? $"Verify worker exited with code {(worker.IsFaulted ? -1 : worker.Result)}."
                : "Timed out waiting for verify worker.";
            return false;
        }

        public bool SendTargetPid(uint pid)
        {
            if (pid == 0)
            {
                LastError = "Invalid PID.";
                return false;
            }

            StreamWriter? writer;
            StreamReader? reader;
            CancellationToken ct;
            lock (_sync)
            {
                if (_canceledOrDisposed || _pipe == null || !_pipe.IsConnected || _writer == null || _reader == null)
                {
                    LastError = "Verify session is not connected.";
                    return false;
                }
                writer = _writer;
                reader = _reader;
                ct = _cts?.Token ?? CancellationToken.None;
            }

            try
            {
                writer.WriteLine($"PID:{pid}");
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                CancelAndCleanup();
                return false;
            }

            if (!ExpectAsync(reader, "STARTED", 10).GetAwaiter().GetResult()) return false;
            _ = Task.Run(() => ListenForResultAsync(reader, ct));
            return true;
        }

        private async Task ListenForResultAsync(StreamReader reader, CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    string? line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line == null)
                    {
                        RaiseFaultedIfActive("Verify worker disconnected before reporting results.");
                        return;
                    }

                    if (string.Equals(line, "RESULT:NODATA", StringComparison.Ordinal))
                    {
                        RaiseCompletedIfActive(null);
                        return;
                    }

                    if (line.StartsWith("RESULT:", StringComparison.Ordinal))
                    {
                        string json = line.Substring(7);
                        var metrics = JsonFile.FromString<VerifyRunMetrics>(json);
                        RaiseCompletedIfActive(metrics);
                        return;
                    }

                    if (line.StartsWith("ERROR:", StringComparison.Ordinal))
                    {
                        RaiseFaultedIfActive(line.Substring(6));
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                RaiseFaultedIfActive(ex.Message);
            }
            finally
            {
                DisposeResources(sendCancel: false);
            }
        }

        private void RaiseCompletedIfActive(VerifyRunMetrics? metrics)
        {
            lock (_sync)
            {
                if (_canceledOrDisposed || _terminalRaised)
                    return;
                _terminalRaised = true;
            }
            Completed?.Invoke(metrics);
        }

        private void RaiseFaultedIfActive(string error)
        {
            lock (_sync)
            {
                if (_canceledOrDisposed || _terminalRaised)
                    return;
                _terminalRaised = true;
                LastError = error;
            }
            Faulted?.Invoke(error);
        }

        public void CancelAndCleanup() => DisposeResources(sendCancel: true);

        private void DisposeResources(bool sendCancel)
        {
            StreamWriter? writer;
            StreamReader? reader;
            NamedPipeServerStream? pipe;
            CancellationTokenSource? cts;
            Process? workerProc;

            lock (_sync)
            {
                if (_canceledOrDisposed)
                    return;
                _canceledOrDisposed = true;
                writer = _writer;
                reader = _reader;
                pipe = _pipe;
                cts = _cts;
                workerProc = _workerProcess;
                _writer = null;
                _reader = null;
                _pipe = null;
                _cts = null;
                _workerProcess = null;
            }

            if (sendCancel)
            {
                try
                {
                    if (writer != null && pipe != null && pipe.IsConnected)
                        writer.WriteLine("CANCEL");
                }
                catch { }
                try { cts?.Cancel(); } catch { }
            }

            try { writer?.Dispose(); } catch { }
            try { reader?.Dispose(); } catch { }
            try { pipe?.Dispose(); } catch { }

            if (workerProc != null)
            {
                if (sendCancel)
                {
                    try { workerProc.WaitForExit(500); } catch { }
                }
                try { workerProc.Dispose(); } catch { }
            }

            try { cts?.Dispose(); } catch { }
        }

        internal static async Task<(string? Line, bool TimedOut, string? Error)> ReadLineWithTimeoutAsync(TextReader reader, int timeoutMs)
        {
            try
            {
                Task<string?> readTask = reader.ReadLineAsync();
                Task done = await Task.WhenAny(readTask, Task.Delay(timeoutMs)).ConfigureAwait(false);
                if (done != readTask)
                {
                    _ = readTask.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    return (null, true, null);
                }
                return (await readTask.ConfigureAwait(false), false, null);
            }
            catch (Exception ex)
            {
                return (null, false, ex.Message);
            }
        }

        public void Dispose() => CancelAndCleanup();
    }
}
