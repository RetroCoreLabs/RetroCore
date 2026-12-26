//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
        /// <summary>Run calls until the instruction is finished; returns the sum of their clock counts.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <returns>The clock cycles of the whole instruction.</returns>
        public static int RunWhole(Cpu8086 cpu)
        {
            int total = cpu.ExecuteOne();
            int guard = 0;
            while (cpu.Registers.State.RepContinuing && guard < 10_000_000)
            {
                total += cpu.ExecuteOne();
                guard++;
            }
            return total;
        }
    }
}
