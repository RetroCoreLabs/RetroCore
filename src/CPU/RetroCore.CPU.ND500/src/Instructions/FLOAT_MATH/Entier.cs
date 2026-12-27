//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// ENTIER - SIMULA Entier function ('87 extension)
        ///
        /// Format: t ENTIER &lt;source/r/t1&gt;,&lt;destination/w/W&gt;
        ///
        /// Assembly:
        ///   F ENTIER                                 Hex 0xFDC7 (octal 176707)
        ///   D ENTIER                                 Hex 0xFDC8 (octal 176710)
        ///
        /// Operation (ND-500 Reference Manual 10.37): the largest integer not greater than the
        /// source (floor), stored as a 32 bit integer.
        ///   if int(source) &gt; source then int(source) - 1 -&gt; destination
        ///   else int(source) -&gt; destination
        ///
        /// Data status bits: result = 0 -&gt; Z, sign of result -&gt; S, integer overflow -&gt; O.
        ///
        /// Settled (manual and the B30 microcode listing agree): floor, a 32 bit result, O from
        /// the conversion, no trap on overflow.
        ///
        /// NOT settled, and mirrored from nd500x src/cpu/instructions/FLOAT_MATH/Entier.c: the
        /// value written when the floor is outside 32 bits (clamped here), what Z and S show after
        /// an overflow, and the result for a NaN-like source.
        /// </summary>
        void Entier()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                return;
            }

            ulong bits = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            if (cpu.InstructionAborted)
            {
                return;
            }

            // 10.37: "if int(source) > source then int(source) - 1 -> destination else
            // int(source) -> destination" - the floor of the source, worked out on the exact
            // value (7.2.5 / 7.2.6: +-significand * 2**scale). Until 2026-11-24 this went through a
            // host double, 53 bits against D's 55: a D source just below a whole number (fraction
            // only in the last two mantissa bits) rounded up to it, and the floor came out one high.
            bool isDouble = fi.DataType == DataType.D;
            ND500ExactFloat.DecodeExact(isDouble ? bits : (bits & 0xFFFFFFFF), isDouble,
                out bool negative, out BigInteger significand, out int scale);
            BigInteger floor;
            if (scale >= 0)
            {
                floor = significand << scale;
                if (negative) floor = -floor;
            }
            else
            {
                BigInteger whole = significand >> -scale;
                bool fraction = !(significand & ((BigInteger.One << -scale) - 1)).IsZero;
                // The magnitude cut off is int(source); for a negative source with a fraction
                // int(source) > source, so one is taken away.
                floor = negative ? -whole - (fraction ? 1 : 0) : whole;
            }
            int result;
            bool overflow = false;
            if (floor > int.MaxValue)
            {
                result = int.MaxValue;
                overflow = true;
            }
            else if (floor < int.MinValue)
            {
                result = int.MinValue;
                overflow = true;
            }
            else
            {
                result = (int)floor;
            }

            WriteOperandValue(fi.Operands[1], (uint)result, DataType.W, 4);
            if (cpu.InstructionAborted)
            {
                return;
            }

            regs.ST.Z = (result == 0);
            regs.ST.S = (result < 0);
            regs.ST.C = false;
            regs.ST.O = overflow;
        }
    }
}
