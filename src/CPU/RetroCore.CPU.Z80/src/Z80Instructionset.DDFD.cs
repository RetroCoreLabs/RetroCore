//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// DD- and FD-prefix dispatch: the IX and IY variants of the HL-based opcodes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both families share the same opcode layout and behaviour and differ only in the index register, so a single set
    /// of handlers with the parameter <c>isIY</c> fills both tables.
    /// </para>
    /// <para>
    /// Coverage is the documented opcode set: the <c>ADD IX/IY,rp</c>, <c>LD IX/IY,nn</c>, <c>LD (nn),IX/IY</c>, <c>LD
    /// IX/IY,(nn)</c>, <c>INC/DEC IX/IY</c>, <c>PUSH/POP IX/IY</c>, <c>EX (SP),IX/IY</c>, <c>JP (IX/IY)</c>, <c>LD
    /// SP,IX/IY</c> group, plus the indexed (IX+d) and (IY+d) load and store, ALU, INC, DEC and LD n variants.
    /// </para>
    /// <para>
    /// The opcodes that name H or L work on the high or low half of the index register (<c>IXH</c>, <c>IXL</c>,
    /// <c>IYH</c>, <c>IYL</c>). Zilog's manual leaves these out, but the chip has them and much software uses them; the
    /// source is Sean Young, "The Undocumented Z80 Documented", the chapter on the DD and FD prefixes. An opcode that
    /// uses neither HL, H nor L is not registered here: it runs from the root table through the <c>IsPrefixFallback</c>
    /// path (the prefix costs 4 T-states).
    /// </para>
    /// </remarks>
    public partial class Z80Instructionset
    {
        // Register numbers in an opcode: 4 is H and 5 is L, 6 stands for (HL).
        private const int GprH = 4;
        private const int GprL = 5;
        private const int GprMemory = 6;

        /// <summary>
        /// An 8-bit ALU operation on A, such as <see cref="OpAdd"/>.
        /// </summary>
        /// <param name="operand">
        /// The other operand.
        /// </param>
        private delegate void ByteAluOp(byte operand);

        /// <summary>
        /// Register every DD-prefix and FD-prefix handler. Called from <see cref="InitializeInstructions"/>.
        /// </summary>
        private void RegisterDDFDPrefix()
        {
            RegisterIndexPrefix(isIY: false);
            RegisterIndexPrefix(isIY: true);
        }

        private void RegisterIndexPrefix(bool isIY)
        {
            // ── 16-bit register-pair ops on IX/IY ──
            AddIndex(isIY, 0x09, "ADD IX,BC",  () => DoAddIdxRp(isIY, BC),        cycles: 15);
            AddIndex(isIY, 0x19, "ADD IX,DE",  () => DoAddIdxRp(isIY, DE),        cycles: 15);
            AddIndex(isIY, 0x29, "ADD IX,IX",  () => DoAddIdxRp(isIY, GetIX(isIY)), cycles: 15);
            AddIndex(isIY, 0x39, "ADD IX,SP",  () => DoAddIdxRp(isIY, _regs.State.SP), cycles: 15);

            AddIndex(isIY, 0x21, "LD IX,nn",   () => SetIX(isIY, _regs.Fetched!.OperandData), cycles: 14, operand: Z80OperandKind.Immediate16);
            AddIndex(isIY, 0x22, "LD (nn),IX", () => _bus.WriteMemory16(_regs.Fetched!.OperandData, GetIX(isIY)), cycles: 20, operand: Z80OperandKind.Address16);
            AddIndex(isIY, 0x2A, "LD IX,(nn)", () => SetIX(isIY, _bus.ReadMemory16(_regs.Fetched!.OperandData)), cycles: 20, operand: Z80OperandKind.Address16);
            AddIndex(isIY, 0x23, "INC IX",     () => SetIX(isIY, (ushort)(GetIX(isIY) + 1)), cycles: 10);
            AddIndex(isIY, 0x2B, "DEC IX",     () => SetIX(isIY, (ushort)(GetIX(isIY) - 1)), cycles: 10);

            AddIndex(isIY, 0xE5, "PUSH IX",    () => PushWord(GetIX(isIY)), cycles: 15);
            AddIndex(isIY, 0xE1, "POP IX",     () => SetIX(isIY, PopWord()), cycles: 14);
            AddIndex(isIY, 0xE3, "EX (SP),IX", () => DoExSpIdx(isIY),        cycles: 23);
            AddIndex(isIY, 0xE9, "JP (IX)",    () => _regs.State.PC = GetIX(isIY), cycles: 8);
            AddIndex(isIY, 0xF9, "LD SP,IX",   () => _regs.State.SP = GetIX(isIY), cycles: 10);

            // ── (IX+d) / (IY+d) 8-bit loads — LD r,(IX+d) and LD (IX+d),r ──
            // Opcode 0x46/0x4E/0x56/0x5E/0x66/0x6E/0x7E handle LD r,(IX+d); 0x70-0x77 handle LD (IX+d),r (no 0x76 — that would collide with HALT).
            byte[] ldRIdxOps = { 0x46, 0x4E, 0x56, 0x5E, 0x66, 0x6E, 0x7E };
            int[]  ldRIdxDst = { 0,    1,    2,    3,    4,    5,    7    };
            for (int i = 0; i < ldRIdxOps.Length; i++)
            {
                int dst = ldRIdxDst[i];
                AddIndex(isIY, ldRIdxOps[i], $"LD r,(IX+d)", () => LoadRegisterFromIndexed(isIY, dst), cycles: 19, operand: Z80OperandKind.Displacement8);
            }
            for (int src = 0; src < 8; src++)
            {
                if (src == 6) continue; // no LD (IX+d),(HL)
                int srcCopy = src;
                AddIndex(isIY, (byte)(0x70 | src), $"LD (IX+d),r", () => StoreRegisterIndexed(isIY, srcCopy), cycles: 19, operand: Z80OperandKind.Displacement8);
            }

            // ── LD (IX+d),n — immediate store ──
            // Special two-operand case: displacement byte THEN immediate value.
            // The fetch pipeline's Displacement8 kind only reads the displacement;
            // the immediate is read inline from OperandData by adjusting
            // InstructionSize after the displacement is consumed.
            AddIndex(isIY, 0x36, "LD (IX+d),n", () => StoreImmediateIndexed(isIY), cycles: 19, operand: Z80OperandKind.Displacement8);

            // ── ALU with (IX+d) — ADD/ADC/SUB/SBC/AND/XOR/OR/CP A,(IX+d) ──
            AddIndex(isIY, 0x86, "ADD A,(IX+d)", () => DoAluIdx(isIY, OpAdd), cycles: 19, operand: Z80OperandKind.Displacement8);
            AddIndex(isIY, 0x8E, "ADC A,(IX+d)", () => DoAluIdx(isIY, OpAdc), cycles: 19, operand: Z80OperandKind.Displacement8);
            AddIndex(isIY, 0x96, "SUB (IX+d)",   () => DoAluIdx(isIY, OpSub), cycles: 19, operand: Z80OperandKind.Displacement8);
            AddIndex(isIY, 0x9E, "SBC A,(IX+d)", () => DoAluIdx(isIY, OpSbc), cycles: 19, operand: Z80OperandKind.Displacement8);
            AddIndex(isIY, 0xA6, "AND (IX+d)",   () => DoAluIdx(isIY, OpAnd), cycles: 19, operand: Z80OperandKind.Displacement8);
            AddIndex(isIY, 0xAE, "XOR (IX+d)",   () => DoAluIdx(isIY, OpXor), cycles: 19, operand: Z80OperandKind.Displacement8);
            AddIndex(isIY, 0xB6, "OR (IX+d)",    () => DoAluIdx(isIY, OpOr),  cycles: 19, operand: Z80OperandKind.Displacement8);
            AddIndex(isIY, 0xBE, "CP (IX+d)",    () => DoAluIdx(isIY, OpCp),  cycles: 19, operand: Z80OperandKind.Displacement8);

            // ── INC/DEC (IX+d) — 23 T-states, read-modify-write ──
            AddIndex(isIY, 0x34, "INC (IX+d)", () => DoIncDecIdx(isIY, isInc: true),  cycles: 23, operand: Z80OperandKind.Displacement8);
            AddIndex(isIY, 0x35, "DEC (IX+d)", () => DoIncDecIdx(isIY, isInc: false), cycles: 23, operand: Z80OperandKind.Displacement8);

            RegisterIndexHalves(isIY);
        }

        /// <summary>
        /// Registers the opcodes that work on one half of IX or IY: LD r,r' with H or L on either side, LD n, INC, DEC
        /// and the eight sums and tests on A.
        /// </summary>
        /// <remarks>
        /// A form that also uses (HL) is left out: there the prefix changes the address only, and H and L stay
        /// themselves (LD H,(IX+d)).
        /// </remarks>
        /// <param name="isIY">
        /// True for IY (prefix FD), false for IX (prefix DD).
        /// </param>
        private void RegisterIndexHalves(bool isIY)
        {
            string[] names = { "B", "C", "D", "E", "IXH", "IXL", "(HL)", "A" };
            for (int dst = 0; dst < 8; dst++)
            {
                for (int src = 0; src < 8; src++)
                {
                    if (dst == GprMemory || src == GprMemory) continue;
                    if (dst != GprH && dst != GprL && src != GprH && src != GprL) continue;
                    int dstReg = dst;
                    int srcReg = src;
                    AddIndex(isIY, (byte)(0x40 | (dst << 3) | src), $"LD {names[dst]},{names[src]}",
                        () => WriteGprOrHalf(isIY, dstReg, ReadGprOrHalf(isIY, srcReg)), cycles: 8, undocumented: true);
                }
            }

            string[] aluNames = { "ADD", "ADC", "SUB", "SBC", "AND", "XOR", "OR", "CP" };
            ByteAluOp[] aluOps = { OpAdd, OpAdc, OpSub, OpSbc, OpAnd, OpXor, OpOr, OpCp };
            for (int half = GprH; half <= GprL; half++)
            {
                int reg = half;
                AddIndex(isIY, (byte)(0x04 | (half << 3)), $"INC {names[half]}", () => WriteGprOrHalf(isIY, reg, AluInc8(ReadGprOrHalf(isIY, reg))), cycles: 8, undocumented: true);
                AddIndex(isIY, (byte)(0x05 | (half << 3)), $"DEC {names[half]}", () => WriteGprOrHalf(isIY, reg, AluDec8(ReadGprOrHalf(isIY, reg))), cycles: 8, undocumented: true);
                AddIndex(isIY, (byte)(0x06 | (half << 3)), $"LD {names[half]},n", () => WriteGprOrHalf(isIY, reg, (byte)_regs.Fetched!.OperandData), cycles: 11, operand: Z80OperandKind.Immediate8, undocumented: true);
                for (int op = 0; op < aluOps.Length; op++)
                {
                    ByteAluOp aluOp = aluOps[op];
                    AddIndex(isIY, (byte)(0x80 | (op << 3) | half), $"{aluNames[op]} A,{names[half]}", () => aluOp(ReadGprOrHalf(isIY, reg)), cycles: 8, undocumented: true);
                }
            }
        }

        /// <summary>
        /// Registers an opcode in the table of IX or of IY, so the call sites need no test of <paramref name="isIY"/>.
        /// </summary>
        /// <param name="isIY">
        /// True for IY (prefix FD), false for IX (prefix DD).
        /// </param>
        /// <param name="opcode">
        /// The opcode byte, which is the index in the table.
        /// </param>
        /// <param name="name">
        /// The assembler text for IX; for IY the register name is replaced.
        /// </param>
        /// <param name="handler">
        /// Runs the instruction.
        /// </param>
        /// <param name="cycles">
        /// Length in T-states; for a conditional branch the length when it is not taken.
        /// </param>
        /// <param name="operand">
        /// The kind of operand bytes that follow the opcode.
        /// </param>
        /// <param name="undocumented">
        /// True when Zilog's manual leaves the opcode out.
        /// </param>
        private void AddIndex(bool isIY, byte opcode, string name, InstructionExecute handler, byte cycles, Z80OperandKind operand = Z80OperandKind.None, bool undocumented = false)
        {
            if (isIY) AddFD(opcode, name.Replace("IX", "IY"), handler, cycles, operand, undocumented);
            else      AddDD(opcode, name,                     handler, cycles, operand, undocumented);
        }

        // ─── IX / IY accessors ─────────────────────────────────────────────
        private ushort GetIX(bool isIY) => isIY ? _regs.State.IY : _regs.State.IX;

        private void SetIX(bool isIY, ushort value)
        {
            if (isIY) _regs.State.IY = value; else _regs.State.IX = value;
        }

        /// <summary>
        /// Reads a register by its opcode number, with the index register's halves in place of H and L.
        /// </summary>
        /// <param name="isIY">
        /// True for IY (prefix FD), false for IX (prefix DD).
        /// </param>
        /// <param name="reg">
        /// Its number in an opcode: 0 to 5 are B, C, D, E, H and L, 7 is A.
        /// </param>
        /// <returns>
        /// The value of the register.
        /// </returns>
        private byte ReadGprOrHalf(bool isIY, int reg) => reg switch
        {
            GprH => (byte)(GetIX(isIY) >> 8),
            GprL => (byte)GetIX(isIY),
            _ => ReadGpr(reg),
        };

        /// <summary>
        /// Writes a register by its opcode number, with the index register's halves in place of H and L.
        /// </summary>
        /// <param name="isIY">
        /// True for IY (prefix FD), false for IX (prefix DD).
        /// </param>
        /// <param name="reg">
        /// Its number in an opcode: 0 to 5 are B, C, D, E, H and L, 7 is A.
        /// </param>
        /// <param name="value">
        /// The new value.
        /// </param>
        private void WriteGprOrHalf(bool isIY, int reg, byte value)
        {
            switch (reg)
            {
                case GprH: SetIX(isIY, (ushort)((value << 8) | (GetIX(isIY) & 0x00FF))); break;
                case GprL: SetIX(isIY, (ushort)((GetIX(isIY) & 0xFF00) | value)); break;
                default: WriteGpr(reg, value); break;
            }
        }

        // ─── ADD IX/IY,rp — 16-bit add, affects H and C only ──────────────
        private void DoAddIdxRp(bool isIY, ushort rp)
        {
            ushort ix = GetIX(isIY);
            int sum = ix + rp;
            ushort result = (ushort)sum;

            Z80Flags preserve = _regs.State.F & (Z80Flags.S | Z80Flags.Z | Z80Flags.P);
            Z80Flags f = preserve;
            if (((ix ^ rp ^ result) & 0x1000) != 0) f |= Z80Flags.H;
            if (sum > 0xFFFF) f |= Z80Flags.C;
            f |= (Z80Flags)((result >> 8) & 0x28);  // X/U from high byte of result
            _regs.State.F = f;

            SetIX(isIY, result);
        }

        // ─── EX (SP),IX/IY ─────────────────────────────────────────────────
        private void DoExSpIdx(bool isIY)
        {
            // As EX (SP),HL: 23 (4, 4, 3, 4, 3, 5), the high byte written first (Zilog p. 128).
            ushort sp = _regs.State.SP;
            ushort spHigh = (ushort)(sp + 1);
            byte lo = _bus.ReadMemory(sp);
            byte hi = _bus.ReadMemory(spHigh);
            Idle(spHigh, 1);
            ushort ix = GetIX(isIY);
            _bus.WriteMemory(spHigh, (byte)(ix >> 8));
            _bus.WriteMemory(sp,     (byte)(ix & 0xFF));
            Idle(sp, 2);
            SetIX(isIY, (ushort)((hi << 8) | lo));
        }

        // ─── (IX+d) addressing — effective-address helper ──────────────────
        private ushort EffIdx(bool isIY) => (ushort)(GetIX(isIY) + _regs.Fetched!.DisplacementOperand);

        // The address for an instruction of three bytes, which takes five T-states to add the displacement, with
        // the address of the displacement byte on the bus: LD r,(IX+d) 19 (4, 4, 3, 5, 3) (Zilog p. 75); Sinclair
        // Wiki, "Contended memory": pc+2:1 x 5.
        private ushort EffIdxAfterAdding(bool isIY)
        {
            Idle(LastByteAddress, 5);
            return EffIdx(isIY);
        }

        private void LoadRegisterFromIndexed(bool isIY, int dstReg)
        {
            byte v = _bus.ReadMemory(EffIdxAfterAdding(isIY));
            WriteGpr(dstReg, v);
        }

        private void StoreRegisterIndexed(bool isIY, int srcReg)
        {
            byte v = ReadGpr(srcReg);
            _bus.WriteMemory(EffIdxAfterAdding(isIY), v);
        }

        private void StoreImmediateIndexed(bool isIY)
        {
            // Two-operand encoding: DD 36 d n. The fetch pipeline stopped at
            // d (Displacement8). Pull n inline from PC.
            // The displacement is added while n is read, and that read is two T-states longer: 19 (4, 4, 3, 5, 3)
            // (Zilog p. 86); Sinclair Wiki, "Contended memory": pc+2:3, pc+3:3, pc+3:1 x 2.
            ushort ea = EffIdx(isIY);
            byte n = _cpu.ReadProgramByte(_regs.State.PC);
            _regs.State.PC = (ushort)(_regs.State.PC + 1);
            Idle(LastByteAddress, 2);
            _bus.WriteMemory(ea, n);
        }

        private void DoAluIdx(bool isIY, ByteAluOp op)
        {
            byte v = _bus.ReadMemory(EffIdxAfterAdding(isIY));
            op(v);
        }

        private void DoIncDecIdx(bool isIY, bool isInc)
        {
            ushort ea = EffIdxAfterAdding(isIY);
            byte v = _bus.ReadMemory(ea);
            Idle(ea, 1);   // 23 (4, 4, 3, 5, 4, 3): the read is one T-state longer (Zilog p. 168)
            byte result = isInc ? AluInc8(v) : AluDec8(v);
            _bus.WriteMemory(ea, result);
        }
    }
}
