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
    /// Z80-specific flag-computation helpers. The Z80 has a richer flag set
    /// than the 8080 — N (add/sub), P/V (parity OR overflow depending on
    /// instruction family), and X/U (undocumented copies of result bits 3
    /// and 5) all need separate bookkeeping. Getting these right is the
    /// difference between a CPU that boots CP/M and one that passes zexall.
    /// </summary>
    public partial class Z80Instructionset
    {
        /// <summary>Parity lookup — byte index, value 1 when the byte has an even number of 1 bits.</summary>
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
        /// Apply the standard SZ53P flag set (Sign / Zero / bits 5+3 / Parity)
        /// from an 8-bit result. Used by AND / OR / XOR / CP-like operations
        /// where N = 0 and the P/V flag is parity (not overflow).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetFlags_SZ53P(byte result)
        {
            Z80Flags f = Z80Flags.None;
            if ((result & 0x80) != 0) f |= Z80Flags.S;
            if (result == 0) f |= Z80Flags.Z;
            if ((result & 0x08) != 0) f |= Z80Flags.X;
            if ((result & 0x20) != 0) f |= Z80Flags.U;
            if (s_parity[result] == 1) f |= Z80Flags.P;
            _regs.State.F = f;
        }

        /// <summary>Apply SZ53 + N (no carry/parity) — used by INR / DCR where C is preserved but everything else is derived from the result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetFlags_SZ53_Preserve_C(byte result, bool halfCarry, bool overflow, bool isSub)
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
        /// Compute flags after an 8-bit ADD / ADC. Sets S/Z/H/P (overflow) /
        /// N=0 / C / X / U correctly for ADD and ADC (where carry-in is either
        /// 0 or the current C flag).
        /// </summary>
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

        /// <summary>Compute flags after an 8-bit SUB / SBC / CP. Sets S/Z/H/P (overflow) / N=1 / C / X / U.</summary>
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

        /// <summary>Flag update for ADD HL,rp (16-bit add). Only H and C and N change; S/Z/P preserved. Sets X/U from the high byte of the result.</summary>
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

        /// <summary>INR 8-bit — increment with flag update; carry is preserved.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte AluInc8(byte v)
        {
            byte r = (byte)(v + 1);
            bool halfCarry = (v & 0x0F) == 0x0F;
            bool overflow = v == 0x7F;
            SetFlags_SZ53_Preserve_C(r, halfCarry, overflow, isSub: false);
            return r;
        }

        /// <summary>DCR 8-bit — decrement with flag update; carry is preserved.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte AluDec8(byte v)
        {
            byte r = (byte)(v - 1);
            bool halfCarry = (v & 0x0F) == 0;
            bool overflow = v == 0x80;
            SetFlags_SZ53_Preserve_C(r, halfCarry, overflow, isSub: true);
            return r;
        }

        /// <summary>AND — sets S/Z/P (parity) / H=1 / N=0 / C=0 / X+U from result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte AluAnd(byte a, byte b)
        {
            byte r = (byte)(a & b);
            SetFlags_SZ53P(r);
            _regs.State.F |= Z80Flags.H;   // AND sets H
            return r;
        }

        /// <summary>XOR — sets S/Z/P (parity) / H=0 / N=0 / C=0 / X+U from result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte AluXor(byte a, byte b)
        {
            byte r = (byte)(a ^ b);
            SetFlags_SZ53P(r);
            return r;
        }

        /// <summary>OR — sets S/Z/P (parity) / H=0 / N=0 / C=0 / X+U from result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte AluOr(byte a, byte b)
        {
            byte r = (byte)(a | b);
            SetFlags_SZ53P(r);
            return r;
        }
    }
}
