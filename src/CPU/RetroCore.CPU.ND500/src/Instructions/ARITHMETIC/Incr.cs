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
        /// INCR - Increment
        /// 
        /// Format: t INCR &lt;operand/rw/t&gt;
        /// 
        /// Assembly:
        ///   BY INCR (byte increment)  Hex 0xFC8A
        ///   H INCR  (halfword increment) Hex 0x004E
        ///   W INCR  (word increment)  Hex 0x004F
        ///   F INCR  (float increment) Hex 0x0050
        ///   D INCR  (double float increment) Hex 0xFC8B
        /// 
        /// Operation: &lt;operand&gt; + 1 -&gt; &lt;operand&gt;
        /// 
        /// Description:
        ///   The &lt;operand&gt; is incremented by one. The Carry bit is set if a 
        ///   carry occurs from the sign bit position of the adder, otherwise it 
        ///   is reset. Carry will occur when and only when integer -1 is incremented.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        /// 
        /// Data status bits:
        ///   - sum.signbit -&gt; S
        ///   - sum = 0 -&gt; Z
        ///   - overflow -&gt; O
        ///   - carry from most significant bit -&gt; C (integer)
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.19
        /// </summary>
        void Incr()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: INCR expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operand
            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Increment by 1
            ulong result = value + 1;

            // Detect carry and overflow
            bool carry = false;
            bool overflow = false;

            if (fi.DataType != DataType.F && fi.DataType != DataType.D)
            {
                // Integer types: carry when -1 is incremented (all bits set -> 0)
                switch (fi.DataType)
                {
                    case DataType.BY:
                        carry = ((byte)value == 0xFF);
                        overflow = ((sbyte)value == sbyte.MaxValue);
                        result &= 0xFF;
                        break;
                    case DataType.H:
                        carry = ((ushort)value == 0xFFFF);
                        overflow = ((short)value == short.MaxValue);
                        result &= 0xFFFF;
                        break;
                    case DataType.W:
                        carry = ((uint)value == 0xFFFFFFFF);
                        overflow = ((int)value == int.MaxValue);
                        result &= 0xFFFFFFFF;
                        break;
                }
            }
            else
            {
                // Float: <operand> + 1 (10.19), one floating add rounded by 7.2.7 in the ND-500
                // format itself. Until 2026-11-24 this went through a host float (24 bits against
                // F's 23) and a host double (53 bits against D's 55), so a D operand whose low
                // mantissa bits mattered came back changed.
                bool isDouble = fi.DataType == DataType.D;
                ulong one = isDouble ? ND500ExactFloat.DoubleOne : ND500ExactFloat.SingleOne;
                ulong operand = isDouble ? value : (value & 0xFFFFFFFF);
                // The exception word is not used: by 7.2.7 the largest F or D value plus 1 rounds
                // back to the largest value (guard bit 0), so the sum never overflows, and no
                // operand plus 1 underflows. O stays clear on a float INCR (6.5.1: "Integer
                // Overflow may be set only when performing integer arithmetic; otherwise it is
                // cleared"; Appendix I, INCR row: O = I).
                result = ND500ExactFloat.Op('+', operand, one, isDouble, out _);
            }

            // Appendix I, INCR row (page 403): IVO, DZ, FU, FO and BO are "unconditionally
            // cleared"; 6.5.1: "All data status bits not mentioned are reset".
            regs.ST.IVO = false;
            regs.ST.DZ = false;
            regs.ST.FU = false;
            regs.ST.FO = false;
            regs.ST.BO = false;

            // Write result back
            WriteOperandValue(fi.Operands[0], result, fi.DataType, fi.DataWidth);

            // Update status flags
            regs.ST.Z = (result == 0);
            regs.ST.C = carry;
            regs.ST.O = overflow;

            // Set sign bit
            bool signBit = false;
            switch (fi.DataType)
            {
                case DataType.BY: signBit = ((result & 0x80) != 0); break;
                case DataType.H: signBit = ((result & 0x8000) != 0); break;
                case DataType.W: signBit = ((result & 0x80000000) != 0); break;
                case DataType.F: signBit = ((result & 0x80000000) != 0); break;
                case DataType.D: signBit = ((result & 0x8000000000000000ul) != 0); break;
            }
            regs.ST.S = signBit;
        }
    }
}
