//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/cpu/pic16c5x/pic16c5x.cpp
//   license:BSD-3-Clause, copyright-holders:Tony La Porta
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// PIC16C5x instruction set: the two dispatch tables and all 33 instruction
    /// handlers. The tables are populated once in the constructor, exactly mirroring
    /// the 256-entry main opcode table and the 16-entry system-opcode table.
    /// </summary>
    /// <remarks>
    /// <see cref="MainTable"/> is indexed by the top 8 bits of the 12-bit opcode word
    /// (<c>(opcode &gt;&gt; 4) &amp; 0xFF</c>); the low bits are operand fields, so a
    /// single mnemonic occupies a contiguous run of slots. <see cref="SpecialTable"/>
    /// is the 16-entry system-opcode table consulted only by the CMOS parts for the
    /// <c>0x00x</c> opcodes (OPTION / SLEEP / CLRWDT / TRIS) — on the GI parts those
    /// encodings fall through the main table as NOP.
    /// </remarks>
    public partial class Pic16C5xInstructionset : IInstructionset
    {
        /// <summary>
        /// Owning CPU — handlers call its register-file / stack / port / timer helpers.
        /// </summary>
        private readonly Pic16C5xCpu _cpu;

        /// <summary>
        /// Register file — handlers read/write W, STATUS, the opcode word, etc. directly.
        /// </summary>
        private readonly Pic16C5xRegisters _regs;

        /// <summary>
        /// 256-entry main dispatch table, indexed by the top 8 bits of the opcode word.
        /// </summary>
        public readonly Pic16C5xInstruction[] MainTable = new Pic16C5xInstruction[256];

        /// <summary>
        /// 16-entry system-opcode table (CMOS-only path) for the <c>0x00x</c> opcodes.
        /// </summary>
        public readonly Pic16C5xInstruction[] SpecialTable = new Pic16C5xInstruction[16];

        /// <summary>
        /// The distinct instruction descriptors (one per mnemonic) for diagnostics.
        /// </summary>
        private readonly List<Pic16C5xInstruction> _distinct = new List<Pic16C5xInstruction>();

        /// <inheritdoc/>
        public int InstructionCount => _distinct.Count;

        /// <summary>
        /// Build the instruction set bound to <paramref name="cpu"/> and <paramref name="regs"/>.
        /// </summary>
        /// <param name="cpu">
        /// Owning CPU.
        /// </param>
        /// <param name="regs">
        /// Register file.
        /// </param>
        public Pic16C5xInstructionset(Pic16C5xCpu cpu, Pic16C5xRegisters regs)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _regs = regs ?? throw new ArgumentNullException(nameof(regs));
            BuildTables();
        }

        /// <summary>
        /// Look up the main-table handler for <paramref name="opcode"/>, interpreting it
        /// as the top-8-bit dispatch index. (PIC has no 1:1 byte-opcode mapping; this is
        /// the interface contract's best fit and is used by diagnostics, not the hot path.)
        /// </summary>
        /// <param name="opcode">
        /// Top-8-bit dispatch index.
        /// </param>
        /// <returns>
        /// The handler descriptor for that index.
        /// </returns>
        public InstructionBase? LookupInstruction(byte opcode)
        {
            return MainTable[opcode];
        }

        /// <summary>
        /// List every distinct mnemonic the core implements.
        /// </summary>
        /// <returns>
        /// One human-readable line per mnemonic.
        /// </returns>
        public IReadOnlyList<string> DumpOpCodes()
        {
            List<string> list = new List<string>(_distinct.Count + 1);
            for (int i = 0; i < _distinct.Count; i++)
            {
                list.Add(_distinct[i].OpCodeName);
            }
            list.Add($"Total number of implemented mnemonics {_distinct.Count}");
            return list;
        }

        // ── Operand accessors (file address / bit position / literal) ──

        /// <summary>
        /// F — file-register address operand (opcode bits 0-4).
        /// </summary>
        private byte Addr => (byte)(_regs.State.Opcode & 0x1F);

        /// <summary>
        /// B — bit position operand (opcode bits 5-7).
        /// </summary>
        private int BitPos => (_regs.State.Opcode >> 5) & 7;

        /// <summary>
        /// K — 8-bit literal operand (opcode low byte).
        /// </summary>
        private byte Lit => (byte)(_regs.State.Opcode & 0xFF);

        // ── ALU flag computation ─────────────────────────────────────────────

        /// <summary>
        /// Set/clear the Z flag from the ALU latch.
        /// </summary>
        private void CalcZeroFlag()
        {
            if (_regs.State.ALU == 0)
                _regs.State.STATUS |= StatusBits.Z;
            else
                _regs.State.STATUS &= ~StatusBits.Z;
        }

        /// <summary>
        /// Compute Z, C and DC for an addition. Carry is set when the 8-bit result
        /// wrapped (result &lt; augend); digit-carry likewise on the low nibble.
        /// </summary>
        /// <param name="augend">
        /// The value W was added to (the original file-register byte).
        /// </param>
        private void CalcAddFlags(byte augend)
        {
            CalcZeroFlag();

            if (augend > _regs.State.ALU)
                _regs.State.STATUS |= StatusBits.C;
            else
                _regs.State.STATUS &= ~StatusBits.C;

            if ((augend & 0x0F) > (_regs.State.ALU & 0x0F))
                _regs.State.STATUS |= StatusBits.DC;
            else
                _regs.State.STATUS &= ~StatusBits.DC;
        }

        /// <summary>
        /// Compute Z, C and DC for a subtraction. C is the inverted borrow (set when no
        /// borrow occurred, i.e. minuend &gt;= result); DC likewise on the low nibble.
        /// </summary>
        /// <param name="minuend">
        /// The value W was subtracted from (the original file-register byte).
        /// </param>
        private void CalcSubFlags(byte minuend)
        {
            CalcZeroFlag();

            if (minuend < _regs.State.ALU)
                _regs.State.STATUS &= ~StatusBits.C; // borrow
            else
                _regs.State.STATUS |= StatusBits.C;

            if ((minuend & 0x0F) < (_regs.State.ALU & 0x0F))
                _regs.State.STATUS &= ~StatusBits.DC;
            else
                _regs.State.STATUS |= StatusBits.DC;
        }

        // ── Dispatch-table construction ──────────────────────────────────────

        /// <summary>
        /// Populate both dispatch tables to match the 256-entry main opcode table and
        /// the 16-entry system-opcode table exactly: one descriptor per mnemonic, placed in every
        /// slot that decodes to it, with the right base cycle count (2 for
        /// CALL / GOTO / RETLW, 1 otherwise).
        /// </summary>
        private void BuildTables()
        {
            // Create one descriptor per mnemonic (reused across all of its table slots).
            Pic16C5xInstruction nop = Make("nop", OpNOP, 1);
            Pic16C5xInstruction illegal = Make("illegal", OpILLEGAL, 1);
            Pic16C5xInstruction movwf = Make("movwf", OpMOVWF, 1);
            Pic16C5xInstruction clrw = Make("clrw", OpCLRW, 1);
            Pic16C5xInstruction clrf = Make("clrf", OpCLRF, 1);
            Pic16C5xInstruction subwf = Make("subwf", OpSUBWF, 1);
            Pic16C5xInstruction decf = Make("decf", OpDECF, 1);
            Pic16C5xInstruction iorwf = Make("iorwf", OpIORWF, 1);
            Pic16C5xInstruction andwf = Make("andwf", OpANDWF, 1);
            Pic16C5xInstruction xorwf = Make("xorwf", OpXORWF, 1);
            Pic16C5xInstruction addwf = Make("addwf", OpADDWF, 1);
            Pic16C5xInstruction movf = Make("movf", OpMOVF, 1);
            Pic16C5xInstruction comf = Make("comf", OpCOMF, 1);
            Pic16C5xInstruction incf = Make("incf", OpINCF, 1);
            Pic16C5xInstruction decfsz = Make("decfsz", OpDECFSZ, 1);
            Pic16C5xInstruction rrf = Make("rrf", OpRRF, 1);
            Pic16C5xInstruction rlf = Make("rlf", OpRLF, 1);
            Pic16C5xInstruction swapf = Make("swapf", OpSWAPF, 1);
            Pic16C5xInstruction incfsz = Make("incfsz", OpINCFSZ, 1);
            Pic16C5xInstruction bcf = Make("bcf", OpBCF, 1);
            Pic16C5xInstruction bsf = Make("bsf", OpBSF, 1);
            Pic16C5xInstruction btfsc = Make("btfsc", OpBTFSC, 1);
            Pic16C5xInstruction btfss = Make("btfss", OpBTFSS, 1);
            Pic16C5xInstruction retlw = Make("retlw", OpRETLW, 2);
            Pic16C5xInstruction call = Make("call", OpCALL, 2);
            Pic16C5xInstruction goto_ = Make("goto", OpGOTO, 2);
            Pic16C5xInstruction movlw = Make("movlw", OpMOVLW, 1);
            Pic16C5xInstruction iorlw = Make("iorlw", OpIORLW, 1);
            Pic16C5xInstruction andlw = Make("andlw", OpANDLW, 1);
            Pic16C5xInstruction xorlw = Make("xorlw", OpXORLW, 1);
            Pic16C5xInstruction option = Make("option", OpOPTION, 1);
            Pic16C5xInstruction sleep = Make("sleep", OpSLEEP, 1);
            Pic16C5xInstruction clrwdt = Make("clrwdt", OpCLRWDT, 1);
            Pic16C5xInstruction tris = Make("tris", OpTRIS, 1);

            // Main table layout (index = top 8 bits of the 12-bit opcode). Ranges are the
            // exact main-table groupings; the comment shows the opcode range each
            // covers (top-index<<4 .. (top-index<<4)|0xF).
            Fill(0x00, 0x00, nop);     // 0x000        NOP
            Fill(0x01, 0x01, illegal); // 0x010-0x01F  (unused)
            Fill(0x02, 0x03, movwf);   // 0x020-0x03F  MOVWF f
            Fill(0x04, 0x04, clrw);    // 0x040-0x04F  CLRW
            Fill(0x05, 0x05, illegal); // 0x050-0x05F  (unused)
            Fill(0x06, 0x07, clrf);    // 0x060-0x07F  CLRF f
            Fill(0x08, 0x0B, subwf);   // 0x080-0x0BF  SUBWF f,d
            Fill(0x0C, 0x0F, decf);    // 0x0C0-0x0FF  DECF f,d
            Fill(0x10, 0x13, iorwf);   // 0x100-0x13F  IORWF f,d
            Fill(0x14, 0x17, andwf);   // 0x140-0x17F  ANDWF f,d
            Fill(0x18, 0x1B, xorwf);   // 0x180-0x1BF  XORWF f,d
            Fill(0x1C, 0x1F, addwf);   // 0x1C0-0x1FF  ADDWF f,d
            Fill(0x20, 0x23, movf);    // 0x200-0x23F  MOVF f,d
            Fill(0x24, 0x27, comf);    // 0x240-0x27F  COMF f,d
            Fill(0x28, 0x2B, incf);    // 0x280-0x2BF  INCF f,d
            Fill(0x2C, 0x2F, decfsz);  // 0x2C0-0x2FF  DECFSZ f,d
            Fill(0x30, 0x33, rrf);     // 0x300-0x33F  RRF f,d
            Fill(0x34, 0x37, rlf);     // 0x340-0x37F  RLF f,d
            Fill(0x38, 0x3B, swapf);   // 0x380-0x3BF  SWAPF f,d
            Fill(0x3C, 0x3F, incfsz);  // 0x3C0-0x3FF  INCFSZ f,d
            Fill(0x40, 0x4F, bcf);     // 0x400-0x4FF  BCF f,b
            Fill(0x50, 0x5F, bsf);     // 0x500-0x5FF  BSF f,b
            Fill(0x60, 0x6F, btfsc);   // 0x600-0x6FF  BTFSC f,b
            Fill(0x70, 0x7F, btfss);   // 0x700-0x7FF  BTFSS f,b
            Fill(0x80, 0x8F, retlw);   // 0x800-0x8FF  RETLW k   (2 cycles)
            Fill(0x90, 0x9F, call);    // 0x900-0x9FF  CALL k    (2 cycles)
            Fill(0xA0, 0xBF, goto_);   // 0xA00-0xBFF  GOTO a    (2 cycles)
            Fill(0xC0, 0xCF, movlw);   // 0xC00-0xCFF  MOVLW k
            Fill(0xD0, 0xDF, iorlw);   // 0xD00-0xDFF  IORLW k
            Fill(0xE0, 0xEF, andlw);   // 0xE00-0xEFF  ANDLW k
            Fill(0xF0, 0xFF, xorlw);   // 0xF00-0xFFF  XORLW k

            // System-opcode table (CMOS-only path) — the 16-entry system-opcode table.
            SpecialTable[0x0] = nop;     // 0x000 NOP
            SpecialTable[0x1] = illegal; // 0x001
            SpecialTable[0x2] = option;  // 0x002 OPTION
            SpecialTable[0x3] = sleep;   // 0x003 SLEEP
            SpecialTable[0x4] = clrwdt;  // 0x004 CLRWDT
            SpecialTable[0x5] = tris;    // 0x005 TRIS A
            SpecialTable[0x6] = tris;    // 0x006 TRIS B
            SpecialTable[0x7] = tris;    // 0x007 TRIS C
            for (int i = 0x8; i <= 0xF; i++) SpecialTable[i] = illegal; // 0x008-0x00F unused
        }

        /// <summary>
        /// Create a descriptor and record it in the distinct-mnemonic list.
        /// </summary>
        private Pic16C5xInstruction Make(string mnemonic, InstructionExecute execute, byte cycles)
        {
            Pic16C5xInstruction inst = new Pic16C5xInstruction(mnemonic, execute, cycles);
            _distinct.Add(inst);
            return inst;
        }

        /// <summary>
        /// Assign <paramref name="inst"/> to every main-table slot in the inclusive index range.
        /// </summary>
        private void Fill(int loIndex, int hiIndex, Pic16C5xInstruction inst)
        {
            for (int i = loIndex; i <= hiIndex; i++)
            {
                MainTable[i] = inst;
            }
        }
    }
}
