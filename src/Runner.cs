// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Lifium
{
    internal abstract class MacroAction { }

    // Repeats one key or mouse button at its own interval. Several of these run
    // at the same time, which is what produces interleaved output such as
    // A at 1 ms and B at 2 ms giving ABABAB.
    internal sealed class PressAction : MacroAction
    {
        internal readonly Binding Binding;
        internal readonly int Interval;
        internal PressAction(Binding binding, int interval) { Binding = binding; Interval = interval; }
    }

    // Writes one word once, then waits the slot's own delay.
    internal sealed class TextAction : MacroAction
    {
        internal readonly string Text;
        internal readonly int Delay;
        internal TextAction(string text, int delay) { Text = text; Delay = delay; }
    }

    // Each run owns its inputs. Stop requests cancellation without blocking the
    // UI thread that services the application's low-level keyboard hook.
    internal sealed class Runner : IDisposable
    {
        private readonly object gate = new object();
        private readonly Action<string> phase;
        private readonly Action<Exception> failed;
        private readonly Action stopped;
        private CancellationTokenSource current;
        private bool disposed;

        internal Runner(Action<string> phase, Action<Exception> failed, Action stopped)
        {
            this.phase = phase;
            this.failed = failed;
            this.stopped = stopped;
        }

        // Remains true while a canceled run is still releasing its inputs.
        internal bool IsRunning { get { lock (gate) return current != null; } }

        internal void Start(IList<MacroAction> actions, bool concurrent, bool repeat, Func<bool> contextValid)
        {
            if (actions == null || actions.Count == 0) throw new ArgumentException("Add at least one action.");
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException("Runner");
                if (current != null) throw new InvalidOperationException("Wait for the current run to stop first.");
                var cancellation = new CancellationTokenSource();
                current = cancellation;
                var worker = new Thread(delegate() { Run(actions, concurrent, repeat, cancellation, contextValid); });
                // A normal form close cancels this thread; keeping it foreground
                // lets its final input-release attempt finish before process exit.
                worker.IsBackground = false;
                worker.Name = "Lifium runner";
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

        private void Run(IList<MacroAction> actions, bool concurrent, bool repeat, CancellationTokenSource cancellation, Func<bool> contextValid)
        {
            CancellationToken token = cancellation.Token;
            Exception error = null;
            try
            {
                if (concurrent) RunConcurrent(actions, token, contextValid);
                else RunSequence(actions, token, repeat, contextValid);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { error = ex; }
            finally
            {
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

        private void RunConcurrent(IList<MacroAction> actions, CancellationToken token, Func<bool> contextValid)
        {
            var threads = new List<Thread>();
            var errors = new List<Exception>();
            foreach (MacroAction action in actions)
            {
                MacroAction captured = action;
                var thread = new Thread(delegate()
                {
                    try { RunConcurrentAction(captured, token, contextValid); }
                    catch (OperationCanceledException) { }
                    catch (Exception ex) { lock (errors) errors.Add(ex); }
                });
                thread.IsBackground = false;
                thread.Name = "Lifium action";
                threads.Add(thread);
            }
            foreach (Thread thread in threads) thread.Start();
            foreach (Thread thread in threads) thread.Join();
            lock (errors) { if (errors.Count != 0) throw errors[0]; }
        }

        private void RunConcurrentAction(MacroAction action, CancellationToken token, Func<bool> contextValid)
        {
            var engine = new InputEngine();
            bool mouse = false;
            try
            {
                var press = action as PressAction;
                if (press != null)
                {
                    mouse = press.Binding.IsMouse;
                    PressLoop(engine, press, token, contextValid);
                }
                else
                {
                    var text = action as TextAction;
                    if (text != null) TextLoop(text, token, contextValid);
                }
            }
            finally
            {
                try { engine.ReleaseBestEffort(); } catch { }
                if (mouse) ReleaseMouse();
            }
        }

        private void RunSequence(IList<MacroAction> actions, CancellationToken token, bool repeat, Func<bool> contextValid)
        {
            var engine = new InputEngine();
            bool mouse = false;
            try
            {
                do
                {
                    foreach (MacroAction action in actions)
                    {
                        if (token.IsCancellationRequested || StopKeyHeld()) return;
                        if (contextValid != null && !contextValid()) return;
                        var press = action as PressAction;
                        if (press != null)
                        {
                            mouse |= press.Binding.IsMouse;
                            int interval = Math.Max(1, press.Interval);
                            int hold = Math.Min(30, Math.Max(1, interval / 2));
                            engine.Down(press.Binding, null);
                            if (!Wait(hold, token, contextValid)) return;
                            engine.Up();
                            if (!Wait(interval - hold, token, contextValid)) return;
                        }
                        else
                        {
                            var text = action as TextAction;
                            if (text == null) continue;
                            ReportPhase(text.Text);
                            Typer.Type(text.Text, token);
                            if (!Wait(text.Delay, token, contextValid)) return;
                        }
                    }
                }
                while (repeat && !token.IsCancellationRequested);
            }
            finally
            {
                try { engine.ReleaseBestEffort(); } catch { }
                if (mouse) ReleaseMouse();
            }
        }

        private static void PressLoop(InputEngine engine, PressAction action, CancellationToken token, Func<bool> contextValid)
        {
            int interval = Math.Max(1, action.Interval);
            int hold = Math.Min(30, Math.Max(1, interval / 2));
            long intervalTicks = Math.Max(1L, (long)Math.Round(Stopwatch.Frequency * (double)interval / 1000.0));
            long holdTicks = Math.Max(1L, (long)Math.Round(Stopwatch.Frequency * (double)hold / 1000.0));
            using (var waiter = new PreciseWaiter(token))
            {
                long deadline = Stopwatch.GetTimestamp();
                while (!token.IsCancellationRequested && !StopKeyHeld() && (contextValid == null || contextValid()))
                {
                    token.ThrowIfCancellationRequested();
                    engine.Down(action.Binding, null);
                    if (!waiter.WaitUntil(Stopwatch.GetTimestamp() + holdTicks)) break;
                    engine.Up();
                    deadline += intervalTicks;
                    long now = Stopwatch.GetTimestamp();
                    // Drop missed slots instead of sending catch-up bursts.
                    if (deadline <= now) deadline = now + intervalTicks;
                    if (!waiter.WaitUntil(deadline)) break;
                }
            }
        }

        private void TextLoop(TextAction action, CancellationToken token, Func<bool> contextValid)
        {
            while (!token.IsCancellationRequested && !StopKeyHeld() && (contextValid == null || contextValid()))
            {
                ReportPhase(action.Text);
                Typer.Type(action.Text, token);
                if (!Wait(action.Delay, token, contextValid)) return;
            }
        }

        private static bool Wait(int milliseconds, CancellationToken token, Func<bool> contextValid)
        {
            if (milliseconds <= 0) return !token.IsCancellationRequested;
            var elapsed = Stopwatch.StartNew();
            while (elapsed.ElapsedMilliseconds < milliseconds)
            {
                if (token.IsCancellationRequested) return false;
                int remaining = (int)(milliseconds - elapsed.ElapsedMilliseconds);
                if (remaining <= 0) break;
                if (token.WaitHandle.WaitOne(Math.Min(25, remaining))) return false;
                if (contextValid != null && !contextValid()) return false;
            }
            return !token.IsCancellationRequested;
        }

        private void ReportPhase(string text)
        {
            if (phase != null) { try { phase(text); } catch { } }
        }

        internal static bool StopKeyHeld()
        {
            return (Native.GetAsyncKeyState(0x12) & 0x8000) != 0
                || (Native.GetAsyncKeyState(0x5b) & 0x8000) != 0
                || (Native.GetAsyncKeyState(0x5c) & 0x8000) != 0;
        }

        private static void ReleaseMouse()
        {
            try
            {
                var left = new Binding(BindingKind.LeftMouse).Event(true);
                var right = new Binding(BindingKind.RightMouse).Event(true);
                Send(new[] { left, right });
            }
            catch { }
        }

        private static void Send(Native.Input[] inputs)
        {
            if (Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Native.Input))) != inputs.Length)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Input could not be sent. If the target runs as administrator, run Lifium as administrator too.");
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
