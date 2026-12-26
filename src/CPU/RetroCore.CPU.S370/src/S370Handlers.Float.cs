//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Hexadecimal floating-point instructions (opcodes 20-3F, 60-7F). GA22-7000-4 pages 157-170.
    /// The arithmetic itself lives in <see cref="S370HexFloat"/>; this file fetches the operands,
    /// checks the register numbers, applies the program mask and stores the result.
    /// </summary>
    /// <remarks>
    /// <para><b>Registers.</b> Floating-point registers are 0, 2, 4 and 6; any other number is a
    /// specification exception. Extended operands use the pair 0+2 or 4+6, so only 0 and 4 are
    /// valid there. A short result replaces only the left 32 bits of its register (page 158).</para>
    /// <para><b>Program mask</b> (PSW bits 36-39): bit 38 (0x2) enables the exponent-underflow
    /// interruption; with it off, an underflowing result becomes a true zero. Bit 39 (0x1)
    /// enables the significance interruption; with it off, a zero sum becomes a true zero.
    /// Exponent overflow has no mask bit: it always interrupts, after the result (characteristic
    /// 128 too small) is stored.</para>
    /// <para><b>Order of checks.</b> Register numbers are checked before the storage operand.
    /// Both suppress the instruction, so the order is visible only in which code a program with
    /// both errors gets; the manual does not rank them on these pages. This is my choice.</para>
    /// </remarks>
    public static partial class S370Handlers
    {
        /// <summary>Program-mask bit 38: exponent underflow.</summary>
        private const int MaskExponentUnderflow = 0x2;

        /// <summary>Program-mask bit 39: significance.</summary>
        private const int MaskSignificance = 0x1;

        /// <summary>What a load-family instruction does to the sign.</summary>
        private enum FloatLoad
        {
            /// <summary>LER/LDR/LE/LD: unchanged, CC unchanged.</summary>
            Load,

            /// <summary>LTER/LTDR: unchanged, CC set.</summary>
            Test,

            /// <summary>LCER/LCDR: inverted, CC set.</summary>
            Complement,

            /// <summary>LNER/LNDR: made minus, CC set.</summary>
            Negative,

            /// <summary>LPER/LPDR: made plus, CC set.</summary>
            Positive,
        }

        // ------------------------------------------------------------------ load family

        /// <summary>LPDR (20).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LPDR(S370Cpu cpu, ulong i) => LoadFloat(cpu, i, false, FloatLoad.Positive);

        /// <summary>LNDR (21).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LNDR(S370Cpu cpu, ulong i) => LoadFloat(cpu, i, false, FloatLoad.Negative);

        /// <summary>LTDR (22).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LTDR(S370Cpu cpu, ulong i) => LoadFloat(cpu, i, false, FloatLoad.Test);

        /// <summary>LCDR (23).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LCDR(S370Cpu cpu, ulong i) => LoadFloat(cpu, i, false, FloatLoad.Complement);

        /// <summary>LDR (28).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LDR(S370Cpu cpu, ulong i) => LoadFloat(cpu, i, false, FloatLoad.Load);

        /// <summary>LPER (30).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LPER(S370Cpu cpu, ulong i) => LoadFloat(cpu, i, true, FloatLoad.Positive);

        /// <summary>LNER (31).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LNER(S370Cpu cpu, ulong i) => LoadFloat(cpu, i, true, FloatLoad.Negative);

        /// <summary>LTER (32).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LTER(S370Cpu cpu, ulong i) => LoadFloat(cpu, i, true, FloatLoad.Test);

        /// <summary>LCER (33).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LCER(S370Cpu cpu, ulong i) => LoadFloat(cpu, i, true, FloatLoad.Complement);

        /// <summary>LER (38).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LER(S370Cpu cpu, ulong i) => LoadFloat(cpu, i, true, FloatLoad.Load);

        /// <summary>LD (68): eight bytes replace R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LD(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            if (!FloatRegister(cpu, r1)) return;
            if (!FetchLong(cpu, i, out ulong v)) return;
            cpu.Registers.SetFloating(r1, v);
        }

        /// <summary>LE (78): four bytes replace the left half of R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LE(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            if (!FloatRegister(cpu, r1)) return;
            if (!FetchShort(cpu, i, out uint v)) return;
            S370Registers r = cpu.Registers;
            r.SetFloating(r1, ((ulong)v << 32) | (r.GetFloating(r1) & 0xFFFFFFFFul));
        }

        /// <summary>STD (60).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void STD(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            if (!FloatRegister(cpu, r1)) return;
            uint a = cpu.AddressRX(i);
            if (!cpu.CheckOperand(a, 8, 8, true)) return;
            ulong v = cpu.Registers.GetFloating(r1);
            cpu.Write32(a, (uint)(v >> 32));
            cpu.Write32((a + 4) & S370Cpu.AddressMask24, (uint)v);
        }

        /// <summary>STE (70).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void STE(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            if (!FloatRegister(cpu, r1)) return;
            uint a = cpu.AddressRX(i);
            if (!cpu.CheckOperand(a, 4, 4, true)) return;
            cpu.Write32(a, (uint)(cpu.Registers.GetFloating(r1) >> 32));
        }

        // ------------------------------------------------------------------ add, subtract

        /// <summary>ADR (2A).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void ADR(S370Cpu cpu, ulong i) => AddFloat(cpu, i, false, false, false, true);

        /// <summary>SDR (2B).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SDR(S370Cpu cpu, ulong i) => AddFloat(cpu, i, false, false, true, true);

        /// <summary>AWR (2E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void AWR(S370Cpu cpu, ulong i) => AddFloat(cpu, i, false, false, false, false);

        /// <summary>SWR (2F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SWR(S370Cpu cpu, ulong i) => AddFloat(cpu, i, false, false, true, false);

        /// <summary>AER (3A).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void AER(S370Cpu cpu, ulong i) => AddFloat(cpu, i, true, false, false, true);

        /// <summary>SER (3B).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SER(S370Cpu cpu, ulong i) => AddFloat(cpu, i, true, false, true, true);

        /// <summary>AUR (3E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void AUR(S370Cpu cpu, ulong i) => AddFloat(cpu, i, true, false, false, false);

        /// <summary>SUR (3F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SUR(S370Cpu cpu, ulong i) => AddFloat(cpu, i, true, false, true, false);

        /// <summary>AD (6A).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void AD(S370Cpu cpu, ulong i) => AddFloat(cpu, i, false, true, false, true);

        /// <summary>SD (6B).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SD(S370Cpu cpu, ulong i) => AddFloat(cpu, i, false, true, true, true);

        /// <summary>AW (6E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void AW(S370Cpu cpu, ulong i) => AddFloat(cpu, i, false, true, false, false);

        /// <summary>SW (6F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SW(S370Cpu cpu, ulong i) => AddFloat(cpu, i, false, true, true, false);

        /// <summary>AE (7A).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void AE(S370Cpu cpu, ulong i) => AddFloat(cpu, i, true, true, false, true);

        /// <summary>SE (7B).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SE(S370Cpu cpu, ulong i) => AddFloat(cpu, i, true, true, true, true);

        /// <summary>AU (7E).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void AU(S370Cpu cpu, ulong i) => AddFloat(cpu, i, true, true, false, false);

        /// <summary>SU (7F).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SU(S370Cpu cpu, ulong i) => AddFloat(cpu, i, true, true, true, false);

        /// <summary>AXR (36): extended add, R1 and R2 0 or 4.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void AXR(S370Cpu cpu, ulong i) => AddExtended(cpu, i, false);

        /// <summary>SXR (37).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void SXR(S370Cpu cpu, ulong i) => AddExtended(cpu, i, true);

        // ------------------------------------------------------------------ compare

        /// <summary>CDR (29).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CDR(S370Cpu cpu, ulong i) => CompareFloat(cpu, i, false, false);

        /// <summary>CER (39).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CER(S370Cpu cpu, ulong i) => CompareFloat(cpu, i, true, false);

        /// <summary>CD (69).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CD(S370Cpu cpu, ulong i) => CompareFloat(cpu, i, false, true);

        /// <summary>CE (79).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void CE(S370Cpu cpu, ulong i) => CompareFloat(cpu, i, true, true);

        // ------------------------------------------------------------------ halve, round

        /// <summary>HDR (24).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void HDR(S370Cpu cpu, ulong i) => HalveFloat(cpu, i, false);

        /// <summary>HER (34).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void HER(S370Cpu cpu, ulong i) => HalveFloat(cpu, i, true);

        /// <summary>LRDR (25): extended R2 (0 or 4) rounded to long R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LRDR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            int r2 = S370Fields.R2(i);
            if (!FloatRegister(cpu, r1) || !ExtendedRegister(cpu, r2)) return;
            S370Registers r = cpu.Registers;
            S370HexFloatValue a = S370HexFloat.UnpackExtended(r.GetFloating(r2), r.GetFloating(r2 + 2));
            S370HexFloatStatus s = S370HexFloat.Round(a, S370HexFloat.ExtendedDigits, S370HexFloat.LongDigits, out S370HexFloatValue v);
            r.SetFloating(r1, S370HexFloat.PackLong(v));
            if (s == S370HexFloatStatus.ExponentOverflow) cpu.ProgramInterruption(S370ProgramInterruption.ExponentOverflow);
        }

        /// <summary>LRER (35): long R2 rounded to short R1.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void LRER(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            int r2 = S370Fields.R2(i);
            if (!FloatRegister(cpu, r1) || !FloatRegister(cpu, r2)) return;
            S370Registers r = cpu.Registers;
            S370HexFloatValue a = S370HexFloat.UnpackLong(r.GetFloating(r2));
            S370HexFloatStatus s = S370HexFloat.Round(a, S370HexFloat.LongDigits, S370HexFloat.ShortDigits, out S370HexFloatValue v);
            r.SetFloating(r1, S370HexFloat.PackShort(v, r.GetFloating(r1)));
            if (s == S370HexFloatStatus.ExponentOverflow) cpu.ProgramInterruption(S370ProgramInterruption.ExponentOverflow);
        }

        // ------------------------------------------------------------------ multiply

        /// <summary>MXR (26): extended times extended, R1 and R2 0 or 4.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MXR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            int r2 = S370Fields.R2(i);
            if (!ExtendedRegister(cpu, r1) || !ExtendedRegister(cpu, r2)) return;
            S370Registers r = cpu.Registers;
            S370HexFloatValue a = S370HexFloat.UnpackExtended(r.GetFloating(r1), r.GetFloating(r1 + 2));
            S370HexFloatValue b = S370HexFloat.UnpackExtended(r.GetFloating(r2), r.GetFloating(r2 + 2));
            S370HexFloatStatus s = S370HexFloat.Multiply(a, b, S370HexFloat.ExtendedDigits, S370HexFloat.ExtendedDigits, out S370HexFloatValue v);
            S370ProgramInterruption code = FloatOutcome(cpu, s, ref v);
            StoreExtended(cpu, r1, v);
            if (code != 0) cpu.ProgramInterruption(code);
        }

        /// <summary>MXDR (27): long R1 times long R2, extended product in R1 (0 or 4).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MXDR(S370Cpu cpu, ulong i)
        {
            int r2 = S370Fields.R2(i);
            if (!FloatRegister(cpu, r2)) return;
            MultiplyToExtended(cpu, i, cpu.Registers.GetFloating(r2), false);
        }

        /// <summary>MXD (67): long R1 times a storage doubleword, extended product.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MXD(S370Cpu cpu, ulong i) => MultiplyToExtended(cpu, i, 0, true);

        /// <summary>MDR (2C).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MDR(S370Cpu cpu, ulong i) => MultiplyFloat(cpu, i, false, false);

        /// <summary>MER (3C): short times short, long product.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MER(S370Cpu cpu, ulong i) => MultiplyFloat(cpu, i, true, false);

        /// <summary>MD (6C).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void MD(S370Cpu cpu, ulong i) => MultiplyFloat(cpu, i, false, true);

        /// <summary>ME (7C): short times short, long product.</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void ME(S370Cpu cpu, ulong i) => MultiplyFloat(cpu, i, true, true);

        // ------------------------------------------------------------------ divide

        /// <summary>DDR (2D).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void DDR(S370Cpu cpu, ulong i) => DivideFloat(cpu, i, false, false);

        /// <summary>DER (3D).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void DER(S370Cpu cpu, ulong i) => DivideFloat(cpu, i, true, false);

        /// <summary>DD (6D).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void DD(S370Cpu cpu, ulong i) => DivideFloat(cpu, i, false, true);

        /// <summary>DE (7D).</summary><param name="cpu">The CPU.</param><param name="i">The instruction.</param>
        public static void DE(S370Cpu cpu, ulong i) => DivideFloat(cpu, i, true, true);

        // ------------------------------------------------------------------ shared bodies

        /// <summary>The load family on registers.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="isShort">True for the short forms (left halves only).</param>
        /// <param name="kind">What happens to the sign and the CC.</param>
        private static void LoadFloat(S370Cpu cpu, ulong i, bool isShort, FloatLoad kind)
        {
            int r1 = S370Fields.R1(i);
            int r2 = S370Fields.R2(i);
            if (!FloatRegister(cpu, r1) || !FloatRegister(cpu, r2)) return;
            S370Registers r = cpu.Registers;
            ulong v = r.GetFloating(r2);
            if (isShort) v &= 0xFFFFFFFF00000000ul;
            const ulong Sign = 0x8000000000000000ul;
            switch (kind)
            {
                case FloatLoad.Complement: v ^= Sign; break;
                case FloatLoad.Negative: v |= Sign; break;
                case FloatLoad.Positive: v &= ~Sign; break;
            }

            if (isShort) v |= r.GetFloating(r1) & 0xFFFFFFFFul;
            r.SetFloating(r1, v);
            if (kind == FloatLoad.Load) return;

            // CC from the result: 0 fraction zero, 1 less than zero, 2 greater than zero.
            ulong fraction = isShort ? (v >> 32) & 0x00FFFFFFul : v & 0x00FFFFFFFFFFFFFFul;
            r.ConditionCode = fraction == 0 ? 0 : (v & Sign) != 0 ? 1 : 2;
        }

        /// <summary>Short and long add and subtract, normalized or not.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="isShort">Short operands.</param>
        /// <param name="rx">Second operand in storage.</param>
        /// <param name="subtract">Invert the second operand's sign.</param>
        /// <param name="normalize">Normalized instruction.</param>
        private static void AddFloat(S370Cpu cpu, ulong i, bool isShort, bool rx, bool subtract, bool normalize)
        {
            int r1 = S370Fields.R1(i);
            if (!FloatRegister(cpu, r1)) return;
            if (!SecondFloat(cpu, i, isShort, rx, out S370HexFloatValue b)) return;
            S370Registers r = cpu.Registers;
            S370HexFloatValue a = isShort ? S370HexFloat.UnpackShort(r.GetFloating(r1)) : S370HexFloat.UnpackLong(r.GetFloating(r1));
            if (subtract) b.Negative = !b.Negative;
            int digits = isShort ? S370HexFloat.ShortDigits : S370HexFloat.LongDigits;
            S370HexFloatStatus s = S370HexFloat.Add(a, b, digits, normalize, out S370HexFloatValue v);
            S370ProgramInterruption code = FloatOutcome(cpu, s, ref v);
            r.SetFloating(r1, isShort ? S370HexFloat.PackShort(v, r.GetFloating(r1)) : S370HexFloat.PackLong(v));
            SetFloatCC(cpu, v);
            if (code != 0) cpu.ProgramInterruption(code);
        }

        /// <summary>AXR and SXR.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="subtract">True for SXR.</param>
        private static void AddExtended(S370Cpu cpu, ulong i, bool subtract)
        {
            int r1 = S370Fields.R1(i);
            int r2 = S370Fields.R2(i);
            if (!ExtendedRegister(cpu, r1) || !ExtendedRegister(cpu, r2)) return;
            S370Registers r = cpu.Registers;
            S370HexFloatValue a = S370HexFloat.UnpackExtended(r.GetFloating(r1), r.GetFloating(r1 + 2));
            S370HexFloatValue b = S370HexFloat.UnpackExtended(r.GetFloating(r2), r.GetFloating(r2 + 2));
            if (subtract) b.Negative = !b.Negative;
            S370HexFloatStatus s = S370HexFloat.Add(a, b, S370HexFloat.ExtendedDigits, true, out S370HexFloatValue v);
            S370ProgramInterruption code = FloatOutcome(cpu, s, ref v);
            StoreExtended(cpu, r1, v);
            SetFloatCC(cpu, v);
            if (code != 0) cpu.ProgramInterruption(code);
        }

        /// <summary>Short and long compare.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="isShort">Short operands.</param>
        /// <param name="rx">Second operand in storage.</param>
        private static void CompareFloat(S370Cpu cpu, ulong i, bool isShort, bool rx)
        {
            int r1 = S370Fields.R1(i);
            if (!FloatRegister(cpu, r1)) return;
            if (!SecondFloat(cpu, i, isShort, rx, out S370HexFloatValue b)) return;
            S370Registers r = cpu.Registers;
            S370HexFloatValue a = isShort ? S370HexFloat.UnpackShort(r.GetFloating(r1)) : S370HexFloat.UnpackLong(r.GetFloating(r1));
            r.ConditionCode = S370HexFloat.Compare(a, b, isShort ? S370HexFloat.ShortDigits : S370HexFloat.LongDigits);
        }

        /// <summary>HER and HDR: R2 halved into R1. CC unchanged.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="isShort">Short operands.</param>
        private static void HalveFloat(S370Cpu cpu, ulong i, bool isShort)
        {
            int r1 = S370Fields.R1(i);
            int r2 = S370Fields.R2(i);
            if (!FloatRegister(cpu, r1) || !FloatRegister(cpu, r2)) return;
            S370Registers r = cpu.Registers;
            S370HexFloatValue a = isShort ? S370HexFloat.UnpackShort(r.GetFloating(r2)) : S370HexFloat.UnpackLong(r.GetFloating(r2));
            S370HexFloatStatus s = S370HexFloat.Halve(a, isShort ? S370HexFloat.ShortDigits : S370HexFloat.LongDigits, out S370HexFloatValue v);
            S370ProgramInterruption code = FloatOutcome(cpu, s, ref v);
            r.SetFloating(r1, isShort ? S370HexFloat.PackShort(v, r.GetFloating(r1)) : S370HexFloat.PackLong(v));
            if (code != 0) cpu.ProgramInterruption(code);
        }

        /// <summary>MER, ME (long product), MDR, MD. CC unchanged.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="isShort">Short operands.</param>
        /// <param name="rx">Second operand in storage.</param>
        private static void MultiplyFloat(S370Cpu cpu, ulong i, bool isShort, bool rx)
        {
            int r1 = S370Fields.R1(i);
            if (!FloatRegister(cpu, r1)) return;
            if (!SecondFloat(cpu, i, isShort, rx, out S370HexFloatValue b)) return;
            S370Registers r = cpu.Registers;
            S370HexFloatValue a = isShort ? S370HexFloat.UnpackShort(r.GetFloating(r1)) : S370HexFloat.UnpackLong(r.GetFloating(r1));
            int digits = isShort ? S370HexFloat.ShortDigits : S370HexFloat.LongDigits;
            S370HexFloatStatus s = S370HexFloat.Multiply(a, b, digits, S370HexFloat.LongDigits, out S370HexFloatValue v);
            S370ProgramInterruption code = FloatOutcome(cpu, s, ref v);
            r.SetFloating(r1, S370HexFloat.PackLong(v));
            if (code != 0) cpu.ProgramInterruption(code);
        }

        /// <summary>MXDR and MXD: long R1 (0 or 4) times a long operand, exact extended product.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="registerOperand">The R2 contents for MXDR.</param>
        /// <param name="rx">True for MXD.</param>
        private static void MultiplyToExtended(S370Cpu cpu, ulong i, ulong registerOperand, bool rx)
        {
            int r1 = S370Fields.R1(i);
            if (!ExtendedRegister(cpu, r1)) return;
            ulong second = registerOperand;
            if (rx && !FetchLong(cpu, i, out second)) return;
            S370Registers r = cpu.Registers;
            S370HexFloatValue a = S370HexFloat.UnpackLong(r.GetFloating(r1));
            S370HexFloatValue b = S370HexFloat.UnpackLong(second);
            S370HexFloatStatus s = S370HexFloat.Multiply(a, b, S370HexFloat.LongDigits, S370HexFloat.ExtendedDigits, out S370HexFloatValue v);
            S370ProgramInterruption code = FloatOutcome(cpu, s, ref v);
            StoreExtended(cpu, r1, v);
            if (code != 0) cpu.ProgramInterruption(code);
        }

        /// <summary>DER, DE, DDR, DD. A zero divisor fraction suppresses the instruction. CC unchanged.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="isShort">Short operands.</param>
        /// <param name="rx">Second operand in storage.</param>
        private static void DivideFloat(S370Cpu cpu, ulong i, bool isShort, bool rx)
        {
            int r1 = S370Fields.R1(i);
            if (!FloatRegister(cpu, r1)) return;
            if (!SecondFloat(cpu, i, isShort, rx, out S370HexFloatValue b)) return;
            if (b.Fraction == 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.FloatingPointDivide);
                return;
            }

            S370Registers r = cpu.Registers;
            S370HexFloatValue a = isShort ? S370HexFloat.UnpackShort(r.GetFloating(r1)) : S370HexFloat.UnpackLong(r.GetFloating(r1));
            S370HexFloatStatus s = S370HexFloat.Divide(a, b, isShort ? S370HexFloat.ShortDigits : S370HexFloat.LongDigits, out S370HexFloatValue v);
            S370ProgramInterruption code = FloatOutcome(cpu, s, ref v);
            r.SetFloating(r1, isShort ? S370HexFloat.PackShort(v, r.GetFloating(r1)) : S370HexFloat.PackLong(v));
            if (code != 0) cpu.ProgramInterruption(code);
        }

        /// <summary>
        /// Apply the program mask to a result: a masked-off underflow or significance becomes
        /// a true zero; otherwise the interruption code to raise after the store is returned.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="status">What the arithmetic found.</param>
        /// <param name="v">The result, made a true zero where the mask says so.</param>
        /// <returns>The interruption code, or 0 for none.</returns>
        private static S370ProgramInterruption FloatOutcome(S370Cpu cpu, S370HexFloatStatus status, ref S370HexFloatValue v)
        {
            int mask = cpu.Registers.ProgramMask;
            switch (status)
            {
                case S370HexFloatStatus.ExponentOverflow:
                    return S370ProgramInterruption.ExponentOverflow;
                case S370HexFloatStatus.ExponentUnderflow:
                    if ((mask & MaskExponentUnderflow) != 0) return S370ProgramInterruption.ExponentUnderflow;
                    v = S370HexFloat.TrueZero();
                    return 0;
                case S370HexFloatStatus.Significance:
                    if ((mask & MaskSignificance) != 0) return S370ProgramInterruption.Significance;
                    v = S370HexFloat.TrueZero();
                    return 0;
                default:
                    return 0;
            }
        }

        /// <summary>CC 0 fraction zero, 1 less than zero, 2 greater than zero.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="v">The stored result.</param>
        private static void SetFloatCC(S370Cpu cpu, in S370HexFloatValue v)
        {
            cpu.Registers.ConditionCode = v.Fraction == 0 ? 0 : v.Negative ? 1 : 2;
        }

        /// <summary>Store an extended result in R and R+2.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">Register 0 or 4.</param>
        /// <param name="v">The result.</param>
        private static void StoreExtended(S370Cpu cpu, int r1, in S370HexFloatValue v)
        {
            S370HexFloat.PackExtended(v, out ulong high, out ulong low);
            cpu.Registers.SetFloating(r1, high);
            cpu.Registers.SetFloating(r1 + 2, low);
        }

        /// <summary>The second operand of a short or long RR or RX instruction.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="isShort">Short operand.</param>
        /// <param name="rx">In storage.</param>
        /// <param name="value">The operand.</param>
        /// <returns>False after an exception.</returns>
        private static bool SecondFloat(S370Cpu cpu, ulong i, bool isShort, bool rx, out S370HexFloatValue value)
        {
            value = default;
            if (rx)
            {
                if (isShort)
                {
                    if (!FetchShort(cpu, i, out uint w)) return false;
                    value = S370HexFloat.UnpackShortWord(w);
                    return true;
                }

                if (!FetchLong(cpu, i, out ulong d)) return false;
                value = S370HexFloat.UnpackLong(d);
                return true;
            }

            int r2 = S370Fields.R2(i);
            if (!FloatRegister(cpu, r2)) return false;
            ulong reg = cpu.Registers.GetFloating(r2);
            value = isShort ? S370HexFloat.UnpackShort(reg) : S370HexFloat.UnpackLong(reg);
            return true;
        }

        /// <summary>Fetch a short (fullword) storage operand.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The RX instruction.</param>
        /// <param name="value">The word.</param>
        /// <returns>False after an exception.</returns>
        private static bool FetchShort(S370Cpu cpu, ulong i, out uint value)
        {
            value = 0;
            uint a = cpu.AddressRX(i);
            if (!cpu.CheckOperand(a, 4, 4, false)) return false;
            value = cpu.Read32(a);
            return true;
        }

        /// <summary>Fetch a long (doubleword) storage operand.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The RX instruction.</param>
        /// <param name="value">The doubleword.</param>
        /// <returns>False after an exception.</returns>
        private static bool FetchLong(S370Cpu cpu, ulong i, out ulong value)
        {
            value = 0;
            uint a = cpu.AddressRX(i);
            if (!cpu.CheckOperand(a, 8, 8, false)) return false;
            value = ((ulong)cpu.Read32(a) << 32) | cpu.Read32((a + 4) & S370Cpu.AddressMask24);
            return true;
        }

        /// <summary>
        /// Register 0, 2, 4 or 6, else a specification exception. With the binary floating-point
        /// group installed all 16 registers exist (the CPU acts as if the AFP-register-control
        /// bit were one; SA22-7832-13 page 9-9: "All floating-point instructions (FPS, BFP, DFP,
        /// and HFP) use the same 16 floating-point registers"), so every number is valid.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r">Register number.</param>
        /// <returns>True when valid.</returns>
        private static bool FloatRegister(S370Cpu cpu, int r)
        {
            if ((r & 0x9) == 0 || cpu.AfpRegistersInstalled) return true;
            cpu.ProgramInterruption(S370ProgramInterruption.Specification);
            return false;
        }

        /// <summary>
        /// Register 0 or 4 (an extended pair), else a specification exception. With the AFP
        /// registers installed the pairs are 0, 1, 4, 5, 8, 9, 12 and 13 (page 9-9).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r">Register number.</param>
        /// <returns>True when valid.</returns>
        private static bool ExtendedRegister(S370Cpu cpu, int r)
        {
            if ((r & 0xB) == 0 || ((r & 0x2) == 0 && cpu.AfpRegistersInstalled)) return true;
            cpu.ProgramInterruption(S370ProgramInterruption.Specification);
            return false;
        }
    }
}
