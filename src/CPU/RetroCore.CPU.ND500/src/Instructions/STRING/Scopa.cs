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
        /// SCOPA - String compare with pad
        ///
        /// Format: BY SCOPA &lt;source-1/r/BY/I1=&gt;, &lt;source-2/r/BY/I2=&gt;, &lt;pad/r/BY&gt;
        ///
        /// Assembly:
        ///   BY SCOPA (string compare with pad)       Hex 0xFDBE
        ///
        /// Operation:
        ///   while not end of strings
        ///   and S(I1) = D(I2) do
        ///     I1 + 1 -&gt; I1, I2 + 1 -&gt; I2
        ///   enddo
        ///
        /// Description:
        ///   Bytes from the &lt;source-1&gt; string are compared with the corresponding
        ///   bytes in the &lt;source-2&gt; string until unequal bytes are found, or until
        ///   the end of both strings has been reached. If the lengths of the
        ///   &lt;source-1&gt; and &lt;source-2&gt; strings are not equal, the shorter string
        ///   is linked with a string of pad bytes. The length of the pad string is
        ///   equal to the difference in length of the &lt;source-1&gt; and the &lt;source-2&gt;
        ///   string. An operand addressed outside the string is treated as consisting
        ///   of pad bytes only.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions (manual p256 - EXACTLY three; bytes are UNSIGNED):
        ///   - exact match (incl. pad):  K=0 Z=1 S=0  I1,I2 := next element
        ///   - greater byte in source-1: K=1 Z=0 S=0  I1,I2 := differing elements
        ///   - smaller byte in source-1: K=1 Z=0 S=1  I1,I2 := differing elements
        ///   There is NO "source-1 longer / source-2 longer" case: the shorter
        ///   string is padded and the comparison continues, so a length
        ///   difference resolves to one of the three cases above.
        ///
        /// Reference: ND-500 Reference Manual ND-05.009.4 EN, section 14.12,
        ///            opcode 176676B (0xFDBE). Mirrors nd500x Scopa.c.
        /// </summary>
        void Scopa()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: SCOPA expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // -----------------------------------------------------------------
            // VALIDATED AGAINST THE MANUAL: ND-05.009.4 EN, section 14.12
            // "String compare with pad", opcode 176676B (0xFDBE). This mirrors
            // nd500x src/cpu/instructions/STRING/Scopa.c.
            //
            // The PREVIOUS C# version stopped the compare as soon as ONE string
            // was exhausted and reported bogus "source-1 longer / source-2 longer"
            // terminations (K=0, Z=0). The manual has NO such case: the shorter
            // string is PADDED and the comparison CONTINUES, so a length mismatch
            // becomes a byte-vs-pad comparison that resolves to exact-match or a
            // greater/smaller (K=1) difference. Manual p256, exactly three cases.
            // -----------------------------------------------------------------

            // operand[0]/[1] = string descriptors; operand[2] = pad BYTE VALUE (scalar).
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint source1DescAddress = GetDescriptorAddress(fi.Operands[0]);
            uint source2DescAddress = GetDescriptorAddress(fi.Operands[1]);
            byte pad = (byte)ReadOperandValue(fi.Operands[2], fi.DataType, fi.DataWidth);

            var source1Desc = StringDescriptor.LoadFromMemory(cpu, source1DescAddress);
            var source2Desc = StringDescriptor.LoadFromMemory(cpu, source2DescAddress);

            uint index1 = regs.I1;
            uint index2 = regs.I2;

            // A string addressed outside its length is all pad (its pointer stays), but it is
            // reported: ND-05.009.4 14.12 and 14.13, "a descriptor range trap condition arises".
            bool outside1 = index1 >= source1Desc.ElementCount;
            bool outside2 = index2 >= source2Desc.ElementCount;
            if (StringOutsideStops(outside1 || outside2,
                    outside1 ? source1DescAddress : source2DescAddress, outside1 ? (byte)1 : (byte)2,
                    outside1 ? index1 : index2,
                    outside1 ? source1Desc.ElementCount : source2Desc.ElementCount))
                return;

            bool stringsEqual = true;
            bool source1Less = false;

            // "while not end of both strings and S(I1) = D(I2)": compare until BOTH
            // strings are exhausted; an exhausted string yields the pad byte.
            while (index1 < source1Desc.ElementCount || index2 < source2Desc.ElementCount)
            {
                byte element1 = (index1 < source1Desc.ElementCount)
                    ? (byte)ReadElementValue(source1Desc, index1, fi.DataType) : pad;
                byte element2 = (index2 < source2Desc.ElementCount)
                    ? (byte)ReadElementValue(source2Desc, index2, fi.DataType) : pad;

                // ABORT on a page fault during either read: I1, I2 and the status flags stay as
                // they were for the restart after the page-in. ND-05.009.4 section 4, trap timing
                // "During" (page fault): SCOPA's two destinations (I1, I2) have unpredictable
                // values; leaving both alone is what the restart needs. With
                // UnwindOnAbortedAccess on (the default) the faulted read does not return here;
                // this guard is for the switch turned off, as in Smove. Same fix as nd500x
                // 3842d47 (nd-lang BUGS.md P16).
                if (cpu.InstructionAborted)
                    return;

                if (element1 != element2)
                {
                    stringsEqual = false;
                    source1Less = element1 < element2; // bytes are UNSIGNED (manual)
                    break;
                }

                // Advance each index only while it is still inside its own string
                // (padding does not advance that string's index).
                if (index1 < source1Desc.ElementCount) index1++;
                if (index2 < source2Desc.ElementCount) index2++;
            }

            regs.I1 = index1;
            regs.I2 = index2;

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

            // C and O are cleared for all string operations (manual p244).
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
