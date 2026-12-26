//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Decimal instructions (AP, SP, ZAP, CP, MP, DP, SRP, ED, EDMK) and the zoned/packed
    /// conversions that are general instructions (PACK, UNPK, MVO, CVB, CVD).
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> GA22-7000-4 "Decimal Instructions", pages 147-155; PACK, UNPK and
    /// MVO pages 135-137 and 146; CVB and CVD page 127-128.</para>
    /// <para><b>Packed format</b> (page 148): two digits per byte, the rightmost byte holds a
    /// digit and the sign. Digits 0000-1001. Signs 1010, 1100, 1110, 1111 are plus and 1011,
    /// 1101 are minus; a digit code in the sign position or a sign code in a digit position is a
    /// data exception. Results are written with the preferred signs 1100 and 1101.</para>
    /// <para><b>USASCII-8 mode</b> (System/360 only, PSW bit 12 one; A22-6821-7 page 71 and
    /// "Decimal Arithmetic" page 36): the preferred USASCII-8 codes are generated instead,
    /// plus 1010, minus 1011 and zone 0101. The sign codes change for AP, SP, ZAP, MP, DP and
    /// CVD; the zone code for UNPK, ED and EDMK. PACK and the recognition of signs on input
    /// (1010, 1100, 1110, 1111 plus; 1011, 1101 minus) are the same in both modes. System/370
    /// removed the mode (GA22-7000-4 Appendix B, page 251), so there <see cref="S370Cpu.UsAscii8"/> is
    /// always false.</para>
    /// <para><b>Arithmetic on values.</b> The manual defines AP, SP, ZAP, CP, MP, DP and SRP by
    /// their results ("addition is algebraic, taking into account the signs and all digits"),
    /// not by a digit-serial procedure a program can observe, apart from overlap rules and
    /// what an interruption leaves behind. Operands are up to 31 digits; a 31-digit value is
    /// below 10^31, which is below 2^104, so <see cref="UInt128"/> holds every magnitude exactly
    /// and no digit is ever rounded or lost. Overlap is handled by reading both operands
    /// completely before the result is stored, which gives the right answer for every overlap
    /// the manual allows (coincident rightmost bytes; for ZAP also operand 1 ending to the right).
    /// Fields that overlap any other way are "recognized as data exceptions" on the real machine
    /// because the codes become invalid mid-operation; that case is NOT modelled here: such a
    /// program gets a result instead of the exception. This is recorded as an open item.</para>
    /// <para><b>Exceptions.</b> All codes are checked before anything is stored. The manual says
    /// a data exception terminates the operation (suppresses it for an invalid sign); since a
    /// program interruption stops this CPU, storage is simply left as it was.</para>
    /// </remarks>
    public static partial class S370Handlers
    {
        /// <summary>
        /// Program-mask bit for decimal overflow: PSW bit 37.
        /// </summary>
        private const int MaskDecimalOverflow = 0x4;

        /// <summary>
        /// Powers of ten 10^0 to 10^32, enough for 31-digit fields and a 32-digit SRP shift.
        /// </summary>
        private static readonly UInt128[] Pow10 = BuildPow10();

        // ---------------------------------------------------------------- add, subtract, zap

        /// <summary>AP D1(L1,B1),D2(L2,B2) (FA): decimal add. Page 149. CC 0/1/2, 3 overflow.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void AP(S370Cpu cpu, ulong i) => AddDecimal(cpu, i, false);

        /// <summary>SP (FB): as AP with the second operand's sign inverted. Page 154.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SP(S370Cpu cpu, ulong i) => AddDecimal(cpu, i, true);

        /// <summary>
        /// ZAP (F8): the second operand is placed in the first; only the second is checked.
        /// Page 155. A zero result is positive, except after overflow, when it has the second
        /// operand's sign.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ZAP(S370Cpu cpu, ulong i)
        {
            if (!DecimalOperands(cpu, i, out uint a1, out uint l1, out uint a2, out uint l2, true)) return;
            if (!ReadPacked(cpu, a2, l2, out UInt128 v, out bool neg)) return;
            StoreDecimalResult(cpu, a1, l1, v, neg);
        }

        /// <summary>
        /// CP (F9): algebraic compare; +0 equals -0. Page 149. CC 0 equal, 1 low, 2 high.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CP(S370Cpu cpu, ulong i)
        {
            if (!DecimalOperands(cpu, i, out uint a1, out uint l1, out uint a2, out uint l2, false)) return;
            if (!ReadPacked(cpu, a1, l1, out UInt128 x, out bool xn)) return;
            if (!ReadPacked(cpu, a2, l2, out UInt128 y, out bool yn)) return;
            cpu.Registers.ConditionCode = CompareSignMagnitude(x, xn, y, yn);
        }

        // ---------------------------------------------------------------- multiply, divide

        /// <summary>
        /// MP (FC): first operand times second. Page 153. L2 above 7 or not below L1 is a
        /// specification exception; the multiplicand needs at least L2+1 bytes of leading zero
        /// digits, else a data exception. The product's sign follows algebra, even for zero.
        /// CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MP(S370Cpu cpu, ulong i)
        {
            uint l1 = (uint)(S370Fields.Byte1(i) >> 4) + 1;
            uint l2 = (uint)(S370Fields.Byte1(i) & 0xF) + 1;
            if (l2 > 8 || l2 >= l1)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!DecimalOperands(cpu, i, out uint a1, out l1, out uint a2, out l2, true)) return;
            if (!ReadPacked(cpu, a1, l1, out UInt128 x, out bool xn)) return;
            if (!ReadPacked(cpu, a2, l2, out UInt128 y, out bool yn)) return;

            // "at least as many bytes of high-order zeros as the multiplier field size, in
            // bytes": the leftmost 2*L2 digit positions of the multiplicand must be zero.
            uint digits1 = (2 * l1) - 1;
            if (x >= Pow10[digits1 - (2 * l2)])
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Data);
                return;
            }

            WritePacked(cpu, a1, l1, x * y, xn != yn);
        }

        /// <summary>
        /// DP (FD): quotient leftmost (L1-L2 bytes), remainder rightmost (L2 bytes). Page 149-150.
        /// L2 above 7 or not below L1 is a specification exception. A quotient too large for its
        /// field (a zero divisor included) is a decimal-divide exception and nothing changes.
        /// The quotient's sign follows algebra and the remainder takes the dividend's sign, even
        /// when either is zero. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void DP(S370Cpu cpu, ulong i)
        {
            uint l1 = (uint)(S370Fields.Byte1(i) >> 4) + 1;
            uint l2 = (uint)(S370Fields.Byte1(i) & 0xF) + 1;
            if (l2 > 8 || l2 >= l1)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!DecimalOperands(cpu, i, out uint a1, out l1, out uint a2, out l2, true)) return;
            if (!ReadPacked(cpu, a1, l1, out UInt128 x, out bool xn)) return;
            if (!ReadPacked(cpu, a2, l2, out UInt128 y, out bool yn)) return;
            uint qBytes = l1 - l2;
            if (y == 0 || x / y >= Pow10[(2 * qBytes) - 1])
            {
                cpu.ProgramInterruption(S370ProgramInterruption.DecimalDivide);
                return;
            }

            WritePacked(cpu, a1, qBytes, x / y, xn != yn);
            WritePacked(cpu, (a1 + qBytes) & S370Cpu.AddressMask24, l2, x % y, xn);
        }

        // ---------------------------------------------------------------- shift and round

        /// <summary>
        /// SRP D1(L1,B1),D2(B2),I3 (F0, System/370): shift the digits by the six-bit signed value
        /// of the second-operand address; on a right shift, add I3 to the leftmost digit shifted
        /// out first. Page 153-154. Left shift losing a significant digit is an overflow. A zero
        /// result without overflow is positive. CC 0/1/2, 3 overflow.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SRP(S370Cpu cpu, ulong i)
        {
            uint l1 = (uint)(S370Fields.Byte1(i) >> 4) + 1;
            uint a1 = cpu.AddressBD1(i);
            int shift = (int)(cpu.AddressBD2(i) & 0x3F);
            if (shift >= 32) shift -= 64;
            int round = S370Fields.Byte1(i) & 0xF;
            if (!cpu.CheckOperand(a1, l1, 1, true)) return;
            if (!ReadPacked(cpu, a1, l1, out UInt128 v, out bool neg)) return;
            if (round > 9)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Data);
                return;
            }

            uint digits = (2 * l1) - 1;
            bool overflow = false;
            if (shift > 0)
            {
                // Digits that would move past the field are the high (shift) digits; any nonzero
                // one is an overflow. Computed without forming v * 10^shift, which for a 31-digit
                // field and a large shift would not fit in 128 bits.
                if (shift >= digits)
                {
                    overflow = v != 0;
                    v = 0;
                }
                else
                {
                    UInt128 keep = Pow10[digits - shift];
                    overflow = v >= keep;
                    v = (v % keep) * Pow10[shift];
                }
            }
            else if (shift < 0)
            {
                // Add the rounding factor to the leftmost digit shifted out, then shift right.
                int n = -shift;
                v = ((v / Pow10[n - 1]) + (UInt128)round) / 10;
            }

            WritePacked(cpu, a1, l1, v, overflow ? neg : (v != 0 && neg));
            if (overflow) DecimalOverflow(cpu);
            else SetDecimalCC(cpu, v, neg);
        }

        // ---------------------------------------------------------------- edit

        /// <summary>ED D1(L,B1),D2(B2) (DE): edit packed source under the pattern. Pages 150-152.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ED(S370Cpu cpu, ulong i) => Edit(cpu, i, false);

        /// <summary>
        /// EDMK (DF): as ED, and the address of each first significant result digit goes into
        /// bits 8-31 of register 1. Page 153.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void EDMK(S370Cpu cpu, ulong i) => Edit(cpu, i, true);

        // ---------------------------------------------------------------- pack, unpack, move with offset

        /// <summary>
        /// PACK (F2): zoned to packed, right to left, codes not checked. Page 137-138. The
        /// rightmost byte has its halves swapped; every other result byte takes the numerics of
        /// two source bytes; missing source digits are zeros.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void PACK(S370Cpu cpu, ulong i)
        {
            if (!DecimalOperands(cpu, i, out uint a1, out uint l1, out uint a2, out uint l2, true)) return;
            uint e1 = a1 + l1 - 1;
            int src = (int)l2 - 1;
            byte last = cpu.Read8((a2 + (uint)src) & S370Cpu.AddressMask24);
            cpu.Write8(e1 & S370Cpu.AddressMask24, (byte)((last << 4) | (last >> 4)));
            src--;
            for (uint k = 1; k < l1; k++)
            {
                int lo = src >= 0 ? cpu.Read8((a2 + (uint)src) & S370Cpu.AddressMask24) & 0xF : 0;
                src--;
                int hi = src >= 0 ? cpu.Read8((a2 + (uint)src) & S370Cpu.AddressMask24) & 0xF : 0;
                src--;
                cpu.Write8((e1 - k) & S370Cpu.AddressMask24, (byte)((hi << 4) | lo));
            }
        }

        /// <summary>
        /// UNPK (F3): packed to zoned, right to left, codes not checked, zone 1111 everywhere but
        /// the rightmost byte, which gets the sign. Page 146. In USASCII-8 mode the zone is 0101.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void UNPK(S370Cpu cpu, ulong i)
        {
            if (!DecimalOperands(cpu, i, out uint a1, out uint l1, out uint a2, out uint l2, true)) return;
            uint e1 = a1 + l1 - 1;
            int src = (int)l2 - 1;

            // Zone 1111 (EBCDIC) or 0101 (USASCII-8 mode, A22-6821-7 page 39).
            int zone = cpu.UsAscii8 ? 0x50 : 0xF0;
            byte last = cpu.Read8((a2 + (uint)src) & S370Cpu.AddressMask24);
            cpu.Write8(e1 & S370Cpu.AddressMask24, (byte)((last << 4) | (last >> 4)));
            src--;
            uint k = 1;
            while (k < l1)
            {
                int b = src >= 0 ? cpu.Read8((a2 + (uint)src) & S370Cpu.AddressMask24) : 0;
                src--;
                cpu.Write8((e1 - k) & S370Cpu.AddressMask24, (byte)(zone | (b & 0xF)));
                k++;
                if (k >= l1) break;
                cpu.Write8((e1 - k) & S370Cpu.AddressMask24, (byte)(zone | (b >> 4)));
                k++;
            }
        }

        /// <summary>
        /// MVO (F1): the second operand is placed left of the low four bits of the first,
        /// offset by one digit; right to left; high-order zeros supplied; codes not checked.
        /// Page 135.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MVO(S370Cpu cpu, ulong i)
        {
            if (!DecimalOperands(cpu, i, out uint a1, out uint l1, out uint a2, out uint l2, true)) return;
            uint e1 = a1 + l1 - 1;
            int src = (int)l2 - 1;
            byte b = cpu.Read8((a2 + (uint)src) & S370Cpu.AddressMask24);
            src--;
            uint p = e1 & S370Cpu.AddressMask24;
            cpu.Write8(p, (byte)(((b & 0xF) << 4) | (cpu.Read8(p) & 0xF)));
            int carry = b >> 4;
            for (uint k = 1; k < l1; k++)
            {
                int nb = src >= 0 ? cpu.Read8((a2 + (uint)src) & S370Cpu.AddressMask24) : 0;
                src--;
                cpu.Write8((e1 - k) & S370Cpu.AddressMask24, (byte)(((nb & 0xF) << 4) | carry));
                carry = nb >> 4;
            }
        }

        // ---------------------------------------------------------------- convert

        /// <summary>
        /// CVB R1,D2(X2,B2) (4F): eight packed bytes to binary in R1. Pages 127-128. Codes are
        /// checked (data exception). A value outside 32 bits is completed with its low 32 bits,
        /// then a fixed-point divide exception. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CVB(S370Cpu cpu, ulong i) => ConvertToBinary(cpu, i, cpu.AddressRX(i), 8);

        /// <summary>The CVB and CVBY body: eight packed bytes at <paramref name="a"/> to R1.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="a">The operand address.</param>
        /// <param name="alignment">8 for CVB, 1 for CVBY.</param>
        private static void ConvertToBinary(S370Cpu cpu, ulong i, uint a, uint alignment)
        {
            if (!cpu.CheckOperand(a, 8, alignment, false)) return;
            if (!ReadPacked(cpu, a, 8, out UInt128 v, out bool neg)) return;
            long value = neg ? -(long)(ulong)v : (long)(ulong)v;
            cpu.Registers.SetGeneral(S370Fields.R1(i), (uint)value);
            if (value < int.MinValue || value > int.MaxValue) cpu.ProgramInterruption(S370ProgramInterruption.FixedPointDivide);
        }

        /// <summary>
        /// CVD R1,D2(X2,B2) (4E): R1 to eight packed bytes, sign 1100 or 1101. Page 128.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CVD(S370Cpu cpu, ulong i) => ConvertToDecimal(cpu, i, cpu.AddressRX(i), 8);

        /// <summary>The CVD and CVDY body: R1 to eight packed bytes at <paramref name="a"/>.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="a">The operand address.</param>
        /// <param name="alignment">8 for CVD, 1 for CVDY.</param>
        private static void ConvertToDecimal(S370Cpu cpu, ulong i, uint a, uint alignment)
        {
            if (!cpu.CheckOperand(a, 8, alignment, true)) return;
            int v = (int)cpu.Registers.GetGeneral(S370Fields.R1(i));
            ulong mag = v < 0 ? (ulong)(-(long)v) : (ulong)v;
            WritePacked(cpu, a, 8, mag, v < 0);
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>
        /// Lengths and addresses of an SS instruction with two length fields, and the access
        /// checks: operand 2 fetch, operand 1 fetch (and store when <paramref name="store1"/>).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="a1">First-operand address.</param>
        /// <param name="l1">First-operand length in bytes.</param>
        /// <param name="a2">Second-operand address.</param>
        /// <param name="l2">Second-operand length in bytes.</param>
        /// <param name="store1">True when operand 1 is stored.</param>
        /// <returns>False after an exception.</returns>
        private static bool DecimalOperands(S370Cpu cpu, ulong i, out uint a1, out uint l1, out uint a2, out uint l2, bool store1)
        {
            l1 = (uint)(S370Fields.Byte1(i) >> 4) + 1;
            l2 = (uint)(S370Fields.Byte1(i) & 0xF) + 1;
            a1 = cpu.AddressBD1(i);
            a2 = cpu.AddressBD2(i);
            return cpu.CheckOperand(a2, l2, 1, false) && cpu.CheckOperand(a1, l1, 1, store1);
        }

        /// <summary>
        /// Read and check a packed field.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="a">Address.</param>
        /// <param name="len">Length in bytes, 1-16.</param>
        /// <param name="value">The magnitude.</param>
        /// <param name="negative">True for a minus sign.</param>
        /// <returns>False after a data exception.</returns>
        private static bool ReadPacked(S370Cpu cpu, uint a, uint len, out UInt128 value, out bool negative)
        {
            value = 0;
            negative = false;
            for (uint n = 0; n < len; n++)
            {
                int b = cpu.Read8((a + n) & S370Cpu.AddressMask24);
                int hi = b >> 4;
                int lo = b & 0xF;
                if (hi > 9)
                {
                    cpu.ProgramInterruption(S370ProgramInterruption.Data);
                    return false;
                }

                value = (value * 10) + (uint)hi;
                if (n == len - 1)
                {
                    if (lo < 10)
                    {
                        cpu.ProgramInterruption(S370ProgramInterruption.Data);
                        return false;
                    }

                    negative = lo == 0xB || lo == 0xD;
                }
                else
                {
                    if (lo > 9)
                    {
                        cpu.ProgramInterruption(S370ProgramInterruption.Data);
                        return false;
                    }

                    value = (value * 10) + (uint)lo;
                }
            }

            return true;
        }

        /// <summary>
        /// Write a packed field: the low (2*len - 1) digits of <paramref name="value"/> and the
        /// preferred sign, 1100 plus or 1101 minus; in USASCII-8 mode 1010 plus or 1011 minus
        /// (A22-6821-7 page 36).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="a">Address.</param>
        /// <param name="len">Length in bytes.</param>
        /// <param name="value">The magnitude; higher digits are dropped.</param>
        /// <param name="negative">True to write a minus sign.</param>
        private static void WritePacked(S370Cpu cpu, uint a, uint len, UInt128 value, bool negative)
        {
            int sign = cpu.UsAscii8 ? (negative ? 0xB : 0xA) : (negative ? 0xD : 0xC);
            int low = (int)(uint)(value % 10);
            value /= 10;
            cpu.Write8((a + len - 1) & S370Cpu.AddressMask24, (byte)((low << 4) | sign));
            for (int n = (int)len - 2; n >= 0; n--)
            {
                int d0 = (int)(uint)(value % 10);
                value /= 10;
                int d1 = (int)(uint)(value % 10);
                value /= 10;
                cpu.Write8((a + (uint)n) & S370Cpu.AddressMask24, (byte)((d1 << 4) | d0));
            }
        }

        /// <summary>The shared body of AP and SP.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="subtract">True for SP.</param>
        private static void AddDecimal(S370Cpu cpu, ulong i, bool subtract)
        {
            if (!DecimalOperands(cpu, i, out uint a1, out uint l1, out uint a2, out uint l2, true)) return;
            if (!ReadPacked(cpu, a1, l1, out UInt128 x, out bool xn)) return;
            if (!ReadPacked(cpu, a2, l2, out UInt128 y, out bool yn)) return;
            if (subtract) yn = !yn;
            UInt128 mag;
            bool neg;
            if (xn == yn)
            {
                mag = x + y;
                neg = xn;
            }
            else if (x >= y)
            {
                mag = x - y;
                neg = xn;
            }
            else
            {
                mag = y - x;
                neg = yn;
            }

            StoreDecimalResult(cpu, a1, l1, mag, neg);
        }

        /// <summary>
        /// Store an AP/SP/ZAP result: overflow when it does not fit; a zero without overflow is
        /// positive, a zero after overflow keeps the correct result's sign. CC 0/1/2/3.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="a1">Result address.</param>
        /// <param name="l1">Result length in bytes.</param>
        /// <param name="mag">The correct magnitude.</param>
        /// <param name="neg">The correct sign.</param>
        private static void StoreDecimalResult(S370Cpu cpu, uint a1, uint l1, UInt128 mag, bool neg)
        {
            UInt128 limit = Pow10[(2 * l1) - 1];
            if (mag >= limit)
            {
                WritePacked(cpu, a1, l1, mag % limit, neg);
                DecimalOverflow(cpu);
                return;
            }

            WritePacked(cpu, a1, l1, mag, mag != 0 && neg);
            SetDecimalCC(cpu, mag, neg);
        }

        /// <summary>CC 0 zero, 1 negative, 2 positive.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="mag">Magnitude.</param>
        /// <param name="neg">Sign.</param>
        private static void SetDecimalCC(S370Cpu cpu, UInt128 mag, bool neg)
        {
            cpu.Registers.ConditionCode = mag == 0 ? 0 : neg ? 1 : 2;
        }

        /// <summary>CC 3, and a decimal-overflow interruption when program-mask bit 37 is one.</summary>
        /// <param name="cpu">The CPU.</param>
        private static void DecimalOverflow(S370Cpu cpu)
        {
            cpu.Registers.ConditionCode = 3;
            if ((cpu.Registers.ProgramMask & MaskDecimalOverflow) != 0) cpu.ProgramInterruption(S370ProgramInterruption.DecimalOverflow);
        }

        /// <summary>Compare two sign-and-magnitude values; zeros are equal whatever their sign.</summary>
        /// <param name="x">First magnitude.</param>
        /// <param name="xn">First sign.</param>
        /// <param name="y">Second magnitude.</param>
        /// <param name="yn">Second sign.</param>
        /// <returns>0 equal, 1 first low, 2 first high.</returns>
        private static int CompareSignMagnitude(UInt128 x, bool xn, UInt128 y, bool yn)
        {
            if (x == 0) xn = false;
            if (y == 0) yn = false;
            if (xn != yn) return xn ? 1 : 2;
            if (x == y) return 0;
            bool firstBigger = x > y;
            return firstBigger != xn ? 2 : 1;
        }

        /// <summary>
        /// EDIT and EDIT AND MARK, one pattern byte at a time, left to right, exactly as the
        /// manual's rules on pages 150-153.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="mark">True for EDMK.</param>
        /// <remarks>
        /// The source has no explicit length: it is read as the pattern asks for digits, and no
        /// exception is indicated for a part not used (GA22-7000-4 page 81, point 4).
        /// <see cref="CheckEditSource"/> checks the part that will be used before anything is stored.
        /// </remarks>
        private static void Edit(S370Cpu cpu, ulong i, bool mark)
        {
            uint len = (uint)S370Fields.Byte1(i) + 1;
            uint a1 = cpu.AddressBD1(i);
            uint src = cpu.AddressBD2(i);
            if (!cpu.CheckOperand(a1, len, 1, true)) return;
            if (!CheckEditSource(cpu, a1, len, src)) return;

            const int DigitSelector = 0x20;
            const int SignificanceStarter = 0x21;
            const int FieldSeparator = 0x22;

            byte fill = cpu.Read8(a1);
            bool significance = false;
            bool fieldZero = true;
            bool haveRight = false;
            int rightDigit = 0;
            int sourceByte = 0;
            S370Registers r = cpu.Registers;
            for (uint n = 0; n < len; n++)
            {
                uint p = (a1 + n) & S370Cpu.AddressMask24;
                int pc = cpu.Read8(p);
                byte result;
                if (pc == DigitSelector || pc == SignificanceStarter)
                {
                    int digit;
                    bool plusAfter = false;
                    if (haveRight)
                    {
                        digit = rightDigit;
                        haveRight = false;
                    }
                    else
                    {
                        if (!cpu.CheckOperand(src, 1, 1, false)) return;
                        sourceByte = cpu.Read8(src);
                        src = (src + 1) & S370Cpu.AddressMask24;
                        digit = sourceByte >> 4;
                        if (digit > 9)
                        {
                            cpu.ProgramInterruption(S370ProgramInterruption.Data);
                            return;
                        }

                        int low = sourceByte & 0xF;
                        if (low <= 9)
                        {
                            rightDigit = low;
                            haveRight = true;
                        }
                        else
                        {
                            plusAfter = low == 0xA || low == 0xC || low == 0xE || low == 0xF;
                        }
                    }

                    if (digit != 0) fieldZero = false;
                    bool significant = significance || digit != 0;
                    if (significant)
                    {
                        if (mark && !significance) r.SetGeneral(1, (r.GetGeneral(1) & 0xFF000000u) | p);
                        // The zone attached: 1111 EBCDIC, 0101 USASCII-8 (A22-6821-7 page 58).
                        result = (byte)((cpu.UsAscii8 ? 0x50 : 0xF0) | digit);
                    }
                    else
                    {
                        result = fill;
                    }

                    if (!significance && (pc == SignificanceStarter || digit != 0)) significance = true;
                    if (plusAfter) significance = false;
                }
                else if (pc == FieldSeparator)
                {
                    result = fill;
                    significance = false;
                    fieldZero = true;
                }
                else
                {
                    result = significance ? (byte)pc : fill;
                }

                cpu.Write8(p, result);
            }

            r.ConditionCode = fieldZero ? 0 : significance ? 1 : 2;
        }

        /// <summary>
        /// Checks access to the source bytes EDIT will fetch, before it stores anything: a page
        /// fault nullifies the instruction, so the pattern must still be as it was when it runs again.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="a1">The pattern.</param>
        /// <param name="len">The pattern's length.</param>
        /// <param name="src">The source.</param>
        /// <returns>False when an access exception was taken.</returns>
        private static bool CheckEditSource(S370Cpu cpu, uint a1, uint len, uint src)
        {
            bool mayCross = (src & 0x7FF) + len > 0x800;
            bool haveRight = false;
            bool first = true;
            for (uint n = 0; n < len; n++)
            {
                // 20 digit selector, 21 significance starter: the pattern bytes that take a digit.
                int pattern = cpu.Read8((a1 + n) & S370Cpu.AddressMask24);
                if (pattern != 0x20 && pattern != 0x21) continue;
                if (haveRight)
                {
                    haveRight = false;
                    continue;
                }

                if ((first || (src & 0x7FF) == 0) && !cpu.CheckOperand(src, 1, 1, false)) return false;
                first = false;
                if (!mayCross) return true;
                int source = cpu.Read8(src);
                if ((source >> 4) > 9) return true; // a data exception, taken by the edit itself
                haveRight = (source & 0xF) <= 9;
                src = (src + 1) & S370Cpu.AddressMask24;
            }

            return true;
        }

        /// <summary>Powers of ten as <see cref="UInt128"/>.</summary>
        /// <returns>10^0 to 10^32.</returns>
        private static UInt128[] BuildPow10()
        {
            UInt128[] p = new UInt128[33];
            p[0] = 1;
            for (int n = 1; n < p.Length; n++) p[n] = p[n - 1] * 10;
            return p;
        }
    }
}
