//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Copyright Ronny Hansen 2021
// Implementation of 6809 16-bit accumulator and memory instructions
//
// Finished November 2021
//
// Reference: Motorola 6809 and Hitachi 6309 Programming Reference (Darren Atkinson)
//   https://colorcomputerarchive.com/repo/Documents/Books/Motorola%206809%20and%20Hitachi%206309%20Programming%20Reference%20(Darren%20Atkinson).pdf
//
// Table 5 - page 27 in MC6809.pdf.
// NOTE: D may be pushed (pulled) to stack with either PSHS, PSHU (PULS, PULU) instructions.

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Implementation of 16-bit accumulator and memory instructions.
    /// Table 5 - page 27 in MC6809.pdf.
    /// NOTE: D may be pushed (pulled) to stack with either PSHS, PSHU (PULS, PULU) instructions.
    /// </summary>
    public partial class MC6809Instructionset
    {
        /// <summary>
        /// Add memory to D accumulator.
        ///
        /// These instructions add the contents of a double-byte value in memory with one of the 16-bit
        /// accumulators (D, W). The 16-bit result is placed back into the specified accumulator.
        /// </summary>
        public void ADDD()
        {
            ushort mem = FetchW();

            uint arg = (uint)((_regs.State.A << 8) | _regs.State.B);
            uint res = arg + mem;

            // The Carry flag is set if a carry out of bit 15 occurred; cleared otherwise.
            SetFlag(CCFlags.C, (res & 0x10000) != 0);

            // The Overflow flag — branch-free carry-chain form on bit 15
            // (a^b^result^(result>>1)), matching the 8-bit handlers. The earlier
            // `>> 8` form tested the wrong bit for a 16-bit add and broke V.
            SetFlag(CCFlags.V, ((arg ^ mem ^ res ^ (res >> 1)) & 0x8000) != 0);

            ushort d = (ushort)res;
            // Write the result back through the A:B pair (D property wrapper would do the same
            // split, but direct field writes are one fewer cast per call on the hot path).
            _regs.State.A = (byte)(d >> 8);
            _regs.State.B = (byte)(d & 0xFF);
            SetNZW(d);
        }

        /// <summary>
        /// Compare memory from D accumulator
        /// </summary>
        public void CMPD()
        {
            DoCMPW((ushort)((_regs.State.A << 8) | _regs.State.B));
        }

        /// <summary>
        /// Load D accumulator from memory
        /// </summary>
        public void LDD()
        {
            ushort d = FetchW();
            _regs.State.A = (byte)(d >> 8);
            _regs.State.B = (byte)(d & 0xFF);

            ClearFlag(CCFlags.V);
            SetNZW(d);
        }

        /// <summary>
        /// Sign Extend the 8-bit Value in B to a 16-bit Value in D.
        /// </summary>
        public void SEX()
        {
            SetNZ(_regs.State.B);
            _regs.State.A = (byte)(CheckFlag(CCFlags.N) ? 0xFF : 0);
        }

        /// <summary>
        /// Store D accumulator to memory
        /// </summary>
        public void STD()
        {
            ushort d = (ushort)((_regs.State.A << 8) | _regs.State.B);
            StoreW(d);

            ClearFlag(CCFlags.V);
            SetNZW(d);
        }

        /// <summary>
        /// Subtract memory from D accumulator
        /// </summary>
        public void SUBD()
        {
            ushort mem = FetchW();
            ushort d = (ushort)((_regs.State.A << 8) | _regs.State.B);
            int tmp = d - mem;

            // The Carry flag is set if a carry out of bit 15 occurred; cleared otherwise.
            SetFlag(CCFlags.C, (tmp & 0x10000) != 0);

            // The Overflow flag — branch-free carry-chain form on bit 15
            // (a^b^result^(result>>1)), matching the 8-bit subtract handler. The
            // earlier `>> 8` form tested the wrong bit for a 16-bit subtract and
            // broke V (and every signed 16-bit branch after SUBD).
            SetFlag(CCFlags.V, ((d ^ mem ^ tmp ^ (tmp >> 1)) & 0x8000) != 0);

            _regs.State.A = (byte)((tmp >> 8) & 0xFF);
            _regs.State.B = (byte)(tmp & 0xFF);
            SetNZW((ushort)tmp);
        }
    }
}
