//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The clock instructions: SCK, STCK, SCKC, STCKC, SPT, STPT (GA22-7000-4 pages 108-109,
    /// 111-112 and 141). See <see cref="S370TodClock"/> and the timing part of
    /// <see cref="S370Cpu"/>.
    /// </summary>
    public static partial class S370Handlers
    {
        /// <summary>
        /// SCK D2(B2) (B204): set the time-of-day clock from the doubleword at the operand
        /// (page 108). Privileged; doubleword boundary, else specification; access exceptions
        /// whatever the clock state and the TOD-clock switch. CC 0 set, 1 secure (switch in the
        /// secure position), 3 when no clock is attached (the not-operational state, page 46).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SCK(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if ((a & 7) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, 8, 8, false)) return;
            S370TodClock? clock = cpu.TodClock;
            if (clock == null)
            {
                cpu.Registers.ConditionCode = 3;
                return;
            }

            ulong value = ((ulong)cpu.Read32(a) << 32) | cpu.Read32(a + 4);
            cpu.Registers.ConditionCode = cpu.SetClock(clock, value);
        }

        /// <summary>
        /// STCK D2(B2) (B205): store the time-of-day clock at the eight bytes of the operand
        /// (page 141). Not privileged, no boundary rule (only "Access (store, operand 2)" is
        /// listed). CC 0 set, 1 not set, 3 stopped, or 3 with zeros stored when no clock is attached
        /// (the not-operational state); 2 (error) cannot happen in this core.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STCK(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 8, 1, true)) return;
            S370TodClock? clock = cpu.TodClock;
            ulong value = 0;
            int cc = clock == null ? 3 : clock.Store(out value);
            cpu.Write32(a, (uint)(value >> 32));
            cpu.Write32((a + 4) & S370Cpu.AddressMask24, (uint)value);
            cpu.Registers.ConditionCode = cc;
        }

        /// <summary>
        /// SCKC D2(B2) (B206): set the clock comparator from the doubleword at the operand (page
        /// 108). Privileged; doubleword boundary; condition code unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SCKC(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if ((a & 7) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, 8, 8, false)) return;
            cpu.SetClockComparator(((ulong)cpu.Read32(a) << 32) | cpu.Read32(a + 4));
        }

        /// <summary>
        /// STCKC D2(B2) (B207): store the clock comparator at the doubleword operand, zeros in the
        /// bits not compared (page 111). Privileged; doubleword boundary.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STCKC(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if ((a & 7) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, 8, 8, true)) return;
            ulong value = cpu.ClockComparator;
            cpu.Write32(a, (uint)(value >> 32));
            cpu.Write32(a + 4, (uint)value);
        }

        /// <summary>
        /// SPT D2(B2) (B208): set the CPU timer from the doubleword at the operand (page 109).
        /// Privileged; doubleword boundary; condition code unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SPT(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if ((a & 7) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, 8, 8, false)) return;
            cpu.SetCpuTimer(((ulong)cpu.Read32(a) << 32) | cpu.Read32(a + 4));
        }

        /// <summary>
        /// STPT D2(B2) (B209): store the CPU timer at the doubleword operand, zeros in the bits it
        /// does not update (page 112). Privileged; doubleword boundary.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STPT(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if ((a & 7) != 0)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (!cpu.CheckOperand(a, 8, 8, true)) return;
            ulong value = (ulong)cpu.CpuTimer;
            cpu.Write32(a, (uint)(value >> 32));
            cpu.Write32(a + 4, (uint)value);
        }
    }
}
