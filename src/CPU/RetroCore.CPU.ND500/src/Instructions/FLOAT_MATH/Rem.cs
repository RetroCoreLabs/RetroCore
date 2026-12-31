//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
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
        /// REM - Floating point remainder (float divide with remainder)
        ///
        /// Format: tn REM &lt;x/r/t&gt;, &lt;y/r/t&gt;, &lt;q/w/t&gt;
        ///
        /// Assembly (manual section 10.33, opcodes 177130B-177137B -- F and D ONLY,
        /// REM has NO integer variants):
        ///   Fn REM (float remainder)         Hex 0xFE58+(n-1) -- remainder to An
        ///   Dn REM (double float remainder)  Hex 0xFE5C+(n-1) -- remainder to An:En pair
        ///
        /// Operation:
        ///   &lt;q&gt; = int(&lt;x&gt;/&lt;y&gt;)   integer part of quotient, in float format, to third operand
        ///   Rn  = &lt;x&gt; - &lt;q&gt;*&lt;y&gt;  remainder, in float format, to float register n
        ///   where n = (opcode low 2 bits) + 1 (fi.TargetRegister, set by fetch)
        ///
        /// Description:
        ///   The &lt;x&gt; operand is divided by the &lt;y&gt; operand. The integer part of
        ///   the quotient (kept in float format) is stored in &lt;q&gt;. The remainder is
        ///   loaded into float register n (A-register for F, A:E pair for D).
        ///   Note (manual): precision may be lost in the subtraction if the quotient
        ///   is large; if the binary point falls outside the floating format then
        ///   int(x/y) = x/y and Rn becomes zero.
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Divide by zero (DZ) if y = 0
        ///   - Floating overflow (FO) / underflow (FU)
        ///
        /// Data status bits:
        ///   remainder = 0 -&gt; Z
        ///   remainder.signbit -&gt; S
        ///   y = 0 -&gt; DZ
        ///
        /// Reference: ND-500 Reference Manual, Chapter 10.33
        /// </summary>
        void Rem()
        {
            var fi = regs.fetchedInstruction;

            // REM is a 3-operand instruction: <x>, <y>, <q> (the old 2-operand guard
            // made the handler silently do nothing -- dispatch registers operandCount=3)
            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: REM expects 3 operands, got {fi.OperandCount}", Logger.LogLevel.Machine);
                return;
            }

            bool isDouble = fi.DataType == DataType.D;

            // Read <x> and <y> as ND-format bits. The arithmetic below is done in the ND-500
            // format itself (ND500ExactFloat), never through a host float or double: those hold
            // 24 and 53 bits against F's 23 and D's 55.
            ulong xBits = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            ulong yBits = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
            if (!isDouble)
            {
                xBits &= 0xFFFFFFFF;
                yBits &= 0xFFFFFFFF;
            }
            int mantissaBits = isDouble ? 54 : 22;

            // <y> = 0 -> DZ (manual section 10.33 -- divide by zero, NOT invalid operation).
            // An exponent field of 0 is exactly zero (7.2.5 / 7.2.6).
            if (((yBits >> mantissaBits) & 0x1FF) == 0)
            {
                regs.ST.DZ = true;
                // No remainder, so no sign; C and O are reset as at the normal end. Z stays, as in the microprogram.
                regs.ST.S = false;
                regs.ST.C = false;
                regs.ST.O = false;
                cpu.TrapDivideByZero(regs.PC, $"REM divide by zero: {DivZeroContext(fi)}");
                return;
            }
            regs.ST.DZ = false;

            // 10.33 "Algorithms used: <q> = int(<x>/<y>), Rn = <x> - <q>*<y>", each a floating
            // operation rounded by 7.2.7. The Note settles that the steps are done in the float
            // format: "Some precision may be lost in the subtraction if the quotient <x>/<y> is
            // large. If it is so large that the binary point is outside the floating format,
            // then int(<x>/<y>) = <x>/<y>, and Rn will be zero." int() cuts off the fraction
            // (10.34 INT, "No rounding is performed"), which is exact in the format.
            ulong quotientBits = ND500ExactFloat.Op('/', xBits, yBits, isDouble, out uint divExc);
            ulong qBits = IntegerPartOf(quotientBits, mantissaBits);
            ulong productBits = ND500ExactFloat.Op('*', qBits, yBits, isDouble, out uint mulExc);
            ulong remBitsExact = ND500ExactFloat.Op('-', xBits, productBits, isDouble, out uint subExc);

            // Overflow check on the quotient (the value being stored to <q>)
            if ((divExc & ND500ExactFloat.ExcFo) != 0)
            {
                regs.ST.FO = true;
                cpu.TrapFloatingOverflow(regs.PC, "REM overflow");
                return;
            }

            // Store: integer part of quotient (float format) -> <q> operand,
            // remainder -> float register n (An for F, An:En pair for D)
            ulong remBits = remBitsExact;
            if (isDouble)
            {
                WriteOperandValue(fi.Operands[2], qBits, DataType.D, 8);
                WriteDoubleRegister(fi.TargetRegister, remBits);
            }
            else
            {
                WriteOperandValue(fi.Operands[2], qBits, DataType.F, 4);
                WriteFloatRegister(fi.TargetRegister, (uint)remBits);
            }

            // Data status bits from the ND-format remainder: Z (zero), S (sign).
            // C and O are not in the list of 10.33, so they are reset (6.5.1).
            regs.ST.C = false;
            regs.ST.O = false;
            if (isDouble)
            {
                ND500Double r = remBits;
                regs.ST.Z = r.IsZero;
                regs.ST.S = r.IsNegative;
            }
            else
            {
                ND500Float r = (uint)remBits;
                regs.ST.Z = r.IsZero;
                regs.ST.S = r.IsNegative;
            }

            // DEBUG: Logger.Log($"ND-500: REM at PC={regs.PC:X8} (x={xBits:X}, y={yBits:X} -> q, rem={remBits:X} in R{fi.TargetRegister})", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// The integer part of an F or D value, as a value of the same type: the mantissa bits
        /// below the units place are cleared (cut off towards zero, 10.34). A magnitude below 1
        /// gives 0. Exact: no rounding is needed, the result has fewer significant bits.
        /// </summary>
        /// <param name="bits">The F (low 32 bits) or D value.</param>
        /// <param name="mantissaBits">22 for F, 54 for D (the stored mantissa bits).</param>
        private static ulong IntegerPartOf(ulong bits, int mantissaBits)
        {
            int exponentField = (int)((bits >> mantissaBits) & 0x1FF);
            // Value = 2**(e - 256) * 0.1mmm (7.2.5): the significand has mantissaBits + 1 bits
            // and its units place is (mantissaBits + 1) - (e - 256) bits up from the bottom.
            int fractionBits = (mantissaBits + 1) - (exponentField - 256);
            if (exponentField == 0 || fractionBits > mantissaBits)
                return 0;   // zero, or a magnitude below 1
            if (fractionBits <= 0)
                return bits;   // the binary point is outside the format: already whole
            return bits & ~((1ul << fractionBits) - 1);
        }
    }
}
