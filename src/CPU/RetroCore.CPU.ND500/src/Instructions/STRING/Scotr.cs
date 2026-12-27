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
        /// SCOTR - String compare translated
        ///
        /// Format: BY SCOTR &lt;source-1/r/BY/I1=&gt;, &lt;source-2/r/BY/I2=&gt;, &lt;trans table/aa/BY&gt;
        ///
        /// Assembly:
        ///   BY SCOTR (string compare translated)      Hex 0xFDAD
        ///
        /// Operation:
        ///   while not end of strings
        ///   and tr(S(I1)) = tr(D(I2)) do
        ///     I1 + 1 -&gt; I1, I2 + 1 -&gt; I2
        ///   enddo
        ///
        /// Description:
        ///   Translated bytes from the &lt;source-1&gt; string are compared with the
        ///   corresponding translated bytes in the &lt;source-2&gt; string. The comparison
        ///   continues until unequal bytes are found, or until the end of the
        ///   &lt;source-1&gt; or &lt;source-2&gt; string is reached. The byte elements are
        ///   considered to be unsigned values. The same outside-string rules as
        ///   for SCOMP apply.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions: Same as for SCOMP
        ///
        /// Reference: ND-500 Reference Manual, Chapter 14.11
        /// </summary>
        void Scotr()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: SCOTR expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source descriptor addresses
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint source1DescAddress = GetDescriptorAddress(fi.Operands[0]);
            uint source2DescAddress = GetDescriptorAddress(fi.Operands[1]);

            // Read translation table address. The <trans table/aa/BY> operand is an ADDRESS
            // operand: its EFFECTIVE ADDRESS is the table base, NOT the byte stored there.
            // Using ReadOperandValue (memory contents) read the first identity-table bytes as a
            // bogus pointer, so every translate returned 0 - masked here (comparing two equal
            // zeros still matches) but it broke SMVTU's move (gated on translated != 0). Both the
            // ND-5000 microword and nd500x use operands[2].effective_address; align to that.
            uint transTableAddress = GetDescriptorAddress(fi.Operands[2]);

            // Load string descriptors
            var source1Desc = StringDescriptor.LoadFromMemory(cpu, source1DescAddress);
            var source2Desc = StringDescriptor.LoadFromMemory(cpu, source2DescAddress);

            // String operations use I1 and I2 as index registers
            uint source1Index = regs.I1;
            uint source2Index = regs.I2;

            // ND-05.009.4 14.1 and 14.11: both outside compare as exact match (K=0 Z=1 S=0);
            // source-1 outside as "source-1 shorter" (K=0 Z=0 S=1); source-2 outside as
            // "source-1 longer" (K=0 Z=0 S=0); I1, I2 unmodified, DR trap condition.
            bool outside1 = source1Index >= source1Desc.ElementCount;
            bool outside2 = source2Index >= source2Desc.ElementCount;
            if (StringExamineOutside(outside1 || outside2, outside1 && outside2, outside1 && !outside2,
                    outside1 ? source1DescAddress : source2DescAddress, outside1 ? (byte)1 : (byte)2,
                    outside1 ? source1Index : source2Index,
                    outside1 ? source1Desc.ElementCount : source2Desc.ElementCount))
                return;

            // Implement string compare translated operation
            uint currentSource1Index = source1Index;
            uint currentSource2Index = source2Index;
            bool source1Outside = false;
            bool source2Outside = false;
            bool exactMatch = false;
            bool source1Longer = false;
            bool source2Longer = false;
            bool source1Greater = false;
            bool source1Smaller = false;

            // Compare elements until difference found or both strings exhausted
            while (!source1Outside && !source2Outside)
            {
                // Get elements
                ulong element1 = ReadElementValue(source1Desc, currentSource1Index, fi.DataType);
                ulong element2 = ReadElementValue(source2Desc, currentSource2Index, fi.DataType);

                // Translate elements using translation table
                byte translated1 = (byte)(cpu.ReadVirtualMemory(transTableAddress + (uint)(element1 & 0xFF)) & 0xFF);
                byte translated2 = (byte)(cpu.ReadVirtualMemory(transTableAddress + (uint)(element2 & 0xFF)) & 0xFF);

                // Compare translated elements
                if (translated1 != translated2)
                {
                    // Found difference
                    if (translated1 > translated2)
                    {
                        source1Greater = true;
                    }
                    else
                    {
                        source1Smaller = true;
                    }
                    break;
                }

                // Elements match, advance indices
                currentSource1Index++;
                currentSource2Index++;

                if (currentSource1Index >= source1Desc.ElementCount)
                    source1Outside = true;

                if (currentSource2Index >= source2Desc.ElementCount)
                    source2Outside = true;
            }

            // Determine termination condition
            if (source1Outside && source2Outside)
            {
                // Both strings exhausted - exact match
                exactMatch = true;
                regs.ST.K = false; // Not outside range
                regs.ST.Z = true;  // Exact match
                regs.ST.S = false; // Not length difference
            }
            else if (source1Greater)
            {
                // Source1 greater
                regs.ST.K = true;  // Greater byte in source1
                regs.ST.Z = false; // Not exact match
                regs.ST.S = false; // Not smaller
            }
            else if (source1Smaller)
            {
                // Source1 smaller
                regs.ST.K = true;  // Smaller byte in source1
                regs.ST.Z = false; // Not exact match
                regs.ST.S = true;  // Smaller
            }
            else if (source1Outside && !source2Outside)
            {
                // Source1 exhausted first - source2 longer
                source2Longer = true;
                regs.ST.K = false; // Not greater/smaller
                regs.ST.Z = false; // Not exact match
                regs.ST.S = true;  // Source2 longer
            }
            else if (!source1Outside && source2Outside)
            {
                // Source2 exhausted first - source1 longer
                source1Longer = true;
                regs.ST.K = false; // Not greater/smaller
                regs.ST.Z = false; // Not exact match
                regs.ST.S = false; // Source1 longer
            }

            // Update index registers
            regs.I1 = currentSource1Index;
            regs.I2 = currentSource2Index;

            // DEBUG: Logger.Log($"ND-500: SCOTR instruction implemented at PC={regs.PC:X8} (desc1: 0x{source1DescAddress:X8}, desc2: 0x{source2DescAddress:X8}, trans: 0x{transTableAddress:X8})", Logger.LogLevel.Machine);

            // Clear other status bits (as per manual)
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
