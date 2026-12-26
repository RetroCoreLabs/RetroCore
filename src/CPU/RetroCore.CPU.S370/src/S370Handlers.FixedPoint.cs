//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The rest of the fixed-point and logical general instructions: subtract, logical add and
    /// subtract, compare, AND, OR, absolute value, multiply, divide, the eight shifts, load and
    /// store multiple, the index branches, TEST UNDER MASK, SET PROGRAM MASK, MOVE NUMERICS,
    /// MOVE ZONES and TRANSLATE.
    /// </summary>
    /// <remarks>
    /// Page numbers are GA22-7000-4, "General Instructions". Register pairs: R1 of a multiply,
    /// divide or double shift must be even, else a specification exception and nothing changes.
    /// </remarks>
    public static partial class S370Handlers
    {
        // ---------------------------------------------------------------- subtract (143)

        /// <summary>SR R1,R2 (1B): signed subtract, CC and overflow as ADD. Page 143.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SR(S370Cpu cpu, ulong i) => Sub(cpu, S370Fields.R1(i), cpu.Registers.GetGeneral(S370Fields.R2(i)));

        /// <summary>S R1,D2(X2,B2) (5B). Page 143.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void S(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch32(a, out uint fetched)) return;
            Sub(cpu, S370Fields.R1(i), fetched);
        }

        /// <summary>SH R1,D2(X2,B2) (4B): halfword sign-extended, then subtracted. Page 143.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SH(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch16(a, out ushort fetched)) return;
            Sub(cpu, S370Fields.R1(i), (uint)(int)(short)fetched);
        }

        // ---------------------------------------------------------------- logical add/sub (120, 143)

        /// <summary>ALR R1,R2 (1E): 32-bit add; CC bit 0 = carry, bit 1 = sum not zero. Page 120.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ALR(S370Cpu cpu, ulong i) => AddLogical(cpu, S370Fields.R1(i), cpu.Registers.GetGeneral(S370Fields.R2(i)));

        /// <summary>AL R1,D2(X2,B2) (5E). Page 120.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void AL(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch32(a, out uint fetched)) return;
            AddLogical(cpu, S370Fields.R1(i), fetched);
        }

        /// <summary>
        /// SLR R1,R2 (1F): adds the one's complement of R2 and a low-order one. Page 143. CC 1
        /// nonzero no carry, 2 zero with carry, 3 nonzero with carry; a zero difference always
        /// carries, so CC 0 cannot occur.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SLR(S370Cpu cpu, ulong i) => SubLogical(cpu, S370Fields.R1(i), cpu.Registers.GetGeneral(S370Fields.R2(i)));

        /// <summary>SL R1,D2(X2,B2) (5F). Page 143.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SL(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch32(a, out uint fetched)) return;
            SubLogical(cpu, S370Fields.R1(i), fetched);
        }

        // ---------------------------------------------------------------- compare (123-127)

        /// <summary>CR R1,R2 (19): signed compare. CC 0 equal, 1 first low, 2 first high. Page 123.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CR(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareSigned((int)r.GetGeneral(S370Fields.R1(i)), (int)r.GetGeneral(S370Fields.R2(i)));
        }

        /// <summary>C R1,D2(X2,B2) (59). Page 123.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void C(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch32(a, out uint fetched)) return;
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareSigned((int)r.GetGeneral(S370Fields.R1(i)), (int)fetched);
        }

        /// <summary>CH R1,D2(X2,B2) (49): halfword sign-extended, then compared. Page 125.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CH(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch16(a, out ushort fetched)) return;
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareSigned((int)r.GetGeneral(S370Fields.R1(i)), (short)fetched);
        }

        /// <summary>CLR R1,R2 (15): unsigned compare. Page 126.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLR(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareUnsigned(r.GetGeneral(S370Fields.R1(i)), r.GetGeneral(S370Fields.R2(i)));
        }

        /// <summary>CL R1,D2(X2,B2) (55). Page 126.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CL(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch32(a, out uint fetched)) return;
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareUnsigned(r.GetGeneral(S370Fields.R1(i)), fetched);
        }

        /// <summary>CLI D1(B1),I2 (95): the storage byte against the immediate byte. Page 126.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.Fetch8(a, out byte fetched)) return;
            cpu.Registers.ConditionCode = CompareUnsigned(fetched, (uint)S370Fields.Byte1(i));
        }

        /// <summary>
        /// CLC D1(L,B1),D2(B2) (D5): unsigned, left to right, ends at the first unequal byte.
        /// Page 126.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLC(S370Cpu cpu, ulong i)
        {
            uint len = (uint)S370Fields.Byte1(i) + 1;
            uint a1 = cpu.AddressBD1(i);
            uint a2 = cpu.AddressBD2(i);
            int cc = 0;
            ref byte first = ref cpu.OperandBytes(a1, len, false);
            if (!Unsafe.IsNullRef(ref first))
            {
                ref byte second = ref cpu.OperandBytes(a2, len, false);
                if (!Unsafe.IsNullRef(ref second))
                {
                    for (uint n = 0; n < len && cc == 0; n++)
                    {
                        cc = CompareUnsigned(Unsafe.Add(ref first, n), Unsafe.Add(ref second, n));
                    }

                    cpu.Registers.ConditionCode = cc;
                    return;
                }
            }

            if (!cpu.CheckOperand(a1, len, 1, false) || !cpu.CheckOperand(a2, len, 1, false)) return;
            for (uint n = 0; n < len && cc == 0; n++)
            {
                cc = CompareUnsigned(cpu.Read8((a1 + n) & S370Cpu.AddressMask24), cpu.Read8((a2 + n) & S370Cpu.AddressMask24));
            }

            cpu.Registers.ConditionCode = cc;
        }

        /// <summary>
        /// CLM R1,M3,D2(B2) (BD, System/370): the R1 bytes picked by the mask, as one field,
        /// against the storage field. Page 126. CC 0 equal or mask zero; with mask zero access
        /// is checked for one byte.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLM(S370Cpu cpu, ulong i)
        {
            int mask = S370Fields.R2(i);
            uint a = cpu.AddressBD1(i);
            uint count = (uint)BitCount4(mask);
            if (!cpu.CheckOperand(a, count == 0 ? 1u : count, 1, false)) return;
            uint value = cpu.Registers.GetGeneral(S370Fields.R1(i));
            int cc = 0;
            for (int byteNo = 0; byteNo < 4 && cc == 0; byteNo++)
            {
                if ((mask & (8 >> byteNo)) == 0) continue;
                cc = CompareUnsigned((value >> (24 - (8 * byteNo))) & 0xFF, cpu.Read8(a));
                a = (a + 1) & S370Cpu.AddressMask24;
            }

            cpu.Registers.ConditionCode = cc;
        }

        // ---------------------------------------------------------------- AND, OR (120, 137)

        /// <summary>NR R1,R2 (14). Page 120. CC 0 zero, 1 not zero.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void NR(S370Cpu cpu, ulong i) => LogicalRR(cpu, i, 0);

        /// <summary>OR R1,R2 (16). Page 137.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void OR(S370Cpu cpu, ulong i) => LogicalRR(cpu, i, 1);

        /// <summary>N R1,D2(X2,B2) (54). Page 120.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void N(S370Cpu cpu, ulong i) => LogicalRX(cpu, i, 0);

        /// <summary>O R1,D2(X2,B2) (56). Page 137.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void O(S370Cpu cpu, ulong i) => LogicalRX(cpu, i, 1);

        /// <summary>NI D1(B1),I2 (94). Page 120.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void NI(S370Cpu cpu, ulong i) => LogicalSI(cpu, i, 0);

        /// <summary>OI D1(B1),I2 (96). Page 137.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void OI(S370Cpu cpu, ulong i) => LogicalSI(cpu, i, 1);

        /// <summary>NC D1(L,B1),D2(B2) (D4): left to right, a byte at a time. Page 120.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void NC(S370Cpu cpu, ulong i) => LogicalSS(cpu, i, 0);

        /// <summary>OC D1(L,B1),D2(B2) (D6). Page 137.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void OC(S370Cpu cpu, ulong i) => LogicalSS(cpu, i, 1);

        // ---------------------------------------------------------------- absolute value (132)

        /// <summary>
        /// LPR R1,R2 (10): absolute value. Page 132. The maximum negative number overflows and
        /// stays unchanged. CC 0 zero, 2 greater, 3 overflow.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LPR(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            uint v = r.GetGeneral(S370Fields.R2(i));
            uint result = (int)v < 0 ? 0u - v : v;
            r.SetGeneral(S370Fields.R1(i), result);
            if (v == 0x80000000u)
            {
                FixedOverflow(cpu);
                return;
            }

            SetSignCC(cpu, result);
        }

        /// <summary>
        /// LNR R1,R2 (11): minus the absolute value; zero stays zero with positive sign.
        /// Page 132. CC 0 zero, 1 less. No overflow.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LNR(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            uint v = r.GetGeneral(S370Fields.R2(i));
            uint result = (int)v > 0 ? 0u - v : v;
            r.SetGeneral(S370Fields.R1(i), result);
            SetSignCC(cpu, result);
        }

        // ---------------------------------------------------------------- multiply, divide (128, 136)

        /// <summary>
        /// MR R1,R2 (1C): the odd register of the pair times R2; the 64-bit product fills the
        /// pair. Page 136. R1 odd is a specification exception. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MR(S370Cpu cpu, ulong i)
        {
            if (!EvenR1(cpu, i)) return;
            Multiply(cpu, S370Fields.R1(i), (int)cpu.Registers.GetGeneral(S370Fields.R2(i)));
        }

        /// <summary>M R1,D2(X2,B2) (5C). Page 136.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void M(S370Cpu cpu, ulong i)
        {
            if (!EvenR1(cpu, i)) return;
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch32(a, out uint fetched)) return;
            Multiply(cpu, S370Fields.R1(i), (int)fetched);
        }

        /// <summary>
        /// MH R1,D2(X2,B2) (4C): R1 times the sign-extended halfword; the low 32 bits of the
        /// product replace R1, with no overflow test. Pages 136-137.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MH(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch16(a, out ushort fetched)) return;
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            r.SetGeneral(r1, unchecked((uint)((int)r.GetGeneral(r1) * (short)fetched)));
        }

        /// <summary>
        /// DR R1,R2 (1D): the 64-bit pair divided by R2; remainder to the even register,
        /// quotient to the odd. Page 128. A quotient that does not fit in 32 bits (division by
        /// zero included) is a fixed-point divide exception and the dividend stays unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void DR(S370Cpu cpu, ulong i)
        {
            if (!EvenR1(cpu, i)) return;
            Divide(cpu, S370Fields.R1(i), (int)cpu.Registers.GetGeneral(S370Fields.R2(i)));
        }

        /// <summary>D R1,D2(X2,B2) (5D). Page 128.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void D(S370Cpu cpu, ulong i)
        {
            if (!EvenR1(cpu, i)) return;
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch32(a, out uint fetched)) return;
            Divide(cpu, S370Fields.R1(i), (int)fetched);
        }

        // ---------------------------------------------------------------- shifts (138-141)

        /// <summary>SLL R1,D2(B2) (89): 32-bit logical left; amount = low six address bits. Page 139.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SLL(S370Cpu cpu, ulong i)
        {
            int n = ShiftAmount(cpu, i);
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            r.SetGeneral(r1, n > 31 ? 0u : r.GetGeneral(r1) << n);
        }

        /// <summary>SRL R1,D2(B2) (88): 32-bit logical right. Page 141.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SRL(S370Cpu cpu, ulong i)
        {
            int n = ShiftAmount(cpu, i);
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            r.SetGeneral(r1, n > 31 ? 0u : r.GetGeneral(r1) >> n);
        }

        /// <summary>
        /// SLA R1,D2(B2) (8B): the 31 integer bits shift left and the sign stays; a bit unlike
        /// the sign leaving bit 1 is an overflow. Page 139. CC 0/1/2, or 3 on overflow.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SLA(S370Cpu cpu, ulong i)
        {
            int n = ShiftAmount(cpu, i);
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            ulong result = ShiftLeftArithmetic(r.GetGeneral(r1), 32, n, out bool overflow);
            r.SetGeneral(r1, (uint)result);
            if (overflow) FixedOverflow(cpu);
            else SetSignCC(cpu, (uint)result);
        }

        /// <summary>SRA R1,D2(B2) (8A): arithmetic right, copies of the sign fill. Page 140.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SRA(S370Cpu cpu, ulong i)
        {
            int n = ShiftAmount(cpu, i);
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            uint v = (uint)((int)r.GetGeneral(r1) >> (n > 31 ? 31 : n));
            r.SetGeneral(r1, v);
            SetSignCC(cpu, v);
        }

        /// <summary>SLDL R1,D2(B2) (8D): 64-bit logical left of the even-odd pair. Page 139.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SLDL(S370Cpu cpu, ulong i)
        {
            if (!EvenR1(cpu, i)) return;
            int r1 = S370Fields.R1(i);
            SetPair(cpu, r1, GetPair(cpu, r1) << ShiftAmount(cpu, i));
        }

        /// <summary>SRDL R1,D2(B2) (8C): 64-bit logical right. Page 140.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SRDL(S370Cpu cpu, ulong i)
        {
            if (!EvenR1(cpu, i)) return;
            int r1 = S370Fields.R1(i);
            SetPair(cpu, r1, GetPair(cpu, r1) >> ShiftAmount(cpu, i));
        }

        /// <summary>
        /// SLDA R1,D2(B2) (8F): the 63 integer bits shift left, the sign stays, overflow as SLA.
        /// Page 138.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SLDA(S370Cpu cpu, ulong i)
        {
            if (!EvenR1(cpu, i)) return;
            int r1 = S370Fields.R1(i);
            ulong result = ShiftLeftArithmetic(GetPair(cpu, r1), 64, ShiftAmount(cpu, i), out bool overflow);
            SetPair(cpu, r1, result);
            if (overflow) FixedOverflow(cpu);
            else SetSignCC64(cpu, result);
        }

        /// <summary>SRDA R1,D2(B2) (8E): 64-bit arithmetic right. Page 140. CC 0/1/2.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SRDA(S370Cpu cpu, ulong i)
        {
            if (!EvenR1(cpu, i)) return;
            int r1 = S370Fields.R1(i);
            ulong v = (ulong)((long)GetPair(cpu, r1) >> ShiftAmount(cpu, i));
            SetPair(cpu, r1, v);
            SetSignCC64(cpu, v);
        }

        // ---------------------------------------------------------------- multiple, index branches

        /// <summary>
        /// LM R1,R3,D2(B2) (98): registers R1 to R3 (15 wraps to 0) from successive words.
        /// Page 132. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LM(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            int count = ((S370Fields.R2(i) - r1) & 15) + 1;
            uint a = cpu.AddressBD1(i);
            S370Registers r = cpu.Registers;
            if ((a & 3) == 0)
            {
                ref byte bytes = ref cpu.OperandBytes(a, (uint)(4 * count), false);
                if (!Unsafe.IsNullRef(ref bytes))
                {
                    for (int n = 0; n < count; n++)
                    {
                        r.SetGeneral((r1 + n) & 15, BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref bytes, n * 4))));
                    }

                    return;
                }
            }

            if (!cpu.CheckOperand(a, (uint)(4 * count), 4, false)) return;
            for (int n = 0; n < count; n++)
            {
                r.SetGeneral((r1 + n) & 15, cpu.Read32((a + (uint)(4 * n)) & S370Cpu.AddressMask24));
            }
        }

        /// <summary>STM R1,R3,D2(B2) (90): registers R1 to R3 to successive words. Pages 142-143.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STM(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            int count = ((S370Fields.R2(i) - r1) & 15) + 1;
            uint a = cpu.AddressBD1(i);
            S370Registers r = cpu.Registers;
            if ((a & 3) == 0)
            {
                ref byte bytes = ref cpu.OperandBytes(a, (uint)(4 * count), true);
                if (!Unsafe.IsNullRef(ref bytes))
                {
                    for (int n = 0; n < count; n++)
                    {
                        Unsafe.WriteUnaligned(ref Unsafe.Add(ref bytes, n * 4), BinaryPrimitives.ReverseEndianness(r.GetGeneral((r1 + n) & 15)));
                    }

                    return;
                }
            }

            if (!cpu.CheckOperand(a, (uint)(4 * count), 4, true)) return;
            for (int n = 0; n < count; n++)
            {
                cpu.Write32((a + (uint)(4 * n)) & S370Cpu.AddressMask24, r.GetGeneral((r1 + n) & 15));
            }
        }

        /// <summary>
        /// BXH R1,R3,D2(B2) (86): R1 + R3 into R1; branch when the sum is high against the
        /// comparand (R3 when odd, else R3 + 1). Pages 122-123. Overflow is ignored, the
        /// comparand is read before R1 changes, and the branch address is computed first.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BXH(S370Cpu cpu, ulong i)
        {
            if (IndexStep(cpu, i, out uint target) > 0) cpu.SuccessfulBranch(target);
        }

        /// <summary>BXLE R1,R3,D2(B2) (87): as BXH, branching when the sum is low or equal. Page 123.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BXLE(S370Cpu cpu, ulong i)
        {
            if (IndexStep(cpu, i, out uint target) <= 0) cpu.SuccessfulBranch(target);
        }

        // ---------------------------------------------------------------- miscellaneous

        /// <summary>
        /// TM D1(B1),I2 (91): CC 0 selected bits all zero or mask zero, 1 mixed, 3 all ones.
        /// Page 145. Access is checked for one byte even with mask zero.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TM(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.Fetch8(a, out byte fetched)) return;
            int mask = S370Fields.Byte1(i);
            int sel = fetched & mask;
            cpu.Registers.ConditionCode = sel == 0 ? 0 : sel == mask ? 3 : 1;
        }

        /// <summary>
        /// SPM R1 (04): bits 2-3 of R1 become the CC and bits 4-7 the program mask. Page 138.
        /// Allowed in problem and supervisor state.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SPM(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            uint v = r.GetGeneral(S370Fields.R1(i));
            r.ConditionCode = (int)(v >> 28) & 3;
            r.ProgramMask = (int)(v >> 24) & 0xF;
        }

        /// <summary>MVN D1(L,B1),D2(B2) (D1): the low four bits of each byte. Page 135.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MVN(S370Cpu cpu, ulong i) => MoveDigits(cpu, i, 0x0F);

        /// <summary>MVZ D1(L,B1),D2(B2) (D3): the high four bits of each byte. Page 136.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MVZ(S370Cpu cpu, ulong i) => MoveDigits(cpu, i, 0xF0);

        /// <summary>
        /// TR D1(L,B1),D2(B2) (DC): each first-operand byte is replaced by the byte at the
        /// second-operand address plus that byte, with 24-bit address arithmetic. Page 145.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <remarks>
        /// The manual allows a table shorter than 256 bytes when not every value occurs, so each
        /// function byte is checked when it is needed, not the whole 256-byte list.
        /// </remarks>
        public static void TR(S370Cpu cpu, ulong i)
        {
            uint len = (uint)S370Fields.Byte1(i) + 1;
            uint a1 = cpu.AddressBD1(i);
            uint a2 = cpu.AddressBD2(i);
            if (!cpu.CheckOperand(a1, len, 1, true)) return;

            // The table entries used are checked before anything is stored: a page fault on one
            // nullifies the instruction, so its first operand must still be as it was
            // (GA22-7000-4 pages 80-82). A table inside one 2K block needs one check, since its
            // first entry used is in the same block as all the others; that is the check below.
            if ((a2 & 0x7FF) > 0x700)
            {
                for (uint n = 0; n < len; n++)
                {
                    uint f = (a2 + cpu.Read8((a1 + n) & S370Cpu.AddressMask24)) & S370Cpu.AddressMask24;
                    if (!cpu.CheckOperand(f, 1, 1, false)) return;
                }
            }

            for (uint n = 0; n < len; n++)
            {
                uint p1 = (a1 + n) & S370Cpu.AddressMask24;
                uint f = (a2 + cpu.Read8(p1)) & S370Cpu.AddressMask24;
                if (!cpu.CheckOperand(f, 1, 1, false)) return;
                cpu.Write8(p1, cpu.Read8(f));
            }
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Signed subtract with ADD's condition code and overflow.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">First-operand register.</param>
        /// <param name="operand">Second operand.</param>
        /// <remarks>
        /// The manual adds the one's complement and a one. That overflows exactly when the
        /// operands' signs differ and the result's sign differs from the first operand.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Sub(S370Cpu cpu, int r1, uint operand)
        {
            S370Registers r = cpu.Registers;
            uint first = r.GetGeneral(r1);
            uint diff = first - operand;
            r.SetGeneral(r1, diff);
            if ((((first ^ operand) & (first ^ diff)) >> 31) != 0)
            {
                FixedOverflow(cpu);
                return;
            }

            SetSignCC(cpu, diff);
        }

        /// <summary>Logical add: CC = carry * 2 + (sum not zero).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">First-operand register.</param>
        /// <param name="operand">Second operand.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void AddLogical(S370Cpu cpu, int r1, uint operand)
        {
            S370Registers r = cpu.Registers;
            ulong sum = (ulong)r.GetGeneral(r1) + operand;
            r.SetGeneral(r1, (uint)sum);
            r.ConditionCode = ((int)(sum >> 32) << 1) | ((uint)sum != 0 ? 1 : 0);
        }

        /// <summary>Logical subtract as first + ~operand + 1; CC = carry * 2 + (difference not zero).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">First-operand register.</param>
        /// <param name="operand">Second operand.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SubLogical(S370Cpu cpu, int r1, uint operand)
        {
            S370Registers r = cpu.Registers;
            ulong sum = (ulong)r.GetGeneral(r1) + (~operand) + 1UL;
            r.SetGeneral(r1, (uint)sum);
            r.ConditionCode = ((int)(sum >> 32) << 1) | ((uint)sum != 0 ? 1 : 0);
        }

        /// <summary>CC for a signed comparison.</summary>
        /// <param name="a">First operand.</param>
        /// <param name="b">Second operand.</param>
        /// <returns>0 equal, 1 first low, 2 first high.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int CompareSigned(int a, int b) => a == b ? 0 : a < b ? 1 : 2;

        /// <summary>CC for an unsigned comparison.</summary>
        /// <param name="a">First operand.</param>
        /// <param name="b">Second operand.</param>
        /// <returns>0 equal, 1 first low, 2 first high.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int CompareUnsigned(uint a, uint b) => a == b ? 0 : a < b ? 1 : 2;

        /// <summary>AND (0) or OR (1) of two values.</summary>
        /// <param name="a">First.</param>
        /// <param name="b">Second.</param>
        /// <param name="op">0 AND, 1 OR.</param>
        /// <returns>The result.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Logic(uint a, uint b, int op) => op == 0 ? a & b : a | b;

        /// <summary>RR form of AND/OR.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="op">0 AND, 1 OR.</param>
        private static void LogicalRR(S370Cpu cpu, ulong i, int op)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            uint v = Logic(r.GetGeneral(r1), r.GetGeneral(S370Fields.R2(i)), op);
            r.SetGeneral(r1, v);
            r.ConditionCode = v == 0 ? 0 : 1;
        }

        /// <summary>RX form of AND/OR.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="op">0 AND, 1 OR.</param>
        private static void LogicalRX(S370Cpu cpu, ulong i, int op)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch32(a, out uint fetched)) return;
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            uint v = Logic(r.GetGeneral(r1), fetched, op);
            r.SetGeneral(r1, v);
            r.ConditionCode = v == 0 ? 0 : 1;
        }

        /// <summary>SI form of AND/OR: one byte fetched and stored.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="op">0 AND, 1 OR.</param>
        private static void LogicalSI(S370Cpu cpu, ulong i, int op)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 1, 1, true)) return;
            byte v = (byte)Logic(cpu.Read8(a), (uint)S370Fields.Byte1(i), op);
            cpu.Write8(a, v);
            cpu.Registers.ConditionCode = v == 0 ? 0 : 1;
        }

        /// <summary>SS form of AND/OR: left to right, each byte stored right after it is fetched.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="op">0 AND, 1 OR.</param>
        private static void LogicalSS(S370Cpu cpu, ulong i, int op)
        {
            uint len = (uint)S370Fields.Byte1(i) + 1;
            uint a1 = cpu.AddressBD1(i);
            uint a2 = cpu.AddressBD2(i);
            uint any = 0;
            ref byte second = ref cpu.OperandBytes(a2, len, false);
            if (!Unsafe.IsNullRef(ref second))
            {
                ref byte first = ref cpu.OperandBytes(a1, len, true);
                if (!Unsafe.IsNullRef(ref first))
                {
                    for (uint n = 0; n < len; n++)
                    {
                        byte v = (byte)Logic(Unsafe.Add(ref first, n), Unsafe.Add(ref second, n), op);
                        Unsafe.Add(ref first, n) = v;
                        any |= v;
                    }

                    cpu.Registers.ConditionCode = any == 0 ? 0 : 1;
                    return;
                }
            }

            if (!cpu.CheckOperand(a2, len, 1, false) || !cpu.CheckOperand(a1, len, 1, true)) return;
            for (uint n = 0; n < len; n++)
            {
                uint p1 = (a1 + n) & S370Cpu.AddressMask24;
                byte v = (byte)Logic(cpu.Read8(p1), cpu.Read8((a2 + n) & S370Cpu.AddressMask24), op);
                cpu.Write8(p1, v);
                any |= v;
            }

            cpu.Registers.ConditionCode = any == 0 ? 0 : 1;
        }

        /// <summary>MVN/MVZ: move the bits in <paramref name="part"/> from operand 2 to operand 1.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="part">0x0F numerics, 0xF0 zones.</param>
        private static void MoveDigits(S370Cpu cpu, ulong i, int part)
        {
            uint len = (uint)S370Fields.Byte1(i) + 1;
            uint a1 = cpu.AddressBD1(i);
            uint a2 = cpu.AddressBD2(i);
            if (!cpu.CheckOperand(a2, len, 1, false) || !cpu.CheckOperand(a1, len, 1, true)) return;
            for (uint n = 0; n < len; n++)
            {
                uint p1 = (a1 + n) & S370Cpu.AddressMask24;
                int src = cpu.Read8((a2 + n) & S370Cpu.AddressMask24);
                cpu.Write8(p1, (byte)((cpu.Read8(p1) & ~part) | (src & part)));
            }
        }

        /// <summary>Specification exception when R1 is odd.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <returns>True when R1 is even.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool EvenR1(S370Cpu cpu, ulong i)
        {
            if ((S370Fields.R1(i) & 1) == 0) return true;
            cpu.ProgramInterruption(S370ProgramInterruption.Specification);
            return false;
        }

        /// <summary>The even-odd pair as one 64-bit value, the even register high.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The even register.</param>
        /// <returns>The pair.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong GetPair(S370Cpu cpu, int r1)
            => ((ulong)cpu.Registers.GetGeneral(r1) << 32) | cpu.Registers.GetGeneral(r1 + 1);

        /// <summary>Store a 64-bit value into the even-odd pair.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The even register.</param>
        /// <param name="v">The value.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SetPair(S370Cpu cpu, int r1, ulong v)
        {
            cpu.Registers.SetGeneral(r1, (uint)(v >> 32));
            cpu.Registers.SetGeneral(r1 + 1, (uint)v);
        }

        /// <summary>Shift amount: the low six bits of the second-operand address.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <returns>0-63.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int ShiftAmount(S370Cpu cpu, ulong i) => (int)(cpu.AddressBD1(i) & 0x3F);

        /// <summary>
        /// Left arithmetic shift of a <paramref name="width"/>-bit value, one bit position at a
        /// time as the manual describes it: the sign stays, the integer bits move left, zeros
        /// enter, and any bit unlike the sign leaving the position next to the sign is an
        /// overflow (pages 138-139).
        /// </summary>
        /// <param name="v">The value in the low <paramref name="width"/> bits.</param>
        /// <param name="width">32 or 64.</param>
        /// <param name="n">Shift amount, 0-63.</param>
        /// <param name="overflow">True when a bit unlike the sign was shifted out.</param>
        /// <returns>The result in the low <paramref name="width"/> bits.</returns>
        private static ulong ShiftLeftArithmetic(ulong v, int width, int n, out bool overflow)
        {
            ulong signBit = 1UL << (width - 1);
            ulong integerMask = signBit - 1;
            ulong sign = v & signBit;
            ulong integer = v & integerMask;
            ulong expect = sign != 0 ? 1UL : 0UL;
            overflow = false;
            for (int k = 0; k < n; k++)
            {
                if (((integer >> (width - 2)) & 1) != expect) overflow = true;
                integer = (integer << 1) & integerMask;
            }

            return sign | integer;
        }

        /// <summary>CC 0/1/2 from the sign of a 64-bit pair.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="v">The pair.</param>
        private static void SetSignCC64(S370Cpu cpu, ulong v)
        {
            cpu.Registers.ConditionCode = v == 0 ? 0 : (long)v < 0 ? 1 : 2;
        }

        /// <summary>The 64-bit product of the odd register and the multiplier, into the pair.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The even register.</param>
        /// <param name="multiplier">The multiplier.</param>
        private static void Multiply(S370Cpu cpu, int r1, int multiplier)
        {
            long product = (long)(int)cpu.Registers.GetGeneral(r1 + 1) * multiplier;
            SetPair(cpu, r1, (ulong)product);
        }

        /// <summary>
        /// Divide the pair. The remainder has the dividend's sign and the quotient the sign
        /// the rules of algebra give; C# integer division truncates toward zero, which is the
        /// same rule. The one case C# itself would trap on (minimum 64-bit value divided by
        /// -1) has a quotient far outside 32 bits, so it is the divide exception anyway.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The even register.</param>
        /// <param name="divisor">The divisor.</param>
        private static void Divide(S370Cpu cpu, int r1, int divisor)
        {
            long dividend = (long)GetPair(cpu, r1);
            if (divisor == 0 || (divisor == -1 && dividend == long.MinValue))
            {
                cpu.ProgramInterruption(S370ProgramInterruption.FixedPointDivide);
                return;
            }

            long q = dividend / divisor;
            if (q < int.MinValue || q > int.MaxValue)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.FixedPointDivide);
                return;
            }

            long rem = dividend % divisor;
            cpu.Registers.SetGeneral(r1, (uint)(int)rem);
            cpu.Registers.SetGeneral(r1 + 1, (uint)(int)q);
        }

        /// <summary>The shared step of BXH and BXLE: add R3 to R1, compare with the comparand.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="target">The branch address, computed before the addition.</param>
        /// <returns>Negative, zero or positive: the sum against the comparand.</returns>
        private static int IndexStep(S370Cpu cpu, ulong i, out uint target)
        {
            target = cpu.AddressBD1(i);
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            int r3 = S370Fields.R2(i);
            int increment = (int)r.GetGeneral(r3);
            int comparand = (int)r.GetGeneral(r3 | 1);
            int sum = unchecked((int)r.GetGeneral(r1) + increment);
            r.SetGeneral(r1, (uint)sum);
            return sum.CompareTo(comparand);
        }
    }
}
