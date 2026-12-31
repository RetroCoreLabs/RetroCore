//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Shared comparison of two SPARC CPUs that ran the same program, one with generated code. A test project takes it in
// with a Compile line in its project file.

#nullable enable

using NUnit.Framework;
using RetroCore.CPU.SPARC;

namespace RetroCore.Testing
{
    /// <summary>
    /// Compares all that a program, the machine or the debugger can see of two SPARC CPUs.
    /// </summary>
    internal static class SparcCpuComparison
    {
        // Eight globals and eight windows of sixteen: the register file of an eight-window CPU.
        private const int RegisterFilePlaces = 136;

        /// <summary>
        /// Fails when the CPUs differ.
        /// </summary>
        /// <param name="plain">
        /// The CPU without generated code; it is right.
        /// </param>
        /// <param name="generated">
        /// The CPU with generated code.
        /// </param>
        /// <param name="when">
        /// Where the test is, for the message.
        /// </param>
        public static unsafe void AssertSame(SPARCCpu plain, SPARCCpu generated, string when)
        {
            ref CpuState p = ref plain.State;
            ref CpuState g = ref generated.State;
            for (int r = 0; r < RegisterFilePlaces; r++)
            {
                if (p.RegFile[r] != g.RegFile[r]) Assert.Fail($"{when}: register file place {r} is {g.RegFile[r]:X8}, not {p.RegFile[r]:X8} (PC {p.PC:X8})");
            }
            (string Name, long Plain, long Generated)[] fields =
            {
                ("PC", p.PC, g.PC), ("nPC", p.NPC, g.NPC), ("PSR", p.PSR, g.PSR), ("WIM", p.WIM, g.WIM), ("TBR", p.TBR, g.TBR), ("Y", p.Y, g.Y),
                ("CWP", p.CWP, g.CWP), ("WindowBase", p.WindowBase, g.WindowBase),
                ("N", p.ICC_N, g.ICC_N), ("Z", p.ICC_Z, g.ICC_Z), ("V", p.ICC_V, g.ICC_V), ("C", p.ICC_C, g.ICC_C),
                ("Annulled", p.Annulled, g.Annulled), ("Halted", p.HaltedFlag, g.HaltedFlag), ("SpcFlags", (long)p.SpcFlags, (long)g.SpcFlags),
                ("TrapEntered", p.TrapEntered, g.TrapEntered), ("AccessTrapTaken", p.AccessTrapTaken, g.AccessTrapTaken),
                ("clocks", p.TotalCycles, g.TotalCycles), ("base clocks", plain.TotalCycles, generated.TotalCycles),
                ("instructions", plain.TotalInstructionsExecuted, generated.TotalInstructionsExecuted),
                ("fetches from the window", p.FetchWindow?.Fetches ?? 0, g.FetchWindow?.Fetches ?? 0),
                ("loads from the window", p.DataWindow?.Loads ?? 0, g.DataWindow?.Loads ?? 0),
                ("stores in the window", p.DataWindow?.Stores ?? 0, g.DataWindow?.Stores ?? 0),
            };
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].Plain != fields[i].Generated) Assert.Fail($"{when}: {fields[i].Name} is {fields[i].Generated:X}, not {fields[i].Plain:X} (PC {p.PC:X8})");
            }
        }
    }
}
