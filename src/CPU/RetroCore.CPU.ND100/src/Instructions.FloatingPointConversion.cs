//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Net;

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;


// Status: NEEDS IMPLEMENTATION
// todo add pointer to nd100emu
// 



namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {

        #region Floating Point Conversion Instructions

        /*
		Two instructions are available. A single precision fixed point number may be converted to a floating point number.
		A floating point number may be converted to a fixed point single precision number.

		For both instructions, the scaling factor is specified in the displacement part of the instruction.

		The range of the scaling factor is from —128 to + 127,
		which gives a conversion range from approximately 10^-39 to 10^39.

		The execution time depends on the scaling factor and the argument to convert.

		The two subinstructions are described in Section 3.2.2.1.1 for the standard 48 bit floating point format, and in Section 3.2.2.1.2 for the alternative optionai 32 bit floating point format.


		During fetch() this is set

			case InstrType.FloatingPointConversion:
						di.riScaling = (byte)(di.opcode & 0xFF);

		*/

        /// <summary>
        /// NLZ - Normalize
        /// Code: 151 400
        /// Format: NLZ&lt;scaling&gt;
        ///
        /// Converts the number in the A register to a standard form floating number in the floating accumulator, using the scaling of the NLZ instruction as a scaling factor.
        /// For integers, a scaling factor of + 16 will give a floating point number with the same value as the integer.
        /// A larger scaling factor will result in a higher floating point number.
        ///
        /// Because of the single precision fixed point number, the D register will be cleared.
        ///
        /// Comments on 48-bit floating point CPU features:
        /// ===============================================
        /// For the ND-110, 48-bit floating point CPU option, a further register (T) and memory location(ea + 2) are used.
        /// In this case, the T register is linked to location ea, A to ea + 1 and D to ea + 2.
        ///
        /// How to test for a 32-bit or 48-bit floating point CPU:
        /// ======================================================
        /// SAT 0
        /// SAA 1
        /// NLZ 20 % OCT
        ///
        /// This tests whether T is changed, i f so, the CPU is 48-bit; otherwise it is 32-bit.
        /// 
        /// OPTIONAL 32 BIT FLOATING POINT CONVERSION:
        /// ==========================================
        /// The normalize and denormalize operations for 32 bit floating point use the same instruction codes as for 48 bit floating point operations, but do not affect the T register.
        /// For the 32 bit DNZ operations, the scaling factor should always be —16 (oct 20). Other scaling factors will not cause a different result but will affect the test for overflow.ND
        ///
        /// Affected: (T), (A), (D)
        /// </summary>

        public void NLZ()
        {
            // The scaling factor is the low byte of the opcode and is a SIGNED value (-128..+127),
            // so it must be sign-extended - the ND microcode treats it as a signed char. Using it
            // unsigned diverged for scaling factors > 127.
            sbyte scaling = (sbyte)regs.fetched.riScaling;

            string extra = "";
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                if (regs.fetched.riScaling != 16) //oct 020
                    extra += $"[Wrong scale factor {Numeric.Num2Str(regs.fetched.riScaling)}] ";

            if (regs.fppType == CpuND100.FPPType.FPP48)
            {
                // 48-bit: normalize the integer in A into the (T,A,D) floating accumulator.
                // Pure INTEGER math, ported 1:1 from the nd100x reference (DoNLZ).
                ushort t = (ushort)regs.currentRegisters.T;
                ushort a = (ushort)regs.currentRegisters.A;
                ushort d = (ushort)regs.currentRegisters.D;
                Nd100FloatMath.NLZ48(scaling, ref t, ref a, ref d);
                regs.currentRegisters.T = t;
                regs.currentRegisters.A = a;
                regs.currentRegisters.D = d;
            }
            else
            {
                // 32-bit single precision: normalize the integer in A into the (A,D) pair. The T
                // register is NOT touched (that is the defining property of 32-bit FPP). Pure INTEGER
                // math validated against the live 32-bit RASK microcode oracle.
                ushort a = (ushort)regs.currentRegisters.A;
                ushort d = (ushort)regs.currentRegisters.D;
                Nd100FloatMath.NLZ32(scaling, ref a, ref d);
                regs.currentRegisters.A = a;
                regs.currentRegisters.D = d;

                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    extra += $" => [A:{Numeric.Num2Str(regs.currentRegisters.A)}] [D:{Numeric.Num2Str(regs.currentRegisters.D)}]";
            }

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"NLZ REGS [{Numeric.Num2Str(regs.currentRegisters.T)} {Numeric.Num2Str(regs.currentRegisters.A)} {Numeric.Num2Str(regs.currentRegisters.D)}] Scaling={regs.fetched.riScaling} {extra}", Logger.LogLevel.CPU);
        }

        /// <summary>
        /// DNZ - Denormalize
        /// Code: 152 000
        /// Format: DNZ&lt;scaling&gt;
        ///
        /// The number in the floating point accumulator (A and D registers) is converted to its single precision fixed point equivalent in the A register using the scaling factor given.		
        ///
        ///
        /// When converting to an integer, a scaling factor of -16(10) should always be used and will give a flxed point number with the same value as the integer part of the
        /// floating point number.
        /// Other scaling factors will have the same result but the overflow test will be affected.
        ///
        /// After this instruction the contents of the T and D registers will all be zeros.
        ///
        /// If the conversion causes underflow, the T, A and D registers will all be set to zero. If the conversion causes overflow (**), the error indicator Z is set to one.
        /// Overflow occurs if the resulting integer in absolute value is greater than 32767. (48 bit only?, what about 32 bit?)
        /// The conversion will truncate and negative numbers are converted to positive numbers before conversion.The result will again be converted to a negative number.
        ///
        /// Affected: (A), (T), (D), Z
        ///
        /// * When converting an exact floating point zero, scaling factors more negative than —16 will give erroneous results.
        /// ** 48-bit CPUs allow different scaling factors to be used for DNZ operations. However, the overflow test is only failproof for a scaling factor of 16 (decimal).
        ///
        /// OPTIONAL 32 BIT FLOATING POINT CONVERSION:
        /// ==========================================
        /// The normalize and denormalize operations for 32 bit floating point use the same instruction codes as for 48 bit floating point operations, but do not affect the T register.
        /// For the 32 bit DNZ operations, the scaling factor should always be —16. Other scaling factors will not cause a different result but will affect the test for overflow.ND
        /// </summary>
        ///

        public void DNZ()
        {
            // Scaling factor is a SIGNED low byte (see NLZ). Sign-extend it.
            sbyte scaling = (sbyte)regs.fetched.riScaling;
            bool overflow;

            if (regs.fppType == CpuND100.FPPType.FPP48)
            {
                // 48-bit: convert the (T,A,D) float to a fixed-point integer in A. T and D are cleared.
                // Pure INTEGER math, ported 1:1 from the nd100x reference (DoDNZ), INCLUDING the
                // underflow guard for shift counts >= 32 (a raw C#/C shift by >= the width is masked/UB;
                // ND hardware underflows to 0). This replaces the previous code whose scalingAdjustment>=0
                // branch did nothing and whose right shift silently masked the count (both were bugs).
                ushort t = (ushort)regs.currentRegisters.T;
                ushort a = (ushort)regs.currentRegisters.A;
                ushort d = (ushort)regs.currentRegisters.D;
                overflow = Nd100FloatMath.DNZ48(scaling, ref t, ref a, ref d);
                regs.currentRegisters.T = t;
                regs.currentRegisters.A = a;
                regs.currentRegisters.D = d;
            }
            else
            {
                // 32-bit single precision: convert the (A,D) float to a fixed-point integer in A. The T
                // register is NOT touched. Pure INTEGER math validated against the live 32-bit RASK oracle.
                ushort a = (ushort)regs.currentRegisters.A;
                ushort d = (ushort)regs.currentRegisters.D;
                overflow = Nd100FloatMath.DNZ32(scaling, ref a, ref d);
                regs.currentRegisters.A = a;
                regs.currentRegisters.D = d;
            }

            // Overflow (|result| > 32767) sets the error indicator Z.
            if (overflow)
                regs.currentRegisters.STS.Z = true;

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"DNZ REGS [{Numeric.Num2Str(regs.currentRegisters.T)} {Numeric.Num2Str(regs.currentRegisters.A)} {Numeric.Num2Str(regs.currentRegisters.D)}] Scaling={regs.fetched.riScaling}", Logger.LogLevel.CPU);
        }

        #endregion Floating Point Conversion Instructions
    }
}
