//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Main-table arithmetic, logic and rotate handlers.
    /// </summary>
    /// <remarks>
    /// Every handler uses the <see cref="Z80Flags"/> helpers to produce silicon-accurate S, Z, H, P/V, N, C, X and U
    /// flags.
    /// </remarks>
    public partial class Z80Instructionset
    {
        /// <summary>
        /// Register every arithmetic / logic / rotate-A handler into the <see cref="RootTable"/>. Called from
        /// <see cref="InitializeInstructions"/>.
        /// </summary>
        private void RegisterArithmeticLogicRotate()
        {
            // ── 8-bit ADD / ADC / SUB / SBC / AND / XOR / OR / CP (register forms) ──
            // Opcode layout: aaa = op (0..7), rrr = src (0..7)
            // 10 aaa rrr = op A,r     (0x80..0xBF)
            RegisterAlu8Register(0x80, OpAdd, "ADD");
            RegisterAlu8Register(0x88, OpAdc, "ADC");
            RegisterAlu8Register(0x90, OpSub, "SUB");
            RegisterAlu8Register(0x98, OpSbc, "SBC");
            RegisterAlu8Register(0xA0, OpAnd, "AND");
            RegisterAlu8Register(0xA8, OpXor, "XOR");
            RegisterAlu8Register(0xB0, OpOr,  "OR");
            RegisterAlu8Register(0xB8, OpCp,  "CP");

            // ── 8-bit ALU immediate forms ──
            AddRoot(0xC6, "ADD A,n", () => { _regs.State.A = AluAdd8(_regs.State.A, (byte)_regs.Fetched!.OperandData, 0); }, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0xCE, "ADC A,n", () => { _regs.State.A = AluAdd8(_regs.State.A, (byte)_regs.Fetched!.OperandData, (_regs.State.F & Z80Flags.C) != 0 ? 1 : 0); }, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0xD6, "SUB n",   () => { _regs.State.A = AluSub8(_regs.State.A, (byte)_regs.Fetched!.OperandData, 0); }, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0xDE, "SBC A,n", () => { _regs.State.A = AluSub8(_regs.State.A, (byte)_regs.Fetched!.OperandData, (_regs.State.F & Z80Flags.C) != 0 ? 1 : 0); }, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0xE6, "AND n",   () => { _regs.State.A = AluAnd(_regs.State.A, (byte)_regs.Fetched!.OperandData); }, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0xEE, "XOR n",   () => { _regs.State.A = AluXor(_regs.State.A, (byte)_regs.Fetched!.OperandData); }, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0xF6, "OR n",    () => { _regs.State.A = AluOr(_regs.State.A,  (byte)_regs.Fetched!.OperandData); }, cycles: 7, operand: Z80OperandKind.Immediate8);
            AddRoot(0xFE, "CP n",    () => OpCp((byte)_regs.Fetched!.OperandData), cycles: 7, operand: Z80OperandKind.Immediate8);

            // ── INC r / DEC r ──
            byte[] incOpcodes = { 0x04, 0x0C, 0x14, 0x1C, 0x24, 0x2C, 0x34, 0x3C };
            byte[] decOpcodes = { 0x05, 0x0D, 0x15, 0x1D, 0x25, 0x2D, 0x35, 0x3D };
            string[] names = { "B", "C", "D", "E", "H", "L", "(HL)", "A" };
            for (int r = 0; r < 8; r++)
            {
                int idx = r;
                byte inc = incOpcodes[r];
                byte dec = decOpcodes[r];
                string name = names[r];
                byte cycles = (r == 6) ? (byte)11 : (byte)4;
                AddRoot(inc, $"INC {name}", () => DoInc8(idx), cycles);
                AddRoot(dec, $"DEC {name}", () => DoDec8(idx), cycles);
            }

            // ── INC / DEC rp ──
            AddRoot(0x03, "INC BC", () => SetBC((ushort)(BC + 1)), cycles: 6);
            AddRoot(0x13, "INC DE", () => SetDE((ushort)(DE + 1)), cycles: 6);
            AddRoot(0x23, "INC HL", () => SetHL((ushort)(HL + 1)), cycles: 6);
            AddRoot(0x33, "INC SP", () => _regs.State.SP++, cycles: 6);
            AddRoot(0x0B, "DEC BC", () => SetBC((ushort)(BC - 1)), cycles: 6);
            AddRoot(0x1B, "DEC DE", () => SetDE((ushort)(DE - 1)), cycles: 6);
            AddRoot(0x2B, "DEC HL", () => SetHL((ushort)(HL - 1)), cycles: 6);
            AddRoot(0x3B, "DEC SP", () => _regs.State.SP--, cycles: 6);

            // ── ADD HL,rp (16-bit add) ──
            AddRoot(0x09, "ADD HL,BC", () => SetHL(AluAdd16(HL, BC)),                       cycles: 11);
            AddRoot(0x19, "ADD HL,DE", () => SetHL(AluAdd16(HL, DE)),                       cycles: 11);
            AddRoot(0x29, "ADD HL,HL", () => SetHL(AluAdd16(HL, HL)),                       cycles: 11);
            AddRoot(0x39, "ADD HL,SP", () => SetHL(AluAdd16(HL, _regs.State.SP)),           cycles: 11);

            // ── Rotate-A (1-byte, no-operand shifts of accumulator) ──
            // RLCA, RRCA, RLA, RRA — all 4 cycles, S/Z/P preserved, N=0, H=0, C=rotated-out-bit, X/U from result.
            AddRoot(0x07, "RLCA", OpRLCA, cycles: 4);
            AddRoot(0x0F, "RRCA", OpRRCA, cycles: 4);
            AddRoot(0x17, "RLA",  OpRLA,  cycles: 4);
            AddRoot(0x1F, "RRA",  OpRRA,  cycles: 4);

            // ── Accumulator misc: DAA / CPL / SCF / CCF ──
            AddRoot(0x27, "DAA", OpDAA, cycles: 4);
            AddRoot(0x2F, "CPL", OpCPL, cycles: 4);
            AddRoot(0x37, "SCF", OpSCF, cycles: 4);
            AddRoot(0x3F, "CCF", OpCCF, cycles: 4);
        }

        /// <summary>
        /// Registers one ALU operation for all 8 source slots (B, C, D, E, H, L, (HL), A).
        /// </summary>
        /// <remarks>
        /// Cycle cost: 4 for register sources, 7 for (HL) because of the memory read.
        /// </remarks>
        /// <param name="baseOpcode">
        /// The opcode with B as the source.
        /// </param>
        /// <param name="op">
        /// The operation on A and the source.
        /// </param>
        /// <param name="mnemonic">
        /// Its name in the assembler text.
        /// </param>
        private void RegisterAlu8Register(byte baseOpcode, ByteAluOp op, string mnemonic)
        {
            string[] names = { "B", "C", "D", "E", "H", "L", "(HL)", "A" };
            for (int r = 0; r < 8; r++)
            {
                int srcIdx = r;
                byte opc = (byte)(baseOpcode + r);
                byte cycles = (r == 6) ? (byte)7 : (byte)4;
                AddRoot(opc, $"{mnemonic} A,{names[r]}", () => op(ReadAluOperand(srcIdx)), cycles);
            }
        }

        /// <summary>
        /// Read the source operand for a register-form ALU instruction. Slot 6 is memory via HL.
        /// </summary>
        /// <param name="index">
        /// Its number in an opcode: 0 to 5 are B, C, D, E, H and L, 6 is (HL), 7 is A.
        /// </param>
        /// <returns>
        /// The value of the operand.
        /// </returns>
        private byte ReadAluOperand(int index) => index == 6 ? _bus.ReadMemory(HL) : ReadGpr(index);

        private void OpAdd(byte src) { _regs.State.A = AluAdd8(_regs.State.A, src, 0); }
        private void OpAdc(byte src) { _regs.State.A = AluAdd8(_regs.State.A, src, (_regs.State.F & Z80Flags.C) != 0 ? 1 : 0); }
        private void OpSub(byte src) { _regs.State.A = AluSub8(_regs.State.A, src, 0); }
        private void OpSbc(byte src) { _regs.State.A = AluSub8(_regs.State.A, src, (_regs.State.F & Z80Flags.C) != 0 ? 1 : 0); }
        private void OpAnd(byte src) { _regs.State.A = AluAnd(_regs.State.A, src); }
        private void OpXor(byte src) { _regs.State.A = AluXor(_regs.State.A, src); }
        private void OpOr(byte src)  { _regs.State.A = AluOr(_regs.State.A, src); }

        private void OpCp(byte src)
        {
            // Only the flags are kept. Bits 5 and 3 come from the operand, not from the result as in SUB
            // ("The Undocumented Z80 Documented", section 8).
            const Z80Flags CopiedFlags = Z80Flags.U | Z80Flags.X;
            AluSub8(_regs.State.A, src, 0);
            _regs.State.F = (_regs.State.F & ~CopiedFlags) | ((Z80Flags)src & CopiedFlags);
        }

        /// <summary>
        /// Runs INC on a register or on (HL).
        /// </summary>
        /// <param name="index">
        /// Its number in an opcode: 0 to 5 are B, C, D, E, H and L, 6 is (HL), 7 is A.
        /// </param>
        private void DoInc8(int index)
        {
            if (index == 6)
            {
                // 11 (4, 4, 3): the read is one T-state longer (Zilog p. 167).
                byte v = _bus.ReadMemory(HL);
                Idle(HL, 1);
                _bus.WriteMemory(HL, AluInc8(v));
            }
            else
            {
                WriteGpr(index, AluInc8(ReadGpr(index)));
            }
        }

        /// <summary>
        /// Runs DEC on a register or on (HL).
        /// </summary>
        /// <param name="index">
        /// Its number in an opcode: 0 to 5 are B, C, D, E, H and L, 6 is (HL), 7 is A.
        /// </param>
        private void DoDec8(int index)
        {
            if (index == 6)
            {
                byte v = _bus.ReadMemory(HL);
                Idle(HL, 1);   // as INC (HL)
                _bus.WriteMemory(HL, AluDec8(v));
            }
            else
            {
                WriteGpr(index, AluDec8(ReadGpr(index)));
            }
        }

        // ── Rotate-A (accumulator-only, flag semantics differ from CB-prefix rotates) ──
        // Common to all: N=0, H=0, C=rotated-out-bit, S/Z/P preserved, X/U from result.

        private void OpRLCA()
        {
            byte a = _regs.State.A;
            byte carry = (byte)((a >> 7) & 1);
            a = (byte)((a << 1) | carry);
            _regs.State.A = a;
            ApplyRotateAFlags(a, carry);
        }

        private void OpRRCA()
        {
            byte a = _regs.State.A;
            byte carry = (byte)(a & 1);
            a = (byte)((a >> 1) | (carry << 7));
            _regs.State.A = a;
            ApplyRotateAFlags(a, carry);
        }

        private void OpRLA()
        {
            byte a = _regs.State.A;
            byte oldCarry = (byte)((_regs.State.F & Z80Flags.C) != 0 ? 1 : 0);
            byte newCarry = (byte)((a >> 7) & 1);
            a = (byte)((a << 1) | oldCarry);
            _regs.State.A = a;
            ApplyRotateAFlags(a, newCarry);
        }

        private void OpRRA()
        {
            byte a = _regs.State.A;
            byte oldCarry = (byte)((_regs.State.F & Z80Flags.C) != 0 ? 1 : 0);
            byte newCarry = (byte)(a & 1);
            a = (byte)((a >> 1) | (oldCarry << 7));
            _regs.State.A = a;
            ApplyRotateAFlags(a, newCarry);
        }

        /// <summary>
        /// Sets the flags of RLCA, RRCA, RLA and RRA.
        /// </summary>
        /// <remarks>
        /// Preserves S, Z and P, clears N and H, sets C to the rotated-out bit, and sets X and U from the result.
        /// </remarks>
        /// <param name="result">
        /// The new accumulator.
        /// </param>
        /// <param name="carry">
        /// The rotated-out bit, 0 or 1.
        /// </param>
        private void ApplyRotateAFlags(byte result, byte carry)
        {
            Z80Flags f = _regs.State.F & (Z80Flags.S | Z80Flags.Z | Z80Flags.P);
            if ((result & 0x08) != 0) f |= Z80Flags.X;
            if ((result & 0x20) != 0) f |= Z80Flags.U;
            if (carry != 0) f |= Z80Flags.C;
            _regs.State.F = f;
        }

        // ── Accumulator misc ──

        private void OpDAA()
        {
            // Turns the binary sum or difference of two BCD values into a BCD value. The amount depends on C,
            // H and the two digits; N only chooses between adding and subtracting it (Zilog UM008011-0816
            // p. 173-174; "The Undocumented Z80 Documented" 4.7 has the tables for every input).
            byte a = _regs.State.A;
            bool cf = (_regs.State.F & Z80Flags.C) != 0;
            bool hf = (_regs.State.F & Z80Flags.H) != 0;
            bool nf = (_regs.State.F & Z80Flags.N) != 0;
            int add = 0;
            bool newC = cf;
            if (hf || (a & 0x0F) > 9) add |= 0x06;
            if (cf || a > 0x99) { add |= 0x60; newC = true; }
            byte r = nf ? (byte)(a - add) : (byte)(a + add);
            bool newH = nf
                ? (((a & 0x0F) - (add & 0x0F)) & 0x10) != 0
                : (((a & 0x0F) + (add & 0x0F)) & 0x10) != 0;
            _regs.State.A = r;
            SetLogicFlags(r);
            if (nf) _regs.State.F |= Z80Flags.N;
            if (newH) _regs.State.F |= Z80Flags.H;
            if (newC) _regs.State.F |= Z80Flags.C;
        }

        private void OpCPL()
        {
            byte a = (byte)(~_regs.State.A);
            _regs.State.A = a;
            // CPL sets H and N, preserves S/Z/P/C, updates X/U from the result.
            Z80Flags f = _regs.State.F & (Z80Flags.S | Z80Flags.Z | Z80Flags.P | Z80Flags.C);
            f |= Z80Flags.H | Z80Flags.N;
            if ((a & 0x08) != 0) f |= Z80Flags.X;
            if ((a & 0x20) != 0) f |= Z80Flags.U;
            _regs.State.F = f;
        }

        private void OpSCF()
        {
            Z80Flags f = _regs.State.F & (Z80Flags.S | Z80Flags.Z | Z80Flags.P);
            f |= Z80Flags.C;
            byte a = _regs.State.A;
            if ((a & 0x08) != 0) f |= Z80Flags.X;
            if ((a & 0x20) != 0) f |= Z80Flags.U;
            _regs.State.F = f;
        }

        private void OpCCF()
        {
            Z80Flags oldF = _regs.State.F;
            bool oldC = (oldF & Z80Flags.C) != 0;
            Z80Flags f = oldF & (Z80Flags.S | Z80Flags.Z | Z80Flags.P);
            if (oldC) f |= Z80Flags.H;  // H gets the old C
            if (!oldC) f |= Z80Flags.C; // C inverted
            byte a = _regs.State.A;
            if ((a & 0x08) != 0) f |= Z80Flags.X;
            if ((a & 0x20) != 0) f |= Z80Flags.U;
            _regs.State.F = f;
        }
    }
}
