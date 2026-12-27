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
        /// WCONV - Convert to word
        ///
        /// Format: t1 WCONV &lt;source/r/t1&gt;, &lt;dest/w/W&gt;
        ///
        /// Assembly:
        ///   BIn WCONV (bit to word convert)             Hex 0xFD46+(n-1)
        ///   BYn WCONV (byte to word convert)            Hex 0xFD4C+(n-1)
        ///   Hn  WCONV (halfword to word convert)        Hex 0xFD51+(n-1)
        ///   Wn  WCONV (word to word convert)            Hex 0xFD56+(n-1)
        ///   Fn  WCONV (float to word convert)          Hex 0xFD5B+(n-1)
        ///   Dn  WCONV (double float to word convert)   Hex 0xFD60+(n-1)
        ///
        /// Operation: &lt;source&gt; type converted to word -&gt; &lt;dest&gt;
        ///
        /// Description:
        ///   The &lt;source&gt; operand is converted to a word value and stored in the
        ///   &lt;dest&gt; operand. For integer types, conversion of shorter to longer
        ///   data type is by sign extension. Conversion of longer to shorter data
        ///   types is by truncation and may cause integer overflow. The result
        ///   is not rounded.
        ///
        /// Trap conditions: Addressing traps, Integer overflow (O)
        ///
        /// Data status bits:
        ///   result = 0 -&gt; Z
        ///   result.signbit -&gt; S
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.2
        /// </summary>
        void Wconv()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: WCONV expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source operand value
            ulong sourceValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Convert source to word (32-bit signed integer)
            uint wordResult = 0;
            bool overflow = false;

            switch (fi.DataType)
            {
                case DataType.BI:
                    // Bit to word: 0 -> 0, 1 -> 1
                    wordResult = (uint)(sourceValue & 0x1);
                    break;

                case DataType.BY:
                    // Byte to word: sign extension
                    sbyte byteValue = (sbyte)(sourceValue & 0xFF);
                    wordResult = (uint)(int)byteValue;
                    break;

                case DataType.H:
                    // Halfword to word: sign extension
                    short halfValue = (short)(sourceValue & 0xFFFF);
                    wordResult = (uint)(int)halfValue;
                    break;

                case DataType.W:
                    // Word to word: direct assignment
                    wordResult = (uint)(sourceValue & 0xFFFFFFFF);
                    break;

                case DataType.F:
                    // Float to word: convert to integer
                    ND500Float floatValue = (uint)(sourceValue & 0xFFFFFFFF);
                    int floatAsInt = floatValue.ToInt32();
                    wordResult = (uint)floatAsInt;
                    // No overflow possible for float->int conversion in this context
                    break;

                case DataType.D:
                    // Double to word: convert to integer first, then to word
                    ND500Double doubleValue = sourceValue;
                    long doubleAsLong = doubleValue.ToInt64();
                    wordResult = (uint)(doubleAsLong & 0xFFFFFFFF);
                    // Check for overflow
                    overflow = doubleAsLong < int.MinValue || doubleAsLong > int.MaxValue;
                    break;
            }

            // Handle overflow trap
            if (overflow)
            {
                cpu.TrapIntegerOverflow(regs.PC, "Integer overflow in word conversion");
                return;
            }

            // Write result to destination word operand (always W type)
            WriteOperandValue(fi.Operands[1], wordResult, DataType.W, 4);

            // Set status bits based on result
            regs.ST.Z = (wordResult == 0);
            regs.ST.S = ((int)wordResult < 0); // Sign bit of word
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: WCONV instruction implemented at PC={regs.PC:X8} (source: {sourceValue:X} -> word: {wordResult:X8})", Logger.LogLevel.Machine);
        }
    }
}
