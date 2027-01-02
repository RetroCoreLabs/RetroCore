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
        /// BICONV - Convert to bit
        ///
        /// Format: t1 BICONV &lt;source/r/t1&gt;, &lt;dest/w/BI&gt;
        ///
        /// Assembly:
        ///   BYn BICONV (byte to bit convert)            Hex 0xFD49+(n-1)
        ///   Hn  BICONV (halfword to bit convert)        Hex 0xFD4E+(n-1)
        ///   Wn  BICONV (word to bit convert)            Hex 0xFD53+(n-1)
        ///   Fn  BICONV (float to bit convert)          Hex 0xFD58+(n-1)
        ///   Dn  BICONV (double float to bit convert)   Hex 0xFD5D+(n-1)
        ///
        /// Operation: &lt;source&gt; type converted to bit -&gt; &lt;dest&gt;
        ///
        /// Description:
        ///   The &lt;source&gt; operand is converted to a bit value and stored in the
        ///   &lt;dest&gt; operand. Conversion to bit implies that the bit is set if the
        ///   source is different from zero, otherwise it is cleared. The result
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
        void Biconv()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: BICONV expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source operand value
            ulong sourceValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Convert source to bit (non-zero -> 1, zero -> 0)
            // For floating point, check if value is exactly zero
            bool bitResult = false;

            switch (fi.DataType)
            {
                case DataType.BI:
                    bitResult = (sourceValue & 0x1) != 0;
                    break;
                case DataType.BY:
                    bitResult = (sourceValue & 0xFF) != 0;
                    break;
                case DataType.H:
                    bitResult = (sourceValue & 0xFFFF) != 0;
                    break;
                case DataType.W:
                    bitResult = (sourceValue & 0xFFFFFFFF) != 0;
                    break;
                case DataType.F:
                    // Check if ND-500 float is non-zero (exponent != 0)
                    var nd500Float = new ND500Float((uint)sourceValue);
                    bitResult = !nd500Float.IsZero;
                    break;
                case DataType.D:
                    // Check if ND-500 double is non-zero (exponent != 0)
                    var nd500Double = new ND500Double(sourceValue);
                    bitResult = !nd500Double.IsZero;
                    break;
            }

            // Write result to destination bit operand (0 or 1, always BI type)
            WriteOperandValue(fi.Operands[1], bitResult ? 1UL : 0UL, DataType.BI, 1);

            // Set status bits based on result
            regs.ST.Z = !bitResult; // Z=1 if result is 0 (bit is clear)
            if (fi.DataType == DataType.F && fi.Operands[1].NeedsMemoryRead && cpu.Generation == Servicer.Nd500Generation.ND500)
            {
                // Only F to memory on the ND-500: 002725B saves the status of the whole byte it writes, and 005217B then switches off S alone.
                // So Z is on only when the other seven bits of the byte are 0 too. The manual (15.2) says "result = 0 -> Z"; the microprogram goes first.
                regs.ST.Z = (ReadDataOf(fi.Operands[1], fi.Operands[1].EffectiveAddress, 1) & 0xFF) == 0;
            }
            // The result is the single bit 1, which has no sign. The tables of Norsk Data's test program (N500-VERIFY, modules FLOAT-CONV-W and FLOAT-CONV-F)
            // have S off on the ND-500 and on the ND-5000. Until 2027-01-02 S was the bit here on the ND-5000, worked out from 003172B (TYP,BI with ST,SAVA).
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: BICONV instruction implemented at PC={regs.PC:X8} (source: {sourceValue:X} -> bit: {bitResult})", Logger.LogLevel.Machine);
        }
    }
}
