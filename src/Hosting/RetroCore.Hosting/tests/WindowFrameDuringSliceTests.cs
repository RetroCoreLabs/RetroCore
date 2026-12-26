//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using System.Threading.Tasks;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// The window keeps answering while the machine is busy: every engine call a window makes on
    /// each frame returns at once while the machine thread holds the engine lock.
    /// </summary>
    /// <remarks>
    /// retrocore-cli's window loop (RetroCore.Cli Program.cs), each frame: queue the keys and mouse
    /// (Input.TryEnqueue), take the newest frame of the main, the terminal and the other screens
    /// (Frames / TerminalFrames / SecondaryFrames, TryConsume), and read what the machine thread is
    /// doing for the stall report (CurrentTickPhase, CurrentTickPhaseMs). The engine holds its lock
    /// for a whole slice of the machine; if any of these waited for it, the window would freeze for
    /// as long as the slice. Calls that do take the lock (SetInputConsole, Invoke) are made only on
    /// a change or a user action, not every frame.
    /// </remarks>
    [TestFixture]
    public class WindowFrameDuringSliceTests
    {
        [Test]
        [Timeout(20000)]
        public void Every_per_frame_call_returns_while_the_machine_holds_the_engine_lock()
        {
            using EmulationEngine engine = new EmulationEngine();
            using ManualResetEventSlim holding = new ManualResetEventSlim(false);
            using ManualResetEventSlim release = new ManualResetEventSlim(false);

            // Stands in for the machine thread inside a long slice: holds the engine lock.
            Thread slice = new Thread(() =>
            {
                engine.Invoke(() =>
                {
                    holding.Set();
                    release.Wait(15_000);
                });
            });
            slice.IsBackground = true;
            slice.Start();
            Assert.That(holding.Wait(5_000), Is.True, "the slice thread should have taken the lock");

            try
            {
                // The lock is really held: a call that takes it gives up.
                Assert.That(engine.TryInvoke(() => { }, timeoutMs: 20), Is.False);

                // One window frame's calls, on a thread of their own so a call that waited for the
                // lock shows as a frame that never finishes (the slice holds it for 15 s).
                Task frame = Task.Run(() =>
                {
                    engine.Input.TryEnqueue(HostInputEvent.KeyDown(HostKey.Return));
                    engine.Frames.TryConsume(out _, out _, out _);
                    for (int i = 0; i < engine.SecondaryDisplayCount; i++) engine.SecondaryFrames(i)?.TryConsume(out _, out _, out _);
                    engine.TerminalFrames(0)?.TryConsume(out _, out _, out _);
                    _ = engine.CurrentTickPhase;
                    _ = engine.CurrentTickPhaseMs;
                });

                Assert.That(frame.Wait(2_000), Is.True, "a window frame waited for the machine's slice");
            }
            finally
            {
                release.Set();
                slice.Join(5_000);
            }
        }
    }
}
