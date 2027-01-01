//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Copyright Ronny Hansen 2021
// Implementation of 6809 8-bit accumulator and memory instructions (DS Table 4, page 27)
//
// Sources:
//   MAN  Motorola, MC6809-MC6809E Microprocessor Programming Manual, M6809PM(AD), 1981
//   DS   Motorola, MC6809 data sheet, DS9845-R2, 1983
//   DSE  Motorola, MC6809E data sheet
//
// What an instruction does and how it sets each flag: MAN Appendix A, one page for each name.
//   ADC A-4, ADD A-5, AND A-7, ASL A-9, ASR A-10, BIT A-18, CLR A-31, CMP A-32, COM A-34, DAA A-36, DEC A-37,
//   EOR A-38, INC A-40, LD A-43, LSL A-46, LSR A-47, MUL A-48, NEG A-49, OR A-51, ROL A-57, ROR A-58, SBC A-61,
//   ST A-63, SUB A-65, TST A-72.
// Which bytes are read and written, and in which order: DSE Figure 17, sheet 5. An instruction that changes
// memory reads the byte once and writes it once. CLR reads before it writes; TST only reads.
//
// H after CMP, NEG, SBC, SUB, ASL and ASR: the manual calls it undefined. These instructions leave H as it was.
//
// A name without A or B at its end works on memory, the other two on the accumulator. The work and the flags are in
// one helper for all three (MC6809Instructionset.Helpers.cs).

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Implementation of 8-bit accumulator and memory instructions.
    /// </summary>
    public partial class MC6809Instructionset
    {
        /// <summary>
        /// Add memory to accumulator with carry
        /// </summary>
        public void ADCA()
        {
            _regs.State.A = Add8(_regs.State.A, Fetch(), CarryIn);
        }

        /// <summary>
        /// Add memory to accumulator with carry
        /// </summary>
        public void ADCB()
        {
            _regs.State.B = Add8(_regs.State.B, Fetch(), CarryIn);
        }

        /// <summary>
        /// Add memory to accumulator
        /// </summary>
        public void ADDA()
        {
            _regs.State.A = Add8(_regs.State.A, Fetch(), 0);
        }

        /// <summary>
        /// Add memory to accumulator
        /// </summary>
        public void ADDB()
        {
            _regs.State.B = Add8(_regs.State.B, Fetch(), 0);
        }

        /// <summary>
        /// And memory with accumulator
        /// </summary>
        public void ANDA()
        {
            _regs.State.A = Logic(_regs.State.A & Fetch());
        }

        /// <summary>
        /// And memory with accumulator
        /// </summary>
        public void ANDB()
        {
            _regs.State.B = Logic(_regs.State.B & Fetch());
        }

        /// <summary>
        /// Arithmetic shift of memory right
        /// </summary>
        public void ASR()
        {
            byte operand = Fetch();
            Store(ShiftRight(operand, operand & 0x80));
        }

        /// <summary>
        /// Arithmetic shift of accumulator A
        /// </summary>
        public void ASRA()
        {
            _regs.State.A = ShiftRight(_regs.State.A, _regs.State.A & 0x80);
        }

        /// <summary>
        /// Arithmetic shift of accumulator B
        /// </summary>
        public void ASRB()
        {
            _regs.State.B = ShiftRight(_regs.State.B, _regs.State.B & 0x80);
        }

        /// <summary>
        /// Bit Test Accumulator A with Memory Byte Value
        /// </summary>
        public void BITA()
        {
            Logic(_regs.State.A & Fetch());
        }

        /// <summary>
        /// Bit Test Accumulator B with Memory Byte Value
        /// </summary>
        public void BITB()
        {
            Logic(_regs.State.B & Fetch());
        }

        /// <summary>
        /// Clear memory location.
        /// This instruction clears (sets to zero) the byte in memory at the Effective Address specified by the operand.
        /// </summary>
        public void CLR()
        {
            // The manual has the byte read first (A-31: "Note that the EA is read during this operation"). On a chip's
            // register that read can have an effect of its own.
            Fetch();
            Store(Clear());
        }

        /// <summary>
        /// Clear accumulator A
        /// </summary>
        public void CLRA()
        {
            _regs.State.A = Clear();
        }

        /// <summary>
        /// Clear accumulator B
        /// </summary>
        public void CLRB()
        {
            _regs.State.B = Clear();
        }

        /// <summary>
        /// Compare memory from accumulator A
        /// </summary>
        public void CMPA()
        {
            Subtract8(_regs.State.A, Fetch(), 0);
        }

        /// <summary>
        /// Compare memory from accumulator B
        /// </summary>
        public void CMPB()
        {
            Subtract8(_regs.State.B, Fetch(), 0);
        }

        /// <summary>
        /// Complement memory location
        /// </summary>
        public void COM()
        {
            Store(Complement(Fetch()));
        }

        /// <summary>
        /// Complement accumulator A
        /// </summary>
        public void COMA()
        {
            _regs.State.A = Complement(_regs.State.A);
        }

        /// <summary>
        /// Complement accumulator B
        /// </summary>
        public void COMB()
        {
            _regs.State.B = Complement(_regs.State.B);
        }

        /// <summary>
        /// Decimal adjust A accumulator: makes the sum that ADDA or ADCA left of two BCD bytes a BCD byte again.
        /// </summary>
        /// <remarks>
        /// <para>The correction is 6 or 0 for each digit (A-36). The low digit gets 6 after a carry out of bit 3 or when it
        /// is above 9. The high digit gets 6 after a carry out of bit 7, when it is above 9, or when it is 9 and the low
        /// digit is above 9, because the low digit's correction then carries into it.</para>
        /// <para>Page A-36 prints "C = 1" as the first condition of the low digit too. That must be H: page 1-5, and DS
        /// page 6, say DAA uses H, and with C the sum 90 + 90 would give 86 and not the 80 the same page promises.</para>
        /// <para>C is set if the correction carries or if C was set before; it is never cleared by DAA when it was set.
        /// H is not affected. V: A-36 calls it undefined, Table D-1 (page D-3) prints 0. It is cleared here.</para>
        /// </remarks>
        public void DAA()
        {
            int sum = _regs.State.A;
            int low = sum & 0x0F;
            int high = sum >> 4;
            bool carry = CheckFlag(CCFlags.C);

            int correction = 0;
            if (CheckFlag(CCFlags.H) || low > 9) correction = 0x06;
            if (carry || high > 9 || (high > 8 && low > 9)) correction |= 0x60;

            sum += correction;
            _regs.State.A = Logic(sum);
            SetFlag(CCFlags.C, carry || sum > 0xFF);
        }

        /// <summary>
        /// Decrement memory location
        /// </summary>
        public void DEC()
        {
            Store(Decrement(Fetch()));
        }

        /// <summary>
        /// Decrement accumulator A
        /// </summary>
        public void DECA()
        {
            _regs.State.A = Decrement(_regs.State.A);
        }

        /// <summary>
        /// Decrement accumulator B
        /// </summary>
        public void DECB()
        {
            _regs.State.B = Decrement(_regs.State.B);
        }

        /// <summary>
        /// Exclusive or memory with accumulator
        /// </summary>
        public void EORA()
        {
            _regs.State.A = Logic(_regs.State.A ^ Fetch());
        }

        /// <summary>
        /// Exclusive or memory with accumulator
        /// </summary>
        public void EORB()
        {
            _regs.State.B = Logic(_regs.State.B ^ Fetch());
        }

        /// <summary>
        /// Increment memory location
        /// </summary>
        public void INC()
        {
            Store(Increment(Fetch()));
        }

        /// <summary>
        /// Increment accumulator A
        /// </summary>
        public void INCA()
        {
            _regs.State.A = Increment(_regs.State.A);
        }

        /// <summary>
        /// Increment accumulator B
        /// </summary>
        public void INCB()
        {
            _regs.State.B = Increment(_regs.State.B);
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
            Store(ShiftLeft(Fetch(), 0));
        }

        /// <summary>
        /// Logical shift left A accumulator
        /// </summary>
        public void LSLA()
        {
            _regs.State.A = ShiftLeft(_regs.State.A, 0);
        }

        /// <summary>
        /// Logical shift left B accumulator
        /// </summary>
        public void LSLB()
        {
            _regs.State.B = ShiftLeft(_regs.State.B, 0);
        }

        /// <summary>
        /// Logical shift right memory location
        /// </summary>
        public void LSR()
        {
            Store(ShiftRight(Fetch(), 0));
        }

        /// <summary>
        /// Logical shift right accumulator A
        /// </summary>
        public void LSRA()
        {
            _regs.State.A = ShiftRight(_regs.State.A, 0);
        }

        /// <summary>
        /// Logical shift right accumulator B
        /// </summary>
        public void LSRB()
        {
            _regs.State.B = ShiftRight(_regs.State.B, 0);
        }

        /// <summary>
        /// Unsigned multiply (A x B => D).
        /// </summary>
        public void MUL()
        {
            int product = _regs.State.A * _regs.State.B;
            _regs.D = (ushort)product;

            // C is bit 7 of the low byte, so that MUL, ADCA #0 rounds the high byte (A-48). N and V are not affected.
            SetFlag(CCFlags.Z, product == 0);
            SetFlag(CCFlags.C, (product & 0x80) != 0);
        }

        /// <summary>
        /// Negate memory
        /// </summary>
        public void NEG()
        {
            // NEG is 0 - M, and every flag follows that subtraction for every operand (A-49). $80 negates to $80 itself: the
            // value does not change, but N, V and C are set and Z is cleared, as for any other operand.
            //
            // NitrOS-9 depends on it. Its RBF works out "bytes left in the sector buffer" as NEGB / SBCA #$FF with the
            // buffer offset in B. When NEG of $80 left C as it was, 128 became 384, RBF copied 256 bytes past its
            // 256-byte buffer, and the MOOH Level 2 boot loaded half of CMDS/utilpak1 (instruction trace, 2026-10-21).
            Store(Subtract8(0, Fetch(), 0));
        }

        /// <summary>
        /// Negate accumulator A
        /// </summary>
        public void NEGA()
        {
            _regs.State.A = Subtract8(0, _regs.State.A, 0);
        }

        /// <summary>
        /// Negate accumulator B
        /// </summary>
        public void NEGB()
        {
            _regs.State.B = Subtract8(0, _regs.State.B, 0);
        }

        /// <summary>
        /// Or memory with accumulator
        /// </summary>
        public void ORA()
        {
            _regs.State.A = Logic(_regs.State.A | Fetch());
        }

        /// <summary>
        /// Or memory with accumulator
        /// </summary>
        public void ORB()
        {
            _regs.State.B = Logic(_regs.State.B | Fetch());
        }

        /// <summary>
        /// Rotate memory left
        /// </summary>
        public void ROL()
        {
            Store(ShiftLeft(Fetch(), (int)CarryIn));
        }

        /// <summary>
        /// Rotate accumulator A left
        /// </summary>
        public void ROLA()
        {
            _regs.State.A = ShiftLeft(_regs.State.A, (int)CarryIn);
        }

        /// <summary>
        /// Rotate accumulator B left
        /// </summary>
        public void ROLB()
        {
            _regs.State.B = ShiftLeft(_regs.State.B, (int)CarryIn);
        }

        /// <summary>
        /// Rotate memory right
        /// </summary>
        public void ROR()
        {
            Store(ShiftRight(Fetch(), (int)CarryIn << 7));
        }

        /// <summary>
        /// Rotate accumulator A right
        /// </summary>
        public void RORA()
        {
            _regs.State.A = ShiftRight(_regs.State.A, (int)CarryIn << 7);
        }

        /// <summary>
        /// Rotate accumulator B right
        /// </summary>
        public void RORB()
        {
            _regs.State.B = ShiftRight(_regs.State.B, (int)CarryIn << 7);
        }

        /// <summary>
        /// Subtract memory from accumulator with borrow
        /// </summary>
        public void SBCA()
        {
            _regs.State.A = Subtract8(_regs.State.A, Fetch(), CarryIn);
        }

        /// <summary>
        /// Subtract memory from accumulator with borrow
        /// </summary>
        public void SBCB()
        {
            _regs.State.B = Subtract8(_regs.State.B, Fetch(), CarryIn);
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
            _regs.State.A = Subtract8(_regs.State.A, Fetch(), 0);
        }

        /// <summary>
        /// Subtract memory from accumulator B
        /// </summary>
        public void SUBB()
        {
            _regs.State.B = Subtract8(_regs.State.B, Fetch(), 0);
        }

        /// <summary>
        /// Test memory location
        /// </summary>
        public void TST()
        {
            Logic(Fetch());
        }

        /// <summary>
        /// Test accumulator A
        /// </summary>
        public void TSTA()
        {
            Logic(_regs.State.A);
        }

        /// <summary>
        /// Test accumulator B
        /// </summary>
        public void TSTB()
        {
            Logic(_regs.State.B);
        }

    }
}
