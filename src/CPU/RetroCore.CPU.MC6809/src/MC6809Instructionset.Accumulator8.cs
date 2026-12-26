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
            DoADC(ref _regs.State.A);
        }

        /// <summary>
        /// Add memory to accumulator with carry
        /// </summary>
        public void ADCB()
        {
            DoADC(ref _regs.State.B);
        }

        /// <summary>
        /// These instructions add the contents of a byte in memory plus the contents of the Carry
        /// flag with either Accumulator A or B. The 8-bit result is placed back into the specified accumulator.
        /// </summary>
        /// <param name="inout">Accumulator to update in place.</param>
        private void DoADC(ref byte inout)
        {
            byte mem = Fetch();

            ushort outW = (ushort)(inout + mem + (CheckFlag(CCFlags.C) ? 1 : 0));

            // Calculate CC register "Half carry".
            byte tmpB = (byte)((inout & 0x0f) + (mem & 0x0f) + (CheckFlag(CCFlags.C) ? 1 : 0));
            // The Half-Carry flag is set if a carry into bit 4 occurred; cleared otherwise.
            SetFlag(CCFlags.H, BitTest(tmpB, 4));

            // The Overflow flag is set if an overflow occurred; cleared otherwise.
            SetFlag(CCFlags.V, BitTest((byte)(inout ^ mem ^ outW ^ (outW >> 1)), 7));

            // The Carry flag is set if a carry out of bit 7 occurred; cleared otherwise.
            SetFlag(CCFlags.C, BitTestW(outW, 8));

            // Set calculated sum.
            inout = (byte)outW;

            SetNZ(inout);
        }

        /// <summary>
        /// Add memory to accumulator
        /// </summary>
        public void ADDA()
        {
            DoADD(ref _regs.State.A);
        }

        /// <summary>
        /// Add memory to accumulator
        /// </summary>
        public void ADDB()
        {
            DoADD(ref _regs.State.B);
        }

        /// <summary>
        /// These instructions add the contents of a byte in memory with one of the 8-bit
        /// accumulators (A, B, E, F). The 8-bit result is placed back into the specified accumulator.
        /// </summary>
        /// <param name="inout">Accumulator to update in place.</param>
        private void DoADD(ref byte inout)
        {
            byte mem = Fetch();
            ushort outW = (ushort)(inout + mem);

            // Calculate CC register "Half carry" (NO carry added for ADDA — only for ADCA).
            byte tmpB = (byte)((inout & 0x0f) + (mem & 0x0f));
            // The Half-Carry flag is set if a carry into bit 4 occurred; cleared otherwise.
            SetFlag(CCFlags.H, BitTest(tmpB, 4));

            // The Overflow flag is set if an overflow occurred; cleared otherwise.
            SetFlag(CCFlags.V, BitTest((byte)(inout ^ mem ^ outW ^ (outW >> 1)), 7));

            // The Carry flag is set if a carry out of bit 7 occurred; cleared otherwise.
            SetFlag(CCFlags.C, BitTestW(outW, 8));

            inout = (byte)outW;
            SetNZ(inout);
        }

        /// <summary>
        /// And memory with accumulator
        /// </summary>
        public void ANDA()
        {
            DoAND(ref _regs.State.A);
        }

        /// <summary>
        /// And memory with accumulator
        /// </summary>
        public void ANDB()
        {
            DoAND(ref _regs.State.B);
        }

        /// <summary>
        /// These instructions logically AND the contents of a byte in memory with either Accumulator A or B.
        /// The 8-bit result is then placed in the specified accumulator.
        /// </summary>
        /// <param name="inout">Accumulator to update in place.</param>
        private void DoAND(ref byte inout)
        {
            inout = (byte)(inout & Fetch());
            ClearFlag(CCFlags.V);
            SetNZ(inout);
        }

        /// <summary>
        /// Arithmetic shift of accumulator or memory right
        /// </summary>
        public void ASR()
        {
            byte input = Fetch();
            DoASR(ref input);
            Store(input);
        }

        /// <summary>
        /// Arithmetic shift of accumulator A
        /// </summary>
        public void ASRA()
        {
            DoASR(ref _regs.State.A);
        }

        /// <summary>
        /// Arithmetic shift of accumulator B
        /// </summary>
        public void ASRB()
        {
            DoASR(ref _regs.State.B);
        }

        /// <summary>
        /// These instructions arithmetically shift the contents of the A or B accumulator or a specified byte in memory to the right by one bit.
        /// Bit 0 is shifted into the Carry flag of the Condition Codes register. The value of bit 7 is not changed.
        ///
        /// CC_H - The affect on the Half-Carry flag is undefined for these instructions.
        /// CC_V - The Overflow flag is not affected by these instructions.
        /// </summary>
        /// <param name="inout">Byte to shift in place.</param>
        private void DoASR(ref byte inout)
        {
            // The Carry flag receives the value shifted out of bit 0.
            SetFlag(CCFlags.C, BitTest(inout, 0));

            // Do the shift, but keep bit 7.
            byte outV = (byte)((inout >> 1) | (inout & 0x80));
            inout = outV;

            // Set NZ flags.
            SetNZ(inout);
        }

        /// <summary>
        /// Bit Test Accumulator A with Memory Byte Value
        /// </summary>
        public void BITA()
        {
            DoBIT(_regs.State.A);
        }

        /// <summary>
        /// Bit Test Accumulator B with Memory Byte Value
        /// </summary>
        public void BITB()
        {
            DoBIT(_regs.State.B);
        }

        /// <summary>
        /// These instructions logically AND the contents of a byte in memory with either Accumulator A or B.
        /// The 8-bit result is tested to set or clear the appropriate flags in the CC register.
        /// Neither the accumulator nor the memory byte are modified.
        /// </summary>
        /// <param name="input">Accumulator value to AND against the fetched memory byte.</param>
        private void DoBIT(byte input)
        {
            byte tmpB = (byte)(input & Fetch());

            ClearFlag(CCFlags.V);
            SetNZ(tmpB);
        }

        /// <summary>
        /// Clear memory location.
        /// This instruction clears (sets to zero) the byte in memory at the Effective Address specified by the operand.
        /// </summary>
        public void CLR()
        {
            byte mem = Fetch();
            DoCLR(ref mem);
            Store(mem);
        }

        /// <summary>
        /// Clear accumulator A
        /// </summary>
        public void CLRA()
        {
            DoCLR(ref _regs.State.A);
        }

        /// <summary>
        /// Clear accumulator B
        /// </summary>
        public void CLRB()
        {
            DoCLR(ref _regs.State.B);
        }

        /// <summary>
        /// Load Zero into Accumulator/Memory and set CC flags.
        /// </summary>
        /// <param name="inout">Byte to zero in place.</param>
        private void DoCLR(ref byte inout)
        {
            // The Carry flag is cleared.
            ClearFlag(CCFlags.C);
            // The Negative flag is cleared.
            ClearFlag(CCFlags.N);
            // The Zero flag is set.
            SetFlag(CCFlags.Z, true);
            // The Overflow flag is cleared.
            ClearFlag(CCFlags.V);

            // CLR
            inout = 0;
        }

        /// <summary>
        /// Compare memory from accumulator A
        /// </summary>
        public void CMPA()
        {
            DoCMP(_regs.State.A);
        }

        /// <summary>
        /// Compare memory from accumulator B
        /// </summary>
        public void CMPB()
        {
            DoCMP(_regs.State.B);
        }

        /// <summary>
        /// These instructions subtract the contents of a byte in memory from the value contained in one of the 8-bit accumulators (A, B, E, F)
        /// and set the Condition Codes accordingly.
        ///
        /// Neither the memory byte nor the accumulator are modified.
        /// </summary>
        /// <param name="input">Accumulator value to compare against the fetched memory byte.</param>
        private void DoCMP(byte input)
        {
            byte mem = Fetch();
            int tmp = input - mem;

            // The Overflow flag is set if an overflow occurred; cleared otherwise.
            SetFlag(CCFlags.V, BitTest((byte)(input ^ mem ^ tmp ^ (tmp >> 1)), 7));

            // The Carry flag is set if a borrow into bit-7 was needed; cleared otherwise.
            SetFlag(CCFlags.C, BitTestW((ushort)tmp, 8));

            SetNZ((byte)tmp);
        }

        /// <summary>
        /// Complement memory location
        /// </summary>
        public void COM()
        {
            byte mem = Fetch();
            DoCOM(ref mem);
            Store(mem);
        }

        /// <summary>
        /// Complement accumulator A
        /// </summary>
        public void COMA()
        {
            DoCOM(ref _regs.State.A);
        }

        /// <summary>
        /// Complement accumulator B
        /// </summary>
        public void COMB()
        {
            DoCOM(ref _regs.State.B);
        }

        /// <summary>
        /// This instruction performs a ones-complement operation.
        /// </summary>
        /// <param name="inout">Byte to complement in place.</param>
        private void DoCOM(ref byte inout)
        {
            inout = (byte)~inout;

            // The Carry flag is always set.
            SetFlag(CCFlags.C, true);
            // The Overflow flag is always cleared.
            ClearFlag(CCFlags.V);

            SetNZ(inout);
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
            // Extract lower and upper nibbles from original A value.
            byte lsn = (byte)(_regs.State.A & 0x0F);
            byte msn = (byte)((_regs.State.A & 0xF0) >> 4);
            byte cf = 0;

            // Adjust lower nibble if > 9 or if half-carry set.
            if (CheckFlag(CCFlags.H) || lsn > 0x09)
                cf += 0x06;

            // Adjust upper nibble — THREE conditions.
            if (CheckFlag(CCFlags.C) || msn > 0x09 || (msn > 0x08 && lsn > 0x09))
                cf += 0x60;

            // Apply correction factor once.
            uint temp16 = (uint)(_regs.State.A + cf);

            // Set carry if result exceeds 8 bits (matches C reference: only sets, never clears).
            if (temp16 > 0xFF)
                SetFlag(CCFlags.C, true);

            _regs.State.A = (byte)temp16;
            SetNZ(_regs.State.A);
        }

        /// <summary>
        /// Decrement memory location
        /// </summary>
        public void DEC()
        {
            byte memByte = Fetch();
            DoDEC(ref memByte);
            Store(memByte);
        }

        /// <summary>
        /// Decrement accumulator A
        /// </summary>
        public void DECA()
        {
            DoDEC(ref _regs.State.A);
        }

        /// <summary>
        /// Decrement accumulator B
        /// </summary>
        public void DECB()
        {
            DoDEC(ref _regs.State.B);
        }

        /// <summary>
        /// Decrement byte; The Overflow flag is set if the original value
        /// was <c>0x80</c> (signed minimum); cleared otherwise.
        /// </summary>
        /// <param name="inout">Byte to decrement in place.</param>
        private void DoDEC(ref byte inout)
        {
            // The Overflow flag is set if the original value was 80 (8-bit) or 8000 (16-bit); cleared otherwise.
            SetFlag(CCFlags.V, (inout == 0x80));
            inout--;
            SetNZ(inout);
        }

        /// <summary>
        /// Exclusive or memory with accumulator
        /// </summary>
        public void EORA()
        {
            DoEOR(ref _regs.State.A);
        }

        /// <summary>
        /// Exclusive or memory with accumulator
        /// </summary>
        public void EORB()
        {
            DoEOR(ref _regs.State.B);
        }

        /// <summary>
        /// These instructions exclusively-OR the contents of a byte in memory with either Accumulator A or B.
        /// The 8-bit result is then placed in the specified accumulator.
        /// </summary>
        /// <param name="inout">Accumulator to update in place.</param>
        private void DoEOR(ref byte inout)
        {
            inout = (byte)(inout ^ Fetch());
            // The Overflow flag is cleared by this instruction.
            ClearFlag(CCFlags.V);
            // Set N and Z flags.
            SetNZ(inout);
        }

        /// <summary>
        /// Increment memory location
        /// </summary>
        public void INC()
        {
            byte mem = Fetch();
            DoINC(ref mem);
            Store(mem);
        }

        /// <summary>
        /// Increment accumulator A
        /// </summary>
        public void INCA()
        {
            DoINC(ref _regs.State.A);
        }

        /// <summary>
        /// Increment accumulator B
        /// </summary>
        public void INCB()
        {
            DoINC(ref _regs.State.B);
        }

        /// <summary>
        /// This instruction adds 1 to the contents of a registry/memory byte.
        /// </summary>
        /// <param name="inout">Byte to increment in place.</param>
        private void DoINC(ref byte inout)
        {
            // The Overflow flag is set if the original value of the memory byte was 0x7F; cleared otherwise.
            SetFlag(CCFlags.V, (inout == 0x7F));
            // Increment.
            inout++;
            // Set N and Z flags.
            SetNZ(inout);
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
            byte memByte = Fetch();
            DoLSL(ref memByte);
            Store(memByte);
        }

        /// <summary>
        /// Logical shift left A accumulator
        /// </summary>
        public void LSLA()
        {
            DoLSL(ref _regs.State.A);
        }

        /// <summary>
        /// Logical shift left B accumulator
        /// </summary>
        public void LSLB()
        {
            DoLSL(ref _regs.State.B);
        }

        /// <summary>
        /// These instructions shift the contents of the A or B accumulator or a specified byte in
        /// memory to the left by one bit, clearing bit 0. Bit 7 is shifted into the Carry flag of the
        /// Condition Codes register.
        ///
        /// The affect on the Half-Carry flag is undefined for these instructions.
        /// </summary>
        /// <param name="input">Byte to shift in place.</param>
        private void DoLSL(ref byte input)
        {
            // The Carry flag receives the value shifted out of bit 7.
            SetFlag(CCFlags.C, BitTest(input, 7));

            // The Overflow flag is set to the Exclusive-OR of the original values of bits 6 and 7.
            SetFlag(CCFlags.V, BitTest(input, 7) ^ BitTest(input, 6));

            input <<= 1;

            SetNZ(input);
        }

        /// <summary>
        /// Logical shift right memory location
        /// </summary>
        public void LSR()
        {
            byte memByte = Fetch();
            DoLSR(ref memByte);
            Store(memByte);
        }

        /// <summary>
        /// Logical shift right accumulator A
        /// </summary>
        public void LSRA()
        {
            DoLSR(ref _regs.State.A);
        }

        /// <summary>
        /// Logical shift right accumulator B
        /// </summary>
        public void LSRB()
        {
            DoLSR(ref _regs.State.B);
        }

        /// <summary>
        /// These instructions logically shift the contents of the A or B accumulator or a specified
        /// byte in memory to the right by one bit, clearing bit 7. Bit 0 is shifted into the Carry flag
        /// of the Condition Codes register.
        /// </summary>
        /// <param name="inout">Byte to shift in place.</param>
        private void DoLSR(ref byte inout)
        {
            SetFlag(CCFlags.C, BitTest(inout, 0));
            inout >>= 1;   // Shift right.
            SetNZ(inout);
        }

        /// <summary>
        /// Unsigned multiply (A x B => D).
        /// </summary>
        public void MUL()
        {
            ushort d = (ushort)(_regs.State.A * _regs.State.B);
            // D = A:B — write the halves back.
            _regs.State.A = (byte)(d >> 8);
            _regs.State.B = (byte)(d & 0xFF);

            // The Carry flag is set equal to the new value of bit 7 in Accumulator B.
            SetFlag(CCFlags.C, BitTest(_regs.State.B, 7));

            // The Zero flag is set if the 16-bit result is zero; cleared otherwise.
            SetFlag(CCFlags.Z, (d == 0));
        }

        /// <summary>
        /// Negate memory
        /// </summary>
        public void NEG()
        {
            byte memByte = Fetch();
            DoNEG(ref memByte);
            Store(memByte);
        }

        /// <summary>
        /// Negate accumulator A
        /// </summary>
        public void NEGA()
        {
            DoNEG(ref _regs.State.A);
        }

        /// <summary>
        /// Negate accumulator B
        /// </summary>
        public void NEGB()
        {
            DoNEG(ref _regs.State.B);
        }

        /// <summary>
        /// Each of these instructions change the value of the specified accumulator to that of its twos-complement;
        /// that is the value which when added to the original value produces a sum of zero.
        /// </summary>
        /// <param name="inout">Byte to negate in place.</param>
        private void DoNEG(ref byte inout)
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
            int t = 0 - inout;

            // The Overflow flag is set if the original value was $80 (the only operand whose negation overflows).
            SetFlag(CCFlags.V, (inout == 0x80));

            // The Carry flag is cleared if the original value was 0; set otherwise.
            SetFlag(CCFlags.C, (inout != 0));

            inout = (byte)t;
            SetNZ(inout);
        }

        /// <summary>
        /// Or memory with accumulator
        /// </summary>
        public void ORA()
        {
            DoOR(ref _regs.State.A);
        }

        /// <summary>
        /// Or memory with accumulator
        /// </summary>
        public void ORB()
        {
            DoOR(ref _regs.State.B);
        }

        /// <summary>
        /// These instructions logically OR the contents of Accumulator A or B with either an 8-bit
        /// immediate value or the contents of a memory byte. The 8-bit result is then placed back in
        /// the specified accumulator.
        /// </summary>
        /// <param name="inout">Accumulator to update in place.</param>
        private void DoOR(ref byte inout)
        {
            inout = (byte)(inout | Fetch());

            // The Overflow flag is cleared by this instruction.
            ClearFlag(CCFlags.V);
            SetNZ(inout);
        }

        /// <summary>
        /// Rotate accumulator or memory left
        /// </summary>
        public void ROL()
        {
            byte memByte = Fetch();
            DoROL(ref memByte);
            Store(memByte);
        }

        /// <summary>
        /// Rotate accumulator or memory left
        /// </summary>
        public void ROLA()
        {
            DoROL(ref _regs.State.A);
        }

        /// <summary>
        /// Rotate accumulator or memory left
        /// </summary>
        public void ROLB()
        {
            DoROL(ref _regs.State.B);
        }

        /// <summary>
        /// These instructions rotate the contents of the A or B accumulator or a specified byte in memory to the left by one bit,
        /// through the Carry bit of the CC register (effectively a 9-bit rotation).
        ///
        /// Bit 0 receives the original value of the Carry flag, while the Carry flag receives the original value of bit 7.
        /// </summary>
        /// <param name="inout">Byte to rotate in place.</param>
        private void DoROL(ref byte inout)
        {
            bool carryIn = CheckFlag(CCFlags.C);

            // The Overflow flag is set equal to the exclusive-OR of the original values of bits 6 and 7.
            SetFlag(CCFlags.V, BitTest(inout, 7) ^ BitTest(inout, 6));

            // The Carry flag receives the value shifted out of bit 7.
            SetFlag(CCFlags.C, BitTest(inout, 7));

            inout = (byte)(inout << 1);

            // Bit 0 receives the original value of the Carry flag.
            if (carryIn)
            {
                inout |= 0x01;
            }
            SetNZ(inout);
        }

        /// <summary>
        /// Rotate memory right
        /// </summary>
        public void ROR()
        {
            byte memByte = Fetch();
            DoROR(ref memByte);
            Store(memByte);
        }

        /// <summary>
        /// Rotate accumulator A right
        /// </summary>
        public void RORA()
        {
            DoROR(ref _regs.State.A);
        }

        /// <summary>
        /// Rotate accumulator B right
        /// </summary>
        public void RORB()
        {
            DoROR(ref _regs.State.B);
        }

        /// <summary>
        /// These instructions rotate the contents of the A or B accumulator or a specified byte in memory to the right by one bit,
        /// through the Carry bit of the CC register (effectively a 9-bit rotation).
        ///
        /// Bit 7 receives the original value of the Carry flag, while the Carry flag receives the original value of bit 0.
        /// </summary>
        /// <param name="inout">Byte to rotate in place.</param>
        private void DoROR(ref byte inout)
        {
            bool carryIn = CheckFlag(CCFlags.C);

            // The Carry flag receives the value shifted out of bit 0.
            SetFlag(CCFlags.C, BitTest(inout, 0));

            // Shift.
            inout = (byte)(inout >> 1);

            // Bit 7 receives the original value of the Carry flag.
            if (carryIn)
            {
                inout |= 0x80;
            }
            SetNZ(inout);
        }

        /// <summary>
        /// Subtract memory from accumulator with borrow
        /// </summary>
        public void SBCA()
        {
            DoSBC(ref _regs.State.A);
        }

        /// <summary>
        /// Subtract memory from accumulator with borrow
        /// </summary>
        public void SBCB()
        {
            DoSBC(ref _regs.State.B);
        }

        /// <summary>
        /// These instructions subtract either an 8-bit immediate value or the contents of a memory byte,
        /// plus the value of the Carry flag from the A or B accumulator.
        ///
        /// The 8-bit result is placed back into the specified accumulator.
        /// </summary>
        /// <param name="inout">Accumulator to update in place.</param>
        private void DoSBC(ref byte inout)
        {
            byte mem = Fetch();
            int tmp = inout - mem - (CheckFlag(CCFlags.C) ? 1 : 0);

            // The Overflow flag is set if an overflow occurred; cleared otherwise.
            SetFlag(CCFlags.V, BitTest((byte)(inout ^ mem ^ tmp ^ (tmp >> 1)), 7));

            // The Carry flag is set if a borrow into bit-7 was needed; cleared otherwise.
            SetFlag(CCFlags.C, BitTestW((ushort)tmp, 8));

            inout = (byte)tmp;
            SetNZ(inout);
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
            DoSUB(ref _regs.State.A);
        }

        /// <summary>
        /// Subtract memory from accumulator B
        /// </summary>
        public void SUBB()
        {
            DoSUB(ref _regs.State.B);
        }

        /// <summary>
        /// These instructions subtract either an 8-bit immediate value or the contents of a byte in
        /// memory from one of the 8-bit accumulators (A, B, E, F). The 8-bit result is placed back into
        /// the specified accumulator.
        ///
        /// Note that since subtraction is performed, the purpose of the Carry flag is to represent a Borrow.
        /// </summary>
        /// <param name="inout">Accumulator to update in place.</param>
        private void DoSUB(ref byte inout)
        {
            byte mem = Fetch();
            int tmp = inout - mem;

            // The Overflow flag is set if an overflow occurred; cleared otherwise.
            SetFlag(CCFlags.V, BitTest((byte)(inout ^ mem ^ tmp ^ (tmp >> 1)), 7));

            // The Carry flag is set if a borrow into bit-7 was needed; cleared otherwise.
            SetFlag(CCFlags.C, BitTestW((ushort)tmp, 8));

            inout = (byte)tmp;
            SetNZ(inout);
        }

        /// <summary>
        /// Test memory location
        /// </summary>
        public void TST()
        {
            byte memByte = Fetch();
            DoTST(memByte);
        }

        /// <summary>
        /// Test accumulator A
        /// </summary>
        public void TSTA()
        {
            DoTST(_regs.State.A);
        }

        /// <summary>
        /// Test accumulator B
        /// </summary>
        public void TSTB()
        {
            DoTST(_regs.State.B);
        }

        /// <summary>
        /// The TST instructions test the value in an accumulator/memory to set up the Condition Codes
        /// register with minimal status for that value.
        ///
        /// The accumulator/memory itself is not modified by these instructions.
        /// </summary>
        /// <param name="input">Byte to test.</param>
        private void DoTST(byte input)
        {
            ClearFlag(CCFlags.V);
            SetNZ(input);
        }
    }
}
