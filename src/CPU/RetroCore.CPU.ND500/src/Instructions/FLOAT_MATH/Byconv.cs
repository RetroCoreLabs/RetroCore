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
        /// BYCONV - Convert to byte
        ///
        /// Format: t1 BYCONV &lt;source/r/t1&gt;, &lt;dest/w/BY&gt;
        ///
        /// Assembly:
        ///   BIn BYCONV (bit to byte convert)            Hex 0xFD44+(n-1)
        ///   BYn BYCONV (byte to byte convert)           Hex 0xFD4A+(n-1)
        ///   Hn  BYCONV (halfword to byte convert)       Hex 0xFD4F+(n-1)
        ///   Wn  BYCONV (word to byte convert)           Hex 0xFD54+(n-1)
        ///   Fn  BYCONV (float to byte convert)         Hex 0xFD59+(n-1)
        ///   Dn  BYCONV (double float to byte convert)  Hex 0xFD5E+(n-1)
        ///
        /// Operation: &lt;source&gt; type converted to byte -&gt; &lt;dest&gt;
        ///
        /// Description:
        ///   The &lt;source&gt; operand is converted to a byte value and stored in the
        ///   &lt;dest&gt; operand. For integer types, conversion of shorter to longer
        ///   data type is by sign extension. Conversion of longer to shorter data
        ///   types is by truncation and may cause integer overflow. The result
        ///   is not rounded.
        ///
        /// Trap conditions: Addressing traps, Illegal Operand Value (IOV, ignorable) on
        /// truncation overflow -- the truncated result is still written before the trap.
        ///
        /// Data status bits (only updated when no overflow occurred):
        ///   result = 0 -&gt; Z
        ///   result.signbit -&gt; S
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.2
        /// </summary>
        void Byconv()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: BYCONV expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source operand value
            ulong sourceValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Convert source to byte (sign extension or truncation as needed)
            byte byteResult = 0;
            bool overflow = false;

            switch (fi.DataType)
            {
                case DataType.BI:
                    // Bit to byte: 0 -> 0, 1 -> 1
                    byteResult = (byte)(sourceValue & 0x1);
                    break;
                case DataType.BY:
                    // Byte to byte: direct assignment
                    byteResult = (byte)(sourceValue & 0xFF);
                    break;
                case DataType.H:
                    // Halfword to byte: truncation, check for overflow
                    byteResult = (byte)(sourceValue & 0xFF);
                    // Check if truncation caused overflow (if original value doesn't fit in signed byte)
                    if ((sourceValue & 0x8000) != 0) // Negative halfword
                    {
                        overflow = (sourceValue & 0xFF00) != 0xFF00; // Not all high bits are 1
                    }
                    else // Positive halfword
                    {
                        overflow = (sourceValue & 0xFF00) != 0x0000; // High bits are not all 0
                    }
                    break;
                case DataType.W:
                    // Word to byte: truncation, check for overflow
                    byteResult = (byte)(sourceValue & 0xFF);
                    // Check if truncation caused overflow (if original value doesn't fit in signed byte)
                    if ((sourceValue & 0x80000000) != 0) // Negative word
                    {
                        overflow = (sourceValue & 0xFFFFFF00) != 0xFFFFFF00; // Not all high bits are 1
                    }
                    else // Positive word
                    {
                        overflow = (sourceValue & 0xFFFFFF00) != 0x00000000; // High bits are not all 0
                    }
                    break;
                case DataType.F:
                    // Float to byte: use ND-500 float format (NOT IEEE 754)
                    var nd500Float = new ND500Float((uint)sourceValue);
                    int intValue = nd500Float.ToInt32();
                    byteResult = (byte)(intValue & 0xFF);
                    // Check for overflow
                    overflow = intValue < -128 || intValue > 127;
                    break;
                case DataType.D:
                    // Double to byte: use ND-500 double format (NOT IEEE 754)
                    var nd500Double = new ND500Double(sourceValue);
                    long intValueD = nd500Double.ToInt64();
                    byteResult = (byte)(intValueD & 0xFF);
                    // Check for overflow
                    overflow = intValueD < -128 || intValueD > 127;
                    break;
            }

            // Per ND-500 Reference Manual 15.2 ("conversion of longer to shorter data
            // types is by truncation and may cause integer overflow"): the truncated
            // result IS written to the destination even when it overflows, and only
            // THEN is the (ignorable) IOV trap raised; flags are left unmodified on
            // the overflow path. Mirrors the C reference (Byconv.c) exactly -- the old
            // code here returned before writing on overflow, leaving the destination
            // untouched (e.g. Byconv_W_truncated expected I2=0x78 but got 0).
            WriteOperandValue(fi.Operands[1], byteResult, DataType.BY, 1);

            if (overflow)
            {
                cpu.RaiseTrap(CpuND500.TrapCondition.IOV, regs.PC, 0, "Integer overflow in byte conversion");
                return;
            }

            // Set status bits based on result
            regs.ST.Z = (byteResult == 0);
            regs.ST.S = (byteResult & 0x80) != 0; // Sign bit of byte
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: BYCONV instruction implemented at PC={regs.PC:X8} (source: {sourceValue:X} -> byte: {byteResult})", Logger.LogLevel.Machine);
        }
    }
}
