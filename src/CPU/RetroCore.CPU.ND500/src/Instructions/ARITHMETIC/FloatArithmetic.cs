//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// One float or double ADD, SUB, MUL or DIV formed exactly and rounded ONCE, per manual
        /// 7.2.7. Host arithmetic cannot be used for this: IEEE single rounds at 24 mantissa bits
        /// where the ND-500 has 23, and IEEE double keeps 53 of the ND-500's 55, so a host result
        /// is rounded twice and its last bits are wrong. See ND500ExactFloat.
        /// </summary>
        /// <remarks>
        /// Out of range, manual 6.5.1: overflow stores the largest value with the sign of the
        /// result, underflow a zero with that sign. An operand whose exponent field is zero IS zero
        /// (7.2.5), so such a divisor is a divide by zero. Manual 6.5.1, DZ: "A division with zero
        /// will leave the largest possible value in the destination with the sign of the dividend,
        /// unless the dividend is also zero. Zero divided by zero gives a result of zero."
        /// <para>The ND-500 differs from 7.2.5 for a number with exponent 0 and other bits set, which
        /// is right after its microprogram: add and subtract count the bits
        /// (<see cref="ND500ExactFloat.AdderOfTheNd500"/>; test program N500-VERIFY, module
        /// FLOAT-CONR), and a divide by zero asks whether the upper 32 bits of the dividend are all
        /// 0 (001261B, 001277B, 001312B) and gives the largest value when they are not.</para>
        /// </remarks>
        protected ulong FloatExactOp(char op, ulong a, ulong b, bool isDouble, out uint exc)
        {
            exc = 0;
            if (op == '/' && FloatOperandIsZero(b, isDouble))
            {
                exc = FloatExcDz;
                bool dividendIsZero = cpu.Generation == Servicer.Nd500Generation.ND500
                    ? (uint)(isDouble ? a >> 32 : a) == 0
                    : FloatOperandIsZero(a, isDouble);
                if (dividendIsZero)
                {
                    return 0;
                }

                // The sign of the dividend is its top bit (bit 31 float, bit 63 double).
                bool dividendNegative = ((a >> (isDouble ? 63 : 31)) & 1) != 0;
                return ND500ExactFloat.Largest(dividendNegative, isDouble);
            }
            if (op is '+' or '-' && cpu.Generation == Servicer.Nd500Generation.ND500)
            {
                return ND500ExactFloat.AdderOfTheNd500(op, a, b, isDouble, out exc);
            }
            return ND500ExactFloat.Op(op, a, b, isDouble, out exc);
        }

        /// <summary>Divide by zero, alongside ND500ExactFloat.ExcFo and ExcFu.</summary>
        protected const uint FloatExcDz = 4;

        /// <summary>
        /// True when the value is a floating zero: manual 7.2.5, "the number zero is represented by
        /// an exponent field of zero", whatever the mantissa and sign hold.
        /// </summary>
        protected static bool FloatOperandIsZero(ulong bits, bool isDouble)
        {
            int mantissaBits = isDouble ? 54 : 22;
            return ((bits >> mantissaBits) & 0x1FF) == 0;
        }

        /// <summary>
        /// The status a float or double COMPARE leaves. F COMP runs COMPF @002143, D COMP runs
        /// COMPD @002147, F COMP2 runs COMP2F @002155 and D COMP2 runs COMP2D @002161: an AAP
        /// subtract, then ST,SAVF, then the status is ANDed with NOT 0x6000, which clears FU and FO
        /// so no floating trap is left behind. Z and S come from the difference and C is 0.
        /// </summary>
        /// <remarks>
        /// Those routines are the ND-5000's. The ND-500 reports a difference that is out of range: ND-05.009.4, 10.9 and 10.10, give
        /// floating overflow and floating underflow as trap conditions of COMP and COMP2, and Norsk Data's own test program has one
        /// table of expected status for the ND-500/I and another for the ND-500/II and the ND-5000 (N500-VERIFY, module FLOAT-COMP:
        /// the program asks for the machine, and the part for the ND-500/I compares with the table at DSEG 29C4 for F and 2B5C for D,
        /// the other part with 29F8 and 2B90). 004A1B60 against 004A1B90 gives S and FU (2080 hex) on the ND-500/I and S alone on the
        /// others; 7FEE8AFF against FFEE8AFF gives FO alone (4000 hex) on the ND-500/I and nothing on the others. So on the ND-500 Z
        /// stays off when the difference is too small, S is the sign of the true difference, and O is not set.
        /// </remarks>
        protected void FloatCompareStatus(ulong difference, uint exc, bool isDouble)
        {
            SetStatusZSFloat(difference, isDouble);
            regs.ST.FO = false;
            regs.ST.FU = false;
            bool tooLarge = (exc & ND500ExactFloat.ExcFo) != 0;
            bool tooSmall = !tooLarge && (exc & ND500ExactFloat.ExcFu) != 0;
            if (tooSmall)
            {
                // The stored zero of an underflow is not the answer of a compare: the numbers differ. Both tables have S alone here.
                regs.ST.Z = false;
            }

            // The ND-5000 saves the floating status and then clears FU and FO (002144B and 002145B, 002151B and 002152B of
            // MICRO-5800-A30: the mask 060000B); no word of the routine sets O. Its table in N500-VERIFY (DSEG 29F8, 2B90) has
            // neither O nor a trap bit.
            if (cpu.Generation != Servicer.Nd500Generation.ND500)
            {
                return;
            }

            if (tooLarge)
            {
                regs.ST.FO = true;
                cpu.TrapFloatingOverflow(regs.PC, "COMP floating overflow");
            }
            else if (tooSmall)
            {
                regs.ST.FU = true;
                cpu.TrapFloatingUnderflow(regs.PC, "COMP floating underflow");
            }
        }

        /// <summary>
        /// The status a float or double arithmetic result leaves, and the trap it raises. Z and S
        /// come from the value, so a minus zero sets Z; C and O are named by no float arithmetic
        /// list and are reset (manual 6.5.1). Z is off after an underflow, see the remarks. The caller stores the result BEFORE calling: the manual's out-of-range rules
        /// describe a value that IS stored.
        /// </summary>
        /// <remarks>
        /// ND-05.009.4, 6.5.1: "The Zero bit is set if the operand/result of the last instruction was exactly zero. Otherwise it is
        /// cleared. Floating underflow is an exception; then the Z-bit in all cases, except in the POLY and IXI instructions." The
        /// verb is missing in print (also in edition 3; edition 1 does not have the sentence). It is "is reset", because setting it
        /// would be no exception, and Norsk Data's test program says so for all three machines: a product that is too small leaves
        /// FU alone (N500-VERIFY, module FLOAT-ARIT, 80555555 times 80555555 gives 2000 hex). "IXI" stands for AXI: IXI works on
        /// whole numbers and has no underflow, and AXI leaves FU and Z there (module FLOAT-FUNC, 2020 hex).
        /// </remarks>
        /// <param name="result">
        /// The stored result.
        /// </param>
        /// <param name="exc">
        /// The exceptions of the last operation, the one that gave <paramref name="result"/>.
        /// </param>
        /// <param name="isDouble">
        /// True for a double float.
        /// </param>
        /// <param name="name">
        /// The name of the instruction, for the log.
        /// </param>
        /// <param name="productExc">
        /// The exceptions of the multiply before it, in MULAD and PSUM. On the ND-500 a product that is too small sets FU and leaves Z to the sum
        /// (002133B and 002153B save the status of the sum, 005222B adds FU). Not known for the ND-5000, which collects both with ST,ACCF: there Z is off.
        /// </param>
        /// <param name="underflowIsZero">
        /// True for AXI, where Z is on after an underflow.
        /// </param>
        protected void FloatArithmeticStatus(ulong result, uint exc, bool isDouble, string name, uint productExc = 0, bool underflowIsZero = false)
        {
            bool sumDecidesZero = (exc & ND500ExactFloat.ExcFu) == 0 && cpu.Generation == Servicer.Nd500Generation.ND500;
            exc |= productExc;
            SetStatusZSFloat(result, isDouble);
            regs.ST.FO = false;
            regs.ST.FU = false;

            if ((exc & FloatExcDz) != 0)
            {
                // A floating divide by zero STORES a result (the largest value with the sign of
                // the dividend, or zero for 0/0; see FloatExactOp), so Z and S describe that
                // stored result like any other, and DZ is added with the trap.
                regs.ST.DZ = true;
                cpu.TrapDivideByZero(regs.PC, $"{name} floating divide by zero");
                return;
            }

            if ((exc & ND500ExactFloat.ExcFo) != 0)
            {
                regs.ST.FO = true;
            }
            if ((exc & ND500ExactFloat.ExcFu) != 0)
            {
                regs.ST.FU = true;
                if (!sumDecidesZero)
                {
                    regs.ST.Z = underflowIsZero;
                }
            }

            if ((exc & ND500ExactFloat.ExcFo) != 0)
            {
                cpu.TrapFloatingOverflow(regs.PC, $"{name} floating overflow");
            }
            else if ((exc & ND500ExactFloat.ExcFu) != 0)
            {
                cpu.TrapFloatingUnderflow(regs.PC, $"{name} floating underflow");
            }
        }
    }
}
