//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// SCOMP - String Compare
        ///
        /// Format: BY SCOMP (source-1/r/BY/I1=), (source-2/r/BY/I2=)
        ///
        /// Assembly:
        ///   BY SCOMP (string compare)  Hex 0xFDAC (176654 octal)
        ///
        /// Operation:
        ///   Compare string1 with string2 element by element using I1 and I2 as indices.
        ///   When unequal bytes are found, the status bits Z and S and the K flag will
        ///   indicate the termination condition.
        ///
        /// Description:
        ///   Bytes from the source-1 string are compared with the corresponding bytes
        ///   in the source-2 string until unequal bytes are found, or until the end of
        ///   source-1 or source-2 string is reached. The byte elements are considered
        ///   to be unsigned values.
        ///
        /// Terminating conditions (per ND-500 Reference Manual Page 240):
        ///   | Condition                      | K | Z | S | Result                   |
        ///   |--------------------------------|---|---|---|--------------------------|
        ///   | both operands outside string   | 0 | 1 | 0 | DR trap                  |
        ///   | exact match                    | 0 | 1 | 0 | strings equal            |
        ///   | source-1 longer                | 0 | 0 | 0 | source-1 > source-2      |
        ///   | source-2 longer                | 0 | 0 | 1 | source-1 &lt; source-2  |
        ///   | smaller byte in source-1       | 1 | 0 | 1 | source-1 &lt; source-2  |
        ///   | greater byte in source-1       | 1 | 0 | 0 | source-1 > source-2      |
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - DR (Descriptor Range) if both operands outside string bounds
        ///
        /// Data status bits (per ND-500 Reference Manual Page 240, 244):
        ///   K = 1 if byte difference found, 0 if length mismatch
        ///   Z = 1 if strings are equal
        ///   S = see termination conditions table (meaning depends on K)
        ///   C = 0 (cleared for all string operations)
        ///   O = 0 (cleared for all string operations)
        ///
        /// Reference: ND-500 Reference Manual ND-05.009.4 EN, Page 240, Section 14.10
        /// </summary>
        void Scomp()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: SCOMP expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Get descriptor addresses from operand effective addresses
            // For LOCAL addressing (B.N), EffectiveAddress is B+N = the descriptor address
            // Note: We use EffectiveAddress directly, NOT ReadOperandValue which would
            // read the VALUE at the address instead of the address itself
            uint desc1Address = fi.Operands[0].EffectiveAddress;
            uint desc2Address = fi.Operands[1].EffectiveAddress;

            // Load string descriptors
            var desc1 = StringDescriptor.LoadFromMemory(cpu, desc1Address);
            var desc2 = StringDescriptor.LoadFromMemory(cpu, desc2Address);

            // String comparison uses I1 for first string, I2 for second string
            uint index1 = regs.I1;
            uint index2 = regs.I2;

            // ND-05.009.4 14.1 and 14.10: both outside compare as exact match (K=0 Z=1 S=0);
            // source-1 outside as "source-1 shorter" (K=0 Z=0 S=1); source-2 outside as
            // "source-1 longer" (K=0 Z=0 S=0); I1, I2 unmodified, DR trap condition.
            bool outside1 = index1 >= desc1.ElementCount;
            bool outside2 = index2 >= desc2.ElementCount;
            if (StringExamineOutside(outside1 || outside2, outside1 && outside2, outside1 && !outside2,
                    outside1 ? desc1Address : desc2Address, outside1 ? (byte)1 : (byte)2,
                    outside1 ? index1 : index2, outside1 ? desc1.ElementCount : desc2.ElementCount))
                return;

            // Compare strings element by element
            bool stringsEqual = true;
            bool string1Less = false;

            while (index1 < desc1.ElementCount && index2 < desc2.ElementCount)
            {
                // Read elements from both strings
                ulong element1 = ReadElementValue(desc1, index1, DataType.BY);
                ulong element2 = ReadElementValue(desc2, index2, DataType.BY);

                if (element1 != element2)
                {
                    // Found difference
                    stringsEqual = false;
                    string1Less = (element1 < element2);
                    break;
                }

                index1++;
                index2++;
            }

            // If we reached end of both strings and no difference found
            if (stringsEqual)
            {
                // Check if one string is longer (shorter string is "less")
                if (index1 < desc1.ElementCount)
                {
                    // String1 is longer, so string1 > string2
                    stringsEqual = false;
                    string1Less = false;
                }
                else if (index2 < desc2.ElementCount)
                {
                    // String2 is longer, so string1 < string2
                    stringsEqual = false;
                    string1Less = true;
                }
            }

            // Update index registers
            regs.I1 = index1;
            regs.I2 = index2;

            // Set status flags per ND-500 Reference Manual Page 240, 244

            // Determine if termination was due to byte difference or length mismatch
            // K = 1 if byte difference found (loop exited due to element mismatch)
            // K = 0 if length mismatch (loop exited because one string ended)
            bool byteDiffFound = !stringsEqual &&
                (index1 < desc1.ElementCount && index2 < desc2.ElementCount);

            if (byteDiffFound)
            {
                // Byte difference found: K=1
                regs.ST.K = true;
                // Per ND-500 Reference Manual §14.10 p254 (terminating-conditions table):
                //   smaller byte in source-1 -> S=1 (source-1 < source-2)
                //   greater byte in source-1 -> S=0 (source-1 > source-2)
                // i.e. S=1 <=> source-1 < source-2, exactly matching COMP/COMP2/PCOMP.
                // The old code set S = !string1Less (INVERTED): S=1 when source-1 was the
                // GREATER byte. NC recognizes C type keywords (int, char, ...) with an SCOMP-
                // driven binary search; the inverted S made that search walk the wrong way and
                // reject every keyword. Fixed 2026-07-14 to align with nd500x Scomp.c.
                regs.ST.S = string1Less;
            }
            else
            {
                // Length mismatch or equal strings: K=0
                regs.ST.K = false;
                // S = 1 if source-2 longer (source-1 < source-2)
                // S = 0 if source-1 longer or equal (source-1 >= source-2)
                regs.ST.S = !stringsEqual && index2 < desc2.ElementCount;
            }

            // Z = 1 if strings are equal
            regs.ST.Z = stringsEqual;

            // C and O flags are ALWAYS CLEARED for string operations (ND-500 Manual page 244)
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: SCOMP instruction at PC={regs.PC:X8} (desc1: 0x{desc1Address:X8}, desc2: 0x{desc2Address:X8}, I1: {index1}, I2: {index2}, equal: {stringsEqual}, less: {string1Less}, K: {regs.ST.K})", Logger.LogLevel.Machine);
        }
    }
}
