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
        /// SMOVE - String move
        ///
        /// Format: t SMOVE &lt;source/r/t/I1=&gt;, &lt;dest/w/t/I2=&gt;
        ///
        /// Assembly:
        ///   BI SMOVE (string move bits)        Hex 0xFD70
        ///   BY SMOVE (string move bytes)       Hex 0xFD71
        ///   H  SMOVE (string move halfwords)   Hex 0xFD72
        ///   W  SMOVE (string move words)       Hex 0xFD73
        ///   F  SMOVE (string move floats)      Hex 0xFD74
        ///   D  SMOVE (string move double floats) Hex 0xFD75
        ///
        /// Operation:
        ///   while not end of strings do
        ///     S(I1) -&gt; D(I2)
        ///     I1 + 1 -&gt; I1, I2 + 1 -&gt; I2
        ///   enddo
        ///
        /// Description:
        ///   Elements are moved from the &lt;source&gt; to the &lt;dest&gt; operand until
        ///   the &lt;source&gt; operand is empty or the &lt;dest&gt; operand is full.
        ///   Overlap is taken care of.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions:
        ///   - outside source: K=0 Z=0 I1,I2 unmodified, DR trap condition
        ///   - outside dest: K=1 Z=0 I1,I2 unmodified, DR trap condition
        ///   - source empty: K=0 Z=1 I1,I2 := next element
        ///   - dest full: K=1 Z=0 I1,I2 := next element
        ///
        /// Reference: ND-500 Reference Manual, Chapter 14.2
        /// </summary>
        void Smove()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: SMOVE expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // String operations use I1 and I2 as index registers
            uint sourceIndex = regs.I1;
            uint destIndex = regs.I2;

            // Read source descriptor address
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint sourceDescAddress = GetDescriptorAddress(fi.Operands[0]);

            // Read destination descriptor address  
            uint destDescAddress = GetDescriptorAddress(fi.Operands[1]);

            // Load string descriptors
            var sourceDesc = LoadStringDescriptor(sourceDescAddress, fi.Operands[0]);
            var destDesc = LoadStringDescriptor(destDescAddress, fi.Operands[1]);

            // ABORT if either descriptor load page-faulted - the counts/base addresses are garbage
            // and the move below would run off them. Re-executes after pagein. See InstructionAborted.
            if (cpu.InstructionAborted)
                return;

            // Overlap is taken care of (ND-05.009.4 EN page 246, 14.2: "Overlap is taken care of";
            // page 244, OVERLAPPING STRINGS: when the string lengths are known before the start,
            // "the microcode will take care of overlap; if necessary, by operating on the string
            // elements in the reverse order"). The move below starts at I1/I2 in both directions:
            // element k of the move is always source[I1+k] -> dest[I2+k]; only the ORDER changes,
            // and only when the destination starts above the source. An earlier reverse branch
            // (keyed on base addresses, and end-aligning the two strings, so a 1-element move into
            // a 256-element destination wrote dest[255]) broke the ND LINKER's token parser on
            // 2026-08-09 and was replaced by a forward-only copy. Forward-only repeats the first
            // elements when the destination is above the source: the real INTERF INTDIS gave
            // " 111" for 123 in a field of 4 and "2121212121" for 2147483647 in a field of 12
            // (nd-lang BUGS.md P41). Same fix as nd500x STRING/Smove.c, which follows Smovn.c.
            // ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS; terminating conditions of 14.2:
            // outside source K=0, outside dest K=1, I1/I2 unmodified, DR trap condition.
            if (StringOutsideCheck(sourceIndex, sourceDesc.ElementCount, sourceDescAddress,
                    destIndex, destDesc.ElementCount, destDescAddress))
                return;

            // Number of elements moved: the shorter of what is left of the source and the destination.
            uint n = sourceDesc.ElementCount - sourceIndex;
            uint destLeft = destDesc.ElementCount - destIndex;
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
                // ABORT on a page fault during the element read/write: do not continue the
                // move from inside the dispatched handler and do not commit I1/I2 or the status
                // flags below. The read is checked before its write, so a failed read is never
                // stored. The restart re-copies from the original I1/I2 after pagein; for a reverse
                // (overlapping) move that is not the same as continuing (same open point as nd500x
                // Smovn.c). Mirrors nd500x STRING/Smv*.c guards.
                if (cpu.InstructionAborted)
                    return;
                WriteElementValue(destDesc, destIndex + off, elementValue, fi.DataType);
                if (cpu.InstructionAborted)
                    return;
            }

            uint currentSourceIndex = sourceIndex + n;
            uint currentDestIndex = destIndex + n;

            // Termination flags. Z is NOT set on completion: the real B30 microcode terminator is
            // `ALU,A A,BM00 B,X1 ST,SAVA` (e.g. @006257 -> SOUR_RANGE, @006261 -> DEST_RANGE) and
            // A,BM00 = 1<<0 = 1, so ST,SAVA latches Z=0. The termination REASON is carried in K:
            // SOUR_RANGE @003117 sets K,ZRO (source exhausted -> K=0), DEST_RANGE @003122 sets
            // K,ONE (dest full -> K=1). Source-exhausted must CLEAR K (the old code only ever set
            // it, leaving a stale K=1 from earlier instructions) - matches nd500x Smove.c.
            if (currentSourceIndex >= sourceDesc.ElementCount)
            {
                regs.ST.K = false;   // Source exhausted
            }
            else if (currentDestIndex >= destDesc.ElementCount)
            {
                regs.ST.K = true;    // Destination full
            }

            // Update index registers to point to next elements
            regs.I1 = currentSourceIndex;
            regs.I2 = currentDestIndex;

            // DEBUG: Logger.Log($"ND-500: SMOVE instruction implemented at PC={regs.PC:X8} (from desc: 0x{sourceDescAddress:X8} to desc: 0x{destDescAddress:X8}, overlap: {hasOverlap}, src: {currentSourceIndex}, dest: {currentDestIndex})", Logger.LogLevel.Machine);

            // Clear other status bits (as per manual)
            regs.ST.Z = false;  // microcode leaves Z=0 on completion (see the SMOVE terminator note above)
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
