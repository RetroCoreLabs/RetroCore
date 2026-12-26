//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The instruction extension (<see cref="S370Facility.InstructionExtension"/>), second pass:
    /// the rest of the general instructions. Sorting (CFC, UPT), long moves and compares with
    /// condition code 3 (MVCLE, CLCLE, MVCLU, CLCLU), CUSE, the translate family (TRE, TROO,
    /// TROT, TRTO, TRTT, TRTE, TRTRE), SRSTU, the Unicode conversions (CU12, CU14, CU21, CU24,
    /// CU41, CU42), PKA, PKU, UNPKA, UNPKU, TP, CVBY, CVDY, CSST and LPD. COMPRESSION CALL is in
    /// <c>S370Handlers.CompressionCall.cs</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> IBM z/Architecture Principles of Operation, SA22-7832-13, chapter 7
    /// (page numbers below are from it) and chapter 8 for TEST DECIMAL. Each instruction runs
    /// as the manual defines it for the 24-bit addressing mode on bits 32-63 of the registers,
    /// the same mapping as the first pass (see <c>S370Handlers.Extension.cs</c>). Addresses
    /// written back into a register have bits 0-7 of the 32-bit register set to zero; the
    /// manual allows "set to zeros or unchanged" for most of these and demands zeros for some.</para>
    /// <para><b>Model choices</b> the manual leaves to the CPU, made here:</para>
    ///  - The CPU-determined amount before condition code 3 is <see cref="StringUnit"/> (256) bytes or characters.
    ///  - The ETF2-enhancement facility is installed: the M3 test-character-comparison bit of TROO, TROT, TRTO and TRTT is honoured and their table is on a doubleword boundary (page 7-423).
    ///  - The ETF3-enhancement facility is installed: the M3 well-formedness bit of CU12, CU14, CU21 and CU24 is honoured (pages 7-238, 7-248).
    ///  - An isolated UTF-16 low surrogate, and a UTF-32 character DC00-DFFF, is converted, not refused: the manual allows both ("on some models"), and the refusal is "not available on the IBM z13 and earlier".
    ///  - MOVE LONG UNICODE takes the "some models" rule that odd lengths are a specification exception (page 7-301).
    ///  - The compare-and-swap-and-store facility 2 is not installed: CSST function code 2 and store characteristic 4 are specification exceptions (page 7-149).
    /// <para><b>CSST function code 1</b> compares and swaps a 64-bit register (bits 0-63 of
    /// R3). A System/370 register has 32 bits; this core does what the reference implementation
    /// does in System/370 mode (Ronny's decision 2026-12-02, "check with the oracle"): every
    /// register has a hidden high half (<see cref="CpuStateS370.GPRH0"/>, zero after power-on)
    /// that no System/370 instruction sees. Function code 1 compares the doubleword with hidden
    /// half and R3 together; on a mismatch the doubleword goes back into both, so a retry loop
    /// works. LLILH, LLILL and LLILF zero the hidden half.</para>
    /// </remarks>
    public static partial class S370Handlers
    {
        // ================================================================ sorting

        /// <summary>
        /// CFC D2(B2) (B21A): COMPARE AND FORM CODEWORD, 24-bit addressing mode (pages 7-139 to
        /// 7-142): halfword units of the operands at GR1 and GR3 are compared from the index in
        /// bits 16-31 of GR2 up to the index limit (second-operand address bits 17-30, times
        /// two); bit 31 of the second-operand address is the operand-control bit. Equal: GR2 =
        /// GR3 with bit 0 one, CC 0. Unequal: GR2 = (index + 2) shifted left 16 with the
        /// codeword halfword on the right, GR1 and GR3 exchanged when the table says, CC 1 or 2.
        /// One unit of operation per halfword; an interruption may come between units.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CFC(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            uint a2 = cpu.AddressBD1(i);
            uint limit = a2 & 0x7FFEu;
            bool descending = (a2 & 1) != 0;
            uint g1 = r.GetGeneral(1);
            uint g3 = r.GetGeneral(3);
            if (((g1 | r.GetGeneral(2) | g3) & 1) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            while (true)
            {
                uint g2 = r.GetGeneral(2);
                uint index = g2 & 0xFFFF;
                if (index > limit)
                {
                    r.SetGeneral(2, g3 | 0x80000000u);
                    r.ConditionCode = 0;
                    return;
                }

                uint p1 = (g1 + index) & S370Cpu.AddressMask24;
                uint p3 = (g3 + index) & S370Cpu.AddressMask24;
                if (!cpu.CheckOperand(p1, 2, 1, false) || !cpu.CheckOperand(p3, 2, 1, false)) return;
                uint h1 = cpu.Read16(p1);
                uint h3 = cpu.Read16(p3);
                g2 += 2;
                if (h1 == h3)
                {
                    r.SetGeneral(2, g2);
                    if (cpu.InterruptionBetweenUnits()) return;
                    continue;
                }

                // Figure 7-191: the codeword half and whether GR1 and GR3 are exchanged.
                bool firstHigh = h1 > h3;
                uint temp;
                bool exchange;
                if (!descending)
                {
                    temp = ~(firstHigh ? h1 : h3) & 0xFFFF;
                    exchange = firstHigh;
                }
                else
                {
                    temp = firstHigh ? h3 : h1;
                    exchange = !firstHigh;
                }

                r.SetGeneral(2, (g2 << 16) | temp);
                if (exchange)
                {
                    r.SetGeneral(1, g3);
                    r.SetGeneral(3, g1);
                }

                r.ConditionCode = exchange ? 2 : 1;
                return;
            }
        }

        /// <summary>
        /// UPT (0102): UPDATE TREE, 24-bit addressing mode (pages 7-430 to 7-433). Eight-byte
        /// nodes at GR4 + index; each unit halves the index in GR5 (bit 29 of the 32-bit
        /// register cleared). CC 1 when the index reaches zero, CC 3 when GR0 is negative, CC 0
        /// on an equal codeword (the node into GR2 and GR3); a higher node codeword is swapped
        /// with GR0 and GR1. An interruption may come between units.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void UPT(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            if (((r.GetGeneral(4) | r.GetGeneral(5)) & 7) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            while (true)
            {
                uint t = (r.GetGeneral(5) >> 1) & ~4u;
                if (t == 0)
                {
                    r.SetGeneral(5, 0);
                    r.ConditionCode = 1;
                    return;
                }

                uint g0 = r.GetGeneral(0);
                if ((g0 & 0x80000000u) != 0)
                {
                    r.SetGeneral(5, t);
                    r.ConditionCode = 3;
                    return;
                }

                // GR5 stays unchanged when the unit is suppressed or nullified (page 7-431).
                uint node = (r.GetGeneral(4) + t) & S370Cpu.AddressMask24;
                if (!cpu.CheckOperand(node, 8, 1, false)) return;
                uint w0 = cpu.Read32(node);
                uint w1 = cpu.Read32((node + 4) & S370Cpu.AddressMask24);
                if (g0 == w0)
                {
                    r.SetGeneral(5, t);
                    r.SetGeneral(2, w0);
                    r.SetGeneral(3, w1);
                    r.ConditionCode = 0;
                    return;
                }

                if (g0 < w0)
                {
                    if (!cpu.CheckOperand(node, 8, 1, true)) return;
                    cpu.Write32(node, g0);
                    cpu.Write32((node + 4) & S370Cpu.AddressMask24, r.GetGeneral(1));
                    r.SetGeneral(0, w0);
                    r.SetGeneral(1, w1);
                }

                r.SetGeneral(5, t);
                if (cpu.InterruptionBetweenUnits()) return;
            }
        }

        // ================================================================ long move and compare with CC 3

        /// <summary>
        /// MVCLE R1,R3,D2(B2) (A8): MOVE LONG EXTENDED (pages 7-297 to 7-299): the third operand
        /// to the first, padded with the rightmost byte of the second-operand address. CC 0/1/2
        /// compare the original lengths when the first operand is full; CC 3 after this core's
        /// CPU-determined amount.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MVCLE(S370Cpu cpu, ulong i) => MoveLongUnits(cpu, S370Fields.R1(i), S370Fields.R2(i), cpu.AddressBD1(i), 1);

        /// <summary>
        /// MVCLU R1,R3,D2(B2) (EB..8E): MOVE LONG UNICODE (pages 7-300 to 7-302): MVCLE in
        /// two-byte characters with a two-byte pad (bits 16-31 of the second-operand address).
        /// Odd lengths are a specification exception (this core's choice of the "some models" rule).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MVCLU(S370Cpu cpu, ulong i) => MoveLongUnits(cpu, S370Fields.R1(i), S370Fields.R2(i), cpu.AddressLongBD(i), 2);

        /// <summary>
        /// CLCLE R1,R3,D2(B2) (A9): COMPARE LOGICAL LONG EXTENDED (pages 7-163 to 7-164): CLCL
        /// with the pad from the second-operand address and CC 3 after this core's
        /// CPU-determined amount. At CC 1 or 2 the registers designate the unequal bytes.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLCLE(S370Cpu cpu, ulong i) => CompareLongUnits(cpu, S370Fields.R1(i), S370Fields.R2(i), cpu.AddressBD1(i), 1);

        /// <summary>
        /// CLCLU R1,R3,D2(B2) (EB..8F): COMPARE LOGICAL LONG UNICODE (pages 7-164 to 7-166):
        /// CLCLE in two-byte characters with a two-byte pad; lengths must be even.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLCLU(S370Cpu cpu, ulong i) => CompareLongUnits(cpu, S370Fields.R1(i), S370Fields.R2(i), cpu.AddressLongBD(i), 2);

        /// <summary>
        /// CUSE R1,R2 (B257): COMPARE UNTIL SUBSTRING EQUAL (pages 7-169 to 7-171). Bits 24-31
        /// of GR0 are the substring length, bits 24-31 of GR1 the pad. CC 0 equal substrings
        /// found (registers at their first bytes), 1 end reached with the last bytes equal, 2
        /// end reached with them unequal, 3 after this core's CPU-determined amount with the
        /// last bytes unequal.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CUSE(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!EvenRegister(cpu, r1) || !EvenRegister(cpu, r2)) return;
            uint sub = r.GetGeneral(0) & 0xFF;
            byte pad = (byte)r.GetGeneral(1);
            uint a1 = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint l1 = r.GetGeneral(r1 + 1);
            uint a2 = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            uint l2 = r.GetGeneral(r2 + 1);

            // The addresses are written back with bits 0-7 zero even when nothing is compared (page 7-170).
            if (sub == 0)
            {
                SetPair(r, r1, a1, l1);
                SetPair(r, r2, a2, l2);
                r.ConditionCode = 0;
                return;
            }

            // Start of the current run of equal bytes, in both operands.
            uint s1 = a1, sl1 = l1, s2 = a2, sl2 = l2;
            uint equal = 0;
            int compared = 0;
            while (l1 != 0 || l2 != 0)
            {
                byte b1 = pad;
                byte b2 = pad;
                if (l1 != 0)
                {
                    if (!cpu.CheckOperand(a1, 1, 1, false)) break;
                    b1 = cpu.Read8(a1);
                }

                if (l2 != 0)
                {
                    if (!cpu.CheckOperand(a2, 1, 1, false)) break;
                    b2 = cpu.Read8(a2);
                }

                // The shorter operand's address stops at its end (page 7-170).
                if (l1 != 0)
                {
                    a1 = (a1 + 1) & S370Cpu.AddressMask24;
                    l1--;
                }

                if (l2 != 0)
                {
                    a2 = (a2 + 1) & S370Cpu.AddressMask24;
                    l2--;
                }

                compared++;
                if (b1 == b2)
                {
                    if (++equal == sub)
                    {
                        SetPair(r, r1, s1, sl1);
                        SetPair(r, r2, s2, sl2);
                        r.ConditionCode = 0;
                        return;
                    }

                    continue;
                }

                // Equal bytes followed by an unequal one count as unequal (page 7-170).
                equal = 0;
                s1 = a1;
                sl1 = l1;
                s2 = a2;
                sl2 = l2;
                if (compared >= StringUnit && (l1 != 0 || l2 != 0))
                {
                    SetPair(r, r1, a1, l1);
                    SetPair(r, r2, a2, l2);
                    r.ConditionCode = 3;
                    return;
                }
            }

            if (l1 != 0 || l2 != 0)
            {
                // An access exception: the registers show the bytes already compared.
                SetPair(r, r1, s1, sl1);
                SetPair(r, r2, s2, sl2);
                return;
            }

            if (equal != 0)
            {
                SetPair(r, r1, s1, sl1);
                SetPair(r, r2, s2, sl2);
                r.ConditionCode = 1;
                return;
            }

            SetPair(r, r1, a1, l1);
            SetPair(r, r2, a2, l2);
            r.ConditionCode = 2;
        }

        // ================================================================ translate

        /// <summary>
        /// TRE R1,R2 (B2A5): TRANSLATE EXTENDED (pages 7-420 to 7-422): bytes at R1 (length
        /// R1+1) are translated in place through the 256-byte table at R2 until a byte equal to
        /// the test byte (GR0 bits 24-31) is met. CC 0 done, 1 test byte found (R1 = its
        /// address), 3 after this core's CPU-determined amount.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TRE(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.RreR1(i);
            if (!EvenRegister(cpu, r1)) return;
            byte test = (byte)r.GetGeneral(0);
            uint table = r.GetGeneral(S370Fields.RreR2(i)) & S370Cpu.AddressMask24;
            uint a1 = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint l1 = r.GetGeneral(r1 + 1);
            int cc = 3;
            for (int n = 0; n < StringUnit; n++)
            {
                if (l1 == 0)
                {
                    cc = 0;
                    break;
                }

                if (!cpu.CheckOperand(a1, 1, 1, true))
                {
                    cc = -1;
                    break;
                }

                byte b = cpu.Read8(a1);
                if (b == test)
                {
                    cc = 1;
                    break;
                }

                uint f = (table + b) & S370Cpu.AddressMask24;
                if (!cpu.CheckOperand(f, 1, 1, false))
                {
                    cc = -1;
                    break;
                }

                cpu.Write8(a1, cpu.Read8(f));
                a1 = (a1 + 1) & S370Cpu.AddressMask24;
                l1--;
            }

            SetPair(r, r1, a1, l1);
            if (cc >= 0) r.ConditionCode = cc;
        }

        /// <summary>TRTT R1,R2,M3 (B990): TRANSLATE TWO TO TWO (pages 7-422 to 7-427).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TRTT(S370Cpu cpu, ulong i) => TranslateUnits(cpu, i, 2, 2);

        /// <summary>TRTO R1,R2,M3 (B991): TRANSLATE TWO TO ONE (pages 7-422 to 7-427).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TRTO(S370Cpu cpu, ulong i) => TranslateUnits(cpu, i, 2, 1);

        /// <summary>TROT R1,R2,M3 (B992): TRANSLATE ONE TO TWO (pages 7-422 to 7-427).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TROT(S370Cpu cpu, ulong i) => TranslateUnits(cpu, i, 1, 2);

        /// <summary>TROO R1,R2,M3 (B993): TRANSLATE ONE TO ONE (pages 7-422 to 7-427).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TROO(S370Cpu cpu, ulong i) => TranslateUnits(cpu, i, 1, 1);

        /// <summary>TRTE R1,R2,M3 (B9BF): TRANSLATE AND TEST EXTENDED, left to right (pages 7-415 to 7-419).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TRTE(S370Cpu cpu, ulong i) => TranslateAndTestExtended(cpu, i, false);

        /// <summary>TRTRE R1,R2,M3 (B9BD): TRANSLATE AND TEST REVERSE EXTENDED, right to left (pages 7-415 to 7-419).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TRTRE(S370Cpu cpu, ulong i) => TranslateAndTestExtended(cpu, i, true);

        /// <summary>
        /// SRSTU R1,R2 (B9BE): SEARCH STRING UNICODE (pages 7-378 to 7-379): search two-byte
        /// characters from R2 for GR0 bits 16-31 (bits 0-15 must be zero) up to the end at R1
        /// (one more when R1 and R2 differ in their low bit). CC 1 found (R1 = its address), 2
        /// not found (registers unchanged), 3 after this core's CPU-determined amount (R2 = next).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SRSTU(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            uint g0 = r.GetGeneral(0);
            if ((g0 & 0xFFFF0000u) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            uint e = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint a2 = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            if (e == a2)
            {
                r.ConditionCode = 2;
                return;
            }

            uint end = (e + ((e ^ a2) & 1)) & S370Cpu.AddressMask24;
            for (int n = 0; n < StringUnit; n++)
            {
                if (!cpu.CheckOperand(a2, 2, 1, false)) return;
                if (cpu.Read16(a2) == (ushort)g0)
                {
                    r.SetGeneral(r1, a2);
                    r.ConditionCode = 1;
                    return;
                }

                a2 = (a2 + 2) & S370Cpu.AddressMask24;
                if (a2 == end)
                {
                    r.ConditionCode = 2;
                    return;
                }
            }

            r.SetGeneral(r2, a2);
            r.ConditionCode = 3;
        }

        // ================================================================ Unicode conversion

        /// <summary>CU12 R1,R2,M3 (B2A7): CONVERT UTF-8 TO UTF-16 (pages 7-247 to 7-251).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CU12(S370Cpu cpu, ulong i) => ConvertUnicode(cpu, i, 8, 16, (S370Fields.RrfR3(i) & 1) != 0);

        /// <summary>CU14 R1,R2,M3 (B9B0): CONVERT UTF-8 TO UTF-32 (pages 7-252 to 7-255).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CU14(S370Cpu cpu, ulong i) => ConvertUnicode(cpu, i, 8, 32, (S370Fields.RrfR3(i) & 1) != 0);

        /// <summary>CU21 R1,R2,M3 (B2A6): CONVERT UTF-16 TO UTF-8 (pages 7-237 to 7-240).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CU21(S370Cpu cpu, ulong i) => ConvertUnicode(cpu, i, 16, 8, (S370Fields.RrfR3(i) & 1) != 0);

        /// <summary>CU24 R1,R2,M3 (B9B1): CONVERT UTF-16 TO UTF-32 (pages 7-234 to 7-236).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CU24(S370Cpu cpu, ulong i) => ConvertUnicode(cpu, i, 16, 32, (S370Fields.RrfR3(i) & 1) != 0);

        /// <summary>CU41 R1,R2 (B9B2): CONVERT UTF-32 TO UTF-8 (pages 7-244 to 7-246).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CU41(S370Cpu cpu, ulong i) => ConvertUnicode(cpu, i, 32, 8, false);

        /// <summary>CU42 R1,R2 (B9B3): CONVERT UTF-32 TO UTF-16 (pages 7-241 to 7-243).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CU42(S370Cpu cpu, ulong i) => ConvertUnicode(cpu, i, 32, 16, false);

        // ================================================================ pack and unpack

        /// <summary>
        /// PKA D1(B1),D2(L2,B2) (E9): PACK ASCII (page 7-318): the low four bits of up to 32
        /// second-operand bytes into a 16-byte packed field with sign 1100. L2 above 31 is a
        /// specification exception. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void PKA(S370Cpu cpu, ulong i) => PackCharacters(cpu, i, 1);

        /// <summary>
        /// PKU D1(B1),D2(L2,B2) (E1): PACK UNICODE (pages 7-319 to 7-320): as PKA on two-byte
        /// characters; L2 must be odd and at most 63.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void PKU(S370Cpu cpu, ulong i) => PackCharacters(cpu, i, 2);

        /// <summary>
        /// UNPKA D1(L1,B1),D2(B2) (EA): UNPACK ASCII (page 7-428): the 31 digits of a 16-byte
        /// packed field as ASCII digits (0011 zone), right-aligned. CC 0 plus sign, 1 minus,
        /// 3 invalid sign. L1 above 31 is a specification exception.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void UNPKA(S370Cpu cpu, ulong i) => UnpackCharacters(cpu, i, 1);

        /// <summary>
        /// UNPKU D1(L1,B1),D2(B2) (E2): UNPACK UNICODE (pages 7-429 to 7-430): as UNPKA with
        /// two-byte characters 0030-0039; L1 must be odd and at most 63.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void UNPKU(S370Cpu cpu, ulong i) => UnpackCharacters(cpu, i, 2);

        /// <summary>
        /// TP D1(L1,B1) (EB..C0): TEST DECIMAL (chapter 8, page 8-14): CC 0 all digits and the
        /// sign valid, 1 sign invalid, 2 a digit invalid, 3 both.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TP(S370Cpu cpu, ulong i)
        {
            uint len = (uint)S370Fields.R1(i) + 1;
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, len, 1, false)) return;
            bool digitBad = false;
            bool signBad = false;
            for (uint n = 0; n < len; n++)
            {
                int b = cpu.Read8((a + n) & S370Cpu.AddressMask24);
                if ((b >> 4) > 9) digitBad = true;
                if (n == len - 1)
                {
                    if ((b & 0xF) < 0xA) signBad = true;
                }
                else if ((b & 0xF) > 9)
                {
                    digitBad = true;
                }
            }

            cpu.Registers.ConditionCode = (digitBad ? 2 : 0) | (signBad ? 1 : 0);
        }

        /// <summary>
        /// CVBY R1,D2(X2,B2) (E3..06): CONVERT TO BINARY with a 20-bit displacement and no
        /// boundary (page 7-221); otherwise as CVB.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CVBY(S370Cpu cpu, ulong i) => ConvertToBinary(cpu, i, cpu.AddressRXY(i), 1);

        /// <summary>
        /// CVDY R1,D2(X2,B2) (E3..26): CONVERT TO DECIMAL with a 20-bit displacement and no
        /// boundary (page 7-223); otherwise as CVD.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CVDY(S370Cpu cpu, ulong i) => ConvertToDecimal(cpu, i, cpu.AddressRXY(i), 1);

        // ================================================================ CSST, LPD

        /// <summary>
        /// CSST D1(B1),D2(B2),R3 (C8x2): COMPARE AND SWAP AND STORE (pages 7-147 to 7-149).
        /// Function code (GR0 bits 24-31) 0: the word at D1(B1) (word boundary) is compared with
        /// R3; equal: the replacement value (parameter-list bytes 0-3) replaces it and the
        /// store value (bytes 16 on, 2^SC bytes, SC = GR0 bits 16-23) goes to D2(B2), CC 0;
        /// unequal: the word goes to R3, CC 1. The parameter list is at GR1 bits 8-27 with four
        /// zeros appended. Function code 1: the same on a doubleword (doubleword boundary,
        /// replacement value parameter-list bytes 0-7), compared with the hidden high half of R3
        /// (bits 0-31) and R3 (bits 32-63); unequal: bytes 0-3 into the hidden half and bytes
        /// 4-7 into R3 (the reference implementation's System/370 behaviour, see the class
        /// remarks).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CSST(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            uint g0 = r.GetGeneral(0);
            int fc = (int)(g0 & 0xFF);
            int sc = (int)((g0 >> 8) & 0xFF);
            if (fc > 2 || sc > 4 || fc == 2 || sc == 4)
            {
                // Function code 2 and store characteristic 4 need the CSST facility 2, not installed here.
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            uint a1 = cpu.AddressBD1(i);
            uint a2 = cpu.AddressBD2(i);
            uint size = 1u << sc;
            uint width = fc == 1 ? 8u : 4u;
            if (!Aligned(cpu, a1, width) || !Aligned(cpu, a2, size)) return;
            uint list = r.GetGeneral(1) & 0x00FFFFF0u;
            if (!cpu.CheckOperand(list, 32, 1, false) || !cpu.CheckOperand(a1, width, 1, true) || !cpu.CheckOperand(a2, size, 1, true)) return;
            int r3 = S370Fields.R1(i);
            if (fc == 1)
            {
                // 64-bit compare value: hidden high half of R3, then R3 (bits 32-63).
                uint high = cpu.Read32(a1);
                uint low = cpu.Read32((a1 + 4) & S370Cpu.AddressMask24);
                if (high != r.GetGeneralHigh(r3) || low != r.GetGeneral(r3))
                {
                    r.SetGeneralHigh(r3, high);
                    r.SetGeneral(r3, low);
                    r.ConditionCode = 1;
                    return;
                }

                cpu.Write32(a1, cpu.Read32(list));
                cpu.Write32((a1 + 4) & S370Cpu.AddressMask24, cpu.Read32((list + 4) & S370Cpu.AddressMask24));
            }
            else
            {
                uint first = cpu.Read32(a1);
                if (first != r.GetGeneral(r3))
                {
                    r.SetGeneral(r3, first);
                    r.ConditionCode = 1;
                    return;
                }

                cpu.Write32(a1, cpu.Read32(list));
            }

            for (uint n = 0; n < size; n++)
            {
                cpu.Write8((a2 + n) & S370Cpu.AddressMask24, cpu.Read8((list + 16 + n) & S370Cpu.AddressMask24));
            }

            r.ConditionCode = 0;
        }

        /// <summary>
        /// LPD R3,D1(B1),D2(B2) (C8x4): LOAD PAIR DISJOINT (page 7-302): the word at D1(B1) into
        /// R3 and the word at D2(B2) into R3+1; both on word boundaries, R3 even. One CPU
        /// fetches them interlocked, so the condition code is 0.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LPD(S370Cpu cpu, ulong i)
        {
            int r3 = S370Fields.R1(i);
            uint a1 = cpu.AddressBD1(i);
            uint a2 = cpu.AddressBD2(i);
            if (!EvenRegister(cpu, r3) || !Aligned(cpu, a1, 4) || !Aligned(cpu, a2, 4)) return;
            if (!cpu.CheckOperand(a1, 4, 1, false) || !cpu.CheckOperand(a2, 4, 1, false)) return;
            S370Registers r = cpu.Registers;
            r.SetGeneral(r3, cpu.Read32(a1));
            r.SetGeneral(r3 + 1, cpu.Read32(a2));
            r.ConditionCode = 0;
        }

        // ================================================================ shared bodies

        /// <summary>Write an address (bits 0-7 zero) and a length into a register pair.</summary>
        /// <param name="r">The registers.</param>
        /// <param name="even">The even register.</param>
        /// <param name="address">The address.</param>
        /// <param name="length">The length.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SetPair(S370Registers r, int even, uint address, uint length)
        {
            r.SetGeneral(even, address & S370Cpu.AddressMask24);
            r.SetGeneral(even + 1, length);
        }

        /// <summary>
        /// MVCLE (unit 1) and MVCLU (unit 2): move from the R3 pair to the R1 pair, padding.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">First-operand pair.</param>
        /// <param name="r3">Third-operand pair.</param>
        /// <param name="padAddress">The second-operand address; its rightmost 8 or 16 bits are the pad.</param>
        /// <param name="unit">Bytes per character.</param>
        private static void MoveLongUnits(S370Cpu cpu, int r1, int r3, uint padAddress, uint unit)
        {
            if (!EvenRegister(cpu, r1) || !EvenRegister(cpu, r3)) return;
            S370Registers r = cpu.Registers;
            uint a1 = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint l1 = r.GetGeneral(r1 + 1);
            uint a3 = r.GetGeneral(r3) & S370Cpu.AddressMask24;
            uint l3 = r.GetGeneral(r3 + 1);
            if (unit == 2 && ((l1 | l3) & 1) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            int cc = l1 == l3 ? 0 : l1 < l3 ? 1 : 2;
            uint pad = unit == 1 ? padAddress & 0xFF : padAddress & 0xFFFF;
            bool faulted = false;
            for (int n = 0; n < StringUnit && l1 != 0; n++)
            {
                if (!cpu.CheckOperand(a1, unit, 1, true))
                {
                    faulted = true;
                    break;
                }

                uint v = pad;
                if (l3 != 0)
                {
                    if (!cpu.CheckOperand(a3, unit, 1, false))
                    {
                        faulted = true;
                        break;
                    }

                    v = unit == 1 ? cpu.Read8(a3) : cpu.Read16(a3);
                    a3 = (a3 + unit) & S370Cpu.AddressMask24;
                    l3 -= unit;
                }

                if (unit == 1) cpu.Write8(a1, (byte)v);
                else cpu.Write16(a1, (ushort)v);
                a1 = (a1 + unit) & S370Cpu.AddressMask24;
                l1 -= unit;
            }

            SetPair(r, r1, a1, l1);
            SetPair(r, r3, a3, l3);
            if (faulted) return;
            r.ConditionCode = l1 == 0 ? cc : 3;
        }

        /// <summary>
        /// CLCLE (unit 1) and CLCLU (unit 2): compare the R1 and R3 pairs, the shorter one
        /// extended with the pad.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">First-operand pair.</param>
        /// <param name="r3">Third-operand pair.</param>
        /// <param name="padAddress">The second-operand address; its rightmost 8 or 16 bits are the pad.</param>
        /// <param name="unit">Bytes per character.</param>
        private static void CompareLongUnits(S370Cpu cpu, int r1, int r3, uint padAddress, uint unit)
        {
            if (!EvenRegister(cpu, r1) || !EvenRegister(cpu, r3)) return;
            S370Registers r = cpu.Registers;
            uint a1 = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint l1 = r.GetGeneral(r1 + 1);
            uint a3 = r.GetGeneral(r3) & S370Cpu.AddressMask24;
            uint l3 = r.GetGeneral(r3 + 1);
            if (unit == 2 && ((l1 | l3) & 1) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            uint pad = unit == 1 ? padAddress & 0xFF : padAddress & 0xFFFF;
            int cc = 3;
            for (int n = 0; n < StringUnit; n++)
            {
                if (l1 == 0 && l3 == 0)
                {
                    cc = 0;
                    break;
                }

                uint v1 = pad;
                uint v3 = pad;
                if (l1 != 0)
                {
                    if (!cpu.CheckOperand(a1, unit, 1, false))
                    {
                        cc = -1;
                        break;
                    }

                    v1 = unit == 1 ? cpu.Read8(a1) : cpu.Read16(a1);
                }

                if (l3 != 0)
                {
                    if (!cpu.CheckOperand(a3, unit, 1, false))
                    {
                        cc = -1;
                        break;
                    }

                    v3 = unit == 1 ? cpu.Read8(a3) : cpu.Read16(a3);
                }

                if (v1 != v3)
                {
                    cc = v1 < v3 ? 1 : 2;
                    break;
                }

                if (l1 != 0)
                {
                    a1 = (a1 + unit) & S370Cpu.AddressMask24;
                    l1 -= unit;
                }

                if (l3 != 0)
                {
                    a3 = (a3 + unit) & S370Cpu.AddressMask24;
                    l3 -= unit;
                }
            }

            // At the 256th unit the operands may both just have ended: that is CC 0, not 3.
            if (cc == 3 && l1 == 0 && l3 == 0) cc = 0;
            SetPair(r, r1, a1, l1);
            SetPair(r, r3, a3, l3);
            if (cc >= 0) r.ConditionCode = cc;
        }

        /// <summary>
        /// TROO, TROT, TRTO, TRTT: source characters of <paramref name="source"/> bytes select
        /// <paramref name="destination"/>-byte function characters from the table at GR1 (bits
        /// 8-28, doubleword boundary), stored at R1, until one equals the test character in GR0
        /// (unless the M3 C bit is one). The length in R1+1 is the second operand's.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="source">Second-operand character size, 1 or 2.</param>
        /// <param name="destination">First-operand and test character size, 1 or 2.</param>
        private static void TranslateUnits(S370Cpu cpu, ulong i, uint source, uint destination)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!EvenRegister(cpu, r1)) return;
            uint l = r.GetGeneral(r1 + 1);
            if (source == 2 && (l & 1) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            bool compare = (S370Fields.RrfR3(i) & 1) == 0;
            uint test = destination == 1 ? r.GetGeneral(0) & 0xFF : r.GetGeneral(0) & 0xFFFF;
            uint table = r.GetGeneral(1) & 0x00FFFFF8u;
            uint a1 = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint a2 = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            int cc = 3;
            for (int n = 0; n < StringUnit; n++)
            {
                if (l == 0)
                {
                    cc = 0;
                    break;
                }

                if (!cpu.CheckOperand(a2, source, 1, false))
                {
                    cc = -1;
                    break;
                }

                uint arg = source == 1 ? cpu.Read8(a2) : cpu.Read16(a2);
                uint fa = (table + (arg * destination)) & S370Cpu.AddressMask24;
                if (!cpu.CheckOperand(fa, destination, 1, false))
                {
                    cc = -1;
                    break;
                }

                uint f = destination == 1 ? cpu.Read8(fa) : cpu.Read16(fa);
                if (compare && f == test)
                {
                    cc = 1;
                    break;
                }

                if (!cpu.CheckOperand(a1, destination, 1, true))
                {
                    cc = -1;
                    break;
                }

                if (destination == 1) cpu.Write8(a1, (byte)f);
                else cpu.Write16(a1, (ushort)f);
                a1 = (a1 + destination) & S370Cpu.AddressMask24;
                a2 = (a2 + source) & S370Cpu.AddressMask24;
                l -= source;
            }

            r.SetGeneral(r1, a1);
            r.SetGeneral(r1 + 1, l);
            r.SetGeneral(r2, a2);
            if (cc >= 0) r.ConditionCode = cc;
        }

        /// <summary>
        /// TRTE and TRTRE. M3 bits: A (8) two-byte arguments, F (4) two-byte function codes, L
        /// (2) arguments above 255 select a zero function code. The table is at GR1 bits 8-28.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="reverse">True for TRTRE (right to left; R1 is the first character processed).</param>
        private static void TranslateAndTestExtended(S370Cpu cpu, ulong i, bool reverse)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            int m3 = S370Fields.RrfR3(i);
            bool twoByteArgument = (m3 & 8) != 0;
            bool twoByteFunction = (m3 & 4) != 0;
            bool limit = twoByteArgument && (m3 & 2) != 0;
            if (!EvenRegister(cpu, r1)) return;
            uint l = r.GetGeneral(r1 + 1);
            if (twoByteArgument && (l & 1) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            uint size = twoByteArgument ? 2u : 1u;
            uint table = r.GetGeneral(1) & 0x00FFFFF8u;
            uint a = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            for (int n = 0; n < StringUnit; n++)
            {
                if (l == 0)
                {
                    r.SetGeneral(r2, 0);
                    SetPair(r, r1, a, 0);
                    r.ConditionCode = 0;
                    return;
                }

                if (!cpu.CheckOperand(a, size, 1, false))
                {
                    SetPair(r, r1, a, l);
                    return;
                }

                uint arg = twoByteArgument ? cpu.Read16(a) : cpu.Read8(a);
                uint fc = 0;
                if (!(limit && arg > 255))
                {
                    uint fa = (table + (twoByteFunction ? arg << 1 : arg)) & S370Cpu.AddressMask24;
                    if (!cpu.CheckOperand(fa, twoByteFunction ? 2u : 1u, 1, false))
                    {
                        SetPair(r, r1, a, l);
                        return;
                    }

                    fc = twoByteFunction ? cpu.Read16(fa) : cpu.Read8(fa);
                }

                if (fc != 0)
                {
                    // R2 first: when R2 is R1 or R1+1, the updated operand wins (page 7-418).
                    r.SetGeneral(r2, fc);
                    SetPair(r, r1, a, l);
                    r.ConditionCode = 1;
                    return;
                }

                a = (reverse ? a - size : a + size) & S370Cpu.AddressMask24;
                l -= size;
            }

            SetPair(r, r1, a, l);
            r.ConditionCode = 3;
        }

        /// <summary>
        /// The six Unicode conversions (pages 7-234 to 7-255): R2 pair (source) to R1 pair
        /// (destination). CC 0 source used up, 1 destination full, 2 invalid character (R2 at
        /// it), 3 after this core's CPU-determined amount of characters.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="from">Source form: 8, 16 or 32.</param>
        /// <param name="to">Destination form: 8, 16 or 32.</param>
        /// <param name="wellFormed">The M3 W bit (enhanced well-formedness checking).</param>
        private static void ConvertUnicode(S370Cpu cpu, ulong i, int from, int to, bool wellFormed)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!EvenRegister(cpu, r1) || !EvenRegister(cpu, r2)) return;
            uint a1 = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint l1 = r.GetGeneral(r1 + 1);
            uint a2 = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            uint l2 = r.GetGeneral(r2 + 1);
            int cc = 3;
            Span<byte> buf = stackalloc byte[4];
            for (int n = 0; n < StringUnit; n++)
            {
                int used = DecodeCharacter(cpu, a2, l2, from, wellFormed, out uint code);
                if (used == 0)
                {
                    cc = 0;
                    break;
                }

                if (used < 0)
                {
                    cc = used == -1 ? 2 : -1;
                    break;
                }

                int length = EncodeCharacter(code, to, buf);
                if (l1 < (uint)length)
                {
                    cc = 1;
                    break;
                }

                if (!cpu.CheckOperand(a1, (uint)length, 1, true))
                {
                    cc = -1;
                    break;
                }

                for (int k = 0; k < length; k++)
                {
                    cpu.Write8((a1 + (uint)k) & S370Cpu.AddressMask24, buf[k]);
                }

                a1 = (a1 + (uint)length) & S370Cpu.AddressMask24;
                l1 -= (uint)length;
                a2 = (a2 + (uint)used) & S370Cpu.AddressMask24;
                l2 -= (uint)used;
            }

            SetPair(r, r1, a1, l1);
            SetPair(r, r2, a2, l2);
            if (cc >= 0) r.ConditionCode = cc;
        }

        /// <summary>
        /// Read one source character and give its code point (UTF-16 surrogate pairs and
        /// four-byte UTF-8 give the 21-bit value).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="a">Source address.</param>
        /// <param name="l">Bytes left in the source.</param>
        /// <param name="from">8, 16 or 32.</param>
        /// <param name="wellFormed">The W bit.</param>
        /// <param name="code">The code point.</param>
        /// <returns>Bytes used; 0 when the source is used up (not enough bytes for the character); -1 invalid character; -2 access exception.</returns>
        private static int DecodeCharacter(S370Cpu cpu, uint a, uint l, int from, bool wellFormed, out uint code)
        {
            code = 0;
            if (from == 32)
            {
                if (l < 4) return 0;
                if (!cpu.CheckOperand(a, 4, 1, false)) return -2;
                code = cpu.Read32(a);

                // D800-DBFF and above 10FFFF are invalid (pages 7-243, 7-246); DC00-DFFF converts (this core's choice).
                return (code >= 0xD800 && code <= 0xDBFF) || code > 0x10FFFF ? -1 : 4;
            }

            if (from == 16)
            {
                if (l < 2) return 0;
                if (!cpu.CheckOperand(a, 2, 1, false)) return -2;
                uint high = cpu.Read16(a);
                if (high < 0xD800 || high > 0xDBFF)
                {
                    code = high;
                    return 2;
                }

                if (l < 4) return 0;
                uint b = (a + 2) & S370Cpu.AddressMask24;
                if (!cpu.CheckOperand(b, 2, 1, false)) return -2;
                uint low = cpu.Read16(b);
                if (wellFormed && (low & 0xFC00) != 0xDC00) return -1;

                // uvwxy = abcd + 1; the first six bits of the low surrogate are ignored without W.
                code = ((((high >> 6) & 0xF) + 1) << 16) | ((high & 0x3F) << 10) | (low & 0x3FF);
                return 4;
            }

            if (l < 1) return 0;
            if (!cpu.CheckOperand(a, 1, 1, false)) return -2;
            uint b0 = cpu.Read8(a);
            int len;
            if (b0 < 0x80)
            {
                code = b0;
                return 1;
            }

            if (b0 < 0xC0) return -1;
            if (b0 < 0xE0)
            {
                if (wellFormed && b0 < 0xC2) return -1;
                len = 2;
            }
            else if (b0 < 0xF0)
            {
                len = 3;
            }
            else if (b0 < 0xF8)
            {
                if (wellFormed && b0 > 0xF4) return -1;
                len = 4;
            }
            else
            {
                return -1;
            }

            if (l < (uint)len) return 0;
            if (!cpu.CheckOperand(a, (uint)len, 1, false)) return -2;
            uint b1 = cpu.Read8((a + 1) & S370Cpu.AddressMask24);
            uint b2 = len > 2 ? cpu.Read8((a + 2) & S370Cpu.AddressMask24) : 0x80u;
            uint b3 = len > 3 ? cpu.Read8((a + 3) & S370Cpu.AddressMask24) : 0x80u;
            if (wellFormed)
            {
                // Second-byte ranges (pages 7-249, 7-250); later bytes 80-BF.
                uint lo = 0x80, hi = 0xBF;
                if (b0 == 0xE0) lo = 0xA0;
                else if (b0 == 0xED) hi = 0x9F;
                else if (b0 == 0xF0) lo = 0x90;
                else if (b0 == 0xF4) hi = 0x8F;
                if (b1 < lo || b1 > hi || b2 < 0x80 || b2 > 0xBF || b3 < 0x80 || b3 > 0xBF) return -1;
            }

            // Without W the first two bits of each continuation byte are ignored.
            code = len == 2 ? ((b0 & 0x1F) << 6) | (b1 & 0x3F)
                : len == 3 ? ((b0 & 0x0F) << 12) | ((b1 & 0x3F) << 6) | (b2 & 0x3F)
                : ((b0 & 0x07) << 18) | ((b1 & 0x3F) << 12) | ((b2 & 0x3F) << 6) | (b3 & 0x3F);
            return len;
        }

        /// <summary>Encode a code point as UTF-8, UTF-16 (big-endian, a pair above FFFF) or UTF-32.</summary>
        /// <param name="code">The code point; below 0x200000.</param>
        /// <param name="to">8, 16 or 32.</param>
        /// <param name="buf">Four bytes of room.</param>
        /// <returns>The number of bytes.</returns>
        private static int EncodeCharacter(uint code, int to, Span<byte> buf)
        {
            if (to == 32)
            {
                buf[0] = (byte)(code >> 24);
                buf[1] = (byte)(code >> 16);
                buf[2] = (byte)(code >> 8);
                buf[3] = (byte)code;
                return 4;
            }

            if (to == 16)
            {
                if (code < 0x10000)
                {
                    buf[0] = (byte)(code >> 8);
                    buf[1] = (byte)code;
                    return 2;
                }

                // zabcd = uvwxy - 1, z ignored (page 7-250).
                uint high = 0xD800 | ((((code >> 16) - 1) & 0xF) << 6) | ((code >> 10) & 0x3F);
                uint low = 0xDC00 | (code & 0x3FF);
                buf[0] = (byte)(high >> 8);
                buf[1] = (byte)high;
                buf[2] = (byte)(low >> 8);
                buf[3] = (byte)low;
                return 4;
            }

            if (code < 0x80)
            {
                buf[0] = (byte)code;
                return 1;
            }

            if (code < 0x800)
            {
                buf[0] = (byte)(0xC0 | (code >> 6));
                buf[1] = (byte)(0x80 | (code & 0x3F));
                return 2;
            }

            if (code < 0x10000)
            {
                buf[0] = (byte)(0xE0 | (code >> 12));
                buf[1] = (byte)(0x80 | ((code >> 6) & 0x3F));
                buf[2] = (byte)(0x80 | (code & 0x3F));
                return 3;
            }

            buf[0] = (byte)(0xF0 | (code >> 18));
            buf[1] = (byte)(0x80 | ((code >> 12) & 0x3F));
            buf[2] = (byte)(0x80 | ((code >> 6) & 0x3F));
            buf[3] = (byte)(0x80 | (code & 0x3F));
            return 4;
        }

        /// <summary>
        /// PKA and PKU: digits from the right of the second operand (characters of
        /// <paramref name="unit"/> bytes, digit in the low four bits) into a 16-byte packed
        /// field with sign 1100; missing digits are zeros.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="unit">Bytes per character, 1 or 2.</param>
        private static void PackCharacters(S370Cpu cpu, ulong i, uint unit)
        {
            uint l2 = (uint)S370Fields.Byte1(i);
            if (unit == 1 ? l2 > 31 : l2 > 63 || (l2 & 1) == 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            uint a1 = cpu.AddressBD1(i);
            uint a2 = cpu.AddressBD2(i);
            uint bytes = l2 + 1;
            if (!cpu.CheckOperand(a2, bytes, 1, false) || !cpu.CheckOperand(a1, 16, 1, true)) return;
            uint count = bytes / unit;
            Span<byte> result = stackalloc byte[16];

            // Digit k (0 = rightmost) goes to nibble 1 + k counted from the right of the field.
            for (uint k = 0; k < 31 && k < count; k++)
            {
                uint at = (a2 + bytes - ((k + 1) * unit) + (unit - 1)) & S370Cpu.AddressMask24;
                uint d = cpu.Read8(at) & 0xFu;
                uint nibble = k + 1;
                int index = 15 - (int)(nibble >> 1);
                result[index] |= (byte)((nibble & 1) != 0 ? d << 4 : d);
            }

            result[15] |= 0x0C;
            for (int n = 0; n < 16; n++)
            {
                cpu.Write8((a1 + (uint)n) & S370Cpu.AddressMask24, result[n]);
            }
        }

        /// <summary>
        /// UNPKA and UNPKU: the 31 digits of a 16-byte packed field into characters of
        /// <paramref name="unit"/> bytes (zone 0011 or 0x003), right-aligned; CC from the sign.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="unit">Bytes per character, 1 or 2.</param>
        private static void UnpackCharacters(S370Cpu cpu, ulong i, uint unit)
        {
            uint l1 = (uint)S370Fields.Byte1(i);
            if (unit == 1 ? l1 > 31 : l1 > 63 || (l1 & 1) == 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            uint a1 = cpu.AddressBD1(i);
            uint a2 = cpu.AddressBD2(i);
            uint bytes = l1 + 1;
            if (!cpu.CheckOperand(a2, 16, 1, false) || !cpu.CheckOperand(a1, bytes, 1, true)) return;
            Span<byte> packed = stackalloc byte[16];
            for (int n = 0; n < 16; n++)
            {
                packed[n] = cpu.Read8((a2 + (uint)n) & S370Cpu.AddressMask24);
            }

            uint count = bytes / unit;
            for (uint k = 0; k < count; k++)
            {
                // Character k from the right holds digit k (nibble k + 1 from the right); a
                // 32nd character has no digit and becomes zero (pages 7-428, 7-429).
                uint d = 0;
                if (k < 31)
                {
                    uint nibble = k + 1;
                    byte b = packed[15 - (int)(nibble >> 1)];
                    d = (nibble & 1) != 0 ? (uint)(b >> 4) : (uint)(b & 0xF);
                }

                uint at = (a1 + bytes - ((k + 1) * unit)) & S370Cpu.AddressMask24;
                if (unit == 1)
                {
                    cpu.Write8(at, (byte)(0x30 | d));
                }
                else
                {
                    cpu.Write8(at, 0x00);
                    cpu.Write8((at + 1) & S370Cpu.AddressMask24, (byte)(0x30 | d));
                }
            }

            int sign = packed[15] & 0xF;
            cpu.Registers.ConditionCode = sign == 0xB || sign == 0xD ? 1 : sign >= 0xA ? 0 : 3;
        }
    }
}
