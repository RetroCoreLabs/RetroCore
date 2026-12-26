//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The hexadecimal floating-point extension group (<see cref="S370Facility.HexFloatExtension"/>):
    /// the later IBM HFP instructions - square root, multiply and add/subtract, the
    /// unnormalized multiplies, extended loads, lengthening, load FP integer, the integer
    /// conversions, and the floating-point-support sign and zero loads. Source: IBM
    /// z/Architecture Principles of Operation SA22-7832-13, chapter 18 (pages 18-1 to 18-25)
    /// and, for LPDFR, LNDFR, LCDFR, CPSDR and LZER/LZDR/LZXR, chapter 9 (pages 9-27 to 9-35).
    /// The arithmetic lives in <see cref="S370HexFloat"/>; this file fetches the operands,
    /// checks the register numbers, applies the program mask and stores the result.
    /// </summary>
    /// <remarks>
    /// <para><b>Field layouts</b> (SA22-7832-13 chapter 5, and each instruction's figure):
    /// RRE has R1 in bits 24-27 and R2 in 28-31; RRD (MAER and the rest) has R1 in bits
    /// 16-19, R3 in 24-27 and R2 in 28-31; RRF-b (CPSDR) has R3 in 16-19; RRF-e (CFER) has M3
    /// in 16-19; RXE has R1 in bits 8-11; RXF (MAE and the rest) has R3 in bits 8-11 and R1 in
    /// bits 32-35.</para>
    /// <para><b>Registers - a choice this core makes.</b> "All HFP instructions are subject to
    /// the AFP-register-control bit, bit 45 of control register 0. The AFP-register-control
    /// bit must be one when an AFP register is specified as an operand location; otherwise,
    /// an AFP-register data exception, DXC 1, is recognized" (page 18-5; the same for the
    /// floating-point-support instructions, page 9-27). This CPU has only the four System/370
    /// floating-point registers 0, 2, 4 and 6 and no control-register-0 bit 45, so it behaves
    /// as with that bit zero: any other register number is a data exception with DXC 1. An
    /// extended operand must name a register pair, 0, 1, 4, 5, 8, 9, 12 or 13 (page 9-2),
    /// else a specification exception; with the AFP registers absent that leaves 0 and 4. When
    /// one field is both an AFP register and an invalid pair (3, 7, 11, 15) both exceptions
    /// exist, and "it is unpredictable which exception is reported" (page 9-8); this core
    /// reports the data exception. With the binary floating-point group installed the CPU acts
    /// as if bit 45 were one (S370Cpu.DataException.cs): the 12 AFP registers exist,
    /// <see cref="HfpRegister"/> lets every number through, and the valid pairs are 0, 1, 4, 5,
    /// 8, 9, 12 and 13.</para>
    /// <para><b>Storage operands</b> of the RXE and RXF forms need no alignment
    /// (z/Architecture has no boundary rule for them), the same choice the general
    /// extension instructions make.</para>
    /// <para><b>Order of checks.</b> Register fields first, then the M3 modifier, then the
    /// storage operand, as the System/370 HFP instructions in this core do.</para>
    /// </remarks>
    public static partial class S370Handlers
    {
        /// <summary>DXC 1: AFP register (SA22-7832-13 figure 6-3).</summary>
        private const byte DxcAfpRegister = 0x01;

        // ------------------------------------------------------------------ square root

        /// <summary>SQER (B245): short square root.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SQER(S370Cpu cpu, ulong i) => SquareRootFloat(cpu, i, S370HexFloat.ShortDigits, false);

        /// <summary>SQDR (B244): long square root.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SQDR(S370Cpu cpu, ulong i) => SquareRootFloat(cpu, i, S370HexFloat.LongDigits, false);

        /// <summary>SQE (ED34): short square root of a storage word.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SQE(S370Cpu cpu, ulong i) => SquareRootFloat(cpu, i, S370HexFloat.ShortDigits, true);

        /// <summary>SQD (ED35): long square root of a storage doubleword.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SQD(S370Cpu cpu, ulong i) => SquareRootFloat(cpu, i, S370HexFloat.LongDigits, true);

        /// <summary>SQXR (B336): extended square root, R1 and R2 register pairs.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SQXR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpPair(cpu, r1) || !HfpPair(cpu, r2)) return;
            if (!S370HexFloat.SquareRoot(GetExtended(cpu, r2), S370HexFloat.ExtendedDigits, out S370HexFloatValue v))
            {
                cpu.ProgramInterruption(S370ProgramInterruption.SquareRoot);
                return;
            }

            StoreExtended(cpu, r1, v);
        }

        // ------------------------------------------------------------------ lengthen

        /// <summary>LDER (B324): short R2 lengthened to long R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LDER(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpRegister(cpu, r1) || !HfpRegister(cpu, r2)) return;
            cpu.Registers.SetFloating(r1, cpu.Registers.GetFloating(r2) & 0xFFFFFFFF00000000ul);
        }

        /// <summary>LDE (ED24): short storage operand lengthened to long R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LDE(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            if (!HfpRegister(cpu, r1)) return;
            if (!FetchAnyShort(cpu, i, out uint w)) return;
            cpu.Registers.SetFloating(r1, (ulong)w << 32);
        }

        /// <summary>LXDR (B325): long R2 lengthened to extended R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LXDR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpPair(cpu, r1) || !HfpRegister(cpu, r2)) return;
            Lengthen(cpu, r1, cpu.Registers.GetFloating(r2));
        }

        /// <summary>LXD (ED25): long storage operand lengthened to extended R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LXD(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            if (!HfpPair(cpu, r1)) return;
            if (!FetchAnyLong(cpu, i, out ulong d)) return;
            Lengthen(cpu, r1, d);
        }

        /// <summary>LXER (B326): short R2 lengthened to extended R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LXER(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpPair(cpu, r1) || !HfpRegister(cpu, r2)) return;
            Lengthen(cpu, r1, cpu.Registers.GetFloating(r2) & 0xFFFFFFFF00000000ul);
        }

        /// <summary>LXE (ED26): short storage operand lengthened to extended R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LXE(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            if (!HfpPair(cpu, r1)) return;
            if (!FetchAnyShort(cpu, i, out uint w)) return;
            Lengthen(cpu, r1, (ulong)w << 32);
        }

        // ------------------------------------------------------------------ multiply and add / subtract

        /// <summary>MAER (B32E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MAER(S370Cpu cpu, ulong i) => MultiplyAddFloat(cpu, i, true, false, false);

        /// <summary>MSER (B32F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MSER(S370Cpu cpu, ulong i) => MultiplyAddFloat(cpu, i, true, false, true);

        /// <summary>MADR (B33E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MADR(S370Cpu cpu, ulong i) => MultiplyAddFloat(cpu, i, false, false, false);

        /// <summary>MSDR (B33F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MSDR(S370Cpu cpu, ulong i) => MultiplyAddFloat(cpu, i, false, false, true);

        /// <summary>MAE (ED2E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MAE(S370Cpu cpu, ulong i) => MultiplyAddFloat(cpu, i, true, true, false);

        /// <summary>MSE (ED2F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MSE(S370Cpu cpu, ulong i) => MultiplyAddFloat(cpu, i, true, true, true);

        /// <summary>MAD (ED3E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MAD(S370Cpu cpu, ulong i) => MultiplyAddFloat(cpu, i, false, true, false);

        /// <summary>MSD (ED3F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MSD(S370Cpu cpu, ulong i) => MultiplyAddFloat(cpu, i, false, true, true);

        // ------------------------------------------------------------------ multiply (short result)

        /// <summary>MEER (B337): short times short, short product.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MEER(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpRegister(cpu, r1) || !HfpRegister(cpu, r2)) return;
            MultiplyShort(cpu, r1, (uint)(cpu.Registers.GetFloating(r2) >> 32));
        }

        /// <summary>MEE (ED37): short times a storage word, short product.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MEE(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            if (!HfpRegister(cpu, r1)) return;
            if (!FetchAnyShort(cpu, i, out uint w)) return;
            MultiplyShort(cpu, r1, w);
        }

        // ------------------------------------------------------------------ unnormalized multiply (and add)

        /// <summary>MYR (B33B).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MYR(S370Cpu cpu, ulong i) => Unnormalized(cpu, i, false, false, UnnormalizedPart.Both);

        /// <summary>MYHR (B33D).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MYHR(S370Cpu cpu, ulong i) => Unnormalized(cpu, i, false, false, UnnormalizedPart.High);

        /// <summary>MYLR (B339).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MYLR(S370Cpu cpu, ulong i) => Unnormalized(cpu, i, false, false, UnnormalizedPart.Low);

        /// <summary>MY (ED3B).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MY(S370Cpu cpu, ulong i) => Unnormalized(cpu, i, true, false, UnnormalizedPart.Both);

        /// <summary>MYH (ED3D).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MYH(S370Cpu cpu, ulong i) => Unnormalized(cpu, i, true, false, UnnormalizedPart.High);

        /// <summary>MYL (ED39).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MYL(S370Cpu cpu, ulong i) => Unnormalized(cpu, i, true, false, UnnormalizedPart.Low);

        /// <summary>MAYR (B33A).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MAYR(S370Cpu cpu, ulong i) => Unnormalized(cpu, i, false, true, UnnormalizedPart.Both);

        /// <summary>MAYHR (B33C).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MAYHR(S370Cpu cpu, ulong i) => Unnormalized(cpu, i, false, true, UnnormalizedPart.High);

        /// <summary>MAYLR (B338).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MAYLR(S370Cpu cpu, ulong i) => Unnormalized(cpu, i, false, true, UnnormalizedPart.Low);

        /// <summary>MAY (ED3A).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MAY(S370Cpu cpu, ulong i) => Unnormalized(cpu, i, true, true, UnnormalizedPart.Both);

        /// <summary>MAYH (ED3C).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MAYH(S370Cpu cpu, ulong i) => Unnormalized(cpu, i, true, true, UnnormalizedPart.High);

        /// <summary>MAYL (ED38).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MAYL(S370Cpu cpu, ulong i) => Unnormalized(cpu, i, true, true, UnnormalizedPart.Low);

        // ------------------------------------------------------------------ extended load family, compare, round

        /// <summary>LPXR (B360).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LPXR(S370Cpu cpu, ulong i) => LoadExtendedSign(cpu, i, ExtendedLoad.Positive);

        /// <summary>LNXR (B361).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LNXR(S370Cpu cpu, ulong i) => LoadExtendedSign(cpu, i, ExtendedLoad.Negative);

        /// <summary>LTXR (B362).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LTXR(S370Cpu cpu, ulong i) => LoadExtendedSign(cpu, i, ExtendedLoad.Test);

        /// <summary>LCXR (B363).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LCXR(S370Cpu cpu, ulong i) => LoadExtendedSign(cpu, i, ExtendedLoad.Complement);

        /// <summary>LXR (B365): the register pair copied unchanged (page 9-30). CC unchanged.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LXR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpPair(cpu, r1) || !HfpPair(cpu, r2)) return;
            S370Registers r = cpu.Registers;
            ulong high = r.GetFloating(r2);
            ulong low = r.GetFloating(r2 + 2);
            r.SetFloating(r1, high);
            r.SetFloating(r1 + 2, low);
        }

        /// <summary>LEXR (B366): extended R2 rounded to short R1 (page 18-17).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LEXR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpRegister(cpu, r1) || !HfpPair(cpu, r2)) return;
            S370HexFloatStatus s = S370HexFloat.Round(GetExtended(cpu, r2), S370HexFloat.ExtendedDigits, S370HexFloat.ShortDigits, out S370HexFloatValue v);
            S370Registers r = cpu.Registers;
            r.SetFloating(r1, S370HexFloat.PackShort(v, r.GetFloating(r1)));
            if (s == S370HexFloatStatus.ExponentOverflow) cpu.ProgramInterruption(S370ProgramInterruption.ExponentOverflow);
        }

        /// <summary>CXR (B369): extended compare (page 18-10).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CXR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpPair(cpu, r1) || !HfpPair(cpu, r2)) return;
            cpu.Registers.ConditionCode = S370HexFloat.Compare(GetExtended(cpu, r1), GetExtended(cpu, r2), S370HexFloat.ExtendedDigits);
        }

        // ------------------------------------------------------------------ load FP integer

        /// <summary>FIER (B377).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void FIER(S370Cpu cpu, ulong i) => LoadInteger(cpu, i, S370HexFloat.ShortDigits);

        /// <summary>FIDR (B37F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void FIDR(S370Cpu cpu, ulong i) => LoadInteger(cpu, i, S370HexFloat.LongDigits);

        /// <summary>FIXR (B367).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void FIXR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpPair(cpu, r1) || !HfpPair(cpu, r2)) return;
            S370HexFloat.LoadInteger(GetExtended(cpu, r2), S370HexFloat.ExtendedDigits, out S370HexFloatValue v);
            StoreExtended(cpu, r1, v);
        }

        // ------------------------------------------------------------------ floating-point-support sign and zero (chapter 9)

        /// <summary>LPDFR (B370): 64 bits with the sign made zero; no arithmetic, CC unchanged.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LPDFR(S370Cpu cpu, ulong i) => SignBits(cpu, i, 0x7FFFFFFFFFFFFFFFul, 0);

        /// <summary>LNDFR (B371): 64 bits with the sign made one.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LNDFR(S370Cpu cpu, ulong i) => SignBits(cpu, i, 0xFFFFFFFFFFFFFFFFul, 0x8000000000000000ul);

        /// <summary>LCDFR (B373): 64 bits with the sign inverted.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LCDFR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpRegister(cpu, r1) || !HfpRegister(cpu, r2)) return;
            cpu.Registers.SetFloating(r1, cpu.Registers.GetFloating(r2) ^ 0x8000000000000000ul);
        }

        /// <summary>
        /// CPSDR (B372, RRF-b): R2 with its sign replaced by the sign of R3; bits 1-63 of R3 and
        /// the sign of R2 are ignored (page 9-28).
        /// </summary>
        /// <param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CPSDR(S370Cpu cpu, ulong i)
        {
            int r3 = S370Fields.RrfR3(i);
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpRegister(cpu, r1) || !HfpRegister(cpu, r2) || !HfpRegister(cpu, r3)) return;
            S370Registers r = cpu.Registers;
            r.SetFloating(r1, (r.GetFloating(r2) & 0x7FFFFFFFFFFFFFFFul) | (r.GetFloating(r3) & 0x8000000000000000ul));
        }

        /// <summary>LZER (B374): the short first operand (left 32 bits) made zero; the right half is kept.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LZER(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            if (!HfpRegister(cpu, r1)) return;
            cpu.Registers.SetFloating(r1, cpu.Registers.GetFloating(r1) & 0xFFFFFFFFul);
        }

        /// <summary>LZDR (B375): the register made zero.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LZDR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            if (!HfpRegister(cpu, r1)) return;
            cpu.Registers.SetFloating(r1, 0);
        }

        /// <summary>LZXR (B376): the register pair made zero.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LZXR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            if (!HfpPair(cpu, r1)) return;
            cpu.Registers.SetFloating(r1, 0);
            cpu.Registers.SetFloating(r1 + 2, 0);
        }

        // ------------------------------------------------------------------ integer conversions

        /// <summary>CEFR (B3B4): 32-bit integer in general register R2 to short R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CEFR(S370Cpu cpu, ulong i) => ConvertFromFixed(cpu, i, S370HexFloat.ShortDigits);

        /// <summary>CDFR (B3B5): 32-bit integer to long R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CDFR(S370Cpu cpu, ulong i) => ConvertFromFixed(cpu, i, S370HexFloat.LongDigits);

        /// <summary>CXFR (B3B6): 32-bit integer to extended R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CXFR(S370Cpu cpu, ulong i) => ConvertFromFixed(cpu, i, S370HexFloat.ExtendedDigits);

        /// <summary>CFER (B3B8): short R2 to a 32-bit integer in general register R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CFER(S370Cpu cpu, ulong i) => ConvertToFixed(cpu, i, S370HexFloat.ShortDigits);

        /// <summary>CFDR (B3B9): long R2 to a 32-bit integer.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CFDR(S370Cpu cpu, ulong i) => ConvertToFixed(cpu, i, S370HexFloat.LongDigits);

        /// <summary>CFXR (B3BA): extended R2 to a 32-bit integer.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CFXR(S370Cpu cpu, ulong i) => ConvertToFixed(cpu, i, S370HexFloat.ExtendedDigits);

        // ------------------------------------------------------------------ shared bodies

        /// <summary>SQER, SQDR, SQE, SQD. A minus operand with a nonzero fraction is the square-root exception (suppressed).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="digits">6 or 14.</param>
        /// <param name="rx">Second operand in storage (RXE).</param>
        private static void SquareRootFloat(S370Cpu cpu, ulong i, int digits, bool rx)
        {
            bool isShort = digits == S370HexFloat.ShortDigits;
            int r1 = rx ? S370Fields.R1(i) : S370Fields.RreR1(i);
            if (!HfpRegister(cpu, r1)) return;
            S370HexFloatValue a;
            if (rx)
            {
                if (!FetchAnyFloat(cpu, i, isShort, out a)) return;
            }
            else
            {
                int r2 = S370Fields.RreR2(i);
                if (!HfpRegister(cpu, r2)) return;
                ulong reg = cpu.Registers.GetFloating(r2);
                a = isShort ? S370HexFloat.UnpackShort(reg) : S370HexFloat.UnpackLong(reg);
            }

            if (!S370HexFloat.SquareRoot(a, digits, out S370HexFloatValue v))
            {
                cpu.ProgramInterruption(S370ProgramInterruption.SquareRoot);
                return;
            }

            S370Registers r = cpu.Registers;
            r.SetFloating(r1, isShort ? S370HexFloat.PackShort(v, r.GetFloating(r1)) : S370HexFloat.PackLong(v));
        }

        /// <summary>
        /// MAER, MSER, MADR, MSDR (RRD) and MAE, MSE, MAD, MSD (RXF). CC unchanged; exponent
        /// overflow and underflow as for MULTIPLY; no significance exception.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="isShort">Short operands.</param>
        /// <param name="rx">RXF form, second operand in storage.</param>
        /// <param name="subtract">MULTIPLY AND SUBTRACT.</param>
        private static void MultiplyAddFloat(S370Cpu cpu, ulong i, bool isShort, bool rx, bool subtract)
        {
            int r1 = rx ? S370Fields.Bits32To35(i) : S370Fields.RrfR3(i);
            int r3 = rx ? S370Fields.R1(i) : S370Fields.RreR1(i);
            if (!HfpRegister(cpu, r1) || !HfpRegister(cpu, r3)) return;
            S370HexFloatValue op2;
            if (rx)
            {
                if (!FetchAnyFloat(cpu, i, isShort, out op2)) return;
            }
            else
            {
                int r2 = S370Fields.RreR2(i);
                if (!HfpRegister(cpu, r2)) return;
                ulong reg = cpu.Registers.GetFloating(r2);
                op2 = isShort ? S370HexFloat.UnpackShort(reg) : S370HexFloat.UnpackLong(reg);
            }

            S370Registers r = cpu.Registers;
            ulong reg1 = r.GetFloating(r1);
            ulong reg3 = r.GetFloating(r3);
            S370HexFloatValue op1 = isShort ? S370HexFloat.UnpackShort(reg1) : S370HexFloat.UnpackLong(reg1);
            S370HexFloatValue op3 = isShort ? S370HexFloat.UnpackShort(reg3) : S370HexFloat.UnpackLong(reg3);
            int digits = isShort ? S370HexFloat.ShortDigits : S370HexFloat.LongDigits;
            S370HexFloatStatus s = S370HexFloat.MultiplyAdd(op1, op2, op3, digits, subtract, out S370HexFloatValue v);
            S370ProgramInterruption code = FloatOutcome(cpu, s, ref v);
            r.SetFloating(r1, isShort ? S370HexFloat.PackShort(v, reg1) : S370HexFloat.PackLong(v));
            if (code != 0) cpu.ProgramInterruption(code);
        }

        /// <summary>MEER and MEE: six-digit fractions, product truncated to six digits into the left half of R1.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The first-operand register (checked).</param>
        /// <param name="multiplier">The second operand word.</param>
        private static void MultiplyShort(S370Cpu cpu, int r1, uint multiplier)
        {
            S370Registers r = cpu.Registers;
            ulong reg1 = r.GetFloating(r1);
            S370HexFloatStatus s = S370HexFloat.Multiply(S370HexFloat.UnpackShort(reg1), S370HexFloat.UnpackShortWord(multiplier), S370HexFloat.ShortDigits, S370HexFloat.ShortDigits, out S370HexFloatValue v);
            S370ProgramInterruption code = FloatOutcome(cpu, s, ref v);
            r.SetFloating(r1, S370HexFloat.PackShort(v, reg1));
            if (code != 0) cpu.ProgramInterruption(code);
        }

        /// <summary>
        /// The MY and MAY families (RRD and RXF). The whole result goes to a register pair;
        /// for MY/MYR R1 must name a valid pair, for MAY/MAYR it may name either register of a
        /// pair (page 18-21), and the addend is the long register R1 itself. CC unchanged, no
        /// exception from the arithmetic.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="rx">RXF form, second operand in storage.</param>
        /// <param name="add">The MULTIPLY AND ADD UNNORMALIZED forms.</param>
        /// <param name="part">Which part of the result is kept.</param>
        private static void Unnormalized(S370Cpu cpu, ulong i, bool rx, bool add, UnnormalizedPart part)
        {
            int r1 = rx ? S370Fields.Bits32To35(i) : S370Fields.RrfR3(i);
            int r3 = rx ? S370Fields.R1(i) : S370Fields.RreR1(i);
            if (part == UnnormalizedPart.Both && !add)
            {
                if (!HfpPair(cpu, r1)) return;
            }
            else if (!HfpRegister(cpu, r1))
            {
                return;
            }

            if (!HfpRegister(cpu, r3)) return;
            ulong second;
            if (rx)
            {
                if (!FetchAnyLong(cpu, i, out second)) return;
            }
            else
            {
                int r2 = S370Fields.RreR2(i);
                if (!HfpRegister(cpu, r2)) return;
                second = cpu.Registers.GetFloating(r2);
            }

            S370Registers r = cpu.Registers;
            S370HexFloatValue op2 = S370HexFloat.UnpackLong(second);
            S370HexFloatValue op3 = S370HexFloat.UnpackLong(r.GetFloating(r3));
            S370HexFloatValue v = add
                ? S370HexFloat.MultiplyAddUnnormalized(S370HexFloat.UnpackLong(r.GetFloating(r1)), op2, op3)
                : S370HexFloat.MultiplyUnnormalized(op2, op3);
            S370HexFloat.PackExtendedParts(v, out ulong high, out ulong low);
            switch (part)
            {
                case UnnormalizedPart.High:
                    r.SetFloating(r1, high);
                    break;
                case UnnormalizedPart.Low:
                    r.SetFloating(r1, low);
                    break;
                default:
                    // The pair: its lower-numbered register gets the high-order part.
                    int pair = r1 & ~2;
                    r.SetFloating(pair, high);
                    r.SetFloating(pair + 2, low);
                    break;
            }
        }

        /// <summary>
        /// LPXR, LNXR, LTXR, LCXR (pages 18-13 to 18-16): the sign set as the instruction says,
        /// the fraction unchanged, the low-order sign equal to the high-order sign; a nonzero
        /// fraction keeps the high characteristic and gets a low characteristic 14 less modulo
        /// 128; a zero fraction gives a true zero (both characteristics zero) with the new sign.
        /// CC: 0 zero fraction, 1 minus, 2 plus.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="kind">What happens to the sign.</param>
        private static void LoadExtendedSign(S370Cpu cpu, ulong i, ExtendedLoad kind)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpPair(cpu, r1) || !HfpPair(cpu, r2)) return;
            S370HexFloatValue v = GetExtended(cpu, r2);
            switch (kind)
            {
                case ExtendedLoad.Complement: v.Negative = !v.Negative; break;
                case ExtendedLoad.Negative: v.Negative = true; break;
                case ExtendedLoad.Positive: v.Negative = false; break;
            }

            StoreExtendedSigned(cpu, r1, v);
            SetFloatCC(cpu, v);
        }

        /// <summary>
        /// LOAD LENGTHENED to extended (page 18-15): the fraction extended with zeros, both signs
        /// the source sign, a nonzero fraction keeps the characteristic (low 14 less modulo 128),
        /// a zero fraction gives a true zero with the source sign. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The checked register pair.</param>
        /// <param name="source">The long (or lengthened short) source bits.</param>
        private static void Lengthen(S370Cpu cpu, int r1, ulong source)
        {
            S370HexFloatValue v = S370HexFloat.UnpackLong(source);
            v.Fraction <<= 56;
            StoreExtendedSigned(cpu, r1, v);
        }

        /// <summary>FIER and FIDR (page 18-15). CC unchanged, no exception from the arithmetic.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="digits">6 or 14.</param>
        private static void LoadInteger(S370Cpu cpu, ulong i, int digits)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpRegister(cpu, r1) || !HfpRegister(cpu, r2)) return;
            S370Registers r = cpu.Registers;
            bool isShort = digits == S370HexFloat.ShortDigits;
            ulong reg = r.GetFloating(r2);
            S370HexFloat.LoadInteger(isShort ? S370HexFloat.UnpackShort(reg) : S370HexFloat.UnpackLong(reg), digits, out S370HexFloatValue v);
            r.SetFloating(r1, isShort ? S370HexFloat.PackShort(v, r.GetFloating(r1)) : S370HexFloat.PackLong(v));
        }

        /// <summary>The 64-bit sign instructions LPDFR and LNDFR: (R2 and mask) or bits.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="and">Mask applied first.</param>
        /// <param name="or">Bits set after.</param>
        private static void SignBits(S370Cpu cpu, ulong i, ulong and, ulong or)
        {
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!HfpRegister(cpu, r1) || !HfpRegister(cpu, r2)) return;
            cpu.Registers.SetFloating(r1, (cpu.Registers.GetFloating(r2) & and) | or);
        }

        /// <summary>CEFR, CDFR, CXFR: the 32-bit general register R2 (signed) converted. CC unchanged.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="digits">Result digits.</param>
        private static void ConvertFromFixed(S370Cpu cpu, ulong i, int digits)
        {
            int r1 = S370Fields.RreR1(i);
            if (digits == S370HexFloat.ExtendedDigits ? !HfpPair(cpu, r1) : !HfpRegister(cpu, r1)) return;
            S370HexFloat.ConvertFromFixed((int)cpu.Registers.GetGeneral(S370Fields.RreR2(i)), digits, out S370HexFloatValue v);
            S370Registers r = cpu.Registers;
            if (digits == S370HexFloat.ExtendedDigits) StoreExtended(cpu, r1, v);
            else if (digits == S370HexFloat.ShortDigits) r.SetFloating(r1, S370HexFloat.PackShort(v, r.GetFloating(r1)));
            else r.SetFloating(r1, S370HexFloat.PackLong(v));
        }

        /// <summary>
        /// CFER, CFDR, CFXR (RRF-e): rounded by M3 to a 32-bit integer in general register R1.
        /// A modifier other than 0, 1 or 4-7 is a specification exception.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="digits">Source digits.</param>
        private static void ConvertToFixed(S370Cpu cpu, ulong i, int digits)
        {
            int m3 = S370Fields.RrfR3(i);
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (digits == S370HexFloat.ExtendedDigits ? !HfpPair(cpu, r2) : !HfpRegister(cpu, r2)) return;
            if (m3 == 2 || m3 == 3 || m3 > 7)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            S370Registers r = cpu.Registers;
            S370HexFloatValue a;
            if (digits == S370HexFloat.ExtendedDigits) a = GetExtended(cpu, r2);
            else if (digits == S370HexFloat.ShortDigits) a = S370HexFloat.UnpackShort(r.GetFloating(r2));
            else a = S370HexFloat.UnpackLong(r.GetFloating(r2));
            int cc = S370HexFloat.ConvertToFixed(a, digits, m3, 32, out long value);
            r.SetGeneral(r1, (uint)value);
            r.ConditionCode = cc;
        }

        /// <summary>
        /// Store an extended result the load family's way: both signs from <paramref name="v"/>,
        /// and a zero fraction stored as a true zero that keeps the sign.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The register pair.</param>
        /// <param name="v">The value.</param>
        private static void StoreExtendedSigned(S370Cpu cpu, int r1, in S370HexFloatValue v)
        {
            ulong high;
            ulong low;
            if (v.Fraction == 0)
            {
                high = v.Negative ? 0x8000000000000000ul : 0;
                low = high;
            }
            else
            {
                S370HexFloat.PackExtendedParts(v, out high, out low);
            }

            cpu.Registers.SetFloating(r1, high);
            cpu.Registers.SetFloating(r1 + 2, low);
        }

        /// <summary>The extended operand in a checked register pair.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r">Register 0 or 4.</param>
        /// <returns>The value.</returns>
        private static S370HexFloatValue GetExtended(S370Cpu cpu, int r)
            => S370HexFloat.UnpackExtended(cpu.Registers.GetFloating(r), cpu.Registers.GetFloating(r + 2));

        /// <summary>A short or long RXE/RXF storage operand, any alignment.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="isShort">Fullword, else doubleword.</param>
        /// <param name="value">The operand.</param>
        /// <returns>False after an access exception.</returns>
        private static bool FetchAnyFloat(S370Cpu cpu, ulong i, bool isShort, out S370HexFloatValue value)
        {
            value = default;
            if (isShort)
            {
                if (!FetchAnyShort(cpu, i, out uint w)) return false;
                value = S370HexFloat.UnpackShortWord(w);
                return true;
            }

            if (!FetchAnyLong(cpu, i, out ulong d)) return false;
            value = S370HexFloat.UnpackLong(d);
            return true;
        }

        /// <summary>Fetch a fullword at the RXE/RXF address, any alignment.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="value">The word.</param>
        /// <returns>False after an access exception.</returns>
        private static bool FetchAnyShort(S370Cpu cpu, ulong i, out uint value)
        {
            value = 0;
            uint a = cpu.AddressRX(i);
            if (!cpu.CheckOperand(a, 4, 1, false)) return false;
            value = cpu.Read32(a);
            return true;
        }

        /// <summary>Fetch a doubleword at the RXE/RXF address, any alignment.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="value">The doubleword.</param>
        /// <returns>False after an access exception.</returns>
        private static bool FetchAnyLong(S370Cpu cpu, ulong i, out ulong value)
        {
            value = 0;
            uint a = cpu.AddressRX(i);
            if (!cpu.CheckOperand(a, 8, 1, false)) return false;
            value = ((ulong)cpu.Read32(a) << 32) | cpu.Read32((a + 4) & S370Cpu.AddressMask24);
            return true;
        }

        /// <summary>
        /// Register 0, 2, 4 or 6; any other is an AFP register: data exception, DXC 1, unless
        /// the binary floating-point group is installed, which makes the AFP registers exist.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r">Register number.</param>
        /// <returns>True when valid.</returns>
        private static bool HfpRegister(S370Cpu cpu, int r)
        {
            if ((r & 0x9) == 0 || cpu.AfpRegistersInstalled) return true;
            cpu.DataException(DxcAfpRegister);
            return false;
        }

        /// <summary>
        /// An extended register pair: an AFP register is a data exception (DXC 1) first; then a
        /// number that is not a valid pair (2 or 6 here) is a specification exception.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r">Register number.</param>
        /// <returns>True for 0 or 4.</returns>
        private static bool HfpPair(S370Cpu cpu, int r)
        {
            if (!HfpRegister(cpu, r)) return false;
            if ((r & 0x2) == 0) return true;
            cpu.ProgramInterruption(S370ProgramInterruption.Specification);
            return false;
        }

        /// <summary>What an extended load-family instruction does to the sign.</summary>
        private enum ExtendedLoad
        {
            /// <summary>LTXR: unchanged.</summary>
            Test,

            /// <summary>LCXR: inverted.</summary>
            Complement,

            /// <summary>LNXR: made one.</summary>
            Negative,

            /// <summary>LPXR: made zero.</summary>
            Positive,
        }

        /// <summary>Which part of an unnormalized extended result an instruction keeps.</summary>
        private enum UnnormalizedPart
        {
            /// <summary>MY, MAY: the whole result into a register pair.</summary>
            Both,

            /// <summary>MYH, MAYH: the high-order part into one register.</summary>
            High,

            /// <summary>MYL, MAYL: the low-order part into one register.</summary>
            Low,
        }
    }
}
