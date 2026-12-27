//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The 8085 clock of the 9 S, checked against the firmware's own delays for the ER3400 set-up memory.
    /// </summary>
    [TestFixture]
    public sealed class Tdv2200CpuClockTests
    {
        // A free place in work RAM for the stack of the one call each test makes.
        private const ushort StackTop = 0x5F00;

        /// <summary>
        /// Runs the firmware's delay after a set-up memory erase or write and checks that it lasts what
        /// the ER3400 data sheet asks for: 10 to 20 ms for an erase, 1 to 2 ms for a write.
        /// </summary>
        /// <remarks>
        /// With the 2215's 2.4576 MHz, which this machine ran at before, both delays come out too long.
        /// </remarks>
        /// <param name="start">
        /// The LXI B that loads the count, U93.
        /// </param>
        /// <param name="end">
        /// The instruction after the call of the delay loop (1F0C).
        /// </param>
        /// <param name="shortestMs">
        /// The shortest time allowed.
        /// </param>
        /// <param name="longestMs">
        /// The longest time allowed.
        /// </param>
        [TestCase(0x10AB, 0x10B1, 10.0, 20.0, TestName = "EraseDelay_LastsWhatTheEr3400AsksFor")]
        [TestCase(0x10B7, 0x10BD, 1.0, 2.0, TestName = "WriteDelay_LastsWhatTheEr3400AsksFor")]
        public void SetupMemoryDelay_AtTheMachinesClock(int start, int end, double shortestMs, double longestMs)
        {
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            // Nothing here changes the set-up, but the user's saved one must stay out of reach.
            machine.NvramDirectoryOverride = Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.CpuClockTests", Guid.NewGuid().ToString("N"));
            machine.Cpu.ClockSpeed = 0;
            machine.Reset();
            machine.Intel8085.Registers.SP = StackTop;
            machine.Intel8085.Registers.PC = (uint)start;

            long from = machine.Cpu.TotalCycles;
            int steps = 0;
            while (machine.Intel8085.Registers.PC != (uint)end)
            {
                machine.Run(1);
                Assert.That(++steps, Is.LessThan(100_000), "the delay never ended");
            }

            double ms = (machine.Cpu.TotalCycles - from) * 1000.0 / machine.CurrentCpuHz;
            TestContext.Out.WriteLine(steps + " instructions, " + ms.ToString("F3") + " ms");
            Assert.That(ms, Is.InRange(shortestMs, longestMs));
        }
    }
}
