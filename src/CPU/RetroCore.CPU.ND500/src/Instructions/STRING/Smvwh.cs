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
        /// SMVWH - String move while
        ///
        /// Format: BY SMVWH &lt;source/r/BY/I1=&gt;, &lt;dest/w/BY/I2=&gt;, &lt;mask/r/BY&gt;, &lt;test/r/BY&gt;
        ///
        /// Assembly:
        ///   BY SMVWH (byte string move while)        Hex 0xFD72
        ///
        /// Operation:
        ///   while not end of strings
        ///   and S(I1) AND &lt;mask&gt; = &lt;test&gt; do
        ///     S(I1) -&gt; D(I2), I1 + 1 -&gt; I1, I2 + 1 -&gt; I2
        ///   enddo
        ///
        /// Description:
        ///   Bytes are moved from the &lt;source&gt; operand to the &lt;dest&gt; operand.
        ///   When the result of a logical AND between the moved byte and the
        ///   &lt;mask&gt; operand is equal to the value of the &lt;test&gt; operand, the
        ///   moving continues until the &lt;source&gt; operand is empty or the
        ///   &lt;dest&gt; operand is full. Overlap is not taken care of.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions:
        ///   - outside source: K=0 Z=0 I1,I2 unmodified, DR trap condition
        ///   - outside dest: K=1 Z=0 I1,I2 unmodified, DR trap condition
        ///   - different bytes: K=0 Z=0 I1,I2 := differing bytes
        ///   - source empty: K=0 Z=1 I1,I2 := next element
        ///   - dest full: K=1 Z=1 I1,I2 := next element
        ///
        /// Reference: ND-500 Reference Manual, Chapter 14.3
        /// </summary>
        void Smvwh()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 4)
            {
                // DEBUG: Logger.Log($"ND-500: SMVWH expects 4 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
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

            // Implement string move while operation
            // ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS; terminating conditions of 14.3:
            // outside source K=0, outside dest K=1, I1/I2 unmodified, DR trap condition.
            if (StringOutsideCheck(sourceIndex, sourceDesc.ElementCount, sourceDescAddress,
                    destIndex, destDesc.ElementCount, destDescAddress))
                return;

            uint currentSourceIndex = sourceIndex;
            uint currentDestIndex = destIndex;
            bool sourceEmpty = false;
            bool destFull = false;
            bool differentBytes = false;
            bool outsideSource = false;
            bool outsideDest = false;

            // Copy elements while condition is met, until source empty or dest full
            while (currentSourceIndex < sourceDesc.ElementCount && currentDestIndex < destDesc.ElementCount)
            {
                // Read source element
                ulong sourceElement = ReadElementValue(sourceDesc, currentSourceIndex, fi.DataType);

                // Check while condition: (sourceElement AND mask) == test
                if ((sourceElement & mask) != test)
                {
                    differentBytes = true;
                    break;
                }

                // Move element to destination
                WriteElementValue(destDesc, currentDestIndex, sourceElement, fi.DataType);

                // Advance indices
                currentSourceIndex++;
                currentDestIndex++;
            }

            // Check termination conditions
            if (differentBytes)
            {
                // Different bytes found (condition no longer met)
                regs.ST.K = false; // Not outside range
                regs.ST.Z = false; // Not source empty or dest full
            }
            else if (currentSourceIndex >= sourceDesc.ElementCount)
            {
                // Source empty: K clear, Z SET. B30 SMVWHBY_F04 @007170 is ALU,FZRO with
                // ST,SAVA, which latches Z=1; the earlier reading took the A,BM00 terminator
                // of the other string instructions and left Z clear.
                sourceEmpty = true;
                regs.ST.K = false;
                regs.ST.Z = true;
            }
            else if (currentDestIndex >= destDesc.ElementCount)
            {
                // Destination full: K and Z BOTH set (@007172 K,ONE after the same FZRO).
                destFull = true;
                regs.ST.K = true;
                regs.ST.Z = true;
            }

            // Update index registers
            regs.I1 = currentSourceIndex;
            regs.I2 = currentDestIndex;

            // DEBUG: Logger.Log($"ND-500: SMVWH instruction implemented at PC={regs.PC:X8} (src: 0x{sourceDescAddress:X8}, dst: 0x{destDescAddress:X8}, mask: 0x{mask:X8}, test: 0x{test:X8}, different: {differentBytes})", Logger.LogLevel.Machine);

            // Clear other status bits (as per manual)
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
