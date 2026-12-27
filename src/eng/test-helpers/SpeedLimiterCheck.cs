//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The check that a machine's own speed limiter holds it, for the tests of every machine that has one.
// A test project takes it in with a Compile line in its project file.

#nullable enable

using System.Diagnostics;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;

namespace RetroCore.Testing
{
    /// <summary>
    /// Checks that a machine does not run ahead of the speed that is set, however short the slices are
    /// that a host asks <see cref="MachineBase.Run"/> for.
    /// </summary>
    internal static class SpeedLimiterCheck
    {
        /// <summary>
        /// A tenth of real time, the lowest speed a host offers. At full speed a busy computer can be
        /// slower than the machine by itself, and then a limiter that does nothing would not show.
        /// </summary>
        private const double Speed = 0.1;

        /// <summary>The emulated time run, in seconds: three seconds of real time.</summary>
        private const double Seconds = 0.3;

        /// <summary>
        /// Instructions in each call of Run: far fewer cycles than <see cref="SpeedLimiter.BatchCycles"/>
        /// on every CPU, so a limiter that forgets the rest of a call never waits.
        /// </summary>
        private const int SliceInstructions = 500;

        /// <summary>
        /// Runs the machine in short slices and fails when it was faster than the speed set, less the one
        /// batch its limiter may still hold. A slow computer only makes the real time longer, so the
        /// check cannot fail from load.
        /// </summary>
        /// <param name="machine">The machine, ready to run and with its limiter on.</param>
        public static void HoldsTheSpeedInShortSlices(MachineBase machine)
        {
            CpuBase cpu = machine.Cpu!;
            double clockHz = cpu.ClockSpeed;
            Assert.That(clockHz, Is.GreaterThan(0.0), "the CPU has a clock to hold");
            Assert.That(cpu.TurboMode, Is.False, "the limiter is on");
            cpu.SpeedFactor = Speed;

            long start = cpu.TotalCycles;
            Stopwatch wall = Stopwatch.StartNew();
            while (cpu.TotalCycles - start < Seconds * clockHz)
            {
                Assert.That(machine.Run(SliceInstructions), Is.GreaterThan(0), "the machine runs");
            }
            wall.Stop();

            double emulated = (cpu.TotalCycles - start) / clockHz;
            double oneBatch = (SpeedLimiter.BatchCycles + 100) / clockHz;
            Assert.That(wall.Elapsed.TotalSeconds, Is.GreaterThanOrEqualTo((emulated - oneBatch) / Speed),
                emulated.ToString("0.000") + " emulated seconds at a tenth of the speed");
        }
    }
}
