//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Copyright Ronny Hansen 2021
// Implementation of 6809 16-bit accumulator and memory instructions (DS Table 5, page 27)
//
// Sources:
//   MAN  Motorola, MC6809-MC6809E Microprocessor Programming Manual, M6809PM(AD), 1981
//   DS   Motorola, MC6809 data sheet, DS9845-R2, 1983
//   DSE  Motorola, MC6809E data sheet
//
// What an instruction does and how it sets each flag: MAN Appendix A.
//   ADDD A-6, CMPD A-33, LDD A-44, SEX A-62, STD A-64, SUBD A-66.
// The high byte is read first, then the low byte (DSE Figure 17, sheet 5). H is not affected by any of them.
// NOTE: D may be pushed (pulled) to stack with either PSHS, PSHU (PULS, PULU) instructions.

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Implementation of 16-bit accumulator and memory instructions.
    /// NOTE: D may be pushed (pulled) to stack with either PSHS, PSHU (PULS, PULU) instructions.
    /// </summary>
    public partial class MC6809Instructionset
    {
        /// <summary>
        /// Add memory to D accumulator
        /// </summary>
        public void ADDD()
        {
            _regs.D = Add16(_regs.D, FetchW());
        }

        /// <summary>
        /// Compare memory from D accumulator
        /// </summary>
        public void CMPD()
        {
            Subtract16(_regs.D, FetchW());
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
            ushort extended = (ushort)(sbyte)_regs.State.B;
            _regs.D = extended;

            // V stays as it was: A-62 says "not affected", and page 1-5 names Appendix A as the place that tells what an
            // instruction does to the flags. Table D-1 (page D-4) and DS page 32 print 0 for V.
            SetNZW(extended);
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
            _regs.D = Subtract16(_regs.D, FetchW());
        }
    }
}
