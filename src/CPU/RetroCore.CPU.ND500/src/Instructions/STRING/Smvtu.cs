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
        /// SMVTU - String move translated until
        ///
        /// Format: BY SMVTU &lt;source/r/BY/I1=&gt;, &lt;dest/w/BY/I2=&gt;, &lt;trans table/aa/BY&gt;
        ///
        /// Assembly:
        ///   BY SMVTU (byte string move translated until) Hex 0xFD75
        ///
        /// Operation:
        ///   while not end of strings
        ///   and tr(S(I1)) &lt;&gt; ASCII "escape" do
        ///     if tr(S(I1)) &lt;&gt; zero then
        ///       tr(S(I1)) -&gt; D(I2), I2 + 1 -&gt; I2
        ///     endif
        ///     I1 + 1 -&gt; I1
        ///   enddo
        ///
        /// Description:
        ///   Bytes from the &lt;source&gt; operand are translated via the translation table
        ///   found at the address specified in the &lt;trans table&gt; operand. Translated
        ///   bytes are moved from &lt;source&gt; to &lt;dest&gt; string if they are not zero.
        ///   The move operation stops if the translated byte is equal to ASCII "escape"
        ///   (10BH or 33B), the &lt;source&gt; operand is empty, or the &lt;dest&gt; operand full.
        ///   Overlap is not taken care of. The "escape" character is not moved.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions:
        ///   - outside source: K=0 Z=0 I1,I2 unmodified, DR trap condition
        ///   - outside dest: K=1 Z=0 I1,I2 unmodified, DR trap condition
        ///   - "escape" found: K=0 Z=1 I1,I2 := position of "escape"
        ///   - source empty: K=0 Z=0 I1,I2 := next element
        ///   - dest full: K=1 Z=0 I1,I2 := next element
        ///
        /// Reference: ND-500 Reference Manual, Chapter 14.6
        /// </summary>
        void Smvtu()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: SMVTU expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source and destination descriptor addresses
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint sourceDescAddress = GetDescriptorAddress(fi.Operands[0]);
            uint destDescAddress = GetDescriptorAddress(fi.Operands[1]);

            // Read translation table address. The <trans table/aa/BY> operand is an ADDRESS
            // operand: its EFFECTIVE ADDRESS is the table base, NOT the byte stored there.
            // ReadOperandValue (memory contents) yielded a bogus pointer so every translate read 0,
            // and since the move is gated on translated != 0 the destination index never advanced
            // (golden I2=0 vs microword I2=10). Both the ND-5000 microword and nd500x use
            // operands[2].effective_address; align to that.
            uint transTableAddress = GetDescriptorAddress(fi.Operands[2]);

            // Load string descriptors
            var sourceDesc = StringDescriptor.LoadFromMemory(cpu, sourceDescAddress);
            var destDesc = StringDescriptor.LoadFromMemory(cpu, destDescAddress);

            // String operations use I1 and I2 as index registers
            uint sourceIndex = regs.I1;
            uint destIndex = regs.I2;

            // Implement string move translated until operation
            // ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS; terminating conditions of 14.6:
            // outside source K=0, outside dest K=1, I1/I2 unmodified, DR trap condition.
            if (StringOutsideCheck(sourceIndex, sourceDesc.ElementCount, sourceDescAddress,
                    destIndex, destDesc.ElementCount, destDescAddress))
                return;

            uint currentSourceIndex = sourceIndex;
            uint currentDestIndex = destIndex;
            bool sourceEmpty = false;
            bool destFull = false;
            bool escapeFound = false;
            bool outsideSource = false;
            bool outsideDest = false;

            // Copy elements until escape found, source empty, or dest full
            while (currentSourceIndex < sourceDesc.ElementCount && currentDestIndex < destDesc.ElementCount)
            {
                // Read source element
                ulong sourceElement = ReadElementValue(sourceDesc, currentSourceIndex, fi.DataType);

                // Translate source element using translation table
                byte translatedElement = (byte)(cpu.ReadVirtualMemory(transTableAddress + (uint)(sourceElement & 0xFF)) & 0xFF);

                // Check for escape character (ASCII "escape" = 27 decimal = 0x1B)
                if (translatedElement == 0x1B)
                {
                    escapeFound = true;
                    break;
                }

                // Only move non-zero translated elements
                if (translatedElement != 0)
                {
                    // Write translated element to destination
                    WriteElementValue(destDesc, currentDestIndex, translatedElement, fi.DataType);
                    currentDestIndex++;
                }

                // Always advance source index
                currentSourceIndex++;
            }

            // Check termination conditions
            if (escapeFound)
            {
                // Escape character found
                regs.ST.K = false; // Not outside range
                regs.ST.Z = true;  // Escape found
            }
            else if (currentSourceIndex >= sourceDesc.ElementCount)
            {
                // Source empty
                sourceEmpty = true;
                regs.ST.K = false; // Not outside range
                regs.ST.Z = false; // Not escape found
            }
            else if (currentDestIndex >= destDesc.ElementCount)
            {
                // Dest full
                destFull = true;
                regs.ST.K = true;  // Outside range (dest full)
                regs.ST.Z = false; // Not escape found
            }

            // Update index registers
            regs.I1 = currentSourceIndex;
            regs.I2 = currentDestIndex;

            // DEBUG: Logger.Log($"ND-500: SMVTU instruction implemented at PC={regs.PC:X8} (src: 0x{sourceDescAddress:X8}, dst: 0x{destDescAddress:X8}, trans: 0x{transTableAddress:X8}, escape: {escapeFound})", Logger.LogLevel.Machine);

            // Clear other status bits (as per manual)
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
