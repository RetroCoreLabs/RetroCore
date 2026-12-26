//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// Flag-update helpers shared by every ALU handler. Ported from legacy
    /// <c>Emulated.HW\MOS\CPU\MOS6502\Registers.cs</c> <c>SetReg / SetA / SetX / SetY</c>
    /// so handler bodies stay byte-for-byte identical to the legacy port.
    /// </summary>
    public partial class MOS6502Instructionset
    {
        /// <summary>Update N and Z flags from <paramref name="value"/>. N mirrors bit 7, Z is set when the byte is zero.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetZN(byte value)
        {
            _regs.State.Z = (value == 0);
            _regs.State.N = (value & 0x80) != 0;
        }

        /// <summary>Assign <paramref name="value"/> to A and update N / Z flags.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetA(int value)
        {
            byte b = (byte)value;
            _regs.State.A = b;
            SetZN(b);
        }

        /// <summary>Assign <paramref name="value"/> to X and update N / Z flags.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetX(int value)
        {
            byte b = (byte)value;
            _regs.State.X = b;
            SetZN(b);
        }

        /// <summary>Assign <paramref name="value"/> to Y and update N / Z flags.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetY(int value)
        {
            byte b = (byte)value;
            _regs.State.Y = b;
            SetZN(b);
        }
    }
}
