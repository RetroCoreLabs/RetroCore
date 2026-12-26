//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Threading;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// A polling observer must never be able to block on the emulation lock.
    /// </summary>
    /// <remarks>
    /// Regression for "loading debugger hangs for a while, then crashes ... and in the end the
    /// retrocore ui crashed" (2026-09-04).
    ///
    /// The debugger refreshes every 150 ms ON THE UI THREAD, and used to do so through
    /// <c>Invoke</c>, which waits for the emulation lock. <c>TickOnce</c> holds that same lock
    /// across an entire CPU slice — up to two million instructions — so the thread that paints
    /// the window and reads input was made to wait on CPU execution six times a second, then
    /// held the lock itself while reading registers, disassembly, memory and trace. The two
    /// threads took turns stalling each other.
    ///
    /// <c>TryInvoke</c> is the fix: observation gives up rather than waits. These tests pin both
    /// halves of that contract, because a TryInvoke that quietly blocked anyway, or that never
    /// ran at all, would each look fine in the UI until it did not.
    /// </remarks>
    [TestFixture]
    public class EngineTryInvokeTests
    {
        [Test]
        public void TryInvoke_RunsTheAction_WhenTheLockIsFree()
        {
            using EmulationEngine engine = new EmulationEngine();
            bool ran = false;

            bool ok = engine.TryInvoke(() => ran = true, timeoutMs: 50);

            Assert.That(ok, Is.True, "with nothing holding the lock the action must run");
            Assert.That(ran, Is.True);
        }

        [Test]
        public void TryInvoke_GivesUpQuickly_WhenTheEmulationLockIsHeld()
        {
            using EmulationEngine engine = new EmulationEngine();

            using ManualResetEventSlim holding = new ManualResetEventSlim(false);
            using ManualResetEventSlim release = new ManualResetEventSlim(false);

            // Stand in for the emulation thread inside a long CPU slice: take the lock via the
            // engine's own blocking Invoke and sit there.
            Thread hog = new Thread(() =>
            {
                engine.Invoke(() =>
                {
                    holding.Set();
                    release.Wait(5_000);
                });
            });
            hog.IsBackground = true;
            hog.Start();

            Assert.That(holding.Wait(2_000), Is.True, "the hog thread should have taken the lock");

            bool ran = false;
            Stopwatch sw = Stopwatch.StartNew();
            bool ok = engine.TryInvoke(() => ran = true, timeoutMs: 30);
            sw.Stop();

            release.Set();
            hog.Join(5_000);

            Assert.That(ok, Is.False, "TryInvoke must report failure rather than wait for the slice");
            Assert.That(ran, Is.False, "the action must not run when the lock could not be taken");

            // The point of the fix: the caller is released promptly. Generous bound so a loaded
            // CI box cannot make this flaky — it still fails loudly if TryInvoke blocks for the
            // full slice, which is the bug.
            Assert.That(sw.ElapsedMilliseconds, Is.LessThan(1_500),
                "the UI thread must not be held for the length of a CPU slice; it waited "
                + sw.ElapsedMilliseconds + " ms");
        }

        [Test]
        public void TryInvoke_IgnoresANullAction()
        {
            using EmulationEngine engine = new EmulationEngine();

            Assert.That(engine.TryInvoke(null!, timeoutMs: 10), Is.False);
        }
    }
}
