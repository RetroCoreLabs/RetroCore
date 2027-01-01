// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// FPU state for 68881/68882/68040 floating-point coprocessor.
    /// Uses C# double (64-bit IEEE 754) for FP register storage.
    /// Real 68881 uses 80-bit extended precision; double is sufficient
    /// for most emulation purposes (53-bit mantissa vs 64-bit).
    /// </summary>
    public struct FpuState
    {
        // FP data registers (8 × 80-bit, stored as double for emulation)
        /// <summary>
        /// Floating-point data registers FP0-FP7. The real device holds 80-bit extended values; they are stored here as 64-bit <c>double</c> for emulation.
        /// </summary>
        public double FP0, FP1, FP2, FP3, FP4, FP5, FP6, FP7;

        // FPU Control Register (FPCR) — 32 bits
        // Bits 15-8: Exception enable (BSUN, SNAN, OPERR, OVFL, UNFL, DZ, INEX2, INEX1)
        // Bits 7-6: Rounding precision (00=extended, 01=single, 10=double)
        // Bits 5-4: Rounding mode (00=nearest, 01=zero, 10=-inf, 11=+inf)
        /// <summary>
        /// FPU Control Register (32 bits): exception-enable byte, rounding precision and rounding mode.
        /// </summary>
        public uint FPCR;

        // FPU Status Register (FPSR) — 32 bits
        // Bits 31-28: Condition code (N, Z, I, NaN)
        // Bits 23-16: Quotient byte
        // Bits 15-8: Exception status
        // Bits 7-3: Accrued exceptions
        /// <summary>
        /// FPU Status Register (32 bits): condition codes, quotient byte, exception status and accrued exceptions.
        /// </summary>
        public uint FPSR;

        // FPU Instruction Address Register (FPIAR) — 32 bits
        /// <summary>
        /// FPU Instruction Address Register (32 bits) — address of the last non-conditional FPU instruction.
        /// </summary>
        public uint FPIAR;

        // Whether FPU is present/enabled
        /// <summary>
        /// Non-zero when the FPU is present and enabled.
        /// </summary>
        public int FpuEnabled;

        // FPU type: 0=none, 1=68881, 2=68882, 3=68040 integrated
        /// <summary>
        /// FPU type: 0=none, 1=68881, 2=68882, 3=68040 integrated.
        /// </summary>
        public int FpuType;

        /// <summary>
        /// 0 after a reset and after FRESTORE of a null frame, 1 as soon as the chip has done any work.
        /// </summary>
        /// <remarks>
        /// With 0 there is nothing to save and FSAVE writes a null frame of 4 bytes. An operating system looks for the
        /// chip in this way, and skips the registers of a program that never used it (MC68881/MC68882 User's Manual, section
        /// 6.4.2.1: https://www.nxp.com/docs/en/reference-manual/MC68881UM.pdf).
        /// </remarks>
        public int HasState;

        /// <summary>
        /// Non-zero when the last instruction was one the 68040 handed to the system: FSAVE then writes the frame
        /// of 26 words with the fields below (M68040 User's Manual, figure 9-10 (d) and table 9-16).
        /// </summary>
        public int HandedOver;

        /// <summary>
        /// The command word of that instruction (CMDREG1B).
        /// </summary>
        public ushort HandedCommand;

        /// <summary>
        /// Its source operand in extended precision (ETEMP): sign and exponent, then the two halves of the mantissa.
        /// </summary>
        public ushort SourceSignExponent;

        /// <summary>
        /// Bits 63 to 32 of the mantissa of the source operand.
        /// </summary>
        public uint SourceHigh;

        /// <summary>
        /// Bits 31 to 0 of the mantissa of the source operand.
        /// </summary>
        public uint SourceLow;

        /// <summary>
        /// Its destination operand in extended precision (FPTEMP): sign and exponent.
        /// </summary>
        public ushort DestinationSignExponent;

        /// <summary>
        /// Bits 63 to 32 of the mantissa of the destination operand.
        /// </summary>
        public uint DestinationHigh;

        /// <summary>
        /// Bits 31 to 0 of the mantissa of the destination operand.
        /// </summary>
        public uint DestinationLow;

        // FSAVE frame parameters (set by MC68881.AttachTo)
        /// <summary>
        /// FSAVE frame version byte (<c>0x1F</c>=68881, <c>0x40</c>=68882, <c>0x41</c>=68040).
        /// </summary>
        public byte FsaveVersionByte;  // 0x1F=68881, 0x40=68882, 0x41=68040

        /// <summary>
        /// FSAVE idle-frame size byte (<c>0x18</c>=68881, <c>0x38</c>=68882, <c>0x00</c>=68040).
        /// </summary>
        public byte FsaveIdleFrameSize; // 0x18=68881, 0x38=68882, 0x00=68040

        // ===== FPSR condition code bits =====
        /// <summary>
        /// FPSR condition code: result is negative.
        /// </summary>
        public const uint FPCC_N = 0x08000000; // Negative

        /// <summary>
        /// FPSR condition code: result is zero.
        /// </summary>
        public const uint FPCC_Z = 0x04000000; // Zero

        /// <summary>
        /// FPSR condition code: result is infinity.
        /// </summary>
        public const uint FPCC_I = 0x02000000; // Infinity

        /// <summary>
        /// FPSR condition code: result is Not a Number (NaN).
        /// </summary>
        public const uint FPCC_NAN = 0x01000000; // Not a Number

        // ===== FPCR rounding mode =====
        /// <summary>
        /// FPCR rounding mode: round to nearest.
        /// </summary>
        public const int FPCR_RND_NEAREST = 0;

        /// <summary>
        /// FPCR rounding mode: round toward zero.
        /// </summary>
        public const int FPCR_RND_ZERO = 1;

        /// <summary>
        /// FPCR rounding mode: round toward minus infinity.
        /// </summary>
        public const int FPCR_RND_MINF = 2;

        /// <summary>
        /// FPCR rounding mode: round toward plus infinity.
        /// </summary>
        public const int FPCR_RND_PINF = 3;

        // ===== FPSR exception status bits (bits 15:8) =====
        /// <summary>
        /// FPSR exception status: Branch/Set on Unordered.
        /// </summary>
        public const uint FPSR_BSUN = 0x00008000; // Branch/Set on Unordered

        /// <summary>
        /// FPSR exception status: Signaling NaN.
        /// </summary>
        public const uint FPSR_SNAN = 0x00004000; // Signaling NaN

        /// <summary>
        /// FPSR exception status: Operand Error (e.g. 0/0, inf-inf).
        /// </summary>
        public const uint FPSR_OPERR = 0x00002000; // Operand Error (0/0, inf-inf, etc.)

        /// <summary>
        /// FPSR exception status: Overflow.
        /// </summary>
        public const uint FPSR_OVFL = 0x00001000; // Overflow

        /// <summary>
        /// FPSR exception status: Underflow.
        /// </summary>
        public const uint FPSR_UNFL = 0x00000800; // Underflow

        /// <summary>
        /// FPSR exception status: Divide by Zero.
        /// </summary>
        public const uint FPSR_DZ = 0x00000400; // Divide by Zero

        /// <summary>
        /// FPSR exception status: Inexact Result.
        /// </summary>
        public const uint FPSR_INEX2 = 0x00000200; // Inexact Result

        /// <summary>
        /// FPSR exception status: Inexact Decimal Input.
        /// </summary>
        public const uint FPSR_INEX1 = 0x00000100; // Inexact Decimal Input

        // ===== FPSR accrued exception bits (bits 7:3) =====
        /// <summary>
        /// FPSR accrued exception: Invalid Operation.
        /// </summary>
        public const uint FPSR_AIOP = 0x00000080; // Invalid Operation (accrued)

        /// <summary>
        /// FPSR accrued exception: Overflow.
        /// </summary>
        public const uint FPSR_AOVFL = 0x00000040; // Overflow (accrued)

        /// <summary>
        /// FPSR accrued exception: Underflow.
        /// </summary>
        public const uint FPSR_AUNFL = 0x00000020; // Underflow (accrued)

        /// <summary>
        /// FPSR accrued exception: Divide by Zero.
        /// </summary>
        public const uint FPSR_ADZ = 0x00000010; // Divide by Zero (accrued)

        /// <summary>
        /// FPSR accrued exception: Inexact.
        /// </summary>
        public const uint FPSR_AINEX = 0x00000008; // Inexact (accrued)

        // ===== FPCR exception enable bits (bits 15:8) — same layout as FPSR status =====
        /// <summary>
        /// FPCR exception enable: Branch/Set on Unordered.
        /// </summary>
        public const uint FPCR_BSUN = 0x00008000;

        /// <summary>
        /// FPCR exception enable: Signaling NaN.
        /// </summary>
        public const uint FPCR_SNAN = 0x00004000;

        /// <summary>
        /// FPCR exception enable: Operand Error.
        /// </summary>
        public const uint FPCR_OPERR = 0x00002000;

        /// <summary>
        /// FPCR exception enable: Overflow.
        /// </summary>
        public const uint FPCR_OVFL = 0x00001000;

        /// <summary>
        /// FPCR exception enable: Underflow.
        /// </summary>
        public const uint FPCR_UNFL = 0x00000800;

        /// <summary>
        /// FPCR exception enable: Divide by Zero.
        /// </summary>
        public const uint FPCR_DZ = 0x00000400;

        /// <summary>
        /// FPCR exception enable: Inexact Result.
        /// </summary>
        public const uint FPCR_INEX2 = 0x00000200;

        /// <summary>
        /// Set an FPSR exception status bit and update accrued bits.
        /// If the exception is enabled in FPCR, returns true (caller should raise FPU exception).
        /// </summary>
        public bool SetException(uint exceptionBit)
        {
            // Set exception status
            FPSR |= exceptionBit;

            // Update accrued bits
            if ((exceptionBit & (FPSR_BSUN | FPSR_SNAN | FPSR_OPERR)) != 0)
                FPSR |= FPSR_AIOP;
            if ((exceptionBit & FPSR_OVFL) != 0)
                FPSR |= FPSR_AOVFL;
            if ((exceptionBit & FPSR_UNFL) != 0)
                FPSR |= FPSR_AUNFL;
            if ((exceptionBit & FPSR_DZ) != 0)
                FPSR |= FPSR_ADZ;
            if ((exceptionBit & (FPSR_INEX2 | FPSR_INEX1 | FPSR_OVFL | FPSR_UNFL)) != 0)
                FPSR |= FPSR_AINEX;

            // Check if exception is enabled in FPCR
            return (FPCR & exceptionBit) != 0;
        }

        /// <summary>
        /// Read FP register by index (0-7).
        /// </summary>
        public double ReadFP(int reg)
        {
            switch (reg)
            {
                case 0: return FP0;
                case 1: return FP1;
                case 2: return FP2;
                case 3: return FP3;
                case 4: return FP4;
                case 5: return FP5;
                case 6: return FP6;
                case 7: return FP7;
                default: return 0.0;
            }
        }

        /// <summary>
        /// Write FP register by index (0-7).
        /// </summary>
        public void WriteFP(int reg, double value)
        {
            switch (reg)
            {
                case 0: FP0 = value; break;
                case 1: FP1 = value; break;
                case 2: FP2 = value; break;
                case 3: FP3 = value; break;
                case 4: FP4 = value; break;
                case 5: FP5 = value; break;
                case 6: FP6 = value; break;
                case 7: FP7 = value; break;
            }
        }

        /// <summary>
        /// Set FPSR condition codes from a double value.
        /// </summary>
        public void SetConditionCodes(double value)
        {
            FPSR &= 0x00FFFFFF; // Clear condition code byte

            if (double.IsNaN(value))
            {
                FPSR |= FPCC_NAN;
            }
            else if (double.IsInfinity(value))
            {
                FPSR |= FPCC_I;
                if (value < 0) FPSR |= FPCC_N;
            }
            else if (value == 0.0)
            {
                FPSR |= FPCC_Z;
                // Check for negative zero
                if (double.IsNegative(value)) FPSR |= FPCC_N;
            }
            else if (value < 0.0)
            {
                FPSR |= FPCC_N;
            }
        }

        // ===== 80-bit Extended Precision Conversion =====

        /// <summary>
        /// Convert 80-bit extended precision (sign + 15-bit exponent + 64-bit mantissa with explicit integer bit)
        /// to C# double (64-bit IEEE 754).
        /// </summary>
        public static double ExtendedToDouble(ushort signExp, uint mantHi, uint mantLo)
        {
            int sign = (signExp >> 15) & 1;
            int exponent = signExp & 0x7FFF;
            ulong mantissa = ((ulong)mantHi << 32) | mantLo;

            // Special cases
            if (exponent == 0 && mantissa == 0)
                return sign != 0 ? -0.0 : 0.0;

            if (exponent == 0x7FFF)
            {
                if (mantissa == 0 || mantissa == 0x8000000000000000)
                    return sign != 0 ? double.NegativeInfinity : double.PositiveInfinity;
                return double.NaN;
            }

            // Rebias exponent: extended bias=16383, double bias=1023
            int dblExp = exponent - 16383 + 1023;

            if (dblExp <= 0)
                return sign != 0 ? -0.0 : 0.0; // Underflow to zero
            if (dblExp >= 2047)
                return sign != 0 ? double.NegativeInfinity : double.PositiveInfinity; // Overflow

            // Extended has explicit integer bit (bit 63). Double has implicit integer bit.
            // Remove explicit bit and take top 52 bits of the remaining 63 mantissa bits.
            ulong dblMant = (mantissa & 0x7FFFFFFFFFFFFFFF) >> 11; // Drop explicit bit, shift to 52 bits

            // Assemble double: sign(1) + exponent(11) + mantissa(52)
            ulong dblBits = ((ulong)sign << 63) | ((ulong)dblExp << 52) | dblMant;
            return BitConverter.Int64BitsToDouble((long)dblBits);
        }

        /// <summary>
        /// Convert C# double to 80-bit extended precision.
        /// Returns signExp (16 bits), mantissaHi (32 bits), mantissaLo (32 bits).
        /// </summary>
        public static void DoubleToExtended(double value, out ushort signExp, out uint mantHi, out uint mantLo)
        {
            if (double.IsNaN(value))
            {
                signExp = 0x7FFF;
                mantHi = 0xFFFFFFFF;
                mantLo = 0xFFFFFFFF;
                return;
            }

            long bits = BitConverter.DoubleToInt64Bits(value);
            int sign = (int)((bits >> 63) & 1);
            int dblExp = (int)((bits >> 52) & 0x7FF);
            long dblMant = bits & 0x000FFFFFFFFFFFFF;

            if (dblExp == 0 && dblMant == 0)
            {
                // Zero
                signExp = (ushort)(sign << 15);
                mantHi = 0;
                mantLo = 0;
                return;
            }

            if (dblExp == 0x7FF)
            {
                // Infinity
                signExp = (ushort)((sign << 15) | 0x7FFF);
                mantHi = dblMant == 0 ? 0x80000000 : 0xFFFFFFFF;
                mantLo = dblMant == 0 ? 0x00000000 : 0xFFFFFFFF;
                return;
            }

            // Rebias exponent: double bias=1023, extended bias=16383
            int extExp = dblExp - 1023 + 16383;

            // Add implicit integer bit and shift mantissa from 52 to 64 bits
            ulong extMant = ((ulong)1 << 63) | ((ulong)dblMant << 11);

            signExp = (ushort)((sign << 15) | (extExp & 0x7FFF));
            mantHi = (uint)(extMant >> 32);
            mantLo = (uint)extMant;
        }

        /// <summary>
        /// FMOVECR ROM constants (indexed by offset 0x00-0x3F).
        /// </summary>
        public static double GetRomConstant(int offset)
        {
            switch (offset)
            {
                case 0x00: return Math.PI;
                case 0x0B: return 0.30102999566398119521;  // log10(2)
                case 0x0C: return Math.E;
                case 0x0D: return 1.44269504088896340736;  // log2(e)
                case 0x0E: return 0.43429448190325182765;  // log10(e)
                case 0x0F: return 0.0;
                case 0x30: return 0.69314718055994530942;  // ln(2)
                case 0x31: return 2.30258509299404568402;  // ln(10)
                case 0x32: return 1.0;                      // 10^0
                case 0x33: return 10.0;                     // 10^1
                case 0x34: return 100.0;                    // 10^2
                case 0x35: return 10000.0;                  // 10^4
                case 0x36: return 1.0e8;                    // 10^8
                case 0x37: return 1.0e16;                   // 10^16
                case 0x38: return 1.0e32;                   // 10^32
                case 0x39: return 1.0e64;                   // 10^64
                case 0x3A: return 1.0e128;                  // 10^128
                case 0x3B: return 1.0e256;                  // 10^256
                default: return 0.0;
            }
        }
    }
}
