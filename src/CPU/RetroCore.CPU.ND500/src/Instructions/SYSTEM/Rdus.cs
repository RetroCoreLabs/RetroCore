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
        /// RDUS - Load bypassing cache
        ///
        /// Format: tn RDUS &lt;source/r/t&gt;
        ///
        /// Assembly:
        ///   BIn RDUS (load bit, bypass cache)        Hex 0xFEA0+(n-1)
        ///   BYn RDUS (load byte, bypass cache)       Hex 0xFEA4+(n-1)
        ///   Hn  RDUS (load halfword, bypass cache)   Hex 0xFEA8+(n-1)
        ///   Wn  RDUS (load word, bypass cache)       Hex 0xFEAC+(n-1)
        ///
        /// Operation: &lt;source&gt; -&gt; Rn
        ///
        /// Description:
        ///   The operand is loaded from main memory, disregarding cache contents.
        ///   This is primarily useful after a DMA transfer to memory has been
        ///   performed to prevent use of obsolete data in the cache. Register and
        ///   constant operands are illegal and will cause an illegal operand
        ///   specifier trap condition.
        ///
        /// Trap conditions: Addressing traps, Illegal operand specifier (IOS)
        ///
        /// Data status bits:
        ///   &lt;source&gt; = 0        -&gt; Z
        ///   &lt;source&gt;.signbit    -&gt; S
        ///   C, O cleared (ALU pass-through)
        ///   The old "None affected" was WRONG: the real B30 microcode RDUS_1 (@004515-004523,
        ///   RDUSBI_1 @004505) runs ST,SAVA on the loaded value (@004522), so Z/S ARE set from
        ///   the loaded source exactly like any typed load. Confirmed by nd500x SYSTEM.md sec 22
        ///   and ND-500 Reference Manual 16.25 ("source=0 -&gt; Z, source.signbit -&gt; S"). Leaving
        ///   Z/S untouched made functional the outlier vs nd500x and the microword. [RDUS 2026-07-24]
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.25
        /// </summary>
        void Rdus()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: RDUS expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Load operand from main memory bypassing cache
            // In a full implementation, this would:
            // 1. Validate operand is not a register or constant (trap IOS if so)
            // 2. Load operand from main memory bypassing cache
            // 3. Store loaded data into cache for later references
            // 4. Load result into target register

            // Cache bypassing is implicit in this emulator since there is no
            // cache simulation. The memory read always fetches current values.
            // A register or a constant has no memory address, so RDUS, which reads main
            // memory past the cache, cannot use one: an illegal operand specifier.
            AddressingMode rdusMode = fi.Operands[0].Mode;
            if (rdusMode == AddressingMode.REGISTER || rdusMode == AddressingMode.CONSTANT
                || rdusMode == AddressingMode.CONSTANT_SHORT)
            {
                cpu.TrapIllegalOperand(regs.PC, "RDUS needs a memory operand");
                return;
            }

            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            WriteIntegerRegister(fi.TargetRegister, (uint)value);

            // DEBUG: Logger.Log($"ND-500: RDUS instruction implemented at PC={regs.PC:X8} (bypass cache load to R{fi.TargetRegister})", Logger.LogLevel.Machine);

            // Data status per microcode ST,SAVA on the loaded value (see xmldoc): the loaded
            // source drives Z (value==0) and S (sign bit at the datatype width), C/O clear.
            uint masked = MaskToDataType((uint)value, fi.DataType);
            regs.ST.Z = (masked == 0);
            // BI (1-bit) has NO sign bit above bit 0, so the loaded bit never sets S - the
            // microword's ST,SAVA on the BI-typed value yields S=0 even for bit==1 (verified:
            // SYSTEM_rdus BI1-4 bit=1 -> microword S=0). IsNegativeResult(BI) returns bit0, which
            // is the loaded VALUE, not a sign - correct for a signed compare but wrong for a plain
            // BI load. Byte/half/word/float/double use the normal datatype-width sign bit. [RDUS-BI 2026-07-24]
            regs.ST.S = fi.DataType == DataType.BI ? false : IsNegativeResult(value, fi.DataType);
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
