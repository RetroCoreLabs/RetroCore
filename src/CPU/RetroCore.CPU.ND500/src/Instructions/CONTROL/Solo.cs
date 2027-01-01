//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// SOLO - Disable process switch
        ///
        /// Format: SOLO
        ///
        /// Assembly:
        ///   SOLO (disable process switch)               Hex 0xFE00
        ///
        /// Operation: disables process switch for maximum 256 micro-cycles
        ///
        /// Description:
        ///   Ensure that instructions up to the next TUTTI instruction are executed
        ///   as an indivisible sequence of operations. SOLO is used for synchronizing
        ///   purposes and implementation of protection mechanisms. If the disable process
        ///   switch is disabled for more than 256 micro-cycles, a disable process switch
        ///   timeout occurs. No enabled trap conditions may occur when the process switch
        ///   is disabled, as any trap handling will take more than 256 micro-cycles and
        ///   cause timeout.
        ///
        /// Trap conditions: Disable process switch timeout (DT), Disable process switch error (DE)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.1
        /// </summary>
        void Solo()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: SOLO expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // ND-500: a SOLO inside an open region is a switch error, bit 31, and it traps. Word 002661B tests bit 4 of the status, 002662B jumps to
            // 002667B, and 002670B turns on bit 31 and goes to the trap. The manual (16.1) calls it a time-out, bit 30.
            if (cpu.Generation == Servicer.Nd500Generation.ND500 && regs.ST.PSD)
            {
                cpu.RaiseTrap(CpuND500.TrapCondition.DE, regs.PC, 0, "SOLO when the process switch is disabled already");
                return;
            }

            // ND-5000: A SOLO inside an already-open region does NOT trap here, and does NOT
            // restart the timer. Both used to be wrong: this raised DT immediately on
            // a nested unprivileged SOLO, which traps two instructions into a region
            // the manual explicitly allows to run for 256.
            //
            // Ch.16.1's "Disable process switch timeout occurs if unprivileged users
            // attempt to repeat SOLO's" describes a CONSEQUENCE, not a separate check,
            // and the ND-5000 control store settles it. SOLO_0 at 004524 arms the
            // region by OR-ing a modus-register bit (004531/004532) and TUTTI clears
            // that same bit at 004536. An OR is a level set: re-arming an armed bit
            // changes nothing, and there is no counter reset anywhere in the SOLO
            // path. So the timer runs from the FIRST SOLO of the region, and a repeat
            // trips it by running out the clock rather than by being detected.
            //
            // Leaving the counter alone on a nested SOLO is what makes that true here:
            // if it were reset, unprivileged code could hold the process switch
            // disabled forever by issuing SOLO every 200 instructions - the very thing
            // ch.16.1 forbids.
            //
            // INFERRED, not proven: the counter itself is not in the microcode - it is
            // hardware watching that modus bit - so this rests on the absence of a
            // reset in the SOLO path rather than on seeing the counter. Corpus case T9
            // in nd500x docs/SPEC-CORPUS-SOLO-TUTTI-DT-DE.md is the test that pins it.
            // Mirrors nd500x Instructions/CONTROL/Solo.c (commit ea4ed54).
            bool wasOpen = regs.ST.PSD;

            // Set Process Switch Disabled flag
            regs.ST.PSD = true;

            // Start the region's clock ONLY on the 0->1 transition. Counted in
            // macroinstructions by CheckSoloTimeout(), which also applies the
            // privileged exemption - SOLO itself is NOT privileged, so there is no
            // privilege test in this instruction at all.
            if (!wasOpen)
                cpu.ProcessSwitchTimeoutCounter = 0;

            // DEBUG: Logger.Log($"ND-500: SOLO disabled process switch at PC={regs.PC:X8} (privileged: {regs.ST.PIA}, timeout: {(regs.ST.PIA ? "unlimited" : "256 cycles")})", Logger.LogLevel.Machine);
        }
    }
}
