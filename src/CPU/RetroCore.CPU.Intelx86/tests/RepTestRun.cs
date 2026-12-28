//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// Runs one whole x86 instruction, also a REP string instruction that the core does over
    /// several <see cref="Cpu8086.ExecuteOne"/> calls.
    /// </summary>
    /// <remarks>
    /// Since 2026-11-20 a REP string instruction does one repetition per call and stays on its
    /// first prefix byte until it is finished (<see cref="CpuState8086.RepContinuing"/>), so an
    /// interrupt can be taken between two repetitions (80386 PRM, REP). Tests written before
    /// that ran a whole string with one call; they now use this.
    /// </remarks>
    internal static class RepTestRun
    {
        // A count in CX is at most 65,535. The tests with a count in ECX use small ones.
        private const int MostRepetitions = 10_000_000;

        /// <summary>Run calls until the instruction is finished; returns the sum of their clock counts.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <returns>The clock cycles of the whole instruction.</returns>
        public static int RunWhole(Cpu8086 cpu)
        {
            int total = cpu.ExecuteOne();
            for (int i = 0; i < MostRepetitions && cpu.Registers.State.RepContinuing; i++) total += cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.RepContinuing, Is.False,
                "the REP instruction must be finished within " + MostRepetitions + " repetitions");
            return total;
        }
    }
}
