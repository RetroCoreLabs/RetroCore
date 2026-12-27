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
        /// ATAN2 - Arc tangent of Y/X
        /// 
        /// Format: tn ATAN2 &lt;y/r/t&gt;, &lt;x/r/t&gt;
        /// 
        /// Assembly:
        ///   Fn ATAN2 (float arctangent2)         Hex 0xFF78+(n-1)
        ///   Dn ATAN2 (double float arctangent2)  Hex 0xFFA4+(n-1)
        /// 
        /// Operation: arctan(&lt;y&gt;/&lt;x&gt;) → Rn
        /// 
        /// Description:
        ///   The arc tangent of &lt;y&gt;/&lt;x&gt; is calculated and loaded into
        ///   the specified register. Unlike ATAN, this two-argument version
        ///   returns the correct angle in range -π to π by considering the
        ///   signs of both arguments.
        ///   
        ///   ATAN2(y, x) determines the quadrant correctly:
        ///   - Quadrant I (x&gt;0, y&gt;0): 0 to π/2
        ///   - Quadrant II (x&lt;0, y&gt;0): π/2 to π
        ///   - Quadrant III (x&lt;0, y&lt;0): -π to -π/2
        ///   - Quadrant IV (x&gt;0, y&lt;0): -π/2 to 0
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Invalid operation (IVO) if both x and y are zero
        /// 
        /// Data status bits:
        ///   result = 0 → Z
        ///   result.signbit → S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 12 (trigonometric functions)
        /// </summary>
        void Atan2()
        {
            // the true value rounded once by the 7.2.7 rule (ND-05.009.4 chapter 12, owner decision 2026-11-24), computed by ND500FloatMath, not the host library.
            var fi = regs.fetchedInstruction;
            if (fi.OperandCount != 2)
            {
                return;
            }
            bool d = fi.DataType == DataType.D;
            ulong y = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            ulong x = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
            ulong r = ND500FloatMath.Atan2(y, x, d, out bool ivo);
            FloatMathStore(d, r, ivo, "ATAN2");
        }
    }
}
