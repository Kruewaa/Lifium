// SPDX-License-Identifier: MIT
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Lifium
{
    internal enum PresetKind { TaijutsuRun, M1Combo }

    // Each run owns its inputs. Stop requests cancellation without blocking the
    // UI thread that services the application's low-level keyboard hook.
    internal sealed class PresetRunner : IDisposable
    {
        private readonly object gate = new object();
        private readonly Action<string> phase;
        private readonly Action<Exception> failed;
        private readonly Action stopped;
        private CancellationTokenSource current;
        private bool disposed;

        internal PresetRunner(Action<string> phase, Action<Exception> failed, Action stopped)
        {
            this.phase = phase;
            this.failed = failed;
            this.stopped = stopped;
        }

        // Remains true while a canceled run is still releasing its inputs.
        internal bool IsRunning { get { lock (gate) return current != null; } }

        internal void Start(PresetKind kind, Func<bool> contextValid = null)
        {
            if (kind != PresetKind.TaijutsuRun && kind != PresetKind.M1Combo)
                throw new ArgumentOutOfRangeException("kind");
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException("PresetRunner");
                if (current != null) throw new InvalidOperationException("Wait for the current preset to stop first.");
                var cancellation = new CancellationTokenSource();
                current = cancellation;
                var worker = new Thread(delegate() { Run(kind, cancellation, contextValid); });
                // A normal form close cancels this thread; keeping it foreground
                // lets its final input-release attempt finish before process exit.
                worker.IsBackground = false;
                worker.Name = "Lifium preset runner";
                try { worker.Start(); }
                catch { current = null; cancellation.Dispose(); throw; }
            }
        }

        internal void Stop()
        {
            lock (gate) { if (current != null) current.Cancel(); }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                if (current != null) current.Cancel();
            }
        }

        private void Run(PresetKind kind, CancellationTokenSource cancellation, Func<bool> contextValid)
        {
            var engine = new InputEngine();
            var token = cancellation.Token;
            bool mouseTouched = false;
            Exception error = null;
            try
            {
                if (kind == PresetKind.TaijutsuRun) RunTaijutsu(engine, token, contextValid);
                else RunM1(token, ref mouseTouched, contextValid);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { error = ex; }
            finally
            {
                // InputEngine retains attempted inputs after a partial SendInput
                // failure, so cleanup also covers half-sent key combinations.
                try { engine.Up(); }
                catch (Exception ex)
                {
                    try { engine.Up(); }
                    catch { if (error == null) error = ex; }
                }
                if (mouseTouched)
                {
                    try { Send(new[] { new Binding(BindingKind.LeftMouse).Event(true) }); }
                    catch (Exception ex)
                    {
                        try { Send(new[] { new Binding(BindingKind.LeftMouse).Event(true) }); }
                        catch { if (error == null) error = ex; }
                    }
                }
                lock (gate)
                {
                    if (ReferenceEquals(current, cancellation)) current = null;
                    cancellation.Dispose();
                }
                // All callbacks execute on this worker. The form must marshal
                // them with BeginInvoke/Post and ignore them after it closes.
                if (error != null && failed != null) { try { failed(error); } catch { } }
                if (stopped != null) { try { stopped(); } catch { } }
            }
        }

        private void RunTaijutsu(InputEngine engine, CancellationToken token, Func<bool> contextValid)
        {
            // Physical scan codes, independent of the current keyboard layout.
            var w = new Binding(new KeySpec(0x57, 0x11, false));
            var shift = new Binding(new KeySpec(0xa0, 0x2a, false));
            while (!token.IsCancellationRequested && !M1StopKeyHeld() && (contextValid == null || contextValid()))
            {
                ReportPhase("Taijutsu Run: holding W + Left Shift (20 s)");
                token.ThrowIfCancellationRequested();
                engine.Down(w, shift);
                if (!WaitPreset(20000, token, contextValid)) break;
                engine.Up();
                ReportPhase("Taijutsu Run: resting (10 s)");
                if (!WaitPreset(10000, token, contextValid)) break;
            }
        }

        private static bool WaitPreset(int milliseconds, CancellationToken token, Func<bool> contextValid)
        {
            var elapsed=Stopwatch.StartNew();
            while(elapsed.ElapsedMilliseconds < milliseconds) {
                if (token.IsCancellationRequested || M1StopKeyHeld() || contextValid != null && !contextValid()) return false;
                int remaining=(int)(milliseconds-elapsed.ElapsedMilliseconds);
                if (remaining>0 && token.WaitHandle.WaitOne(Math.Min(10, remaining))) return false;
            }
            return !token.IsCancellationRequested && !M1StopKeyHeld() && (contextValid == null || contextValid());
        }

        private void RunM1(CancellationToken token, ref bool mouseTouched, Func<bool> contextValid)
        {
            var left = new Binding(BindingKind.LeftMouse);
            var click = new[] { left.Event(false), left.Event(true) };
            long interval = Math.Max(1L, Stopwatch.Frequency / 1000L);
            long deadline = Stopwatch.GetTimestamp();
            ReportPhase("M1 Combo: left click (1 ms target)");
            using (var waiter = new PreciseWaiter(token))
            {
                while (!token.IsCancellationRequested && !M1StopKeyHeld() && (contextValid == null || contextValid()))
                {
                    token.ThrowIfCancellationRequested();
                    mouseTouched = true;
                    // Both transitions are submitted in one call, with no wait
                    // between them. Always send a complete mouse click.
                    Send(click);
                    deadline += interval;
                    long now = Stopwatch.GetTimestamp();
                    // Drop missed slots instead of sending catch-up bursts. The
                    // worker always waits; it never spins to chase a deadline.
                    if (deadline <= now) deadline = now + interval;
                    if (!waiter.WaitUntil(deadline)) break;
                }
            }
        }

        private void ReportPhase(string text)
        {
            if (phase != null) { try { phase(text); } catch { } }
        }

        private static bool M1StopKeyHeld()
        {
            return (Native.GetAsyncKeyState(0x12) & 0x8000) != 0
                || (Native.GetAsyncKeyState(0x5b) & 0x8000) != 0
                || (Native.GetAsyncKeyState(0x5c) & 0x8000) != 0;
        }

        private static void Send(Native.Input[] inputs)
        {
            if (Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Native.Input))) != inputs.Length)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Preset input could not be sent. If the target runs as administrator, run Lifium as administrator too.");
        }

        private sealed class PreciseWaiter : IDisposable
        {
            private readonly CancellationToken token;
            private TimerWaitHandle timer;
            private WaitHandle[] waits;

            internal PreciseWaiter(CancellationToken token)
            {
                this.token = token;
                IntPtr handle = IntPtr.Zero;
                try
                {
                    // High-resolution timers are available from Windows 10 1803.
                    handle = CreateWaitableTimerEx(IntPtr.Zero, null, 0x00000002, 0x001f0003);
                    if (handle == IntPtr.Zero) handle = CreateWaitableTimerEx(IntPtr.Zero, null, 0, 0x001f0003);
                }
                catch (EntryPointNotFoundException) { }
                if (handle != IntPtr.Zero)
                {
                    timer = new TimerWaitHandle(handle);
                    waits = new WaitHandle[] { token.WaitHandle, timer };
                }
            }

            internal bool WaitUntil(long deadline)
            {
                if (token.IsCancellationRequested) return false;
                long remaining = Math.Max(1L, deadline - Stopwatch.GetTimestamp());
                if (timer != null)
                {
                    long due = -Math.Max(1L, (long)Math.Ceiling(remaining * 10000000.0 / Stopwatch.Frequency));
                    if (SetWaitableTimer(timer.SafeWaitHandle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                        return WaitHandle.WaitAny(waits) != 0 && !token.IsCancellationRequested;
                    // Keep cancellation reliable if native timer setup fails.
                    timer.Dispose(); timer = null; waits = null;
                }
                int milliseconds = (int)Math.Max(1.0, Math.Ceiling(remaining * 1000.0 / Stopwatch.Frequency));
                return !token.WaitHandle.WaitOne(milliseconds);
            }

            public void Dispose()
            {
                if (timer != null) { timer.Dispose(); timer = null; }
            }

            private sealed class TimerWaitHandle : WaitHandle
            {
                internal TimerWaitHandle(IntPtr handle) { SafeWaitHandle = new SafeWaitHandle(handle, true); }
            }

            [DllImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW", CharSet = CharSet.Unicode, SetLastError = true)]
            private static extern IntPtr CreateWaitableTimerEx(IntPtr attributes, string name, uint flags, uint desiredAccess);
            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long dueTime, int period, IntPtr completion, IntPtr argument, [MarshalAs(UnmanagedType.Bool)] bool resume);
        }
    }
}
