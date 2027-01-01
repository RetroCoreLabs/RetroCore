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
        /// SMVUN - String move until
        ///
        /// Format: BY SMVUN &lt;source/r/BY/I1=&gt;, &lt;dest/w/BY/I2=&gt;, &lt;mask/r/BY&gt;, &lt;test/r/BY&gt;
        ///
        /// Assembly:
        ///   BY SMVUN (byte string move until)        Hex 0xFD73
        ///
        /// Operation:
        ///   while not end of strings
        ///   and S(I1) AND &lt;mask&gt; &lt;&gt; &lt;test&gt; do
        ///     S(I1) -&gt; D(I2), I1 + 1 -&gt; I1, I2 + 1 -&gt; I2
        ///   enddo
        ///
        /// Description:
        ///   Bytes are moved from the &lt;source&gt; to the &lt;dest&gt; operand until the
        ///   &lt;source&gt; is empty, the &lt;dest&gt; is full or the result of a logical AND
        ///   between the next byte to be moved and the value of the &lt;mask&gt; operand
        ///   is equal to the value of the &lt;test&gt; operand. Overlap is not taken care of.
        ///   The byte satisfying the until-condition is not moved.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions:
        ///   - outside source: K=0 Z=0 I1,I2 unmodified, DR trap condition
        ///   - outside dest: K=1 Z=0 I1,I2 unmodified, DR trap condition
        ///   - byte found: K=0 Z=1 I1,I2 := found byte in source
        ///   - source empty: K=0 Z=0 I1,I2 := next element
        ///   - dest full: K=1 Z=0 I1,I2 := next element
        ///
        /// Reference: ND-500 Reference Manual, Chapter 14.4
        /// </summary>
        void Smvun()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 4)
            {
                // DEBUG: Logger.Log($"ND-500: SMVUN expects 4 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source and destination descriptor addresses
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint sourceDescAddress = GetDescriptorAddress(fi.Operands[0]);
            uint destDescAddress = GetDescriptorAddress(fi.Operands[1]);

            // Read mask and test operands
            uint mask = (uint)ReadOperandValue(fi.Operands[2], fi.DataType, fi.DataWidth);
            uint test = (uint)ReadOperandValue(fi.Operands[3], fi.DataType, fi.DataWidth);

            // Load string descriptors
            var sourceDesc = LoadStringDescriptor(sourceDescAddress, fi.Operands[0]);
            var destDesc = LoadStringDescriptor(destDescAddress, fi.Operands[1]);

            // String operations use I1 and I2 as index registers
            uint sourceIndex = regs.I1;
            uint destIndex = regs.I2;

            // Implement string move until operation
            // ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS; terminating conditions of 14.4:
            // outside source K=0, outside dest K=1, I1/I2 unmodified, DR trap condition.
            if (StringOutsideCheck(sourceIndex, sourceDesc.ElementCount, sourceDescAddress,
                    destIndex, destDesc.ElementCount, destDescAddress))
                return;

            uint currentSourceIndex = sourceIndex;
            uint currentDestIndex = destIndex;
            bool sourceEmpty = false;
            bool destFull = false;
            bool byteFound = false;
            bool outsideSource = false;
            bool outsideDest = false;

            // Copy elements until until condition met, source empty, or dest full
            while (currentSourceIndex < sourceDesc.ElementCount && currentDestIndex < destDesc.ElementCount)
            {
                // Read source element
                ulong sourceElement = ReadElementValue(sourceDesc, currentSourceIndex, fi.DataType);

                // Check until condition: (sourceElement AND mask) == test
                if ((sourceElement & mask) == test)
                {
                    byteFound = true;
                    break;
                }

                // Move element to destination
                WriteElementValue(destDesc, currentDestIndex, sourceElement, fi.DataType);

                // Advance indices
                currentSourceIndex++;
                currentDestIndex++;
            }

            // Check termination conditions
            if (byteFound)
            {
                // Byte satisfying until condition found
                regs.ST.K = false; // Not outside range
                regs.ST.Z = true;  // Byte found
            }
            else if (currentSourceIndex >= sourceDesc.ElementCount)
            {
                // Source empty
                sourceEmpty = true;
                regs.ST.K = false; // Not outside range
                regs.ST.Z = false; // Not byte found
            }
            else if (currentDestIndex >= destDesc.ElementCount)
            {
                // Dest full
                destFull = true;
                regs.ST.K = true;  // Outside range (dest full)
                regs.ST.Z = false; // Not byte found
            }

            // Update index registers
            regs.I1 = currentSourceIndex;
            regs.I2 = currentDestIndex;

            // DEBUG: Logger.Log($"ND-500: SMVUN instruction implemented at PC={regs.PC:X8} (src: 0x{sourceDescAddress:X8}, dst: 0x{destDescAddress:X8}, mask: 0x{mask:X8}, test: 0x{test:X8}, found: {byteFound})", Logger.LogLevel.Machine);

            // Clear other status bits (as per manual)
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
