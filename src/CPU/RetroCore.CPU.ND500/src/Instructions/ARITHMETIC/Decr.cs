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
        /// DECR - Decrement
        /// 
        /// Format: t DECR &lt;operand/rw/t&gt;
        /// 
        /// Assembly:
        ///   BY DECR (byte decrement)   Hex 0xFC86
        ///   H DECR  (halfword decrement) Hex 0xFC87
        ///   W DECR  (word decrement)   Hex 0x0051
        ///   F DECR  (float decrement)  Hex 0xFC88
        ///   D DECR  (double float decrement) Hex 0xFC89
        /// 
        /// Operation: &lt;operand&gt; - 1 -&gt; &lt;operand&gt;
        /// 
        /// Description:
        ///   The &lt;operand&gt; is decremented by one.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        /// 
        /// Data status bits:
        ///   - difference = 0 -&gt; Z
        ///   - difference.signbit -&gt; S
        ///   - overflow -&gt; O
        ///   - carry from most significant bit -&gt; C
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.20
        /// </summary>
        void Decr()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: DECR expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operand
            ulong value = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Decrement by 1
            ulong result = value - 1;

            // Detect carry and overflow
            bool carry = false;
            bool overflow = false;

            if (fi.DataType != DataType.F && fi.DataType != DataType.D)
            {
                // Integer types: ND-500 carry convention: C=1 means NO borrow (value >= 1),
                // C=0 only when decrementing 0 wraps. Same convention as SUB/SUBC/COMP
                // (see Comp.cs and the conditional jump table where IF>>=GO jumps on C=1).
                // Reference: ND-500 Reference Manual page 2040. The previous Intel-style
                // borrow polarity here was inverted and failed the shared cross-emulator
                // corpus (49 Decr cases).
                switch (fi.DataType)
                {
                    case DataType.BY:
                        carry = ((byte)value >= 1);  // No borrow when value >= 1
                        overflow = ((sbyte)value == sbyte.MinValue);
                        result &= 0xFF;
                        break;
                    case DataType.H:
                        carry = ((ushort)value >= 1);
                        overflow = ((short)value == short.MinValue);
                        result &= 0xFFFF;
                        break;
                    case DataType.W:
                        carry = ((uint)value >= 1);
                        overflow = ((int)value == int.MinValue);
                        result &= 0xFFFFFFFF;
                        break;
                }
            }
            else
            {
                // Float: decrement float value using proper float arithmetic
                if (fi.DataType == DataType.F)
                {
                    ND500Float nd500Float = (uint)(value & 0xFFFFFFFF);
                    float ieeeFloat = nd500Float.ToIeee754Single();
                    float decremented = ieeeFloat - 1.0f;
                    ND500Float resultFloat = ND500Float.FromIeee754Single(decremented);
                    result = resultFloat.Bits;

                    // Check for float overflow/underflow
                    if (float.IsInfinity(decremented))
                    {
                        overflow = true;
                    }
                }
                else // DataType.D
                {
                    ND500Double nd500Double = value;
                    double ieeeDouble = nd500Double.ToIeee754Double();
                    double decremented = ieeeDouble - 1.0;
                    ND500Double resultDouble = ND500Double.FromIeee754Double(decremented);
                    result = resultDouble.Bits;

                    // Check for double overflow/underflow
                    if (double.IsInfinity(decremented))
                    {
                        overflow = true;
                    }
                }
            }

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
