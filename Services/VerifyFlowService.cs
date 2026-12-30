using System;
using System.Diagnostics;
using System.Media;
using System.Threading.Tasks;
using System.Windows.Threading;
using Untweak.Models;
using Untweak.SystemCheck;
using Untweak.Verify;

namespace Untweak.Services
{
    public enum TestPhase
    {
        Idle,
        Starting,
        WaitingKey,
        Running
    }

    /// <summary>One frame rate test from start to result: the elevated session, the F11 hotkey, the game's process and the countdown. UI thread only.</summary>
    public sealed class VerifyFlowService
    {
        private const int HotkeyId = 0x5554;

        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private readonly DispatcherTimer _countdown;
        private readonly uint _currentPid = (uint)Process.GetCurrentProcess().Id;
        private VerifySessionController? _session;
        private bool _hotkeyRegistered;
        private string? _processName;
        private (int? Width, int? Height, int? Hz) _display;

        /// <summary>The window that receives WM_HOTKEY.</summary>
        public IntPtr WindowHandle { get; set; }
        public TestPhase Phase { get; private set; }
        public int SecondsRemaining { get; private set; }

        public event Action? Changed; // Phase or SecondsRemaining
        public event Action<VerifyRunMetrics?>? Completed; // Null: too little data
        public event Action<string>? Failed;
        public event Action? HotkeyBusy;
        public event Action? UacCanceled;

        /// <summary>Only for the self-check, to stand in for the UAC prompt.</summary>
        internal Func<ProcessStartInfo, Process?>? StartWorker { get; set; }
        internal Func<bool, bool>? TestHotkey { get; set; }

        public VerifyFlowService()
        {
            _countdown = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromSeconds(1) };
            _countdown.Tick += (_, __) =>
            {
                if (--SecondsRemaining <= 0) _countdown.Stop();
                Changed?.Invoke();
            };
        }

        public Task StartAsync() => StartAsync(null);

        internal async Task StartAsync(Func<string, Task<int>>? testWorker)
        {
            if (Phase != TestPhase.Idle) return;

            var session = new VerifySessionController(StartWorker);
            session.Completed += metrics => _dispatcher.BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(_session, session)) return;
                if (metrics != null)
                {
                    if (string.IsNullOrWhiteSpace(metrics.ProcessName)) metrics.ProcessName = _processName;
                    (metrics.DisplayWidth, metrics.DisplayHeight, metrics.DisplayHz) = _display;
                }
                Finish();
                Completed?.Invoke(metrics);
            }));
            session.Faulted += error => _dispatcher.BeginInvoke(new Action(() => Fail(session, error)));
            _session = session;
            SetPhase(TestPhase.Starting);

            try
            {
                var result = await session.StartAndWaitReadyAsync(testWorker);
                if (!ReferenceEquals(_session, session)) return; // Canceled meanwhile
                if (result == StartWaitResult.UacCanceled)
                {
                    Cancel();
                    UacCanceled?.Invoke();
                }
                else if (result == StartWaitResult.Failed)
                {
                    Fail(session, session.LastError);
                }
                else if (!TryRegisterHotkey())
                {
                    Cancel();
                    HotkeyBusy?.Invoke();
                }
                else
                {
                    SetPhase(TestPhase.WaitingKey);
                }
            }
            catch (Exception ex) { Fail(session, ex.Message); }
        }

        private static string? ProcessFileName(uint pid)
        {
            try
            {
                using var process = Process.GetProcessById((int)pid);
                return process.ProcessName + ".exe";
            }
            catch (Exception) { return null; } // The game may have closed or denied access.
        }

        /// <summary>F11 was pressed: measures the program in the foreground. Any error ends the test and is reported through <see cref="Failed"/>.</summary>
        public async Task HandleHotkeyAsync()
        {
            if (Phase != TestPhase.WaitingKey || _session is not { } session) return;
            try
            {
                IntPtr fg = NativeMethods.GetForegroundWindow();
                if (fg == IntPtr.Zero) return;

                // Store games sit inside a frame window that belongs to another process
                IntPtr storeApp = NativeMethods.FindWindowExW(fg, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
                NativeMethods.GetWindowThreadProcessId(storeApp != IntPtr.Zero ? storeApp : fg, out uint pid);
                if (pid == 0 || pid == _currentPid) return;

                UnregisterHotkey();
                _processName = ProcessFileName(pid);
                _display = NativeMethods.WindowDisplay(fg);
                bool started = await Task.Run(() => session.SendTargetPid(pid)); // Waits up to 10 s for the worker
                if (!ReferenceEquals(_session, session)) return; // Canceled meanwhile
                if (!started)
                {
                    Fail(session, session.LastError);
                    return;
                }

                SecondsRemaining = PresentMonService.CaptureDurationSeconds;
                _countdown.Start();
                SetPhase(TestPhase.Running);
            }
            catch (Exception ex) { Fail(session, ex.Message); }
        }

        /// <summary>Ends the test, if any. Disposing the session stops PresentMon.</summary>
        public void Cancel()
        {
            _countdown.Stop();
            UnregisterHotkey();
            var session = _session;
            _session = null;
            try { session?.Dispose(); } catch { }
            SetPhase(TestPhase.Idle);
        }

        private void Fail(VerifySessionController session, string error)
        {
            if (!ReferenceEquals(_session, session)) return;
            Finish();
            Failed?.Invoke(error);
        }

        private void Finish()
        {
            bool inGame = Phase is TestPhase.WaitingKey or TestPhase.Running; // Out of sight of this window
            Cancel();
            if (inGame)
                try { SystemSounds.Asterisk.Play(); } catch { }
        }

        private void SetPhase(TestPhase phase)
        {
            if (Phase == phase) return;
            Phase = phase;
            Changed?.Invoke();
        }

        private bool TryRegisterHotkey() => _hotkeyRegistered = TestHotkey?.Invoke(true) ??
            (WindowHandle != IntPtr.Zero && NativeMethods.RegisterHotKey(WindowHandle, HotkeyId, NativeMethods.MOD_NOREPEAT, NativeMethods.VK_F11));

        private void UnregisterHotkey()
        {
            if (!_hotkeyRegistered) return;
            if (TestHotkey != null) TestHotkey(false);
            else NativeMethods.UnregisterHotKey(WindowHandle, HotkeyId);
            _hotkeyRegistered = false;
        }
    }
}
