//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// The MCS-51 opcode table: all 256 opcodes (255 instructions and the reserved A5h).
    /// </summary>
    /// <remarks>
    /// Opcode map: pages 2-25 to 2-27. Bytes and oscillator periods: Table 10, pages 2-21 to
    /// 2-24 (12 periods = 1 machine cycle, 24 = 2, 48 = 4).
    /// </remarks>
    public sealed class Mcs51Instructionset : IInstructionset
    {
        /// <summary>
        /// The table, indexed by opcode.
        /// </summary>
        private readonly Mcs51Instruction[] _table;

        /// <summary>
        /// Wrap a table built by <see cref="BuildTable"/>.
        /// </summary>
        /// <param name="table">
        /// The 256-entry table.
        /// </param>
        internal Mcs51Instructionset(Mcs51Instruction[] table)
        {
            _table = table;
        }

        /// <inheritdoc/>
        public int InstructionCount => _table.Length;

        /// <summary>
        /// The entry for one opcode.
        /// </summary>
        /// <param name="opcode">
        /// The opcode byte.
        /// </param>
        /// <returns>
        /// The entry (never null: every opcode has one).
        /// </returns>
        public Mcs51Instruction Lookup(byte opcode) => _table[opcode];

        /// <inheritdoc/>
        public InstructionBase? LookupInstruction(byte opcode) => _table[opcode];

        /// <inheritdoc/>
        public IReadOnlyList<string> DumpOpCodes()
        {
            List<string> lines = new List<string>(_table.Length);
            for (int i = 0; i < _table.Length; i++)
            {
                Mcs51Instruction inst = _table[i];
                lines.Add(i.ToString("X2") + "  " + inst.Format + "  bytes " + inst.Length + "  cycles " + inst.Cycles);
            }
            return lines;
        }

        /// <summary>
        /// Build the 256-entry table.
        /// </summary>
        /// <returns>
        /// The table, indexed by opcode.
        /// </returns>
        internal static Mcs51Instruction[] BuildTable()
        {
            Mcs51Instruction[] t = new Mcs51Instruction[256];
            const InstructionFlags None = InstructionFlags.None;
            const InstructionFlags Branch = InstructionFlags.IsControlInstruction;
            const InstructionFlags Conditional = InstructionFlags.IsControlInstruction | InstructionFlags.IsConditionalBranch;
            const InstructionFlags Call = InstructionFlags.IsCallInstruction | InstructionFlags.IsControlInstruction | InstructionFlags.IsStackInstruction;
            const InstructionFlags Return = InstructionFlags.IsReturnInstruction | InstructionFlags.IsControlInstruction | InstructionFlags.IsStackInstruction;
            const InstructionFlags Alu = InstructionFlags.AffectsFlags;

            // The rows that repeat across the map: AJMP at x1h for even x, ACALL at x1h for odd x.
            for (int x = 0; x < 8; x++)
            {
                byte ajmp = (byte)((x << 5) | 0x01);
                byte acall = (byte)((x << 5) | 0x11);
                Set(t, ajmp, "AJMP {a11}", 2, 2, Mcs51Ops.Ajmp, Branch);
                Set(t, acall, "ACALL {a11}", 2, 2, Mcs51Ops.Acall, Call);
            }

            // ── Row 0x: NOP, LJMP, RR, INC.
            Set(t, 0x00, "NOP", 1, 1, Mcs51Ops.Nop, None);
            Set(t, 0x02, "LJMP {a16}", 3, 2, Mcs51Ops.Ljmp, Branch);
            Set(t, 0x03, "RR A", 1, 1, Mcs51Ops.RrA, None);
            Set(t, 0x04, "INC A", 1, 1, Mcs51Ops.IncA, None);
            Set(t, 0x05, "INC {d1}", 2, 1, Mcs51Ops.IncDirect, None);
            SetIndirectAndRegisters(t, 0x06, "INC", "", 1, 1, Mcs51Ops.IncIndirect, Mcs51Ops.IncRegister, 1, 1, None);

            // ── Row 1x: JBC, LCALL, RRC, DEC.
            Set(t, 0x10, "JBC {b1},{r2}", 3, 2, Mcs51Ops.Jbc, Conditional);
            Set(t, 0x12, "LCALL {a16}", 3, 2, Mcs51Ops.Lcall, Call);
            Set(t, 0x13, "RRC A", 1, 1, Mcs51Ops.RrcA, Alu);
            Set(t, 0x14, "DEC A", 1, 1, Mcs51Ops.DecA, None);
            Set(t, 0x15, "DEC {d1}", 2, 1, Mcs51Ops.DecDirect, None);
            SetIndirectAndRegisters(t, 0x16, "DEC", "", 1, 1, Mcs51Ops.DecIndirect, Mcs51Ops.DecRegister, 1, 1, None);

            // ── Row 2x: JB, RET, RL, ADD.
            Set(t, 0x20, "JB {b1},{r2}", 3, 2, Mcs51Ops.Jb, Conditional);
            Set(t, 0x22, "RET", 1, 2, Mcs51Ops.Ret, Return);
            Set(t, 0x23, "RL A", 1, 1, Mcs51Ops.RlA, None);
            SetAccumulatorRow(t, 0x20, "ADD A,", Mcs51Ops.Add, Alu);

            // ── Row 3x: JNB, RETI, RLC, ADDC.
            Set(t, 0x30, "JNB {b1},{r2}", 3, 2, Mcs51Ops.Jnb, Conditional);
            Set(t, 0x32, "RETI", 1, 2, Mcs51Ops.Reti, Return);
            Set(t, 0x33, "RLC A", 1, 1, Mcs51Ops.RlcA, Alu);
            SetAccumulatorRow(t, 0x30, "ADDC A,", Mcs51Ops.Addc, Alu);

            // ── Row 4x: JC, ORL.
            Set(t, 0x40, "JC {r1}", 2, 2, Mcs51Ops.Jc, Conditional);
            Set(t, 0x42, "ORL {d1},A", 2, 1, Mcs51Ops.OrlDirect, None);
            Set(t, 0x43, "ORL {d1},#{i2}", 3, 2, Mcs51Ops.OrlDirect, None);
            SetAccumulatorRow(t, 0x40, "ORL A,", Mcs51Ops.OrlA, None);

            // ── Row 5x: JNC, ANL.
            Set(t, 0x50, "JNC {r1}", 2, 2, Mcs51Ops.Jnc, Conditional);
            Set(t, 0x52, "ANL {d1},A", 2, 1, Mcs51Ops.AnlDirect, None);
            Set(t, 0x53, "ANL {d1},#{i2}", 3, 2, Mcs51Ops.AnlDirect, None);
            SetAccumulatorRow(t, 0x50, "ANL A,", Mcs51Ops.AnlA, None);

            // ── Row 6x: JZ, XRL.
            Set(t, 0x60, "JZ {r1}", 2, 2, Mcs51Ops.Jz, Conditional);
            Set(t, 0x62, "XRL {d1},A", 2, 1, Mcs51Ops.XrlDirect, None);
            Set(t, 0x63, "XRL {d1},#{i2}", 3, 2, Mcs51Ops.XrlDirect, None);
            SetAccumulatorRow(t, 0x60, "XRL A,", Mcs51Ops.XrlA, None);

            // ── Row 7x: JNZ, ORL C, JMP @A+DPTR, MOV #data.
            Set(t, 0x70, "JNZ {r1}", 2, 2, Mcs51Ops.Jnz, Conditional);
            Set(t, 0x72, "ORL C,{b1}", 2, 2, Mcs51Ops.OrlC, Alu);
            Set(t, 0x73, "JMP @A+DPTR", 1, 2, Mcs51Ops.JmpIndirect, Branch);
            Set(t, 0x74, "MOV A,#{i1}", 2, 1, Mcs51Ops.MovA, None);
            Set(t, 0x75, "MOV {d1},#{i2}", 3, 2, Mcs51Ops.MovDirectImmediate, None);
            SetIndirectAndRegisters(t, 0x76, "MOV", ",#{i1}", 2, 1, Mcs51Ops.MovIndirectImmediate, Mcs51Ops.MovRegisterImmediate, 2, 1, None);

            // ── Row 8x: SJMP, ANL C, MOVC @A+PC, DIV, MOV direct.
            Set(t, 0x80, "SJMP {r1}", 2, 2, Mcs51Ops.Sjmp, Branch);
            Set(t, 0x82, "ANL C,{b1}", 2, 2, Mcs51Ops.AnlC, Alu);
            Set(t, 0x83, "MOVC A,@A+PC", 1, 2, Mcs51Ops.Movc, None);
            Set(t, 0x84, "DIV AB", 1, 4, Mcs51Ops.Div, Alu);
            Set(t, 0x85, "MOV {d2},{d1}", 3, 2, Mcs51Ops.MovDirectDirect, None);
            Set(t, 0x86, "MOV {d1},@R0", 2, 2, Mcs51Ops.MovDirectIndirect, None);
            Set(t, 0x87, "MOV {d1},@R1", 2, 2, Mcs51Ops.MovDirectIndirect, None);
            for (int n = 0; n < 8; n++) Set(t, (byte)(0x88 + n), "MOV {d1},R" + n, 2, 2, Mcs51Ops.MovDirectRegister, None);

            // ── Row 9x: MOV DPTR, MOV bit,C, MOVC @A+DPTR, SUBB.
            Set(t, 0x90, "MOV DPTR,#{i16}", 3, 2, Mcs51Ops.MovDptr, None);
            Set(t, 0x92, "MOV {b1},C", 2, 2, Mcs51Ops.MovBitC, None);
            Set(t, 0x93, "MOVC A,@A+DPTR", 1, 2, Mcs51Ops.Movc, None);
            SetAccumulatorRow(t, 0x90, "SUBB A,", Mcs51Ops.Subb, Alu);

            // ── Row Ax: ORL C,/bit, MOV C,bit, INC DPTR, MUL, reserved, MOV from direct.
            Set(t, 0xA0, "ORL C,/{b1}", 2, 2, Mcs51Ops.OrlC, Alu);
            Set(t, 0xA2, "MOV C,{b1}", 2, 1, Mcs51Ops.MovCBit, Alu);
            Set(t, 0xA3, "INC DPTR", 1, 2, Mcs51Ops.IncDptr, None);
            Set(t, 0xA4, "MUL AB", 1, 4, Mcs51Ops.Mul, Alu);
            Set(t, 0xA5, "DB A5h", 1, 1, Mcs51Ops.Reserved, None);
            SetIndirectAndRegisters(t, 0xA6, "MOV", ",{d1}", 2, 2, Mcs51Ops.MovIndirectDirect, Mcs51Ops.MovRegisterDirect, 2, 2, None);

            // ── Row Bx: ANL C,/bit, CPL, CJNE.
            Set(t, 0xB0, "ANL C,/{b1}", 2, 2, Mcs51Ops.AnlC, Alu);
            Set(t, 0xB2, "CPL {b1}", 2, 1, Mcs51Ops.CplBit, None);
            Set(t, 0xB3, "CPL C", 1, 1, Mcs51Ops.CplC, Alu);
            Set(t, 0xB4, "CJNE A,#{i1},{r2}", 3, 2, Mcs51Ops.Cjne, Conditional | Alu);
            Set(t, 0xB5, "CJNE A,{d1},{r2}", 3, 2, Mcs51Ops.Cjne, Conditional | Alu);
            SetIndirectAndRegisters(t, 0xB6, "CJNE", ",#{i1},{r2}", 3, 2, Mcs51Ops.Cjne, Mcs51Ops.Cjne, 3, 2, Conditional | Alu);

            // ── Row Cx: PUSH, CLR, SWAP, XCH.
            Set(t, 0xC0, "PUSH {d1}", 2, 2, Mcs51Ops.PushDirect, InstructionFlags.IsStackInstruction);
            Set(t, 0xC2, "CLR {b1}", 2, 1, Mcs51Ops.ClrBit, None);
            Set(t, 0xC3, "CLR C", 1, 1, Mcs51Ops.ClrC, Alu);
            Set(t, 0xC4, "SWAP A", 1, 1, Mcs51Ops.SwapA, None);
            Set(t, 0xC5, "XCH A,{d1}", 2, 1, Mcs51Ops.Xch, None);
            SetIndirectAndRegisters(t, 0xC6, "XCH A,", "", 1, 1, Mcs51Ops.Xch, Mcs51Ops.Xch, 1, 1, None);

            // ── Row Dx: POP, SETB, DA, DJNZ, XCHD.
            Set(t, 0xD0, "POP {d1}", 2, 2, Mcs51Ops.PopDirect, InstructionFlags.IsStackInstruction);
            Set(t, 0xD2, "SETB {b1}", 2, 1, Mcs51Ops.SetbBit, None);
            Set(t, 0xD3, "SETB C", 1, 1, Mcs51Ops.SetbC, Alu);
            Set(t, 0xD4, "DA A", 1, 1, Mcs51Ops.DecimalAdjust, Alu);
            Set(t, 0xD5, "DJNZ {d1},{r2}", 3, 2, Mcs51Ops.DjnzDirect, Conditional);
            Set(t, 0xD6, "XCHD A,@R0", 1, 1, Mcs51Ops.Xchd, None);
            Set(t, 0xD7, "XCHD A,@R1", 1, 1, Mcs51Ops.Xchd, None);
            for (int n = 0; n < 8; n++) Set(t, (byte)(0xD8 + n), "DJNZ R" + n + ",{r1}", 2, 2, Mcs51Ops.DjnzRegister, Conditional);

            // ── Row Ex: MOVX read, CLR A, MOV A.
            Set(t, 0xE0, "MOVX A,@DPTR", 1, 2, Mcs51Ops.MovxRead, None);
            Set(t, 0xE2, "MOVX A,@R0", 1, 2, Mcs51Ops.MovxRead, None);
            Set(t, 0xE3, "MOVX A,@R1", 1, 2, Mcs51Ops.MovxRead, None);
            Set(t, 0xE4, "CLR A", 1, 1, Mcs51Ops.ClrA, None);
            Set(t, 0xE5, "MOV A,{d1}", 2, 1, Mcs51Ops.MovA, None);
            SetIndirectAndRegisters(t, 0xE6, "MOV A,", "", 1, 1, Mcs51Ops.MovA, Mcs51Ops.MovA, 1, 1, None);

            // ── Row Fx: MOVX write, CPL A, MOV from A.
            Set(t, 0xF0, "MOVX @DPTR,A", 1, 2, Mcs51Ops.MovxWrite, None);
            Set(t, 0xF2, "MOVX @R0,A", 1, 2, Mcs51Ops.MovxWrite, None);
            Set(t, 0xF3, "MOVX @R1,A", 1, 2, Mcs51Ops.MovxWrite, None);
            Set(t, 0xF4, "CPL A", 1, 1, Mcs51Ops.CplA, None);
            Set(t, 0xF5, "MOV {d1},A", 2, 1, Mcs51Ops.MovDirectA, None);
            SetIndirectAndRegisters(t, 0xF6, "MOV", ",A", 1, 1, Mcs51Ops.MovIndirectA, Mcs51Ops.MovRegisterA, 1, 1, None);

            for (int i = 0; i < 256; i++)
            {
                if (t[i] == null) throw new InvalidOperationException("MCS-51 opcode table has no entry for " + i.ToString("X2") + "h.");
            }
            return t;
        }

        /// <summary>
        /// Fill one entry.
        /// </summary>
        /// <param name="t">
        /// The table.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        /// <param name="format">
        /// The disassembly pattern.
        /// </param>
        /// <param name="length">
        /// Bytes.
        /// </param>
        /// <param name="cycles">
        /// Machine cycles.
        /// </param>
        /// <param name="handler">
        /// The handler.
        /// </param>
        /// <param name="flags">
        /// Debugger flags.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// When the entry is already filled (a table typo).
        /// </exception>
        private static void Set(Mcs51Instruction[] t, byte opcode, string format, byte length, byte cycles, Mcs51OpHandler handler, InstructionFlags flags)
        {
            if (t[opcode] != null) throw new InvalidOperationException("MCS-51 opcode " + opcode.ToString("X2") + "h is defined twice.");
            t[opcode] = new Mcs51Instruction(opcode, format, length, cycles, handler, flags);
        }

        /// <summary>
        /// Fill the ten entries of a row's @R0, @R1 and R0 to R7 columns (low nibble 6 to F).
        /// </summary>
        /// <param name="t">
        /// The table.
        /// </param>
        /// <param name="first">
        /// The @R0 opcode (low nibble 6).
        /// </param>
        /// <param name="prefix">
        /// Text before the operand, e.g. "INC" or "MOV A,".
        /// </param>
        /// <param name="suffix">
        /// Text after the operand, e.g. ",A".
        /// </param>
        /// <param name="indirectLength">
        /// Bytes of the @Ri forms.
        /// </param>
        /// <param name="indirectCycles">
        /// Cycles of the @Ri forms.
        /// </param>
        /// <param name="indirect">
        /// The @Ri handler.
        /// </param>
        /// <param name="register">
        /// The Rn handler.
        /// </param>
        /// <param name="registerLength">
        /// Bytes of the Rn forms.
        /// </param>
        /// <param name="registerCycles">
        /// Cycles of the Rn forms.
        /// </param>
        /// <param name="flags">
        /// Debugger flags.
        /// </param>
        private static void SetIndirectAndRegisters(
            Mcs51Instruction[] t, byte first, string prefix, string suffix,
            byte indirectLength, byte indirectCycles, Mcs51OpHandler indirect, Mcs51OpHandler register,
            byte registerLength, byte registerCycles, InstructionFlags flags)
        {
            string space = prefix.EndsWith(",", StringComparison.Ordinal) ? string.Empty : " ";
            Set(t, first, prefix + space + "@R0" + suffix, indirectLength, indirectCycles, indirect, flags);
            Set(t, (byte)(first + 1), prefix + space + "@R1" + suffix, indirectLength, indirectCycles, indirect, flags);
            for (int n = 0; n < 8; n++)
            {
                Set(t, (byte)(first + 2 + n), prefix + space + "R" + n + suffix, registerLength, registerCycles, register, flags);
            }
        }

        /// <summary>
        /// Fill an accumulator row's #data, direct, @Ri and Rn columns (low nibble 4 to F), all
        /// one machine cycle, with the same handler.
        /// </summary>
        /// <param name="t">
        /// The table.
        /// </param>
        /// <param name="row">
        /// The row (high nibble, low nibble 0).
        /// </param>
        /// <param name="prefix">
        /// The text before the source operand, e.g. "ADD A,".
        /// </param>
        /// <param name="handler">
        /// The handler.
        /// </param>
        /// <param name="flags">
        /// Debugger flags.
        /// </param>
        private static void SetAccumulatorRow(Mcs51Instruction[] t, byte row, string prefix, Mcs51OpHandler handler, InstructionFlags flags)
        {
            Set(t, (byte)(row + 4), prefix + "#{i1}", 2, 1, handler, flags);
            Set(t, (byte)(row + 5), prefix + "{d1}", 2, 1, handler, flags);
            SetIndirectAndRegisters(t, (byte)(row + 6), prefix, string.Empty, 1, 1, handler, handler, 1, 1, flags);
        }
    }
}
