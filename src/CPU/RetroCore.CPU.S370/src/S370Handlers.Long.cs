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
    /// TRANSLATE AND TEST, the long-operand instructions MVCL and CLCL, and the conditional
    /// swapping instructions CS and CDS. GA22-7000-4 pages 123-127, 133-135 and 146.
    /// </summary>
    /// <remarks>
    /// <b>Interruptible instructions.</b> MVCL and CLCL run in units of operation of at most
    /// <see cref="S370Cpu.UnitOfOperationBytes"/> bytes (GA22-7000-4 pages 73-74). After each
    /// unit the registers hold the progress so far; between units a pending external, I/O or
    /// restart interruption the CPU is enabled for is taken with the old PSW pointing at the
    /// instruction, which then resumes where it stopped. An access exception ends only the
    /// unit it occurs in: earlier units stay done and their register updates stay.
    /// </remarks>
    public static partial class S370Handlers
    {
        /// <summary>
        /// TRT D1(L,B1),D2(B2) (DD): scan the first operand; the first nonzero function byte
        /// puts its argument address in bits 8-31 of R1 and itself in bits 24-31 of R2.
        /// CC 0 all zero, 1 found before the last byte, 2 found at the last byte.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TRT(S370Cpu cpu, ulong i)
        {
            uint len = (uint)S370Fields.Byte1(i) + 1;
            uint a1 = cpu.AddressBD1(i);
            uint a2 = cpu.AddressBD2(i);
            S370Registers r = cpu.Registers;
            for (uint n = 0; n < len; n++)
            {
                uint p1 = (a1 + n) & S370Cpu.AddressMask24;

                // No exception for the part of the first operand the scan never reaches
                // (GA22-7000-4 page 81, point 2), so each 2K block is checked when it is entered.
                if ((n == 0 || (p1 & 0x7FF) == 0) && !cpu.CheckOperand(p1, 1, 1, false)) return;
                uint f = (a2 + cpu.Read8(p1)) & S370Cpu.AddressMask24;
                if (!cpu.CheckOperand(f, 1, 1, false)) return;
                byte function = cpu.Read8(f);
                if (function == 0) continue;
                r.SetGeneral(1, (r.GetGeneral(1) & 0xFF000000u) | p1);
                r.SetGeneral(2, (r.GetGeneral(2) & 0xFFFFFF00u) | function);
                r.ConditionCode = n == len - 1 ? 2 : 1;
                return;
            }

            r.ConditionCode = 0;
        }

        /// <summary>
        /// MVCL R1,R2 (0E, System/370): move with padding. Even registers only. CC 0 counts
        /// equal, 1 first count low, 2 first count high, 3 destructive overlap (nothing moved).
        /// GA22-7000-4 "Move Long", pages 133-135.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <remarks>
        /// <para>Interruptible: after each unit, R1+1 and R2+1 are decremented and R1 and R2
        /// incremented by the bytes moved, bits 0-7 of R1 and R2 zero, bits 0-7 of R1+1 and
        /// R2+1 kept. During padding R2+1 is zero and R2 is past the whole second operand. A
        /// re-executed MVCL compares the remaining counts, which keep the order of the original
        /// ones, so the condition code at the end is the one the whole operation would set.
        /// The condition code at an interruption is unpredictable; this core leaves it alone.</para>
        /// <para>Each unit is checked before it moves: second-operand bytes for the part still
        /// to be moved from it, then the first-operand bytes (page 134: no exceptions when R1+1
        /// is zero or CC 3, none for the second operand when R2+1 is zero or beyond the first
        /// operand's length).</para>
        /// </remarks>
        public static void MVCL(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            int r2 = S370Fields.R2(i);
            if (((r1 | r2) & 1) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            S370Registers r = cpu.Registers;
            uint a1 = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint c1 = r.GetGeneral(r1 + 1);
            uint l1 = c1 & 0xFFFFFF;
            uint a2 = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            uint c2 = r.GetGeneral(r2 + 1);
            uint l2 = c2 & 0xFFFFFF;
            byte pad = (byte)(c2 >> 24);
            uint n = l1 < l2 ? l1 : l2;
            int cc = l1 == l2 ? 0 : l1 < l2 ? 1 : 2;

            // Bits 0-7 of R1 and R2 become zero in every ending (page 134).
            r.SetGeneral(r1, a1);
            r.SetGeneral(r2, a2);

            // The count registers are written back as they are: MOVE LONG is "always considered
            // to alter the contents of the four registers ... including the cases where the
            // padding character is used, when both operands have a zero length, or when
            // condition code 3 is set" (GA22-7000-4 page 43, program-event recording), on the
            // initial execution and on each resumption (page 44).
            r.SetGeneral(r1 + 1, c1);
            r.SetGeneral(r2 + 1, c2);

            // Destructive overlap (page 134), judged on the bytes that will be moved.
            if (n != 0)
            {
                uint last2 = a2 + n - 1;
                bool wraps = last2 > S370Cpu.AddressMask24;
                last2 &= S370Cpu.AddressMask24;
                bool move = wraps ? (a1 <= a2 && a1 > last2) : (a1 <= a2 || a1 > last2);
                if (!move)
                {
                    // CC 3: nothing moved, no access exceptions.
                    r.ConditionCode = 3;
                    return;
                }
            }

            while (l1 != 0)
            {
                // One unit: up to the next unit boundary of the first operand, and of the
                // second while bytes still come from it.
                uint unit = S370Cpu.UnitOfOperationBytes - (a1 & (S370Cpu.UnitOfOperationBytes - 1));
                if (unit > l1) unit = l1;
                uint fromSecond = 0;
                if (l2 != 0)
                {
                    uint toBoundary = S370Cpu.UnitOfOperationBytes - (a2 & (S370Cpu.UnitOfOperationBytes - 1));
                    if (unit > toBoundary) unit = toBoundary;
                    fromSecond = unit < l2 ? unit : l2;
                    unit = fromSecond;
                }

                if (fromSecond != 0 && !cpu.CheckOperand(a2, fromSecond, 1, false)) return;
                if (!cpu.CheckOperand(a1, unit, 1, true)) return;

                // A unit is either all from the second operand or all padding.
                ref byte target = ref cpu.OperandBytes(a1, unit, true);
                ref byte source = ref fromSecond != 0 ? ref cpu.OperandBytes(a2, fromSecond, false) : ref target;
                if (!Unsafe.IsNullRef(ref target) && !Unsafe.IsNullRef(ref source) && (fromSecond == 0 || fromSecond == unit))
                {
                    if (fromSecond != 0) MoveBytes(ref target, ref source, unit);
                    else Unsafe.InitBlockUnaligned(ref target, pad, unit);
                }
                else
                {
                    for (uint k = 0; k < unit; k++)
                    {
                        byte b = k < fromSecond ? cpu.Read8((a2 + k) & S370Cpu.AddressMask24) : pad;
                        cpu.Write8((a1 + k) & S370Cpu.AddressMask24, b);
                    }
                }

                a1 = (a1 + unit) & S370Cpu.AddressMask24;
                l1 -= unit;
                a2 = (a2 + fromSecond) & S370Cpu.AddressMask24;
                l2 -= fromSecond;
                r.SetGeneral(r1, a1);
                r.SetGeneral(r1 + 1, (c1 & 0xFF000000u) | l1);
                r.SetGeneral(r2, a2);
                r.SetGeneral(r2 + 1, (c2 & 0xFF000000u) | l2);

                if (l1 != 0 && cpu.InterruptionBetweenUnits()) return;
            }

            r.ConditionCode = cc;
        }

        /// <summary>
        /// CLCL R1,R2 (0F, System/370): unsigned compare, the shorter operand extended with the
        /// pad. At completion the counts and addresses point at the mismatching byte; an operand
        /// already used up has count zero (page 127). CC 0 equal, 1 first low, 2 first high.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <remarks>
        /// Interruptible (page 127): the registers are brought up to date by the bytes found
        /// equal so far, so the instruction resumes. Each byte is checked as it is fetched,
        /// because the comparison stops at a mismatch and bytes after it are never accessed; an
        /// access exception leaves the registers at the bytes already compared equal. Pending
        /// interruptions are looked at every <see cref="S370Cpu.UnitOfOperationBytes"/> bytes.
        /// </remarks>
        public static void CLCL(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            int r2 = S370Fields.R2(i);
            if (((r1 | r2) & 1) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            S370Registers r = cpu.Registers;
            uint a1 = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint c1 = r.GetGeneral(r1 + 1);
            uint l1 = c1 & 0xFFFFFF;
            uint a2 = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            uint c2 = r.GetGeneral(r2 + 1);
            uint l2 = c2 & 0xFFFFFF;
            byte pad = (byte)(c2 >> 24);
            uint done = 0;
            int cc = 0;
            bool faulted = false;
            while (l1 != 0 || l2 != 0)
            {
                byte x = pad;
                if (l1 != 0)
                {
                    if (!cpu.CheckOperand(a1, 1, 1, false))
                    {
                        faulted = true;
                        break;
                    }

                    x = cpu.Read8(a1);
                }

                byte y = pad;
                if (l2 != 0)
                {
                    if (!cpu.CheckOperand(a2, 1, 1, false))
                    {
                        faulted = true;
                        break;
                    }

                    y = cpu.Read8(a2);
                }

                if (x != y)
                {
                    cc = x < y ? 1 : 2;
                    break;
                }

                // Equal: this byte is done; an operand that is used up stops advancing.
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

                done++;
                if ((done & (S370Cpu.UnitOfOperationBytes - 1)) == 0 && (l1 != 0 || l2 != 0))
                {
                    SetClclRegisters(r, r1, r2, a1, c1, l1, a2, c2, l2);
                    if (cpu.InterruptionBetweenUnits()) return;
                }
            }

            // Also reached after an access exception (break): the registers then show the
            // bytes already compared, and the condition code is left alone.
            SetClclRegisters(r, r1, r2, a1, c1, l1, a2, c2, l2);
            if (faulted) return;
            r.ConditionCode = cc;
        }

        /// <summary>
        /// CS R1,R3,D2(B2) (BA): if R1 equals the word, store R3 there (CC 0); else load the
        /// word into R1 (CC 1). The word must be on a word boundary on every model (page 123).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <remarks>
        /// One CPU and no channels yet, so nothing else can touch storage between the fetch and
        /// the store; the interlock the manual requires is therefore met. A multiprocessor
        /// machine must revisit this.
        /// </remarks>
        public static void CS(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if ((a & 3) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, 4, 4, true)) return;
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            uint word = cpu.Read32(a);
            if (word == r.GetGeneral(r1))
            {
                cpu.Write32(a, r.GetGeneral(S370Fields.R2(i)));
                r.ConditionCode = 0;
            }
            else
            {
                r.SetGeneral(r1, word);
                r.ConditionCode = 1;
            }
        }

        /// <summary>
        /// CDS R1,R3,D2(B2) (BB): CS on an even register pair and a doubleword (doubleword
        /// boundary; R1 and R3 even, else specification).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CDS(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            int r3 = S370Fields.R2(i);
            uint a = cpu.AddressBD1(i);
            if (((r1 | r3) & 1) != 0 || (a & 7) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, 8, 8, true)) return;
            S370Registers r = cpu.Registers;
            uint hi = cpu.Read32(a);
            uint lo = cpu.Read32((a + 4) & S370Cpu.AddressMask24);
            if (hi == r.GetGeneral(r1) && lo == r.GetGeneral(r1 + 1))
            {
                cpu.Write32(a, r.GetGeneral(r3));
                cpu.Write32((a + 4) & S370Cpu.AddressMask24, r.GetGeneral(r3 + 1));
                r.ConditionCode = 0;
            }
            else
            {
                r.SetGeneral(r1, hi);
                r.SetGeneral(r1 + 1, lo);
                r.ConditionCode = 1;
            }
        }

        /// <summary>
        /// Write CLCL's progress into its registers: addresses with bits 0-7 zero, counts with
        /// bits 0-7 kept (GA22-7000-4 page 127).
        /// </summary>
        /// <param name="r">The registers.</param>
        /// <param name="r1">First even register.</param>
        /// <param name="r2">Second even register.</param>
        /// <param name="a1">First-operand address now.</param>
        /// <param name="c1">Original R1+1.</param>
        /// <param name="l1">First-operand count left.</param>
        /// <param name="a2">Second-operand address now.</param>
        /// <param name="c2">Original R2+1.</param>
        /// <param name="l2">Second-operand count left.</param>
        private static void SetClclRegisters(S370Registers r, int r1, int r2, uint a1, uint c1, uint l1, uint a2, uint c2, uint l2)
        {
            r.SetGeneral(r1, a1);
            r.SetGeneral(r1 + 1, (c1 & 0xFF000000u) | l1);
            r.SetGeneral(r2, a2);
            r.SetGeneral(r2 + 1, (c2 & 0xFF000000u) | l2);
        }
    }
}
