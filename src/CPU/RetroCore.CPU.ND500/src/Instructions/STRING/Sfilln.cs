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
        /// SFILLN - String fill m elements
        ///
        /// Format: tn SFILLN &lt;dest/w/t/I2=&gt;, &lt;m/r/W&gt;
        ///
        /// Assembly:
        ///   BIn SFILLN (string fill m bits)        Hex 0xFD94+(n-1)
        ///   BYn SFILLN (string fill m bytes)       Hex 0xFD98+(n-1)
        ///   Hn  SFILLN (string fill m halfwords)   Hex 0xFD9C+(n-1)
        ///   Wn  SFILLN (string fill m words)         Hex 0xFDA0+(n-1)
        ///   Fn  SFILLN (string fill m floats)      Hex 0xFDA4+(n-1)
        ///   Dn  SFILLN (string fill m double float) Hex 0xFDA8+(n-1)
        ///
        /// Operation:
        ///   0 -&gt; i
        ///   while not end of string and i &lt; m do
        ///     tn -&gt; D(I2)
        ///     I2 + 1 -&gt; I2
        ///     i + 1 -&gt; i
        ///   enddo
        ///
        /// Description:
        ///   If the number of elements in the &lt;dest&gt; string, starting at the element
        ///   indicated by I2, is greater than m, the contents of the specified register
        ///   are stored in the m first elements of the &lt;dest&gt; string, starting at element I2.
        ///   Otherwise all elements of the &lt;dest&gt; string from I2 to the end are filled
        ///   with the contents of the register. m is unsigned.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions:
        ///   - outside dest: K=1 Z=0 I2 unmodified, DR trap condition
        ///   - m elements filled: K=0 Z=1 I2 := next element
        ///   - dest full: K=1 Z=0 I2 := next element
        ///
        /// Reference: ND-500 Reference Manual, Chapter 14.9
        /// </summary>
        void Sfilln()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: SFILLN expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // The string operand IS the descriptor address: the operand's effective address
            // points at the 8-byte descriptor. Do NOT dereference it with ReadOperandValue
            // (double indirection loaded a bogus descriptor from 0 and left the string unfilled).
            // The C reference uses fi->operands[0].effective_address here.
            uint destDescAddress = GetDescriptorAddress(fi.Operands[0]);

            // Read m (count of elements to fill)
            uint m = (uint)ReadOperandValue(fi.Operands[1], DataType.W, 4);

            // Load string descriptor
            var destDesc = StringDescriptor.LoadFromMemory(cpu, destDescAddress);

            // String operations use I2 as index register
            uint destIndex = regs.I2;

            // Get fill value from the specified register based on data type
            ulong fillValue = 0;
            switch (fi.DataType)
            {
                case DataType.BI:
                case DataType.BY:
                    fillValue = ReadIntegerRegister(fi.TargetRegister) & 0xFF;
                    break;
                case DataType.H:
                    fillValue = ReadIntegerRegister(fi.TargetRegister) & 0xFFFF;
                    break;
                case DataType.W:
                    fillValue = ReadIntegerRegister(fi.TargetRegister) & 0xFFFFFFFF;
                    break;
                case DataType.F:
                    fillValue = ReadFloatRegister(fi.TargetRegister) & 0xFFFFFFFF;
                    break;
                case DataType.D:
                    fillValue = ReadDoubleRegister(fi.TargetRegister);
                    break;
            }

            // Outside dest: K=1 Z=0, I2 unmodified, DR trap condition (ND-05.009.4 14.9).
            // 14.1 ADDRESSING OUTSIDE STRINGS: "If the pointer register points outside the
            // string when the instruction starts execution, a descriptor range trap condition
            // arises ... Addressing a string of length zero will always be outside the
            // string." No element is written.
            if (destIndex >= destDesc.ElementCount)
            {
                regs.ST.K = true;
                regs.ST.Z = false;
                regs.ST.S = false;
                regs.ST.C = false;
                regs.ST.O = false;
                cpu.TrapDescriptorRange(regs.PC, destDescAddress, 2, destIndex, destDesc.ElementCount);
                return;
            }

            // Implement string fill m elements operation
            uint currentIndex = destIndex;
            uint elementsFilled = 0;
            bool destFull = false;

            // Loop through string elements filling with register value (up to m elements)
            while (currentIndex < destDesc.ElementCount && elementsFilled < m)
            {
                // Write fill value to current element
                WriteElementValue(destDesc, currentIndex, fillValue, fi.DataType);

                // ABORT on a page fault during the write: I2 and the status flags stay as they
                // were and the restart after the page-in fills again from the same I2.
                // ND-05.009.4 section 4, trap timing "During" (page fault): SFILLN's destinations
                // (the string and I2) have unpredictable values. With UnwindOnAbortedAccess on
                // (the default) the faulted write does not return here; this guard is for the
                // switch turned off, as in Smove. Same fix as nd500x 3842d47 (nd-lang BUGS.md P16).
                if (cpu.InstructionAborted)
                    return;

                currentIndex++;
                elementsFilled++;
            }

            // Check termination conditions.
            // ND-05.009.4 14.1: "When more than one termination condition is reached at the
            // same time, the instruction terminates with the first one mentioned in the
            // termination condition list of the instruction." The SFILLN list (14.9) is
            // outside dest, m elements filled, dest full - so m filled is tested first. This
            // tested dest full first, which gave K=1 Z=0 when m ran out exactly at the end.
            if (elementsFilled == m)
            {
                // m elements filled
                regs.ST.K = false; // Not destination full
                regs.ST.Z = true;  // m elements filled
            }
            else if (currentIndex >= destDesc.ElementCount)
            {
                // Destination full - all elements filled
                destFull = true;
                regs.ST.K = true;  // Destination full
                regs.ST.Z = false; // Not all m elements filled
            }
            else
            {
                // Should not reach here, but handle gracefully
                regs.ST.K = false;
                regs.ST.Z = false;
            }

            // Update I2 register to point to next element (or end)
            regs.I2 = currentIndex;

            // DEBUG: Logger.Log($"ND-500: SFILLN instruction implemented at PC={regs.PC:X8} (desc: 0x{destDescAddress:X8}, m={m}, filled={elementsFilled})", Logger.LogLevel.Machine);

            // Clear other status bits (as per manual)
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
