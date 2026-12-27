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
        /// WDUS - Store bypassing cache
        ///
        /// Format: tn WDUS &lt;dest/w/t&gt;
        ///
        /// Assembly:
        ///   BIn WDUS (store bit, bypass cache)       Hex 0xFEB0+(n-1)
        ///   BYn WDUS (store byte, bypass cache)      Hex 0xFEB4+(n-1)
        ///   Hn  WDUS (store halfword, bypass cache)  Hex 0xFEB8+(n-1)
        ///   Wn  WDUS (store word, bypass cache)      Hex 0xFEBC+(n-1)
        ///
        /// Operation: Rn -&gt; &lt;dest&gt;
        ///
        /// Description:
        ///   The operand is stored to main memory, disregarding cache contents.
        ///   This is primarily useful after a DMA transfer to memory has been
        ///   performed to prevent use of obsolete data in the cache. Register and
        ///   constant operands are illegal and will cause an illegal operand
        ///   specifier trap condition.
        ///
        /// Trap conditions: Addressing traps, Illegal operand specifier (IOS)
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.25
        /// </summary>
        void Wdus()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: WDUS expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read value from target register
            ulong value = ReadIntegerRegister(fi.TargetRegister);

            // Write to destination, bypassing cache
            // In emulator with no cache, this is identical to normal write
            WriteOperandValue(fi.Operands[0], value, fi.DataType, fi.DataWidth);

            // Data status per the microcode ST,SAVA on the STORED value. The old "None affected"
            // was WRONG (mirroring the RDUS fix): the real B30 microcode WDUS_1 tail runs
            // ST,SAVA @004503 (ALU,A A,SC12 ... ST,SAVA ... WRITE) on the value being stored, so
            // Z=(value==0) and S=value.signbit are latched exactly like a typed store, with C/O
            // cleared by the ALU pass-through. Leaving Z/S untouched made functional the outlier
            // vs nd500x and the microword (the SYSTEM_wdus sweep divergence). [WDUS @004502-004503]
            uint masked = MaskToDataType((uint)value, fi.DataType);
            regs.ST.Z = (masked == 0);
            // BI (1-bit) has NO sign bit above bit 0, so a stored bit never sets S (same rule as
            // RDUS: IsNegativeResult(BI) returns bit0 which is the value, not a sign). Byte/half/
            // word use the normal datatype-width sign bit. [WDUS-BI @004503]
            regs.ST.S = fi.DataType == DataType.BI ? false : IsNegativeResult(value, fi.DataType);
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: WDUS wrote from R{fi.TargetRegister} at PC={regs.PC:X8} (0x{value:X}, emulator: no cache to bypass)", Logger.LogLevel.Machine);
        }
    }
}
