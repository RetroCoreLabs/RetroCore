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
        /// SLOCA - String locate element
        ///
        /// Format: t SLOCA &lt;source/r/t/I1=&gt;, &lt;test/r/BI,BY&gt;
        ///
        /// Assembly:
        ///   BI SLOCA (string locate bit)             Hex 0xFDAF
        ///   BY SLOCA (string locate byte)            Hex 0xFDB0
        ///
        /// Operation:
        ///   while not end of string
        ///   and S(I1) &lt;&gt; &lt;test&gt; do
        ///     I1 + 1 -&gt; I1
        ///   enddo
        ///   if S(I1) &gt;&gt; &lt;test&gt; then
        ///     0 -&gt; S
        ///   else
        ///     1 -&gt; S
        ///   endif
        ///
        /// Description:
        ///   Elements are skipped in the &lt;source&gt; string until an element
        ///   equal to the &lt;test&gt; operand is found or the end of the string
        ///   is reached. The S bit is set to 1 if the end of the string
        ///   is reached, otherwise it is set to 0.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions:
        ///   - outside source: K=0 Z=0 I1 unmodified, DR trap condition
        ///   - matching element: K=0 Z=1 I1 := matching element
        ///   - source empty: K=0 Z=0 I1 := next element
        ///
        /// Reference: ND-500 Reference Manual, Chapter 14.15
        /// </summary>
        void Sloca()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: SLOCA expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // The operand's EFFECTIVE ADDRESS is the descriptor's address - same rule as SMOVE
            // (see GetDescriptorAddress). The old code read the operand's VALUE as the address:
            // for the ND LINKER's `by sloca b.20,b.32` (helper 0xB0002860, descriptor {count=6,
            // base} sitting AT b.20) that made descAddress = 6 - the COUNT - and the descriptor
            // load from address 6 hit segment 0 with no capability, a PV the linker's trap
            // handler turned into an abort of every OPEN-DOMAIN. nd500x SYSTEM/Sloca.c:58 uses
            // operands[0].effective_address. [LINKER-B01 fix part 8, 2026-08-09]
            uint descAddress = GetDescriptorAddress(fi.Operands[0]);
            ulong testValue = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // Load string descriptor
            var desc = StringDescriptor.LoadFromMemory(cpu, descAddress);

            // String operations use I1 as index register
            uint index = regs.I1;

            // ND-05.009.4 14.1 and 14.15: outside source K=0, I1 unmodified, DR trap
            // condition. "Addressing a string of length zero will always be outside the string"
            // (14.1), so the empty string is the same row. S is not named in 14.15; 14.1 DATA
            // STATUS BITS leave it zero.
            // Z: 14.15 says 1, but both machines leave 0. The word that ends this case saves the status of the
            // constant 1: 004516B in the ND-500, 010133B (bits) and 010153B (bytes) in the ND-5000.
            if (StringExamineOutside(index >= desc.ElementCount, false, false,
                    descAddress, 1, index, desc.ElementCount))
                return;

            // Search for matching element
            bool found = false;
            while (index < desc.ElementCount)
            {
                // Read element from string
                ulong element = ReadElementValue(desc, index, fi.DataType);

                // ABORT on a page fault during the element read: store nothing, so I1 and the
                // status flags stay as they were and the restart after the page-in searches again
                // from the same I1. ND-05.009.4 section 4, trap timing "During" (page fault): an
                // instruction with one destination operand has not stored a result; SLOCA's one
                // result is I1. With UnwindOnAbortedAccess on (the default) the faulted read does
                // not return here at all; this guard is for the switch turned off, as in Smove.
                // nd500x f8353a1 measured the fault: COBOL-85 K01's run-time looking for LF in a
                // record whose page was not in memory stored I1 = 49 and read the whole file as
                // one record (nd-lang BUGS.md P15).
                if (cpu.InstructionAborted)
                    return;

                if (element == testValue)
                {
                    // Found matching element
                    found = true;
                    break;
                }

                index++;
            }

            // Update I1 register
            regs.I1 = index;

            // C and O are named by no SLOCA outcome, so they are reset (manual 6.5.1).
            regs.ST.C = false;
            regs.ST.O = false;

            // Set status flags based on result
            if (found)
            {
                // Matching element: K=0 Z=1 I1 := matching element
                regs.ST.K = false;
                regs.ST.Z = true;
                regs.ST.S = false;  // Match found (not end of string)
            }
            else
            {
                // End of string reached without match: K=0 Z=0 S=0.
                // The old `regs.ST.S = true` here was the whole divergence (golden S=1 != microword
                // S=0 across SYSTEM_sloca). Microcode is authority: SLOCA always ends with S=0 (see the
                // empty-string note above), so we CLEAR S rather than following the manual's "S=1 at
                // end of string" prose.
                regs.ST.K = false;
                regs.ST.Z = false;
                regs.ST.S = false;
            }

            // DEBUG: Logger.Log($"ND-500: SLOCA at PC={regs.PC:X8} (test: 0x{testValue:X}, found: {found}, index: {index}, S: {regs.ST.S})", Logger.LogLevel.Machine);
        }
    }
}
