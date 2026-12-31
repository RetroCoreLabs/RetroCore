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
        /// SMOVN - String move m elements
        /// 
        /// Format: t SMOVN &lt;source/r/t/I1=&gt;, &lt;dest/w/t/I2=&gt;, &lt;m/r/W&gt;
        /// 
        /// Assembly:
        ///   BI SMOVN (string move m bits)        Hex 0xFD76
        ///   BY SMOVN (string move m bytes)       Hex 0xFD77
        ///   H  SMOVN (string move m halfwords)   Hex 0xFD78
        ///   W  SMOVN (string move m words)       Hex 0xFD79
        ///   F  SMOVN (string move m floats)      Hex 0xFD7A
        ///   D  SMOVN (string move m double floats) Hex 0xFD7B
        /// 
        /// Operation:
        ///   0 -&gt; i
        ///   while not end of strings and i &lt; m do
        ///     S(I1) -&gt; D(I2)
        ///     I1 + 1 -&gt; I1, I2 + 1 -&gt; I2
        ///     i + 1 -&gt; i
        ///   enddo
        /// 
        /// Description:
        ///   m items are moved from the &lt;source&gt; to the &lt;dest&gt; operand, unless the 
        ///   end of the &lt;source&gt; operand is reached or the &lt;dest&gt; operand is full. 
        ///   Overlap is taken care of.
        /// 
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        /// 
        /// Terminating conditions:
        ///   - outside source: K=0 Z=0 I1,I2 unmodified, DR trap condition
        ///   - outside dest: K=1 Z=0 I1,I2 unmodified, DR trap condition
        ///   - m items moved: K=0 Z=1 I1,I2 := next element
        ///   - source empty: K=0 Z=0 I1,I2 := next element
        ///   - dest full: K=1 Z=0 I1,I2 := next element
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 14.7
        /// </summary>
        void Smovn()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: SMOVN expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source descriptor address
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint sourceDescAddress = GetDescriptorAddress(fi.Operands[0]);

            // Read destination descriptor address  
            uint destDescAddress = GetDescriptorAddress(fi.Operands[1]);

            // Read m (count of items to move)
            uint m = (uint)ReadOperandValue(fi.Operands[2], DataType.W, 4);

            // Load string descriptors
            var sourceDesc = StringDescriptor.LoadFromMemory(cpu, sourceDescAddress);
            var destDesc = StringDescriptor.LoadFromMemory(cpu, destDescAddress);

            // String operations use I1 and I2 as index registers
            uint sourceIndex = regs.I1;
            uint destIndex = regs.I2;

            // ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS; terminating conditions of 14.7:
            // outside source K=0, outside dest K=1, Z=0, I1/I2 unmodified, DR trap condition.
            if (StringOutsideCheck(sourceIndex, sourceDesc.ElementCount, sourceDescAddress,
                    destIndex, destDesc.ElementCount, destDescAddress))
                return;

            // Overlap is taken care of (ND-05.009.4 14.7; page 244, OVERLAPPING STRINGS: when the
            // lengths are known before the start, "the microcode will take care of overlap; if
            // necessary, by operating on the string elements in the reverse order"). The number
            // of elements is known before the start: the smallest of m and what is left of the
            // source and the destination. Element k of the move is always source[I1+k] ->
            // dest[I2+k] (the manual's loop); only the ORDER changes, and only when the
            // destination starts above the source. The earlier reverse branch here was keyed on
            // the descriptors' base addresses (source above target) and lined the strings up at
            // their ends, so "2 of 4 elements" went to dest[2..3] from source[2..3] - the same
            // fault that broke the ND LINKER in SMOVE on 2026-08-09; and with the target above
            // the source it copied forward and repeated the first elements. Same rule as nd500x
            // STRING/Smovn.c and this repository's Smove.cs.
            uint n = m;
            uint sourceLeft = sourceDesc.ElementCount - sourceIndex;
            uint destLeft = destDesc.ElementCount - destIndex;
            if (n > sourceLeft)
                n = sourceLeft;
            if (n > destLeft)
                n = destLeft;

            // Compare start positions in bits, so BI strings (8 elements a byte) are ordered the
            // same way as the others.
            ulong elementBits = fi.DataType switch
            {
                DataType.BI => 1UL,
                DataType.BY => 8UL,
                DataType.H => 16UL,
                DataType.D => 64UL,
                _ => 32UL, // W, F
            };
            ulong sourceStart = (ulong)sourceDesc.BaseAddress * 8UL + (ulong)sourceIndex * elementBits;
            ulong destStart = (ulong)destDesc.BaseAddress * 8UL + (ulong)destIndex * elementBits;
            bool reverse = destStart > sourceStart;

            for (uint k = 0; k < n; k++)
            {
                uint off = reverse ? n - 1 - k : k;
                ulong elementValue = ReadElementValue(sourceDesc, sourceIndex + off, fi.DataType);
                // ABORT on a page fault during the read or the write: I1, I2 and the status
                // flags stay as they were and the restart after the page-in moves again from
                // the same I1 and I2; the read is checked before its write, so a failed read
                // is never stored. ND-05.009.4 section 4, trap timing "During" (page fault):
                // SMOVN's destinations (the string, I1, I2) have unpredictable values. With
                // UnwindOnAbortedAccess on (the default) the faulted access does not return
                // here; this guard is for the switch turned off, as in Smove. Same fix as
                // nd500x 3842d47 (nd-lang BUGS.md P16). For a reverse (overlapping) move a
                // restart is not the same as continuing (same open point as nd500x Smovn.c).
                if (cpu.InstructionAborted)
                    return;
                WriteElementValue(destDesc, destIndex + off, elementValue, fi.DataType);
                if (cpu.InstructionAborted)
                    return;
            }

            uint currentSourceIndex = sourceIndex + n;
            uint currentDestIndex = destIndex + n;
            uint itemsMoved = n;
            bool sourceEmpty = currentSourceIndex >= sourceDesc.ElementCount;
            bool destFull = false;

            // The terminating conditions in the manual's order: m items moved sets Z with K
            // clear; the destination running out sets K with Z clear; the source running out
            // leaves both clear. The microword engine on the corpus gives Z=1 for "m moved",
            // which the earlier reading of the A,BM00 terminator words missed.
            // The source running out (K=0 Z=0) is the remaining case of the else below. When both strings end at
            // the same element the source counts: it is the first in the list of 14.7 ("the instruction terminates
            // with the first one mentioned", 14), and the microprogram tests it first (003704B-003706B; ND-5000: 007432B).
            if (currentDestIndex >= destDesc.ElementCount)
            {
                destFull = true;
            }

            if (itemsMoved == m)
            {
                regs.ST.K = false;
                regs.ST.Z = true;
            }
            else if (destFull && !sourceEmpty)
            {
                regs.ST.K = true;
                regs.ST.Z = false;
            }
            else
            {
                regs.ST.K = false;
                regs.ST.Z = false;
            }

            // Update index registers to point to next elements
            regs.I1 = currentSourceIndex;
            regs.I2 = currentDestIndex;

            // DEBUG: Logger.Log($"ND-500: SMOVN instruction implemented at PC={regs.PC:X8} (from desc: 0x{sourceDescAddress:X8} to desc: 0x{destDescAddress:X8}, m={m}, moved={itemsMoved}, reverse: {reverse})", Logger.LogLevel.Machine);

            // Clear other status bits (as per manual)
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
