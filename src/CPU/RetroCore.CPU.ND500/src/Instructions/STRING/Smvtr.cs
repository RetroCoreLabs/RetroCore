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
        /// SMVTR - String move translated
        ///
        /// Format: BY SMVTR &lt;source/r/BY/I1=&gt;, &lt;dest/w/BY/I2=&gt;, &lt;trans table/aa/BY&gt;
        ///
        /// Assembly:
        ///   BY SMVTR (byte string move translated)   Hex 0xFD74
        ///
        /// Operation:
        ///   while not end of strings do
        ///     tr(S(I1)) -&gt; D(I2), I1 + 1 -&gt; I1, I2 + 1 -&gt; I2
        ///   enddo
        ///
        /// Description:
        ///   Bytes from the &lt;source&gt; operand are translated via a translation table
        ///   found at the address specified in the operand &lt;trans table&gt;.
        ///   Translated bytes are moved from the &lt;source&gt; to the &lt;dest&gt; operand
        ///   until the &lt;source&gt; is empty or the &lt;dest&gt; is full. Overlap is taken care of.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions:
        ///   - outside source: K=0 I1,I2 unmodified, DR trap condition
        ///   - outside dest: K=1 I1,I2 unmodified, DR trap condition
        ///   - source empty: K=0 I1,I2 := next element
        ///   - dest full: K=1 I1,I2 := next element
        ///
        /// Reference: ND-500 Reference Manual, Chapter 14.5
        /// </summary>
        void Smvtr()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: SMVTR expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source and destination descriptor addresses
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint sourceDescAddress = GetDescriptorAddress(fi.Operands[0]);
            uint destDescAddress = GetDescriptorAddress(fi.Operands[1]);

            // Read translation table address. The <trans table/aa/BY> operand is an ADDRESS
            // operand: its EFFECTIVE ADDRESS is the table base, NOT the byte stored there.
            // ReadOperandValue (memory contents) yielded a bogus pointer so every translate read 0.
            // Both the ND-5000 microword and nd500x use operands[2].effective_address; align to that.
            uint transTableAddress = GetDescriptorAddress(fi.Operands[2]);

            // Load string descriptors
            var sourceDesc = StringDescriptor.LoadFromMemory(cpu, sourceDescAddress);
            var destDesc = StringDescriptor.LoadFromMemory(cpu, destDescAddress);

            // String operations use I1 and I2 as index registers
            uint sourceIndex = regs.I1;
            uint destIndex = regs.I2;

            // Implement string move translated operation
            // ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS; terminating conditions of 14.5:
            // outside source K=0, outside dest K=1, I1/I2 unmodified, DR trap condition.
            if (StringOutsideCheck(sourceIndex, sourceDesc.ElementCount, sourceDescAddress,
                    destIndex, destDesc.ElementCount, destDescAddress))
                return;

            uint currentSourceIndex = sourceIndex;
            uint currentDestIndex = destIndex;
            bool sourceEmpty = false;
            bool destFull = false;
            bool outsideSource = false;
            bool outsideDest = false;

            // Copy elements until source empty or dest full.
            // "Overlap is taken care of" (14.5 and 14.1): the length is known before the start, so when the
            // destination starts above the source the elements are moved from the last to the first, as in SMOVE.
            uint n = Math.Min(sourceDesc.ElementCount - sourceIndex, destDesc.ElementCount - destIndex);
            bool reverse = (ulong)destDesc.BaseAddress + destIndex > (ulong)sourceDesc.BaseAddress + sourceIndex;
            for (uint k = 0; k < n; k++)
            {
                uint off = reverse ? n - 1 - k : k;
                // Read source element
                ulong sourceElement = ReadElementValue(sourceDesc, sourceIndex + off, fi.DataType);

                // Translate source element using translation table
                byte translatedElement = (byte)(cpu.ReadVirtualMemory(transTableAddress + (uint)(sourceElement & 0xFF)) & 0xFF);

                // Write translated element to destination
                WriteElementValue(destDesc, destIndex + off, translatedElement, fi.DataType);
            }

            // Advance indices
            currentSourceIndex += n;
            currentDestIndex += n;

            // Check termination conditions
            if (currentSourceIndex >= sourceDesc.ElementCount)
            {
                // Source empty
                sourceEmpty = true;
                regs.ST.K = false; // Not outside range
            }
            else if (currentDestIndex >= destDesc.ElementCount)
            {
                // Dest full
                destFull = true;
                regs.ST.K = true; // Outside range (dest full)
            }

            // Update index registers
            regs.I1 = currentSourceIndex;
            regs.I2 = currentDestIndex;

            // DEBUG: Logger.Log($"ND-500: SMVTR instruction implemented at PC={regs.PC:X8} (src: 0x{sourceDescAddress:X8}, dst: 0x{destDescAddress:X8}, trans: 0x{transTableAddress:X8})", Logger.LogLevel.Machine);

            // Clear other status bits (as per manual)
            regs.ST.Z = false;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
