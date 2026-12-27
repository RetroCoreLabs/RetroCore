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
        /// SFILL - String fill
        ///
        /// Format: tn SFILL &lt;dest/w/t/I2=&gt;
        ///
        /// Assembly:
        ///   BIn SFILL (bit string fill)           Hex 0xFD7C+(n-1)
        ///   BYn SFILL (byte string fill)          Hex 0xFD80+(n-1)
        ///   Hn  SFILL (halfword string fill)     Hex 0xFD84+(n-1)
        ///   Wn  SFILL (word string fill)         Hex 0xFD88+(n-1)
        ///   Fn  SFILL (float string fill)        Hex 0xFD8C+(n-1)
        ///   Dn  SFILL (double float string fill) Hex 0xFD90+(n-1)
        ///
        /// Operation:
        ///   while not end of string do
        ///     tn -&gt; D(I2)
        ///     I2 + 1 -&gt; I2
        ///   enddo
        ///
        /// Description:
        ///   The contents of the specified register are put into every element
        ///   of the &lt;dest&gt; string starting at the element specified by the I2 register.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions:
        ///   - outside dest: K=1 I2 unmodified, DR trap condition
        ///   - string filled: K=1 I2 := next element
        ///
        /// Reference: ND-500 Reference Manual, Chapter 14.8
        /// </summary>
        void Sfill()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: SFILL expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // The string operand IS the descriptor address: the operand's effective address
            // points at the 8-byte descriptor. Do NOT dereference it with ReadOperandValue
            // (that would read the first descriptor word and use it as an address - a double
            // indirection that loaded a bogus descriptor from 0 and left the string unfilled).
            // The C reference uses fi->operands[0].effective_address here.
            uint destDescAddress = GetDescriptorAddress(fi.Operands[0]);

            // Load string descriptor
            var destDesc = StringDescriptor.LoadFromMemory(cpu, destDescAddress);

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

            // String operations use I2 as index register
            uint destIndex = regs.I2;

            // Outside dest: K=1, I2 unmodified, DR trap condition (ND-05.009.4 14.8).
            // 14.1 ADDRESSING OUTSIDE STRINGS: "If the pointer register points outside the
            // string when the instruction starts execution, a descriptor range trap condition
            // arises ... Addressing a string of length zero will always be outside the
            // string." Z is not in the SFILL list, so it is zero (14.1 DATA STATUS BITS).
            // For BI2/BY2/H2/W2 SFILL the fill register R2 IS I2, so its value is the index.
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

            // Implement string fill operation
            uint currentIndex = destIndex;
            bool destFull = false;

            // Loop through string elements filling with register value
            while (currentIndex < destDesc.ElementCount)
            {
                // Write fill value to current element
                WriteElementValue(destDesc, currentIndex, fillValue, fi.DataType);

                currentIndex++;
            }

            // Check termination conditions
            if (currentIndex >= destDesc.ElementCount)
            {
                // Destination full - all elements filled
                destFull = true;
                regs.ST.K = true;  // Destination full
                regs.ST.Z = false; // Not zero condition
            }

            // Update I2 register to point to next element (or end)
            regs.I2 = currentIndex;

            // DEBUG: Logger.Log($"ND-500: SFILL instruction implemented at PC={regs.PC:X8} (desc: 0x{destDescAddress:X8}, fill: 0x{fillValue:X8}, filled: {currentIndex})", Logger.LogLevel.Machine);

            // Clear other status bits (as per manual)
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
