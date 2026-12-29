//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

//
// Implemented 32 and 48 bits:
//		FAD
//		FSB
//		FMU
//		FDV
// 

//TODO: how to calculate and set STS.TG field. Not sure if its used anywhere..
//regs.currentRegisters.STS.TG = true;




// 32 bit ND   float has 22 bits mantissa and  9 bits exponent + sign bit - BIAS = 0400
// IEEE 754 Double Precission (sometimes called FP64 or float64) has  52 bit fraction 11 bit exponent + SIGN BIT -  BIAS 02000
// https://en.wikipedia.org/wiki/Double-precision_floating-point_format
// https://float-visualizer.surge.sh/
/*
 
 ND 32 bit floating point
 ========================
 +------+-----------------+-------------------------------+
 | 31	| 30 -         22 | 21          -              0  |
 +------+-----------------+-------------------------------+
 | Sign | Exponent 9-bit  | fraction/mantissa  22 bit     |
 +------+-----------------+-------------------------------+

 The T register is unused (only for 48 bits fpp)
 The first 16 bits are stored in A register
 The next 16 bits are stored in D register
 


The 32-bit word occupies two consecutive 16-bit memory locations, such that address n provides the
	* sign 
	* exponent 
	* 6 most significant bits of the mantissa 
While address n+1 provides:
	* the lower 16 bits of the mantissa.

These 32 bits are packed in two 16 bit words by omitting the most significant bit of the mantissa, which is always a one in nonzero numbers,

The two words are operated on in the floating bit accumulator (A and D registers)
The exponent consists of 9 bits : the most significant bit is the complement of the sign and the remaining 8 bits the exponent value (-256 to 256).





The mantissa is normalised to lie from 0.5 to approximately 1 ; the decimal point is one place to the left of the mantissa.
The exponent is biassed with 2^8 (256)


	mantissa		: 0.5 = m < 1
	range			: 10 ^-76 < x < 10 ^76
	accuracy		: 23 bits (approximately 7 decimal places)
	floating zero	: 0 in all 32 bits


	Examples

					octal
	+-----------+-----------+-----------+
	|integer	| A word	|  D word   |
	+-----------+-----------+-----------+
	|0			|  000000	| 000000	|
	+-----------+-----------+-----------+
	|+1			|  040100	| 000000	|
	+-----------+-----------+-----------+
	|-1			|  140100	| 000000	|
	+-----------+-----------+-----------+
	|+3			|  040240	| 000000	|
	+-----------+-----------+-----------+


 ND 48 bit floating point
 ========================

The data format of floating point words uses 32 bits for the mantissa, one bit for sign and 15 bits for *biased* exponent.

 +------+-----------------+---------------+---------------+
 | 47	| 46 -         32 | 31         16 |  15   -    0  |
 +------+-----------------+---------------+---------------+
 | Sign | Exponent 15-bit | fraction/mantissa  22 bit     |
 +------+-----------------+---------------+---------------+

 The first 16 bits are stored in T register
 The next 16 bits are stored in A register
 The last 16 bits are stored in D register
 
 Here the floating point data word occupies three consecutive locations in memory.
	* Address n holds the single bit sign and the 15-bit exponent value (T)
	* Address n+1 the most significant part of the mantissa  (A)
	* Address n+2 the least significant.  (D)

The exponent is biased with 2^14 (16384)

For operations, the three words become the T, A and D registers respectively and are defined as the floating point accumulator.


	Range			: 10 ^-4920 < x < 10  ^4920
	Accuracy		: 32 bits (approximately 10 decimal digits)
	Floating Zero	: O in all bits

	Examples

					octal
	+-----------+-----------+-----------+-----------+
	|integer	| T word	|  A word   |  D word   |
	+-----------+-----------+-----------+-----------+
	|0			|  000000	| 000000	| 000000	|
	+-----------+-----------+-----------+-----------+
	|+1			|  040001	| 100000	| 000000	|
	+-----------+-----------+-----------+-----------+
	|-1			|  140001	| 100000	| 000000	|
	+-----------+-----------+-----------+-----------+
	|+3			|  040240	| 100000	| 000000	|
	+-----------+-----------+-----------+-----------+


*/
namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {

        const double MIN32_float = 9.99999999999E-76;           // The range of ND-float is 10^—76 <X< 1O^76
        const double MAX32_float = 9.99999999999E+76;
        //#define MAX32_float  5.789609E+76
        //#define MIN32_float  5.789609E-76


        #region Arithmetical and Logical Instructions - Floating Point


        /// <summary>
        /// FAD - Add to floating accumulator
        /// Code: 100 000
        /// Format: FAD&lt;address mode&gt; &lt;disp.&gt;
        ///
        /// The contents of the effective location and the two following locations are added to the floating accumulator with the result in the floating accumulator.
        ///
        /// Affected: (T), (A), (D), TG
        /// </summary>
        public void FAD()
        {
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"FAD REGS [{Numeric.Num2Str(regs.currentRegisters.T)} {Numeric.Num2Str(regs.currentRegisters.A)} {Numeric.Num2Str(regs.currentRegisters.D)}] FPPType[{regs.fppType}]", Logger.LogLevel.CPU);

            FetchMemWords(out ushort mt, out ushort ma, out ushort md);

            // Pure INTEGER floating point (no host double). 48-bit is a 1:1 port of nd100x;
            // 32-bit is validated against the live 32-bit RASK microcode oracle.
            if (regs.fppType == CpuND100.FPPType.FPP48)
            {
                Nd100FloatMath.Add48(
                    (ushort)regs.currentRegisters.T, (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D,
                    mt, ma, md,
                    out ushort ot, out ushort oa, out ushort od);
                regs.currentRegisters.T = ot;
                regs.currentRegisters.A = oa;
                regs.currentRegisters.D = od;
            }
            else
            {
                Nd100FloatMath.Add32(
                    (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D,
                    ma, md,
                    out ushort oa, out ushort od);
                regs.currentRegisters.A = oa;
                regs.currentRegisters.D = od;
            }

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"FAD RESULT[{Numeric.Num2Str(regs.currentRegisters.T)} {Numeric.Num2Str(regs.currentRegisters.A)} {Numeric.Num2Str(regs.currentRegisters.D)}]", Logger.LogLevel.CPU);
        }



        /// <summary>
        /// FSB - Subtract from floating accumulator (REG - MEM)
        /// Code: 104 000
        /// Format: FSB&lt;address mode&gt; &lt;disp&gt;
        ///
        /// The contents of the effective location and the two following locations are subtracted from the floating accumulator with the result in the floating accumulator.
        /// 
        /// 
        /// Affected: (T), (A), (D), TG
        /// </summary>
        public void FSB()
        {
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"FSB REGS [{Numeric.Num2Str(regs.currentRegisters.T)} {Numeric.Num2Str(regs.currentRegisters.A)} {Numeric.Num2Str(regs.currentRegisters.D)}]  FPPType[{regs.fppType}]", Logger.LogLevel.CPU);

            FetchMemWords(out ushort mt, out ushort ma, out ushort md);

            // REG - MEM, pure INTEGER floating point (no host double).
            if (regs.fppType == CpuND100.FPPType.FPP48)
            {
                Nd100FloatMath.Sub48(
                    (ushort)regs.currentRegisters.T, (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D,
                    mt, ma, md,
                    out ushort ot, out ushort oa, out ushort od);
                regs.currentRegisters.T = ot;
                regs.currentRegisters.A = oa;
                regs.currentRegisters.D = od;
            }
            else
            {
                Nd100FloatMath.Sub32(
                    (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D,
                    ma, md,
                    out ushort oa, out ushort od);
                regs.currentRegisters.A = oa;
                regs.currentRegisters.D = od;
            }

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"FSB RESULT[{Numeric.Num2Str(regs.currentRegisters.T)} {Numeric.Num2Str(regs.currentRegisters.A)} {Numeric.Num2Str(regs.currentRegisters.D)}]", Logger.LogLevel.CPU);
        }



        /// <summary>
        /// FMU  - Multiply floating accumulator
        /// Code: 110000
        /// Format: FMU&lt;address mode&gt; &lt;disp.&gt;
        ///
        /// The contents of the floating accumulator are multiplied with the number in the effective floating word locations with the result in the floating accumulator.
        ///
        /// Affected: (T), (A), (D), TG
        /// </summary>
        public void FMU()
        {
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"FMU REGS [{Numeric.Num2Str(regs.currentRegisters.T)} {Numeric.Num2Str(regs.currentRegisters.A)} {Numeric.Num2Str(regs.currentRegisters.D)}] FPPType[{regs.fppType}]", Logger.LogLevel.CPU);

            FetchMemWords(out ushort mt, out ushort ma, out ushort md);

            // REG * MEM, pure INTEGER floating point (no host double).
            if (regs.fppType == CpuND100.FPPType.FPP48)
            {
                Nd100FloatMath.Mul48(
                    (ushort)regs.currentRegisters.T, (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D,
                    mt, ma, md,
                    out ushort ot, out ushort oa, out ushort od);
                regs.currentRegisters.T = ot;
                regs.currentRegisters.A = oa;
                regs.currentRegisters.D = od;
            }
            else
            {
                Nd100FloatMath.Mul32(
                    (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D,
                    ma, md,
                    out ushort oa, out ushort od);
                regs.currentRegisters.A = oa;
                regs.currentRegisters.D = od;
            }

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"FMU RESULT[{Numeric.Num2Str(regs.currentRegisters.T)} {Numeric.Num2Str(regs.currentRegisters.A)} {Numeric.Num2Str(regs.currentRegisters.D)}]", Logger.LogLevel.CPU);
        }




        /// <summary>
        /// FDV - Divide floating accumulator
        /// Code: 114000
        /// Format: FDV&lt;address mode&gt; &lt;disp.&gt;
        ///
        /// The contents of the floating accumulator are divided by the number in the effective floating word locations.Result in floating accumulator.
        /// If division by zero is attempted, the error indicator Z is set to one.
        /// The error indicator Z maybe sensed by a BSKP instruction (see BOP).
        ///
        /// Affected: (T), (A), (D), Z, TG
        /// </summary>
        public void FDV()
        {
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"FDV REGS [{Numeric.Num2Str(regs.currentRegisters.T)} {Numeric.Num2Str(regs.currentRegisters.A)} {Numeric.Num2Str(regs.currentRegisters.D)}] FPPType[{regs.fppType}]", Logger.LogLevel.CPU);

            FetchMemWords(out ushort mt, out ushort ma, out ushort md);

            // REG / MEM, pure INTEGER floating point (no host double). Divide-by-zero sets the
            // error indicator Z (which may raise an interrupt) and yields the ND largest-magnitude
            // pattern, exactly as the nd100x reference / microcode do.
            bool divZero;
            if (regs.fppType == CpuND100.FPPType.FPP48)
            {
                divZero = Nd100FloatMath.Div48(
                    (ushort)regs.currentRegisters.T, (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D,
                    mt, ma, md,
                    out ushort ot, out ushort oa, out ushort od);
                regs.currentRegisters.T = ot;
                regs.currentRegisters.A = oa;
                regs.currentRegisters.D = od;
            }
            else
            {
                divZero = Nd100FloatMath.Div32(
                    (ushort)regs.currentRegisters.A, (ushort)regs.currentRegisters.D,
                    ma, md,
                    out ushort oa, out ushort od);
                regs.currentRegisters.A = oa;
                regs.currentRegisters.D = od;
            }

            if (divZero)
            {
                regs.currentRegisters.STS.Z = true;
                cpu.CheckForInterruptSTS_Z();
            }

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"FDV RESULT[{Numeric.Num2Str(regs.currentRegisters.T)} {Numeric.Num2Str(regs.currentRegisters.A)} {Numeric.Num2Str(regs.currentRegisters.D)}]", Logger.LogLevel.CPU);
        }

        #endregion Arithmetical and Logical Instructions - Floating Point


        #region Helper Function for FPP

        /// <summary>
        /// Reads the floating operand at the effective address into three 16-bit words.
        /// 48-bit reads three consecutive words (T,A,D); 32-bit reads two words (A,D) and
        /// leaves the T word zero (32-bit floats do not use the T word).
        /// </summary>
        private void FetchMemWords(out ushort t, out ushort a, out ushort d)
        {
            t = 0; a = 0; d = 0;

            if (regs.fetched.EffectiveAddress < 0) return;

            uint ea = (uint)regs.fetched.EffectiveAddress;

            if (regs.fppType == CpuND100.FPPType.FPP48)
            {
                t = (ushort)cpu.ReadVirtualMemory(ea + 0, regs.fetched.pageTable);
                a = (ushort)cpu.ReadVirtualMemory(ea + 1, regs.fetched.pageTable);
                d = (ushort)cpu.ReadVirtualMemory(ea + 2, regs.fetched.pageTable);

                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    Logger.Log($"MEM48 [{Numeric.Num2Str(t)} {Numeric.Num2Str(a)} {Numeric.Num2Str(d)}]", Logger.LogLevel.CPU);
            }
            else
            {
                a = (ushort)cpu.ReadVirtualMemory(ea + 0, regs.fetched.pageTable);
                d = (ushort)cpu.ReadVirtualMemory(ea + 1, regs.fetched.pageTable);

                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    Logger.Log($"MEM32 [{Numeric.Num2Str(t)} {Numeric.Num2Str(a)} {Numeric.Num2Str(d)}]", Logger.LogLevel.CPU);
            }
        }
        #endregion Helper Function for FPP
    }

}
