//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Z80-specific flag-computation helpers.
    /// </summary>
    /// <remarks>
    /// The Z80 has a richer flag set than the 8080 — N (add/sub), P/V (parity OR overflow depending on instruction
    /// family), and X/U (undocumented copies of result bits 3 and 5) all need separate bookkeeping. Getting these right
    /// is the difference between a CPU that boots CP/M and one that passes zexall.
    /// </remarks>
    public partial class Z80Instructionset
    {
        /// <summary>
        /// Parity lookup — byte index, value 1 when the byte has an even number of 1 bits.
        /// </summary>
        private static readonly byte[] s_parity = new byte[256];

        static Z80Instructionset()
        {
            for (int i = 0; i < 256; i++)
            {
                int bits = 0;
                int x = i;
                while (x != 0) { bits += x & 1; x >>= 1; }
                s_parity[i] = (byte)((bits & 1) == 0 ? 1 : 0);
            }
        }

        /// <summary>
        /// Sets S, Z, bits 5 and 3, and P as parity from an 8-bit result, and clears H, N and C.
        /// </summary>
        /// <remarks>
        /// Used by AND, OR, XOR and DAA, where P/V is the parity and not the overflow; AND and DAA then add the flags
        /// of their own.
        /// </remarks>
        /// <param name="result">
        /// The result.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetLogicFlags(byte result)
        {
            Z80Flags f = Z80Flags.None;
            if ((result & 0x80) != 0) f |= Z80Flags.S;
            if (result == 0) f |= Z80Flags.Z;
            if ((result & 0x08) != 0) f |= Z80Flags.X;
            if ((result & 0x20) != 0) f |= Z80Flags.U;
            if (s_parity[result] == 1) f |= Z80Flags.P;
            _regs.State.F = f;
        }

        /// <summary>
        /// Sets the flags of an 8-bit INC or DEC: C is preserved, everything else follows from the result.
        /// </summary>
        /// <param name="result">
        /// The result.
        /// </param>
        /// <param name="halfCarry">
        /// True on a carry or borrow between bits 3 and 4.
        /// </param>
        /// <param name="overflow">
        /// True on signed overflow.
        /// </param>
        /// <param name="isSub">
        /// True for DEC, which sets N.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetIncrementFlags(byte result, bool halfCarry, bool overflow, bool isSub)
        {
            Z80Flags f = _regs.State.F & Z80Flags.C;  // preserve carry
            if ((result & 0x80) != 0) f |= Z80Flags.S;
            if (result == 0) f |= Z80Flags.Z;
            if ((result & 0x08) != 0) f |= Z80Flags.X;
            if ((result & 0x20) != 0) f |= Z80Flags.U;
            if (halfCarry) f |= Z80Flags.H;
            if (overflow) f |= Z80Flags.P;
            if (isSub) f |= Z80Flags.N;
            _regs.State.F = f;
        }

        /// <summary>
        /// Adds two bytes and sets the flags of ADD and ADC.
        /// </summary>
        /// <remarks>
        /// Sets S, Z, H, P (overflow), N = 0, C, X and U.
        /// </remarks>
        /// <param name="a">
        /// The accumulator.
        /// </param>
        /// <param name="b">
        /// The other operand.
        /// </param>
        /// <param name="carryIn">
        /// 0 for ADD, the C flag for ADC.
        /// </param>
        /// <returns>
        /// The sum.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte AluAdd8(byte a, byte b, int carryIn)
        {
            int result = a + b + carryIn;
            byte r = (byte)result;
            Z80Flags f = Z80Flags.None;
            if ((r & 0x80) != 0) f |= Z80Flags.S;
            if (r == 0) f |= Z80Flags.Z;
            if ((r & 0x08) != 0) f |= Z80Flags.X;
            if ((r & 0x20) != 0) f |= Z80Flags.U;
            // Half carry: carry out of bit 3.
            if (((a & 0x0F) + (b & 0x0F) + carryIn) > 0x0F) f |= Z80Flags.H;
            // Overflow: operands had same sign, result has different sign.
            if ((~(a ^ b) & (a ^ r) & 0x80) != 0) f |= Z80Flags.P;
            // Carry out of bit 7.
            if (result > 0xFF) f |= Z80Flags.C;
            // N = 0 for ADD/ADC.
            _regs.State.F = f;
            return r;
        }

        /// <summary>
        /// Subtracts two bytes and sets the flags of SUB, SBC and CP.
        /// </summary>
        /// <remarks>
        /// Sets S, Z, H, P (overflow), N = 1, C, X and U.
        /// </remarks>
        /// <param name="a">
        /// The accumulator.
        /// </param>
        /// <param name="b">
        /// The other operand.
        /// </param>
        /// <param name="borrowIn">
        /// 0 for SUB and CP, the C flag for SBC.
        /// </param>
        /// <returns>
        /// The difference.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte AluSub8(byte a, byte b, int borrowIn)
        {
            int result = a - b - borrowIn;
            byte r = (byte)result;
            Z80Flags f = Z80Flags.N;
            if ((r & 0x80) != 0) f |= Z80Flags.S;
            if (r == 0) f |= Z80Flags.Z;
            if ((r & 0x08) != 0) f |= Z80Flags.X;
            if ((r & 0x20) != 0) f |= Z80Flags.U;
            if (((a & 0x0F) - (b & 0x0F) - borrowIn) < 0) f |= Z80Flags.H;
            if (((a ^ b) & (a ^ r) & 0x80) != 0) f |= Z80Flags.P;
            if (result < 0) f |= Z80Flags.C;
            _regs.State.F = f;
            return r;
        }

        /// <summary>
        /// Adds two words and sets the flags of ADD HL,rp.
        /// </summary>
        /// <remarks>
        /// Only H, C and N change, and X and U, which come from the high byte of the result; S, Z and P are preserved.
        /// </remarks>
        /// <param name="a">
        /// HL.
        /// </param>
        /// <param name="b">
        /// The register pair.
        /// </param>
        /// <returns>
        /// The sum.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal ushort AluAdd16(ushort a, ushort b)
        {
            int result = a + b;
            ushort r = (ushort)result;
            Z80Flags preserved = _regs.State.F & (Z80Flags.S | Z80Flags.Z | Z80Flags.P);
            Z80Flags f = preserved;
            if (((a & 0x0FFF) + (b & 0x0FFF)) > 0x0FFF) f |= Z80Flags.H;
            if (result > 0xFFFF) f |= Z80Flags.C;
            byte hi = (byte)(r >> 8);
            if ((hi & 0x08) != 0) f |= Z80Flags.X;
            if ((hi & 0x20) != 0) f |= Z80Flags.U;
            _regs.State.F = f;
            return r;
        }

        /// <summary>
        /// Adds one to a byte and sets the flags of INC; C is preserved.
        /// </summary>
        /// <param name="v">
        /// The value.
        /// </param>
        /// <returns>
        /// The value plus one.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte AluInc8(byte v)
        {
            byte r = (byte)(v + 1);
            bool halfCarry = (v & 0x0F) == 0x0F;
            bool overflow = v == 0x7F;
            SetIncrementFlags(r, halfCarry, overflow, isSub: false);
            return r;
        }

        /// <summary>
        /// Takes one from a byte and sets the flags of DEC; C is preserved.
        /// </summary>
        /// <param name="v">
        /// The value.
        /// </param>
        /// <returns>
        /// The value minus one.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte AluDec8(byte v)
        {
            byte r = (byte)(v - 1);
            bool halfCarry = (v & 0x0F) == 0;
            bool overflow = v == 0x80;
            SetIncrementFlags(r, halfCarry, overflow, isSub: true);
            return r;
        }

        /// <summary>
        /// Runs AND: sets S, Z, P (parity), H = 1, N = 0, C = 0, and X and U from the result.
        /// </summary>
        /// <param name="a">
        /// The accumulator.
        /// </param>
        /// <param name="b">
        /// The other operand.
        /// </param>
        /// <returns>
        /// The result.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte AluAnd(byte a, byte b)
        {
            byte r = (byte)(a & b);
            SetLogicFlags(r);
            _regs.State.F |= Z80Flags.H;   // AND sets H
            return r;
        }

        /// <summary>
        /// Runs XOR: sets S, Z, P (parity), H = 0, N = 0, C = 0, and X and U from the result.
        /// </summary>
        /// <param name="a">
        /// The accumulator.
        /// </param>
        /// <param name="b">
        /// The other operand.
        /// </param>
        /// <returns>
        /// The result.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte AluXor(byte a, byte b)
        {
            byte r = (byte)(a ^ b);
            SetLogicFlags(r);
            return r;
        }

        /// <summary>
        /// Runs OR: sets S, Z, P (parity), H = 0, N = 0, C = 0, and X and U from the result.
        /// </summary>
        /// <param name="a">
        /// The accumulator.
        /// </param>
        /// <param name="b">
        /// The other operand.
        /// </param>
        /// <returns>
        /// The result.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte AluOr(byte a, byte b)
        {
            byte r = (byte)(a | b);
            SetLogicFlags(r);
            return r;
        }
    }
}
