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
        /// SMATCH - String match (Manual 14.18)
        ///
        /// Format: BY SMATCH &lt;substring/r/BY/I1=&gt;, &lt;string/r/BY/I2=&gt;
        ///
        /// Assembly:
        ///   BY SMATCH (string match)              Hex 0xFDB3 / 176663B
        ///
        /// Operation:
        ///   subptr = I1 (kept; I1 is NOT modified)
        ///   while not end-of-string:
        ///     if substring == string[I2 .. I2+sublen-1] byte-for-byte:
        ///       Z=1 ; I2 := first matching byte ; stop
        ///     I2 + 1 -&gt; I2
        ///   enddo
        ///
        /// Description:
        ///   Naive substring search. &lt;substring&gt; (operand 0, indexed by I1, which
        ///   is left unmodified) is searched for within &lt;string&gt; (operand 1,
        ///   indexed by I2). On a match, I2 points at the first matching byte. This
        ///   is a two-operand match, NOT a three-operand copy; the index that
        ///   advances is I2, not I1.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions (manual 14.18):
        ///   - substring outside          : K=0 Z=1 ; DR trap ; I2 unchanged
        ///   - string outside (sub inside): K=0 Z=0 ; DR trap ; I2 unchanged
        ///   - substring found            : K=0 Z=1 ; I2 := first matching byte
        ///   - string exhausted (no match): K=0 Z=0 ; I2 := next element
        ///   K CLEARED, Z CONDITIONAL, C/O/S CLEARED.
        ///
        /// Reference: ND-500 Reference Manual, Section 14.18. Mirrors nd500x Smatch.c.
        /// </summary>
        void Smatch()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: SMATCH expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // operand[0] = substring descriptor (indexed by I1, kept);
            // operand[1] = string descriptor (indexed by I2, advances).
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint substrDescAddress = GetDescriptorAddress(fi.Operands[0]);
            uint stringDescAddress = GetDescriptorAddress(fi.Operands[1]);

            var substrDesc = StringDescriptor.LoadFromMemory(cpu, substrDescAddress);
            var stringDesc = StringDescriptor.LoadFromMemory(cpu, stringDescAddress);

            // subptr = I1 (kept). The substring runs from I1 to the end of its descriptor.
            uint subStart = regs.I1;

            // ND-05.009.4 14.1 and 14.18: a substring outside (alone or with the string) is
            // "immediately found" K=0 Z=1; the string outside with the substring inside is "not
            // found" K=0 Z=0; I2 unmodified, DR trap condition.
            bool subOutside = subStart >= substrDesc.ElementCount;
            bool strOutside = regs.I2 >= stringDesc.ElementCount;
            if (StringExamineOutside(subOutside || strOutside, subOutside, false,
                    subOutside ? substrDescAddress : stringDescAddress, subOutside ? (byte)1 : (byte)2,
                    subOutside ? subStart : regs.I2,
                    subOutside ? substrDesc.ElementCount : stringDesc.ElementCount))
                return;
            uint sublen = (substrDesc.ElementCount > subStart)
                          ? (substrDesc.ElementCount - subStart) : 0;

            uint strIndex = regs.I2;

            // Naive substring search: advance I2 until the substring matches at I2.
            bool found = false;
            // The ND-500 compares byte by byte until the string itself ends (004603B to 004615B): a match that
            // has begun and runs past the end stops the search, with I2 on its first byte.
            bool isNd500 = cpu.Generation == Servicer.Nd500Generation.ND500;
            bool ranOut = false;
            while (isNd500 ? strIndex < stringDesc.ElementCount : strIndex + sublen <= stringDesc.ElementCount)
            {
                bool match = true;
                for (uint i = 0; i < sublen; i++)
                {
                    if (strIndex + i >= stringDesc.ElementCount)
                    {
                        match = false;
                        ranOut = true;
                        break;
                    }
                    byte s = (byte)(ReadElementValue(substrDesc, subStart + i, fi.DataType) & 0xFF);
                    byte d = (byte)(ReadElementValue(stringDesc, strIndex + i, fi.DataType) & 0xFF);
                    if (s != d)
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                {
                    found = true;
                    break;
                }
                if (ranOut)
                {
                    break;
                }
                strIndex++;
            }

            // I1 is left unmodified; I2 updated to the match position or next element.
            if (!found && !ranOut)
            {
                strIndex = stringDesc.ElementCount;
            }
            regs.I2 = strIndex;

            // Status: K/S/C/O cleared; Z=1 if found, Z=0 if the string was exhausted.
            regs.ST.Z = found;
            regs.ST.K = false;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
