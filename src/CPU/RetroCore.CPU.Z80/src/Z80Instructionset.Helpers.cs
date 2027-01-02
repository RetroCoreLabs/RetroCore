//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Z80
{
    public partial class Z80Instructionset
    {
        // ── 16-bit register-pair accessors ──────────────────────────────────
        // Z80 register pairs map to pairs of 8-bit fields inside CpuStateZ80.
        // These helpers keep the handler code compact without sacrificing the
        // dual-surface property: every read/write still lands on the packed
        // struct fields.

        /// <summary>
        /// Read the BC register pair as a 16-bit value (B high, C low).
        /// </summary>
        internal ushort BC
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (ushort)((_regs.State.B << 8) | _regs.State.C);
        }

        /// <summary>
        /// Read the DE register pair as a 16-bit value (D high, E low).
        /// </summary>
        internal ushort DE
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (ushort)((_regs.State.D << 8) | _regs.State.E);
        }

        /// <summary>
        /// Read the HL register pair as a 16-bit value (H high, L low). The default Z80 memory pointer.
        /// </summary>
        internal ushort HL
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (ushort)((_regs.State.H << 8) | _regs.State.L);
        }

        /// <summary>
        /// Write the BC register pair.
        /// </summary>
        /// <param name="value">
        /// B in the high byte, C in the low one.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetBC(ushort value)
        {
            _regs.State.B = (byte)(value >> 8);
            _regs.State.C = (byte)(value & 0xFF);
        }

        /// <summary>
        /// Write the DE register pair.
        /// </summary>
        /// <param name="value">
        /// D in the high byte, E in the low one.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetDE(ushort value)
        {
            _regs.State.D = (byte)(value >> 8);
            _regs.State.E = (byte)(value & 0xFF);
        }

        /// <summary>
        /// Write the HL register pair.
        /// </summary>
        /// <param name="value">
        /// H in the high byte, L in the low one.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetHL(ushort value)
        {
            _regs.State.H = (byte)(value >> 8);
            _regs.State.L = (byte)(value & 0xFF);
        }

        // ── Stack primitives (little-endian push / pop) ────────────────────

        /// <summary>
        /// Push a 16-bit word onto the Z80 stack. SP decrements by 2; high byte written first at SP-1, low byte at SP-2
        /// — matches silicon push order.
        /// </summary>
        /// <param name="value">
        /// The word.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void PushWord(ushort value)
        {
            _regs.State.SP--;
            _bus.WriteMemory(_regs.State.SP, (byte)(value >> 8));       // high byte at SP-1
            _regs.State.SP--;
            _bus.WriteMemory(_regs.State.SP, (byte)(value & 0xFF));     // low byte at SP-2
        }

        /// <summary>
        /// Pop a 16-bit word off the Z80 stack. Reads low byte at SP, high byte at SP+1, then increments SP by 2.
        /// </summary>
        /// <returns>
        /// The word.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal ushort PopWord()
        {
            byte lo = _bus.ReadMemory(_regs.State.SP);
            _regs.State.SP++;
            byte hi = _bus.ReadMemory(_regs.State.SP);
            _regs.State.SP++;
            return (ushort)((hi << 8) | lo);
        }
    }
}
