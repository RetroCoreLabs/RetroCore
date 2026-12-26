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
    /// General instructions, first working set: load, store, insert, add, exclusive or, move,
    /// test and set, the branches and EXECUTE.
    /// </summary>
    /// <remarks>
    /// Each handler cites its page in GA22-7000-4 ("General Instructions", pages 117-144).
    /// The System/360 manual GA22-6821-8 describes the same instructions; where System/370
    /// adds something (serialization, the monitor class) it is said at the handler.
    /// </remarks>
    public static partial class S370Handlers
    {
        /// <summary>
        /// Program-mask bit for fixed-point overflow: PSW bit 36, the leftmost of the four.
        /// </summary>
        private const int MaskFixedPointOverflow = 0x8;

        // ---------------------------------------------------------------- load and store

        /// <summary>
        /// LR R1,R2 (18): the second operand replaces the first. Page 130. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LR(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            r.SetGeneral(S370Fields.R1(i), r.GetGeneral(S370Fields.R2(i)));
        }

        /// <summary>
        /// L R1,D2(X2,B2) (58): the fullword at the second-operand address replaces R1.
        /// Page 130. CC unchanged. Access (fetch, operand 2).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void L(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch32(a, out uint fetched)) return;
            cpu.Registers.SetGeneral(S370Fields.R1(i), fetched);
        }

        /// <summary>
        /// LTR R1,R2 (12): load and set the condition code from the sign and magnitude.
        /// Page 131. CC 0 zero, 1 less than zero, 2 greater than zero.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LTR(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            uint v = r.GetGeneral(S370Fields.R2(i));
            r.SetGeneral(S370Fields.R1(i), v);
            SetSignCC(cpu, v);
        }

        /// <summary>
        /// LCR R1,R2 (13): the two's complement of R2 goes to R1. Page 131. Complementing the
        /// maximum negative number is an overflow: the number is left unchanged, CC 3, and a
        /// fixed-point-overflow interruption when program-mask bit 36 is one.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LCR(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            uint v = r.GetGeneral(S370Fields.R2(i));
            uint result = 0u - v;
            r.SetGeneral(S370Fields.R1(i), result);
            if (v == 0x80000000u)
            {
                FixedOverflow(cpu);
                return;
            }

            SetSignCC(cpu, result);
        }

        /// <summary>
        /// LH R1,D2(X2,B2) (48): the halfword, sign-extended to 32 bits, replaces R1. Page 131.
        /// CC unchanged. Access (fetch, operand 2).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LH(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch16(a, out ushort fetched)) return;
            cpu.Registers.SetGeneral(S370Fields.R1(i), (uint)(int)(short)fetched);
        }

        /// <summary>
        /// LA R1,D2(X2,B2) (41): the 24-bit address goes into bits 8-31 of R1, bits 0-7 zero.
        /// Page 131. No storage reference, no access check, CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LA(S370Cpu cpu, ulong i)
        {
            cpu.Registers.SetGeneral(S370Fields.R1(i), cpu.AddressRX(i));
        }

        /// <summary>
        /// IC R1,D2(X2,B2) (43): the byte goes into bits 24-31 of R1, the rest unchanged.
        /// Page 130. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void IC(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch8(a, out byte fetched)) return;
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            r.SetGeneral(r1, (r.GetGeneral(r1) & 0xFFFFFF00u) | fetched);
        }

        /// <summary>
        /// ICM R1,M3,D2(B2) (BF, System/370): bytes from storage go into the R1 bytes whose
        /// mask bit is one, left to right. Page 130. CC 0 when the mask or every inserted bit is
        /// zero, else 1 when the first inserted bit is one, 2 when it is zero. With mask zero,
        /// access exceptions are recognized for one byte.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ICM(S370Cpu cpu, ulong i)
        {
            int mask = S370Fields.R2(i);
            uint a = cpu.AddressBD1(i);
            uint count = (uint)BitCount4(mask);
            if (!cpu.CheckOperand(a, count == 0 ? 1u : count, 1, false)) return;
            if (mask == 0)
            {
                cpu.Registers.ConditionCode = 0;
                return;
            }

            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            uint value = r.GetGeneral(r1);
            uint inserted = 0;
            int first = -1;
            for (int byteNo = 0; byteNo < 4; byteNo++)
            {
                if ((mask & (8 >> byteNo)) == 0) continue;
                uint b = cpu.Read8(a);
                a = (a + 1) & S370Cpu.AddressMask24;
                int shift = 24 - (8 * byteNo);
                value = (value & ~(0xFFu << shift)) | (b << shift);
                inserted |= b;
                if (first < 0) first = (int)(b >> 7);
            }

            r.SetGeneral(r1, value);
            r.ConditionCode = inserted == 0 ? 0 : first == 1 ? 1 : 2;
        }

        /// <summary>
        /// ST R1,D2(X2,B2) (50): R1 is stored at the second-operand address. Page 141.
        /// CC unchanged. Access (store, operand 2).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ST(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            cpu.Store32(a, cpu.Registers.GetGeneral(S370Fields.R1(i)));
        }

        /// <summary>
        /// STC R1,D2(X2,B2) (42): bits 24-31 of R1 are stored. Page 141. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STC(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            cpu.Store8(a, (byte)cpu.Registers.GetGeneral(S370Fields.R1(i)));
        }

        /// <summary>
        /// STH R1,D2(X2,B2) (40): bits 16-31 of R1 are stored. Page 142. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STH(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            cpu.Store16(a, (ushort)cpu.Registers.GetGeneral(S370Fields.R1(i)));
        }

        /// <summary>
        /// STCM R1,M3,D2(B2) (BE, System/370): the R1 bytes whose mask bit is one are stored in
        /// successive bytes. Page 141. CC unchanged. With mask zero no access exception.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STCM(S370Cpu cpu, ulong i)
        {
            int mask = S370Fields.R2(i);
            if (mask == 0) return;
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, (uint)BitCount4(mask), 1, true)) return;
            uint value = cpu.Registers.GetGeneral(S370Fields.R1(i));
            for (int byteNo = 0; byteNo < 4; byteNo++)
            {
                if ((mask & (8 >> byteNo)) == 0) continue;
                cpu.Write8(a, (byte)(value >> (24 - (8 * byteNo))));
                a = (a + 1) & S370Cpu.AddressMask24;
            }
        }

        // ---------------------------------------------------------------- arithmetic

        /// <summary>
        /// AR R1,R2 (1A): signed 32-bit add. Page 117. CC 0 zero, 1 less, 2 greater, 3 overflow.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void AR(S370Cpu cpu, ulong i)
        {
            Add(cpu, S370Fields.R1(i), cpu.Registers.GetGeneral(S370Fields.R2(i)));
        }

        /// <summary>
        /// A R1,D2(X2,B2) (5A): signed add of a fullword. Page 117.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void A(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch32(a, out uint fetched)) return;
            Add(cpu, S370Fields.R1(i), fetched);
        }

        /// <summary>
        /// AH R1,D2(X2,B2) (4A): the halfword is sign-extended to 32 bits, then added. Page 117.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void AH(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch16(a, out ushort fetched)) return;
            Add(cpu, S370Fields.R1(i), (uint)(int)(short)fetched);
        }

        // ---------------------------------------------------------------- exclusive or

        /// <summary>
        /// XR R1,R2 (17). Page 129. CC 0 result zero, 1 not zero.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void XR(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            uint v = r.GetGeneral(r1) ^ r.GetGeneral(S370Fields.R2(i));
            r.SetGeneral(r1, v);
            r.ConditionCode = v == 0 ? 0 : 1;
        }

        /// <summary>
        /// X R1,D2(X2,B2) (57). Page 129.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void X(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.Fetch32(a, out uint fetched)) return;
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            uint v = r.GetGeneral(r1) ^ fetched;
            r.SetGeneral(r1, v);
            r.ConditionCode = v == 0 ? 0 : 1;
        }

        /// <summary>
        /// XI D1(B1),I2 (97): one byte is fetched, exclusive-ored and stored. Page 129.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void XI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 1, 1, true)) return;
            byte v = (byte)(cpu.Read8(a) ^ S370Fields.Byte1(i));
            cpu.Write8(a, v);
            cpu.Registers.ConditionCode = v == 0 ? 0 : 1;
        }

        /// <summary>
        /// XC D1(L,B1),D2(B2) (D7): processed left to right one byte at a time, each result
        /// byte stored right after its operand byte is fetched, so overlap behaves as the
        /// manual says. Page 129. CC 0 when every result byte is zero.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void XC(S370Cpu cpu, ulong i)
        {
            uint len = (uint)S370Fields.Byte1(i) + 1;
            uint a1 = cpu.AddressBD1(i);
            uint a2 = cpu.AddressBD2(i);
            int any = 0;
            ref byte second = ref cpu.OperandBytes(a2, len, false);
            if (!Unsafe.IsNullRef(ref second))
            {
                ref byte first = ref cpu.OperandBytes(a1, len, true);
                if (!Unsafe.IsNullRef(ref first))
                {
                    for (uint n = 0; n < len; n++)
                    {
                        byte v = (byte)(Unsafe.Add(ref first, n) ^ Unsafe.Add(ref second, n));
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
                byte v = (byte)(cpu.Read8(p1) ^ cpu.Read8((a2 + n) & S370Cpu.AddressMask24));
                cpu.Write8(p1, v);
                any |= v;
            }

            cpu.Registers.ConditionCode = any == 0 ? 0 : 1;
        }

        // ---------------------------------------------------------------- move

        /// <summary>
        /// MVI D1(B1),I2 (92): the immediate byte is stored. Page 133. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MVI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            cpu.Store8(a, (byte)S370Fields.Byte1(i));
        }

        /// <summary>
        /// MVC D1(L,B1),D2(B2) (D2): left to right, one byte at a time, each stored right after
        /// it is fetched; a first operand one byte to the right of the second propagates one
        /// character through the field (programming note). Page 133. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MVC(S370Cpu cpu, ulong i)
        {
            uint len = (uint)S370Fields.Byte1(i) + 1;
            uint a1 = cpu.AddressBD1(i);
            uint a2 = cpu.AddressBD2(i);
            ref byte source = ref cpu.OperandBytes(a2, len, false);
            if (!Unsafe.IsNullRef(ref source))
            {
                ref byte target = ref cpu.OperandBytes(a1, len, true);
                if (!Unsafe.IsNullRef(ref target))
                {
                    MoveBytes(ref target, ref source, len);
                    return;
                }
            }

            if (!cpu.CheckOperand(a2, len, 1, false) || !cpu.CheckOperand(a1, len, 1, true)) return;
            for (uint n = 0; n < len; n++)
            {
                cpu.Write8((a1 + n) & S370Cpu.AddressMask24, cpu.Read8((a2 + n) & S370Cpu.AddressMask24));
            }
        }

        /// <summary>
        /// TS D2(B2) (93): bit 0 of the byte sets the condition code, then the byte is set to
        /// all ones. Page 144. CC 0 bit was zero, 1 bit was one. Bits 8-15 ignored.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <remarks>
        /// The interlock against other CPUs and channels does not arise: this machine has one
        /// CPU and no channels yet. When channels are added, they run between instructions,
        /// never inside one, which keeps the fetch and the store together.
        /// </remarks>
        public static void TS(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 1, 1, true)) return;
            byte v = cpu.Read8(a);
            cpu.Write8(a, 0xFF);
            cpu.Registers.ConditionCode = v >> 7;
        }

        // ---------------------------------------------------------------- branches

        /// <summary>
        /// BALR R1,R2 (05): link information to R1, then branch to bits 8-31 of R2 unless R2
        /// is 0. Page 121. The branch address is taken before the link is loaded, so
        /// <c>BALR 14,14</c> branches to the old contents of 14.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BALR(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int r2 = S370Fields.R2(i);
            uint target = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            r.SetGeneral(S370Fields.R1(i), LinkInformation(cpu));
            if (r2 != 0) cpu.SuccessfulBranch(target);
        }

        /// <summary>
        /// BAL R1,D2(X2,B2) (45): link information to R1, then branch to the second-operand
        /// address. Page 121.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BAL(S370Cpu cpu, ulong i)
        {
            uint target = cpu.AddressRX(i);
            S370Registers r = cpu.Registers;
            r.SetGeneral(S370Fields.R1(i), LinkInformation(cpu));
            cpu.SuccessfulBranch(target);
        }

        /// <summary>
        /// BCR M1,R2 (07): branch to bits 8-31 of R2 when the mask bit for the current
        /// condition code is one; no branch when R2 is 0. Page 121. BCR 15,0 is the
        /// serialization function on System/370; with one CPU and no channels running inside
        /// an instruction there is nothing to wait for.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BCR(S370Cpu cpu, ulong i)
        {
            int r2 = S370Fields.R2(i);
            if (r2 == 0) return;
            S370Registers r = cpu.Registers;
            if (Taken(S370Fields.R1(i), r.ConditionCode)) cpu.SuccessfulBranch(r.GetGeneral(r2));
        }

        /// <summary>
        /// BC M1,D2(X2,B2) (47): branch to the second-operand address on the mask. Page 121.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BC(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            if (Taken(S370Fields.R1(i), r.ConditionCode)) cpu.SuccessfulBranch(cpu.AddressRX(i));
        }

        /// <summary>
        /// BCTR R1,R2 (06): R1 minus one; branch to R2 when the result is not zero and R2 is
        /// not 0. Page 122. Counting is done even when R2 is 0. The overflow from the maximum
        /// negative number is ignored. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BCTR(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            int r2 = S370Fields.R2(i);
            uint target = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            uint v = r.GetGeneral(r1) - 1;
            r.SetGeneral(r1, v);
            if (v != 0 && r2 != 0) cpu.SuccessfulBranch(target);
        }

        /// <summary>
        /// BCT R1,D2(X2,B2) (46): R1 minus one; branch when not zero. Page 122. The branch
        /// address is computed before the count, so R1 may also be X2 or B2.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BCT(S370Cpu cpu, ulong i)
        {
            uint target = cpu.AddressRX(i);
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            uint v = r.GetGeneral(r1) - 1;
            r.SetGeneral(r1, v);
            if (v != 0) cpu.SuccessfulBranch(target);
        }

        /// <summary>
        /// EX R1,D2(X2,B2) (44): run the instruction at the second-operand address with its
        /// bits 8-15 ORed with bits 24-31 of R1 (not when R1 is 0). Page 129.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void EX(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            byte or = r1 == 0 ? (byte)0 : (byte)cpu.Registers.GetGeneral(r1);
            cpu.ExecuteSubject(cpu.AddressRX(i), or);
        }

        /// <summary>
        /// SVC I (0A): causes a supervisor-call interruption with I as the code. Page 144.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SVC(S370Cpu cpu, ulong i)
        {
            cpu.SupervisorCallInterruption(S370Fields.Byte1(i));
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>
        /// Move bytes left to right, one at a time as the move instructions do (GA22-7000-4 page
        /// 133: "When the operands overlap, the result is obtained as if the operands were
        /// processed one byte at a time"); operands that do not overlap that way are moved at once.
        /// </summary>
        /// <param name="target">First byte of the first operand.</param>
        /// <param name="source">First byte of the second operand.</param>
        /// <param name="length">How many.</param>
        private static void MoveBytes(ref byte target, ref byte source, uint length)
        {
            nint ahead = Unsafe.ByteOffset(ref source, ref target);
            if (ahead > 0 && ahead < (nint)length)
            {
                for (uint n = 0; n < length; n++) Unsafe.Add(ref target, n) = Unsafe.Add(ref source, n);
                return;
            }

            System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref source, (int)length)
                .CopyTo(System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref target, (int)length));
        }

        /// <summary>
        /// Signed add into R1 with the condition code of ADD (page 117).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">First-operand register.</param>
        /// <param name="operand">Second operand, 32 bits.</param>
        /// <remarks>
        /// Overflow when both operands have the same sign and the sum's sign differs: the
        /// carries out of the sign position and out of bit 1 disagree. The sum is stored as
        /// computed, with the sign the wrapped addition gives, as the manual says.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Add(S370Cpu cpu, int r1, uint operand)
        {
            S370Registers r = cpu.Registers;
            uint first = r.GetGeneral(r1);
            uint sum = first + operand;
            r.SetGeneral(r1, sum);
            if ((((first ^ sum) & (operand ^ sum)) >> 31) != 0)
            {
                FixedOverflow(cpu);
                return;
            }

            SetSignCC(cpu, sum);
        }

        /// <summary>
        /// CC 3, and a fixed-point-overflow interruption when program-mask bit 36 is one.
        /// The operation is completed: the result is already stored.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        private static void FixedOverflow(S370Cpu cpu)
        {
            S370Registers r = cpu.Registers;
            r.ConditionCode = 3;
            if ((r.ProgramMask & MaskFixedPointOverflow) != 0) cpu.ProgramInterruption(S370ProgramInterruption.FixedPointOverflow);
        }

        /// <summary>
        /// CC 0 for zero, 1 for less than zero, 2 for greater than zero.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="value">The 32-bit result.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SetSignCC(S370Cpu cpu, uint value)
        {
            cpu.Registers.ConditionCode = value == 0 ? 0 : (int)value < 0 ? 1 : 2;
        }

        /// <summary>
        /// True when the branch mask selects the condition code: mask bits 8, 9, 10, 11 (values
        /// 8, 4, 2, 1) stand for condition codes 0, 1, 2, 3 (page 121).
        /// </summary>
        /// <param name="mask">The M1 field.</param>
        /// <param name="cc">The condition code.</param>
        /// <returns>True when the branch is taken.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Taken(int mask, int cc) => ((mask >> (3 - cc)) & 1) != 0;

        /// <summary>
        /// Link information: ILC in bits 0-1, CC in 2-3, program mask in 4-7, updated
        /// instruction address in 8-31 (page 121; the same in BC and EC mode). Under EXECUTE
        /// the ILC is 2, the length of EXECUTE, which the fetch already holds.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <returns>The link word.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint LinkInformation(S370Cpu cpu)
        {
            S370Registers r = cpu.Registers;
            return ((uint)r.InstructionLengthCode << 30) | ((uint)r.ConditionCode << 28)
                | ((uint)r.ProgramMask << 24) | (r.PC & S370Cpu.AddressMask24);
        }

        /// <summary>
        /// Number of one bits in a 4-bit mask.
        /// </summary>
        /// <param name="mask">The mask, 0-15.</param>
        /// <returns>0-4.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int BitCount4(int mask) => System.Numerics.BitOperations.PopCount((uint)mask & 0xF);
    }
}
