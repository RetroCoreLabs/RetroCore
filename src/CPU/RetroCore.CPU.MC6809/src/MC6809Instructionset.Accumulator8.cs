//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Copyright Ronny Hansen 2021
// Implementation of 6809 8-bit accumulator and memory instructions
//
// Finished November 2021
//
// Reference: Motorola 6809 and Hitachi 6309 Programming Reference (Darren Atkinson)
//   https://colorcomputerarchive.com/repo/Documents/Books/Motorola%206809%20and%20Hitachi%206309%20Programming%20Reference%20(Darren%20Atkinson).pdf
//
// Table 4 - page 27 in MC6809.pdf
//
// Handler layout: each mnemonic has up to three entry points — a memory
// variant (`OP`) that fetches / stores through the current effective
// address, and two accumulator variants (`OPA` and `OPB`). All variants
// share a common `DoXXX(ref byte inout)` helper so flag semantics stay
// identical across the operand forms. The memory variant calls
// <see cref="Fetch"/> before the helper and <see cref="Store"/> after it;
// the accumulator variants pass `ref _regs.State.A` or `ref _regs.State.B`
// directly so there's no extra temporary.

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Implementation of 8-bit accumulator and memory instructions.
    /// Table 4 - page 27 in MC6809.pdf.
    /// </summary>
    public partial class MC6809Instructionset
    {
        /// <summary>
        /// Add memory to accumulator with carry
        /// </summary>
        public void ADCA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Add memory to accumulator with carry
        /// </summary>
        public void ADCB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Add memory to accumulator
        /// </summary>
        public void ADDA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Add memory to accumulator
        /// </summary>
        public void ADDB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// And memory with accumulator
        /// </summary>
        public void ANDA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// And memory with accumulator
        /// </summary>
        public void ANDB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Arithmetic shift of accumulator or memory right
        /// </summary>
        public void ASR()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Arithmetic shift of accumulator A
        /// </summary>
        public void ASRA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Arithmetic shift of accumulator B
        /// </summary>
        public void ASRB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Bit Test Accumulator A with Memory Byte Value
        /// </summary>
        public void BITA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Bit Test Accumulator B with Memory Byte Value
        /// </summary>
        public void BITB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Clear memory location.
        /// This instruction clears (sets to zero) the byte in memory at the Effective Address specified by the operand.
        /// </summary>
        public void CLR()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Clear accumulator A
        /// </summary>
        public void CLRA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Clear accumulator B
        /// </summary>
        public void CLRB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Compare memory from accumulator A
        /// </summary>
        public void CMPA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Compare memory from accumulator B
        /// </summary>
        public void CMPB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Complement memory location
        /// </summary>
        public void COM()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Complement accumulator A
        /// </summary>
        public void COMA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Complement accumulator B
        /// </summary>
        public void COMB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Decimal adjust A accumulator.
        ///
        /// The DAA instruction is used after performing an 8-bit addition of Binary Coded Decimal values using either the ADDA or ADCA instructions.
        /// DAA adjusts the value resulting from the binary addition in accumulator A so that it contains the desired BCD result instead.
        ///
        /// The Carry flag is also updated to properly reflect BCD addition.
        /// </summary>
        public void DAA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Decrement memory location
        /// </summary>
        public void DEC()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Decrement accumulator A
        /// </summary>
        public void DECA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Decrement accumulator B
        /// </summary>
        public void DECB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Exclusive or memory with accumulator
        /// </summary>
        public void EORA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Exclusive or memory with accumulator
        /// </summary>
        public void EORB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Increment memory location
        /// </summary>
        public void INC()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Increment accumulator A
        /// </summary>
        public void INCA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Increment accumulator B
        /// </summary>
        public void INCB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Load accumulator from memory
        /// </summary>
        public void LDA()
        {
            _regs.State.A = Fetch();

            ClearFlag(CCFlags.V);
            SetNZ(_regs.State.A);
        }

        /// <summary>
        /// Load accumulator from memory
        /// </summary>
        public void LDB()
        {
            _regs.State.B = Fetch();

            ClearFlag(CCFlags.V);
            SetNZ(_regs.State.B);
        }

        /// <summary>
        /// Arithmetic shift memory left (LSL / ASL — same encoding on the 6809).
        /// </summary>
        public void ASL()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Logical shift left A accumulator
        /// </summary>
        public void LSLA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Logical shift left B accumulator
        /// </summary>
        public void LSLB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Logical shift right memory location
        /// </summary>
        public void LSR()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Logical shift right accumulator A
        /// </summary>
        public void LSRA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Logical shift right accumulator B
        /// </summary>
        public void LSRB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Unsigned multiply (A x B => D).
        /// </summary>
        public void MUL()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Negate memory
        /// </summary>
        public void NEG()
        {
            // NEG is 0 - M, and every flag follows that subtraction for every operand (Motorola MC6809 datasheet,
            // NEG: N = bit 7 of the result, Z = result zero, V = set if the operand was $80, C = set if a borrow is
            // generated, which is every operand except 0).
            //
            // An operand of $80 negates to $80 itself, so the value does not change, but its flags still do: N = 1,
            // Z = 0, V = 1, C = 1. This used to return early after setting only V, leaving C, N and Z from the previous
            // instruction. NitrOS-9 RBF computes "bytes left in the sector buffer" as NEGB / SBCA #$FF with the buffer
            // offset in B; at offset $80 the stale C turned 128 into 384, RBF copied 256 bytes past its 256-byte buffer,
            // and the MOOH Level 2 boot loaded half of CMDS/utilpak1 (found with an instruction trace, 2026-10-21).
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Negate accumulator A
        /// </summary>
        public void NEGA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Negate accumulator B
        /// </summary>
        public void NEGB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Or memory with accumulator
        /// </summary>
        public void ORA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Or memory with accumulator
        /// </summary>
        public void ORB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Rotate accumulator or memory left
        /// </summary>
        public void ROL()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Rotate accumulator or memory left
        /// </summary>
        public void ROLA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Rotate accumulator or memory left
        /// </summary>
        public void ROLB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Rotate memory right
        /// </summary>
        public void ROR()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Rotate accumulator A right
        /// </summary>
        public void RORA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Rotate accumulator B right
        /// </summary>
        public void RORB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Subtract memory from accumulator with borrow
        /// </summary>
        public void SBCA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Subtract memory from accumulator with borrow
        /// </summary>
        public void SBCB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Store accumulator to memory
        /// </summary>
        public void STA()
        {
            Store(_regs.State.A);

            ClearFlag(CCFlags.V);
            SetNZ(_regs.State.A);
        }

        /// <summary>
        /// Store accumulator to memory
        /// </summary>
        public void STB()
        {
            Store(_regs.State.B);

            ClearFlag(CCFlags.V);
            SetNZ(_regs.State.B);
        }

        /// <summary>
        /// Subtract memory from accumulator A
        /// </summary>
        public void SUBA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Subtract memory from accumulator B
        /// </summary>
        public void SUBB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Test memory location
        /// </summary>
        public void TST()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Test accumulator A
        /// </summary>
        public void TSTA()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

        /// <summary>
        /// Test accumulator B
        /// </summary>
        public void TSTB()
        {
            throw new NotImplementedException("to be written from Motorola's manual");
        }

    }
}
