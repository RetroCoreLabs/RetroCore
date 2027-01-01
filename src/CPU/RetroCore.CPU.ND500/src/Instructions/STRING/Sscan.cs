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
        /// SSCAN - String scan (Manual 14.16)
        ///
        /// Format: BY SSCAN &lt;source/r/BY/I1=&gt;, &lt;mask/r/BY&gt;, &lt;trans table/aa/BY&gt;
        ///
        /// Assembly:
        ///   BY SSCAN (string scan)                Hex 0xFDB1 / 176661B
        ///
        /// Operation:
        ///   while not end-of-source
        ///   and (table[S(I1)] AND mask) = 0 do
        ///     I1 + 1 -&gt; I1
        ///   enddo
        ///
        /// Description:
        ///   Scan the &lt;source&gt; string, translating each element through the
        ///   256-byte &lt;trans table&gt; and ANDing with &lt;mask&gt;, until a translated
        ///   element has any masked bit set (found) or the end of the source is
        ///   reached. This is NOT a plain equal-byte scan - both the mask and the
        ///   translate table participate.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions (manual 14.16):
        ///   - source outside:              K=0 Z=1 ; DR trap ; I1 unchanged
        ///   - (tr(byte) AND mask) != 0:    K=0 Z=0 ; I1 := found element
        ///   - source empty / end reached:  K=0 Z=1 ; I1 := next element
        ///   K CLEARED, Z CONDITIONAL, C/O/S CLEARED.
        ///
        /// Reference: ND-500 Reference Manual, Section 14.16. Mirrors nd500x Sscan.c.
        /// </summary>
        void Sscan()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: SSCAN expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // operand[0] = source string descriptor; operand[1] = mask BYTE value;
            // operand[2] = translate-table base (256-byte, absolute address).
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint sourceDescAddress = GetDescriptorAddress(fi.Operands[0]);
            byte mask = (byte)ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
            // operand[2] is the /aa/ translate-table operand: its EFFECTIVE ADDRESS is the
            // table base, not its memory CONTENTS. Reading the value (below the fix) picked up
            // the byte AT the table base as the pointer, truncated to BY width, so no entry ever
            // matched. Aligned with the correct siblings Scotr/Smvtr/Smvtu, whose comment cites
            // "the ND-5000 microword and nd500x use operands[2].effective_address".
            uint tableAddress = GetDescriptorAddress(fi.Operands[2]);

            var sourceDesc = LoadStringDescriptor(sourceDescAddress, fi.Operands[0]);

            uint srcIndex = regs.I1;

            // ND-05.009.4 14.1 and 14.16: outside source K=0 Z=1, I1 unmodified, DR trap condition.
            if (StringExamineOutside(srcIndex >= sourceDesc.ElementCount, true, false,
                    sourceDescAddress, 1, srcIndex, sourceDesc.ElementCount))
                return;

            // Scan until (table[S(I1)] AND mask) != 0, or end of source.
            bool found = false;
            while (srcIndex < sourceDesc.ElementCount)
            {
                byte element = (byte)(ReadElementValue(sourceDesc, srcIndex, fi.DataType) & 0xFF);
                byte translated = (byte)ReadDataOf(fi.Operands[2], tableAddress + element, 1);

                // ABORT on a page fault during the element or table read: store nothing, so I1
                // and the status flags stay as they were for the restart after the page-in.
                // ND-05.009.4 section 4, trap timing "During" (page fault): one destination
                // operand (I1) has not stored a result. With UnwindOnAbortedAccess on (the
                // default) the faulted read does not return here; this guard is for the switch
                // turned off, as in Smove. Same fix as nd500x 3842d47 (nd-lang BUGS.md P16).
                if (cpu.InstructionAborted)
                    return;
                if ((translated & mask) != 0)
                {
                    found = true;
                    break;
                }
                srcIndex++;
            }

            // Update I1: found element, or next element (end).
            regs.I1 = srcIndex;

            // Status: K/S/C/O cleared; Z=0 if found, Z=1 if end/empty reached.
            regs.ST.Z = !found;
            regs.ST.K = false;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
