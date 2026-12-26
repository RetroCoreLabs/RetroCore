//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using NUnit.Framework;

namespace RetroCore.Machines.CpmZ80.Tests
{
    /// <summary>
    /// The guest must not be throttled by its own console polling.
    /// </summary>
    /// <remarks>
    /// Reported 2026-09-06: the host displays roughly 15 kHz for this machine, against a rated
    /// 2 MHz. Two very different faults produce that number and they need separating before
    /// anything is changed:
    ///  - the machine really is running about 130 times too slowly.
    ///  - the machine is fine and the READOUT is wrong, which would make it a host display bug.
    /// The engine derives its figure from the CPU's cumulative cycle counter, so this measures
    /// the same counter directly, with no host and no threads in the way.
    ///
    /// <para>The answer was neither of those two guesses exactly: the readout was honest and the
    /// machine really was that slow, but the cause was not the emulator being heavy. A
    /// Thread.Sleep(1) sat on the 8251 status-read path, added to stop a polling guest pegging
    /// the host. CP/M polls that port continuously while waiting for a key, so the guest paid a
    /// millisecond every few instructions. Removing it took the machine from 194 instructions per
    /// second to 7.8 million.</para>
    /// </remarks>
    [TestFixture]
    public class CpmZ80ThroughputTests
    {
        /// <summary>Instructions per second below which the machine is considered throttled.</summary>
        /// <remarks>
        /// Measured after the fix: about 7.8 million per second. Measured before it: 194. Any
        /// floor between those two catches a reintroduced sleep, and 200 000 leaves room for a
        /// slow or loaded build agent without ever being satisfied by the broken behaviour.
        /// </remarks>
        private const long MinInstructionsPerSecond = 200_000;

        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the monitor ROM file is
        /// not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CpmZ80Machine));
        }

        [Test]
        public void TheGuestIsNotThrottledByItsOwnConsolePolling()
        {
            CpmZ80Machine machine = new CpmZ80Machine();
            machine.Reset();

            // The budget the engine hands this machine at 60 fps for its declared 2 MHz.
            const int FrameBudget = 2_000_000 / 60;

            long cyclesBefore = machine.Cpu.TotalCycles;
            long instrBefore = machine.Cpu.TotalInstructionsExecuted;

            Stopwatch sw = Stopwatch.StartNew();
            int slices = 0;
            while (sw.ElapsedMilliseconds < 2000)
            {
                machine.Run(FrameBudget);
                slices++;
            }
            sw.Stop();

            long cycles = machine.Cpu.TotalCycles - cyclesBefore;
            long instr = machine.Cpu.TotalInstructionsExecuted - instrBefore;
            double seconds = sw.ElapsedMilliseconds / 1000.0;

            TestContext.Out.WriteLine("slices=" + slices
                + "  wallSeconds=" + seconds.ToString("F2")
                + "  instructions=" + instr
                + "  cycles=" + cycles);
            TestContext.Out.WriteLine("  instructions/sec = " + (instr / seconds).ToString("F0"));
            TestContext.Out.WriteLine("  effective clock  = " + (cycles / seconds / 1000.0).ToString("F1") + " kHz"
                + "   (rated 2000.0 kHz)");
            TestContext.Out.WriteLine("  declared CpuClockHz = " + machine.CpuClockHz);
            TestContext.Out.WriteLine("  scheduler = " + (machine.DeviceScheduler == null ? "none" : "present"));
            TestContext.Out.WriteLine("  cpu.ClockSpeed = " + machine.Cpu.ClockSpeed);

            long perSecond = (long)(instr / seconds);
            Assert.That(perSecond, Is.GreaterThan(MinInstructionsPerSecond),
                "the Z80 retired only " + perSecond + " instructions per second (effective "
                + (cycles / seconds / 1000.0).ToString("F1") + " kHz against a rated 2000 kHz). "
                + "That is the signature of a sleep on a device-access path: CP/M polls console "
                + "status continuously while waiting for a key, so a Thread.Sleep on the "
                + "not-ready path costs a millisecond every few instructions. Pacing belongs to "
                + "the host run loop, never to a register read.");
        }
    }
}
