//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Copyright Ronny Hansen 2021
// Implementation of 6809 Branch instructions
//
// Finished November 2021
//
// Reference: Motorola 6809 and Hitachi 6309 Programming Reference (Darren Atkinson)
//   https://colorcomputerarchive.com/repo/Documents/Books/Motorola%206809%20and%20Hitachi%206309%20Programming%20Reference%20(Darren%20Atkinson).pdf
//
// Reference table (legacy inline doc):
//
//    _____________________ _____________________     _____________________
//   |  Mnem  |   Immed.   |   |  Mnem  |   Immed.   |   |  Mnem  |   Immed.   |
//   |        |  OP ~/~  # |   |        | OP  ~/~  # |   |        | OP  ~/~  # |
//   |--------+------------+   |--------+------------+   |--------+------------+
//   | BCC    | 24   3   2 |   | BLE    | 2F   3   2 |   | BPL    | 2A   3   2 |
//   | LBCC   | 10  5/6  4 |   | LBLE   | 10  5/6  4 |   | LBPL   | 10  5/6  4 |
//   |        | 24         |   |        | 2F         |   |        | 2A         |
//   | BCS    | 25   3   2 |   | BLO    | 25   3   2 |   | BRA    | 20   3   2 |
//   | LBCS   | 10  5/6  4 |   | LBLO   | 10  5/6  4 |   | LBRA   | 16  5/4  3 |
//   |        | 25         |   |        | 25         |   |        |            |
//   | BEQ    | 27   3   2 |   | BLS    | 23   3   2 |   | BRN    | 21   3   2 |
//   | LBEQ   | 10  5/6  4 |   | LBLS   | 10  5/6  4 |   | LBRN   | 10  5/6  4 |
//   |        | 27         |   |        | 23         |   |        | 21         |
//   | BGE    | 2C   3   2 |   | BLT    | 2D   3   2 |   | BSR    | 8D  7/6  2 |
//   | LBGE   | 10  5/6  4 |   | LBLT   | 10  5/6  4 |   | LBSR   | 17  9/7  3 |
//   |        | 2C         |   |        | 2D         |   |        |            |
//   | BGT    | 2E   3   2 |   | BMI    | 28   3   2 |   | BVC    | 28   3   2 |
//   | LBGT   | 10  5/6  4 |   | LBMI   | 10  5/6  4 |   | LBVC   | 10  5/6  4 |
//   |        | 2E         |   |        | 28         |   |        | 28         |
//   | BHI    | 22   3   2 |   | BNE    | 26   3   2 |   | BVS    | 29   3   2 |
//   | LBHI   | 10  5/6  4 |   | LBNE   | 10  5/6  4 |   | LBVS   | 10  5/6  4 |
//   |        | 22         |   |        | 26         |   |        | 29         |
//   | BHS    | 2F   3   2 |
//   | LBHS   | 10  5/6  4 |
//   |        | 2F         |
//    ---------------------
//
// Implementation note: branch targets are already computed into
// AddressAbsolute by the fetch pipeline (short branches by DecodePostByte,
// long branches by the 16-bit Relative decode). Each handler just applies
// the flag test and copies AddressAbsolute into PC when taken.

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Implementation of 6809 Branch instructions — Table 7, page 28 of the MC6809 datasheet.
    /// </summary>
    public partial class MC6809Instructionset
    {
        #region Simple Branches

        /// <summary>
        /// Branch if equal
        /// </summary>
        public void BEQ()
        {
            DoBranch(CheckFlag(CCFlags.Z));
        }

        /// <summary>
        /// Branch if equal (long)
        /// </summary>
        public void LBEQ()
        {
            DoLongBranch(CheckFlag(CCFlags.Z));
        }

        /// <summary>
        /// Branch if not equal
        /// </summary>
        public void BNE()
        {
            DoBranch(!CheckFlag(CCFlags.Z));
        }

        /// <summary>
        /// Branch if not equal (long)
        /// </summary>
        public void LBNE()
        {
            DoLongBranch(!CheckFlag(CCFlags.Z));
        }

        /// <summary>
        /// Branch if minus
        /// </summary>
        public void BMI()
        {
            DoBranch(CheckFlag(CCFlags.N));
        }

        /// <summary>
        /// Branch if minus (long)
        /// </summary>
        public void LBMI()
        {
            DoLongBranch(CheckFlag(CCFlags.N));
        }

        /// <summary>
        /// Branch if plus
        /// </summary>
        public void BPL()
        {
            DoBranch(!CheckFlag(CCFlags.N));
        }

        /// <summary>
        /// Branch if plus (long)
        /// </summary>
        public void LBPL()
        {
            DoLongBranch(!CheckFlag(CCFlags.N));
        }

        /// <summary>
        /// Branch if carry set.
        /// </summary>
        public void BCS()
        {
            DoBranch(CheckFlag(CCFlags.C));
        }

        /// <summary>
        /// Branch if carry set (long).
        /// </summary>
        public void LBCS()
        {
            DoLongBranch(CheckFlag(CCFlags.C));
        }

        /// <summary>
        /// Branch if carry clear
        /// </summary>
        public void BCC()
        {
            DoBranch(!CheckFlag(CCFlags.C));
        }

        /// <summary>
        /// Branch if carry clear (long)
        /// </summary>
        public void LBCC()
        {
            DoLongBranch(!CheckFlag(CCFlags.C));
        }

        /// <summary>
        /// Branch if overflow set
        /// </summary>
        public void BVS()
        {
            DoBranch(CheckFlag(CCFlags.V));
        }

        /// <summary>
        /// Branch if overflow set (long)
        /// </summary>
        public void LBVS()
        {
            DoLongBranch(CheckFlag(CCFlags.V));
        }

        /// <summary>
        /// Branch if overflow clear
        /// </summary>
        public void BVC()
        {
            DoBranch(!CheckFlag(CCFlags.V));
        }

        /// <summary>
        /// Branch if overflow clear (long)
        /// </summary>
        public void LBVC()
        {
            DoLongBranch(!CheckFlag(CCFlags.V));
        }

        #endregion Simple Branches

        #region SIGNED BRANCHES

        /// <summary>
        /// Branch if greater (signed)
        /// </summary>
        public void BGT()
        {
            // Condition: !(Z | (N XOR V))
            bool expression = !(_regs.CC_Z | (_regs.CC_N ^ _regs.CC_V));
            DoBranch(expression);
        }

        /// <summary>
        /// Long Branch if greater (signed)
        /// </summary>
        public void LBGT()
        {
            bool expression = !(_regs.CC_Z | (_regs.CC_N ^ _regs.CC_V));
            DoLongBranch(expression);
        }

        /// <summary>
        /// Branch if greater than or equal (signed)
        /// </summary>
        public void BGE()
        {
            // Condition: !(N XOR V)
            bool expression = !(_regs.CC_N ^ _regs.CC_V);
            DoBranch(expression);
        }

        /// <summary>
        /// Branch if greater than or equal (signed, long)
        /// </summary>
        public void LBGE()
        {
            bool expression = !(_regs.CC_N ^ _regs.CC_V);
            DoLongBranch(expression);
        }

        /// <summary>
        /// Branch if less than or equal (signed)
        /// </summary>
        public void BLE()
        {
            // Condition: Z | (N XOR V)
            bool expression = _regs.CC_Z | (_regs.CC_N ^ _regs.CC_V);
            DoBranch(expression);
        }

        /// <summary>
        /// Branch if less than or equal (signed, long)
        /// </summary>
        public void LBLE()
        {
            bool expression = _regs.CC_Z | (_regs.CC_N ^ _regs.CC_V);
            DoLongBranch(expression);
        }

        /// <summary>
        /// Branch if less than (signed)
        /// </summary>
        public void BLT()
        {
            // Condition: N XOR V
            DoBranch(_regs.CC_N ^ _regs.CC_V);
        }

        /// <summary>
        /// Branch if less than (signed, long)
        /// </summary>
        public void LBLT()
        {
            DoLongBranch(_regs.CC_N ^ _regs.CC_V);
        }

        #endregion SIGNED BRANCHES

        #region UNSIGNED BRANCHES

        /// <summary>
        /// Branch if higher (unsigned)
        /// </summary>
        public void BHI()
        {
            // Condition: !(C | Z)
            bool expression = !(_regs.CC_C | CheckFlag(CCFlags.Z));
            DoBranch(expression);
        }

        /// <summary>
        /// Branch if higher (unsigned, long)
        /// </summary>
        public void LBHI()
        {
            bool expression = !(_regs.CC_C | CheckFlag(CCFlags.Z));
            DoLongBranch(expression);
        }

        /// <summary>
        /// Branch if lower or same (unsigned)
        /// </summary>
        public void BLS()
        {
            // Condition: C | Z
            bool expression = (_regs.CC_C | CheckFlag(CCFlags.Z));
            DoBranch(expression);
        }

        /// <summary>
        /// Branch if lower or same (unsigned, long)
        /// </summary>
        public void LBLS()
        {
            bool expression = (_regs.CC_C | CheckFlag(CCFlags.Z));
            DoLongBranch(expression);
        }

        #endregion UNSIGNED BRANCHES

        #region OTHER BRANCHES

        /// <summary>
        /// Branch to subroutine
        /// </summary>
        public void BSR()
        {
            // Push the address following this instruction (PC already advanced by fetch),
            // then jump to the pre-computed AddressAbsolute branch target. BSR is a
            // 2-byte instruction (opcode + signed displacement) — callerPc = PC − 2.
            uint returnPc = _regs.State.PC;
            uint targetPc = (uint)_regs.AddressAbsolute;
            StackPushWord(Stack.SystemStack, _regs.State.PC);
            _regs.State.PC = (ushort)targetPc;
            // The return address now sits at S (pushed high byte at S, low byte at S+1).
            _cpu.CallStack?.OnCallOnStack(callerPc: returnPc - 2u, targetPc: targetPc, returnPc: returnPc, returnSlot: _regs.State.S);
        }

        /// <summary>
        /// Branch to subroutine (long)
        /// </summary>
        public void LBSR()
        {
            // LBSR is a 3-byte instruction (opcode + signed 16-bit displacement).
            uint returnPc = _regs.State.PC;
            uint targetPc = (uint)_regs.AddressAbsolute;
            StackPushWord(Stack.SystemStack, _regs.State.PC);
            _regs.State.PC = (ushort)targetPc;
            _cpu.CallStack?.OnCallOnStack(callerPc: returnPc - 3u, targetPc: targetPc, returnPc: returnPc, returnSlot: _regs.State.S);
        }

        /// <summary>
        /// Branch always
        /// </summary>
        public void BRA()
        {
            DoBranch(true);
        }

        /// <summary>
        /// Branch always (long)
        /// </summary>
        public void LBRA()
        {
            DoLongBranch(true);
        }

        /// <summary>
        /// Branch never
        /// </summary>
        public void BRN()
        {
            DoBranch(false);
        }

        /// <summary>
        /// Branch never (long)
        /// </summary>
        public void LBRN()
        {
            DoLongBranch(false);
        }

        #endregion OTHER BRANCHES

        #region Helper code

        /// <summary>
        /// Apply a short-branch decision — sets PC to <c>AddressAbsolute</c> (the
        /// pre-computed PC-relative target) when <paramref name="expression"/> is true.
        /// </summary>
        /// <param name="expression">Branch-taken condition.</param>
        private void DoBranch(bool expression)
        {
            if (expression) _regs.State.PC = (ushort)_regs.AddressAbsolute;
        }

        /// <summary>
        /// Apply a long-branch decision — same semantics as <see cref="DoBranch"/> but
        /// reached via the <c>0x10</c>-prefix table.
        /// </summary>
        /// <param name="expression">Branch-taken condition.</param>
        private void DoLongBranch(bool expression)
        {
            if (expression) _regs.State.PC = (ushort)_regs.AddressAbsolute;
        }

        #endregion
    }
}
