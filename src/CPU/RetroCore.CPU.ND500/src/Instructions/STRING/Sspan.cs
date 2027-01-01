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
        /// SSPAN - String span (Manual 14.17)
        ///
        /// Format: BY SSPAN &lt;source/r/BY/I1=&gt;, &lt;mask/r/BY&gt;, &lt;trans table/aa/BY&gt;
        ///
        /// Assembly:
        ///   BY SSPAN (string span)                Hex 0xFDB2 / 176662B
        ///
        /// Operation:
        ///   while not end-of-source
        ///   and (table[S(I1)] AND mask) != 0 do
        ///     I1 + 1 -&gt; I1
        ///   enddo
        ///
        /// Description:
        ///   The complement of SSCAN: span (skip) elements while the translated,
        ///   masked element is nonzero; stop at the first element whose translated,
        ///   masked value is zero, or at the end of the source. Both the mask and
        ///   the 256-byte translate table participate.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions (manual 14.17):
        ///   - source outside:              K=0 Z=0 ; DR trap ; I1 unchanged
        ///   - (tr(byte) AND mask) == 0:    K=0 Z=1 ; I1 := found element
        ///   - source empty / end reached:  K=0 Z=0 ; I1 := next element
        ///   K CLEARED, Z CONDITIONAL, C/O/S CLEARED.
        ///
        /// Reference: ND-500 Reference Manual, Section 14.17. Mirrors nd500x Sspan.c.
        /// </summary>
        void Sspan()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: SSPAN expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // operand[0] = source string descriptor; operand[1] = mask BYTE value;
            // operand[2] = translate-table base (256-byte, absolute address).
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint sourceDescAddress = GetDescriptorAddress(fi.Operands[0]);
            byte mask = (byte)ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
            // operand[2] is the /aa/ translate-table operand: its EFFECTIVE ADDRESS is the
            // table base, not its memory CONTENTS - same bug and fix as Sscan. Aligned with the
            // correct siblings Scotr/Smvtr/Smvtu (operands[2].effective_address).
            uint tableAddress = GetDescriptorAddress(fi.Operands[2]);

            var sourceDesc = LoadStringDescriptor(sourceDescAddress, fi.Operands[0]);

            uint srcIndex = regs.I1;

            // ND-05.009.4 14.1 and 14.17: outside source K=0 Z=0, I1 unmodified, DR trap condition.
            if (StringExamineOutside(srcIndex >= sourceDesc.ElementCount, false, false,
                    sourceDescAddress, 1, srcIndex, sourceDesc.ElementCount))
                return;

            // Span while (table[S(I1)] AND mask) != 0, stopping when it becomes zero.
            bool stoppedOnZero = false;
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
                if ((translated & mask) == 0)
                {
                    stoppedOnZero = true;
                    break;
                }
                srcIndex++;
            }

            // Update I1: stopping element, or next element (end).
            regs.I1 = srcIndex;

            // Status: K/S/C/O cleared; Z=1 if stopped on a masked-zero element,
            // Z=0 if the source was exhausted/empty (manual 14.17).
            regs.ST.Z = stoppedOnZero;
            regs.ST.K = false;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
