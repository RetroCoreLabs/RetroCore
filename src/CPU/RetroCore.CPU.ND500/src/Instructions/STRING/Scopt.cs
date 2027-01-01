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
        /// SCOPT - String compare translated with pad (Manual 14.13)
        ///
        /// Format: BY SCOPT &lt;source-1/r/BY/I1=&gt;, &lt;source-2/r/BY/I2=&gt;,
        ///                  &lt;trans table/aa/BY&gt;, &lt;pad/r/BY&gt;
        ///
        /// Assembly:
        ///   BY SCOPT (string compare translated with pad) Hex 0xFDBF / 176677B
        ///
        /// Operation:
        ///   while not end of strings
        ///   and table[(I1&lt;L1)? S(I1):pad] = table[(I2&lt;L2)? D(I2):pad] do
        ///     I1 + 1 -&gt; I1, I2 + 1 -&gt; I2
        ///   enddo
        ///
        /// Description:
        ///   SCOPT is SCOPA (compare-with-pad) with every compared byte - including
        ///   the pad substituted past a string's end - passed through a 256-byte
        ///   translate table. It is NOT a "copy-translate-until-stop" (the real op
        ///   writes nothing and compares). If the lengths of the strings are
        ///   unequal, the shorter string is linked with pad bytes; the pad byte is
        ///   also translated. An index is only advanced while it is still inside its
        ///   own string.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions (manual 14.13, same K/Z/S as SCOPA):
        ///   - exact match (incl. pad):  K=0 Z=1 S=0  I1,I2 := next element
        ///   - greater byte in source-1: K=1 Z=0 S=0  I1,I2 := differing elements
        ///   - smaller byte in source-1: K=1 Z=0 S=1  I1,I2 := differing elements
        ///   C and O are cleared for all string operations.
        ///
        /// Reference: ND-500 Reference Manual, Section 14.13. Mirrors nd500x Scopt.c.
        /// </summary>
        void Scopt()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 4)
            {
                // DEBUG: Logger.Log($"ND-500: SCOPT expects 4 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // operand[0]/[1] = string descriptors; operand[2] = translate-table base
            // (256-byte, absolute address); operand[3] = pad BYTE VALUE.
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint source1DescAddress = GetDescriptorAddress(fi.Operands[0]);
            uint source2DescAddress = GetDescriptorAddress(fi.Operands[1]);
            // operand[2] is the /aa/ translate-table operand: its EFFECTIVE ADDRESS is the
            // table base, not its memory CONTENTS - same bug and fix as Sscan. Aligned with the
            // correct siblings Scotr/Smvtr/Smvtu (operands[2].effective_address).
            uint tableAddress = GetDescriptorAddress(fi.Operands[2]);
            byte pad = (byte)ReadOperandValue(fi.Operands[3], fi.DataType, fi.DataWidth);

            var desc1 = LoadStringDescriptor(source1DescAddress, fi.Operands[0]);
            var desc2 = LoadStringDescriptor(source2DescAddress, fi.Operands[1]);

            uint index1 = regs.I1;
            uint index2 = regs.I2;

            // A string addressed outside its length is all pad (its pointer stays), but it is
            // reported: ND-05.009.4 14.12 and 14.13, "a descriptor range trap condition arises".
            bool outside1 = index1 >= desc1.ElementCount;
            bool outside2 = index2 >= desc2.ElementCount;
            if (StringOutsideStops(outside1 || outside2,
                    outside1 ? source1DescAddress : source2DescAddress, outside1 ? (byte)1 : (byte)2,
                    outside1 ? index1 : index2,
                    outside1 ? desc1.ElementCount : desc2.ElementCount))
                return;

            bool stringsEqual = true;
            bool source1Less = false;

            // Compare until BOTH strings are exhausted; an exhausted string yields pad.
            // Every compared byte (including pad) is translated through the table.
            while (index1 < desc1.ElementCount || index2 < desc2.ElementCount)
            {
                byte raw1 = (index1 < desc1.ElementCount)
                    ? (byte)(ReadElementValue(desc1, index1, fi.DataType) & 0xFF) : pad;
                byte raw2 = (index2 < desc2.ElementCount)
                    ? (byte)(ReadElementValue(desc2, index2, fi.DataType) & 0xFF) : pad;

                byte a = (byte)ReadDataOf(fi.Operands[2], tableAddress + raw1, 1);
                byte b = (byte)ReadDataOf(fi.Operands[2], tableAddress + raw2, 1);

                // ABORT on a page fault during any of the four reads: I1, I2 and the status
                // flags stay as they were for the restart after the page-in. ND-05.009.4
                // section 4, trap timing "During" (page fault): SCOPT's two destinations (I1, I2)
                // have unpredictable values; leaving both alone is what the restart needs. With
                // UnwindOnAbortedAccess on (the default) the faulted read does not return here;
                // this guard is for the switch turned off, as in Smove. Same fix as nd500x
                // 3842d47 (nd-lang BUGS.md P16).
                if (cpu.InstructionAborted)
                    return;

                if (a != b)
                {
                    stringsEqual = false;
                    source1Less = a < b; // bytes are UNSIGNED (manual)
                    break;
                }

                // Advance each index only while it is still inside its own string.
                if (index1 < desc1.ElementCount) index1++;
                if (index2 < desc2.ElementCount) index2++;
            }

            regs.I1 = index1;
            regs.I2 = index2;

            // Flags: same convention as SCOPA (source1 < source2 -> S=1).
            if (stringsEqual)
            {
                // exact match (incl. pad): K=0 Z=1 S=0
                regs.ST.K = false;
                regs.ST.Z = true;
                regs.ST.S = false;
            }
            else
            {
                // unequal byte found: K=1; source-1 smaller -> S=1, else S=0
                regs.ST.K = true;
                regs.ST.Z = false;
                regs.ST.S = source1Less;
            }

            // C and O are cleared for all string operations.
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
