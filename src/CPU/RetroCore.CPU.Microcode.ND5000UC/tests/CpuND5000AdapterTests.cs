//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using RetroCore.CPU.ND500;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// The run-thread lifecycle <see cref="CpuND5000Adapter"/> gives the microword CPU, which is
    /// what lets the octobus station drive it in place of the functional CpuND500.
    /// </summary>
    /// <remarks>
    /// These assert OBSERVABLE lifecycle behaviour - does it tick, does it stop ticking, does the
    /// park hook fire on the right thread - rather than internal flags. The thread-identity
    /// assertion is the important one: the station's whole no-reentrancy argument depends on
    /// DrainDoorbells running only on the CPU thread at park time.
    /// </remarks>
    [TestFixture]
    public class CpuND5000AdapterTests
    {
        private const uint ExtBlock = 0x1000;
        private const uint HeaderBase = 0x2000;
        private const uint RingBase = 0x3000;
        private const int IdleAddress = 0x29B8;   // octal 024670

        /// <summary>Boots a CPU sitting in the microcode's IDLE poll over an empty mailbox.</summary>
        /// <returns>The CPU.</returns>
        private static CpuND5000UC BuildIdleCpu()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x10000);
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = mem;
            _ = new StubAccpController(cpu.Regs.Access);
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x40E] = 0;
            mem.Write(ExtBlock + 0x00, 4, 0xFFFFFFFF);   // X5BEX: empty chain
            mem.Write(ExtBlock + 0x0A, 2, 1);            // X5ACT non-zero = no work
            mem.Write(HeaderBase + 10, 2, 8);
            cpu.State.Mpc = IdleAddress;
            return cpu;
        }

        /// <summary>Spins until <paramref name="condition"/> holds or the budget expires.</summary>
        /// <param name="condition">The condition to wait for.</param>
        /// <param name="timeoutMs">Budget in milliseconds.</param>
        /// <returns><c>true</c> if the condition became true in time.</returns>
        private static bool WaitFor(Func<bool> condition, int timeoutMs = 2000)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (condition())
                {
                    return true;
                }
                Thread.Sleep(1);
            }
            return condition();
        }

        /// <summary>
        /// A parked adapter runs no microwords; waking it runs them; parking again stops them.
        /// </summary>
        [Test]
        public void ParkAndWake_GateTheTickLoop()
        {
            CpuND5000UC cpu = BuildIdleCpu();
            CpuND5000Adapter adapter = new CpuND5000Adapter(cpu);
            try
            {
                adapter.ParkOnIdle();
                adapter.StartRunThread("adapter-test");
                Assert.That(WaitFor(() => adapter.RunThreadActive), Is.True, "thread must come up");

                Thread.Sleep(50);
                Assert.That(adapter.Ticks, Is.EqualTo(0L),
                    "a parked adapter must execute no microwords at all");

                adapter.WakeRunThread();
                Assert.That(WaitFor(() => adapter.Ticks > 0), Is.True,
                    "waking must let the microcode's IDLE poll run");

                adapter.ParkOnIdle();
                Assert.That(WaitFor(() =>
                {
                    long a = adapter.Ticks;
                    Thread.Sleep(30);
                    return adapter.Ticks == a;
                }), Is.True, "parking must bring the tick count to a standstill");
            }
            finally
            {
                adapter.StopRunThread();
            }
            Assert.That(adapter.RunThreadActive, Is.False, "StopRunThread must join the thread");
        }

        /// <summary>
        /// A CPU stopped by the microcode (what a taken MON call does) parks the loop by itself,
        /// without anyone calling <see cref="CpuND5000Adapter.ParkOnIdle"/>.
        /// </summary>
        [Test]
        public void MicrocodeStop_ParksTheLoopByItself()
        {
            CpuND5000UC cpu = BuildIdleCpu();
            CpuND5000Adapter adapter = new CpuND5000Adapter(cpu);
            try
            {
                adapter.StartRunThread("adapter-stop-test");
                Assert.That(WaitFor(() => adapter.Ticks > 0), Is.True, "must be running first");

                cpu.State.Stopped = 1;
                Assert.That(WaitFor(() =>
                {
                    long a = adapter.Ticks;
                    Thread.Sleep(30);
                    return adapter.Ticks == a;
                }), Is.True, "State.Stopped must halt the loop - a MON stop is a park");

                // ...and clearing it plus a doorbell resumes, which is exactly what a restart does.
                cpu.State.Stopped = 0;
                long before = adapter.Ticks;
                adapter.WakeRunThread();
                Assert.That(WaitFor(() => adapter.Ticks > before), Is.True,
                    "clearing Stopped and ringing the doorbell must resume execution");
            }
            finally
            {
                adapter.StopRunThread();
            }
        }

        /// <summary>
        /// The park hook fires ON THE CPU'S OWN THREAD. The octobus station drains its doorbell
        /// ring from this hook, and the no-reentrancy argument is only valid if that never
        /// happens on the ND-100 device thread.
        /// </summary>
        [Test]
        public void ParkHook_RunsOnTheCpuThread()
        {
            CpuND5000UC cpu = BuildIdleCpu();
            CpuND5000Adapter adapter = new CpuND5000Adapter(cpu);
            int hookThreadId = -1;
            int hookCalls = 0;
            adapter.OnRunThreadPark = () =>
            {
                hookThreadId = Thread.CurrentThread.ManagedThreadId;
                Interlocked.Increment(ref hookCalls);
            };
            try
            {
                adapter.ParkOnIdle();
                adapter.StartRunThread("adapter-hook-test");
                Assert.That(WaitFor(() => Volatile.Read(ref hookCalls) > 0), Is.True,
                    "the park hook must fire while parked");

                Assert.That(hookThreadId, Is.Not.EqualTo(Thread.CurrentThread.ManagedThreadId),
                    "the hook must NOT run on the caller's (device) thread");
            }
            finally
            {
                adapter.StopRunThread();
            }
        }

        /// <summary>Starting twice is a no-op, per the interface contract.</summary>
        [Test]
        public void StartRunThread_IsIdempotent()
        {
            CpuND5000UC cpu = BuildIdleCpu();
            CpuND5000Adapter adapter = new CpuND5000Adapter(cpu);
            try
            {
                adapter.ParkOnIdle();
                adapter.StartRunThread("adapter-idem-test");
                Assert.That(WaitFor(() => adapter.RunThreadActive), Is.True);
                adapter.StartRunThread("adapter-idem-test-again");
                Assert.That(adapter.RunThreadActive, Is.True, "still exactly one live thread");
            }
            finally
            {
                adapter.StopRunThread();
            }
        }
    }
}
