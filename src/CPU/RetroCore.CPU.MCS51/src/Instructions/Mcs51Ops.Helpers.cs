//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// The instruction handlers. Every handler runs after the opcode byte was fetched (PC points
    /// at the first operand byte) and fetches its own operand bytes.
    /// </summary>
    /// <remarks>
    /// The low bits of the opcode pick the operand in most rows of the opcode map (page 2-25):
    /// low nibble 4 is #data, 5 is a direct address, 6 and 7 are @R0 and @R1, 8 to F are R0 to R7.
    /// Port reads: the instructions the manual lists as read-modify-write read the port latch,
    /// every other read of a port reads the pins (page 3-9).
    /// </remarks>
    internal static partial class Mcs51Ops
    {
        /// <summary>
        /// The source operand of an accumulator row (ADD, ADDC, SUBB, ORL, ANL, XRL, MOV A, ...):
        /// #data, direct, @Ri or Rn by the opcode's low nibble.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        /// <returns>
        /// The operand value.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte AccumulatorSource(Mcs51Cpu cpu, byte opcode)
        {
            int low = opcode & 0x0F;
            if (low >= 8) return cpu.R(opcode & 7);
            if (low == 4) return cpu.FetchCodeByte();
            if (low == 5) return cpu.ReadDirect(cpu.FetchCodeByte());
            return cpu.ReadIndirect(cpu.R(opcode & 1));
        }

        /// <summary>
        /// Set or clear one PSW flag.
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        /// <param name="mask">
        /// The flag bit.
        /// </param>
        /// <param name="value">
        /// The new value.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SetFlag(ref CpuStateMcs51 s, byte mask, bool value)
        {
            s.PSW = value ? (byte)(s.PSW | mask) : (byte)(s.PSW & ~mask);
        }

        /// <summary>
        /// The carry flag as 0 or 1.
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        /// <returns>
        /// CY.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Carry(ref CpuStateMcs51 s) => s.PSW >> 7;

        /// <summary>
        /// ADD and ADDC (pages 2-29 and 2-30): A = A + value + carryIn, with CY, AC and OV.
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        /// <param name="value">
        /// The source operand.
        /// </param>
        /// <param name="carryIn">
        /// 0 for ADD, CY for ADDC.
        /// </param>
        /// <remarks>
        /// "The carry and auxiliary-carry flags are set, respectively, if there is a carry-out from
        /// bit 7 or bit 3, and cleared otherwise. ... OV is set if there is a carry-out of bit 6
        /// but not out of bit 7, or a carry-out of bit 7 but not bit 6" (page 2-29).
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void AddToAccumulator(ref CpuStateMcs51 s, int value, int carryIn)
        {
            int a = s.ACC;
            int sum = a + value + carryIn;
            int carry6 = ((a & 0x7F) + (value & 0x7F) + carryIn) >> 7;
            int carry7 = sum >> 8;
            int psw = s.PSW & ~(Mcs51Sfr.PswCY | Mcs51Sfr.PswAC | Mcs51Sfr.PswOV);
            if (carry7 != 0) psw |= Mcs51Sfr.PswCY;
            if (((a & 0x0F) + (value & 0x0F) + carryIn) > 0x0F) psw |= Mcs51Sfr.PswAC;
            if ((carry6 ^ carry7) != 0) psw |= Mcs51Sfr.PswOV;
            s.PSW = (byte)psw;
            s.ACC = (byte)sum;
        }

        /// <summary>
        /// SUBB (page 2-70): A = A - value - CY, with CY, AC and OV.
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        /// <param name="value">
        /// The source operand.
        /// </param>
        /// <remarks>
        /// "SUBB sets the carry (borrow) flag if a borrow is needed for bit 7, and clears C
        /// otherwise. ... AC is set if a borrow is needed for bit 3, and cleared otherwise. OV is
        /// set if a borrow is needed into bit 6, but not into bit 7, or into bit 7, but not bit 6."
        /// That is read as: OV is the borrow out of bit 6 XOR the borrow out of bit 7, the signed
        /// overflow. The manual's own example on page 2-70 (A = C9h, R2 = 54h, CY = 1 gives
        /// A = 74h, CY = 0, AC = 0, OV = 1) gives OV = 1 only with this reading, and a test pins it.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SubtractFromAccumulator(ref CpuStateMcs51 s, int value)
        {
            int a = s.ACC;
            int borrowIn = Carry(ref s);
            int diff = a - value - borrowIn;
            int borrow6 = ((a & 0x7F) - (value & 0x7F) - borrowIn) < 0 ? 1 : 0;
            int borrow7 = diff < 0 ? 1 : 0;
            int psw = s.PSW & ~(Mcs51Sfr.PswCY | Mcs51Sfr.PswAC | Mcs51Sfr.PswOV);
            if (borrow7 != 0) psw |= Mcs51Sfr.PswCY;
            if (((a & 0x0F) - (value & 0x0F) - borrowIn) < 0) psw |= Mcs51Sfr.PswAC;
            if ((borrow6 ^ borrow7) != 0) psw |= Mcs51Sfr.PswOV;
            s.PSW = (byte)psw;
            s.ACC = (byte)diff;
        }

        /// <summary>
        /// Take a relative jump: PC (already past the instruction) plus a signed offset.
        /// </summary>
        /// <param name="s">
        /// The hot state.
        /// </param>
        /// <param name="offset">
        /// The rel byte.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void JumpRelative(ref CpuStateMcs51 s, byte offset)
        {
            s.PC = (ushort)(s.PC + (sbyte)offset);
        }
    }
}
