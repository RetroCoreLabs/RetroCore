//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Populates the three 6809 dispatch tables (root / 0x10 / 0x11) with
    /// every opcode defined in the Motorola MC6809 Programming Manual and
    /// a handful of commonly-referenced Hitachi 6309 opcodes marked as
    /// illegal on the 6809 so disassembly still renders something useful.
    /// </summary>
    /// <remarks>
    /// Cycle counts and byte lengths come from the MC6809 datasheet
    /// (<c>http://atjs.mbnet.fi/mc6809/Information/6809.htm</c>).
    /// Indexed-mode length fields are the base length excluding the extra
    /// bytes consumed by the post-byte — the fetch pipeline accounts for
    /// those dynamically from the post-byte sub-mode.
    /// </remarks>
    public partial class MC6809Instructionset
    {
        private partial void initializeInstructions()
        {
            AddRootTable();
            Add10Table();
            Add11Table();
        }

        private void AddRootTable()
        {
            // ── 0x00-0x0F ────────────────────────────────────────────────
            AddRoot(new MC6809Instruction(0x00, "NEG", NEG, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0x01, "OIM", OIM, MC6809AddressingMode.Direct, 6, 3, illegal: true));
            AddRoot(new MC6809Instruction(0x02, "AIM", AIM, MC6809AddressingMode.Direct, 6, 3, illegal: true));
            AddRoot(new MC6809Instruction(0x03, "COM", COM, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0x04, "LSR", LSR, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0x05, "EIM", EIM, MC6809AddressingMode.Direct, 6, 3, illegal: true));
            AddRoot(new MC6809Instruction(0x06, "ROR", ROR, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0x07, "ASR", ASR, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0x08, "ASL", ASL, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0x09, "ROL", ROL, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0x0A, "DEC", DEC, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0x0B, "TIM", TIM, MC6809AddressingMode.Direct, 6, 2, illegal: true));
            AddRoot(new MC6809Instruction(0x0C, "INC", INC, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0x0D, "TST", TST, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0x0E, "JMP", JMP, MC6809AddressingMode.Direct, 3, 2));
            AddRoot(new MC6809Instruction(0x0F, "CLR", CLR, MC6809AddressingMode.Direct, 6, 2));

            // ── 0x10-0x1F (0x10 and 0x11 are prefix bytes) ───────────────
            AddRoot(new MC6809Instruction(0x12, "NOP", NOP, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x13, "SYNC", SYNC, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x16, "LBRA", LBRA, MC6809AddressingMode.RelativeW, 5, 3));
            AddRoot(new MC6809Instruction(0x17, "LBSR", LBSR, MC6809AddressingMode.RelativeW, 9, 3));
            AddRoot(new MC6809Instruction(0x19, "DAA", DAA, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x1A, "ORCC", ORCC, MC6809AddressingMode.Immediate, 3, 2));
            AddRoot(new MC6809Instruction(0x1C, "ANDCC", ANDCC, MC6809AddressingMode.Immediate, 3, 2));
            AddRoot(new MC6809Instruction(0x1D, "SEX", SEX, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x1E, "EXG", EXG, MC6809AddressingMode.Immediate, 8, 2));
            AddRoot(new MC6809Instruction(0x1F, "TFR", TFR, MC6809AddressingMode.Immediate, 6, 2));

            // ── 0x20-0x2F — short branches ───────────────────────────────
            AddRoot(new MC6809Instruction(0x20, "BRA", BRA, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x21, "BRN", BRN, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x22, "BHI", BHI, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x23, "BLS", BLS, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x24, "BCC", BCC, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x25, "BCS", BCS, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x26, "BNE", BNE, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x27, "BEQ", BEQ, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x28, "BVC", BVC, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x29, "BVS", BVS, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x2A, "BPL", BPL, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x2B, "BMI", BMI, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x2C, "BGE", BGE, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x2D, "BLT", BLT, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x2E, "BGT", BGT, MC6809AddressingMode.Relative, 3, 2));
            AddRoot(new MC6809Instruction(0x2F, "BLE", BLE, MC6809AddressingMode.Relative, 3, 2));

            // ── 0x30-0x3F — LEA, PSH, PUL, stack ops ─────────────────────
            AddRoot(new MC6809Instruction(0x30, "LEAX", LEAX, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0x31, "LEAY", LEAY, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0x32, "LEAS", LEAS, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0x33, "LEAU", LEAU, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0x34, "PSHS", PSHS, MC6809AddressingMode.Immediate, 5, 2));
            AddRoot(new MC6809Instruction(0x35, "PULS", PULS, MC6809AddressingMode.Immediate, 5, 2));
            AddRoot(new MC6809Instruction(0x36, "PSHU", PSHU, MC6809AddressingMode.Immediate, 5, 2));
            AddRoot(new MC6809Instruction(0x37, "PULU", PULU, MC6809AddressingMode.Immediate, 5, 2));
            AddRoot(new MC6809Instruction(0x39, "RTS", RTS, MC6809AddressingMode.Inherent, 5, 1));
            AddRoot(new MC6809Instruction(0x3A, "ABX", ABX, MC6809AddressingMode.Inherent, 3, 1));
            AddRoot(new MC6809Instruction(0x3B, "RTI", RTI, MC6809AddressingMode.Inherent, 6, 1));
            AddRoot(new MC6809Instruction(0x3C, "CWAI", CWAI, MC6809AddressingMode.Immediate, 22, 2));
            AddRoot(new MC6809Instruction(0x3D, "MUL", MUL, MC6809AddressingMode.Inherent, 11, 1));
            AddRoot(new MC6809Instruction(0x3F, "SWI", SWI, MC6809AddressingMode.Inherent, 19, 1));

            // ── 0x40-0x4F — A-register inherent ops ──────────────────────
            AddRoot(new MC6809Instruction(0x40, "NEGA", NEGA, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x43, "COMA", COMA, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x44, "LSRA", LSRA, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x46, "RORA", RORA, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x47, "ASRA", ASRA, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x48, "LSLA", LSLA, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x49, "ROLA", ROLA, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x4A, "DECA", DECA, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x4C, "INCA", INCA, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x4D, "TSTA", TSTA, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x4F, "CLRA", CLRA, MC6809AddressingMode.Inherent, 2, 1));

            // ── 0x50-0x5F — B-register inherent ops ──────────────────────
            AddRoot(new MC6809Instruction(0x50, "NEGB", NEGB, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x53, "COMB", COMB, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x54, "LSRB", LSRB, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x56, "RORB", RORB, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x57, "ASRB", ASRB, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x58, "LSLB", LSLB, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x59, "ROLB", ROLB, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x5A, "DECB", DECB, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x5C, "INCB", INCB, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x5D, "TSTB", TSTB, MC6809AddressingMode.Inherent, 2, 1));
            AddRoot(new MC6809Instruction(0x5F, "CLRB", CLRB, MC6809AddressingMode.Inherent, 2, 1));

            // ── 0x60-0x6F — Indexed-mode memory ops ──────────────────────
            AddRoot(new MC6809Instruction(0x60, "NEG", NEG, MC6809AddressingMode.Indexed, 6, 2));
            AddRoot(new MC6809Instruction(0x61, "OIM", OIM, MC6809AddressingMode.Indexed, 6, 3, illegal: true));
            AddRoot(new MC6809Instruction(0x62, "AIM", AIM, MC6809AddressingMode.Indexed, 7, 3, illegal: true));
            AddRoot(new MC6809Instruction(0x63, "COM", COM, MC6809AddressingMode.Indexed, 6, 2));
            AddRoot(new MC6809Instruction(0x64, "LSR", LSR, MC6809AddressingMode.Indexed, 6, 2));
            AddRoot(new MC6809Instruction(0x65, "EIM", EIM, MC6809AddressingMode.Indexed, 7, 3, illegal: true));
            AddRoot(new MC6809Instruction(0x66, "ROR", ROR, MC6809AddressingMode.Indexed, 6, 2));
            AddRoot(new MC6809Instruction(0x67, "ASR", ASR, MC6809AddressingMode.Indexed, 6, 2));
            AddRoot(new MC6809Instruction(0x68, "ASL", ASL, MC6809AddressingMode.Indexed, 6, 2));
            AddRoot(new MC6809Instruction(0x69, "ROL", ROL, MC6809AddressingMode.Indexed, 6, 2));
            AddRoot(new MC6809Instruction(0x6A, "DEC", DEC, MC6809AddressingMode.Indexed, 6, 2));
            AddRoot(new MC6809Instruction(0x6B, "TIM", TIM, MC6809AddressingMode.Indexed, 7, 3, illegal: true));
            AddRoot(new MC6809Instruction(0x6C, "INC", INC, MC6809AddressingMode.Indexed, 6, 2));
            AddRoot(new MC6809Instruction(0x6D, "TST", TST, MC6809AddressingMode.Indexed, 6, 2));
            AddRoot(new MC6809Instruction(0x6E, "JMP", JMP, MC6809AddressingMode.Indexed, 3, 2));
            AddRoot(new MC6809Instruction(0x6F, "CLR", CLR, MC6809AddressingMode.Indexed, 6, 2));

            // ── 0x70-0x7F — Extended-mode memory ops ─────────────────────
            AddRoot(new MC6809Instruction(0x70, "NEG", NEG, MC6809AddressingMode.Extended, 7, 3));
            AddRoot(new MC6809Instruction(0x71, "OIM", OIM, MC6809AddressingMode.Extended, 7, 4, illegal: true));
            AddRoot(new MC6809Instruction(0x72, "AIM", AIM, MC6809AddressingMode.Extended, 7, 4, illegal: true));
            AddRoot(new MC6809Instruction(0x73, "COM", COM, MC6809AddressingMode.Extended, 7, 3));
            AddRoot(new MC6809Instruction(0x74, "LSR", LSR, MC6809AddressingMode.Extended, 7, 3));
            AddRoot(new MC6809Instruction(0x75, "EIM", EIM, MC6809AddressingMode.Extended, 7, 4, illegal: true));
            AddRoot(new MC6809Instruction(0x76, "ROR", ROR, MC6809AddressingMode.Extended, 7, 3));
            AddRoot(new MC6809Instruction(0x77, "ASR", ASR, MC6809AddressingMode.Extended, 7, 3));
            AddRoot(new MC6809Instruction(0x78, "ASL", ASL, MC6809AddressingMode.Extended, 7, 3));
            AddRoot(new MC6809Instruction(0x79, "ROL", ROL, MC6809AddressingMode.Extended, 7, 3));
            AddRoot(new MC6809Instruction(0x7A, "DEC", DEC, MC6809AddressingMode.Extended, 7, 3));
            AddRoot(new MC6809Instruction(0x7B, "TIM", TIM, MC6809AddressingMode.Extended, 7, 4, illegal: true));
            AddRoot(new MC6809Instruction(0x7C, "INC", INC, MC6809AddressingMode.Extended, 7, 3));
            AddRoot(new MC6809Instruction(0x7D, "TST", TST, MC6809AddressingMode.Extended, 7, 3));
            AddRoot(new MC6809Instruction(0x7E, "JMP", JMP, MC6809AddressingMode.Extended, 4, 3));
            AddRoot(new MC6809Instruction(0x7F, "CLR", CLR, MC6809AddressingMode.Extended, 7, 3));

            // ── 0x80-0x8F — Immediate A-family + BSR + LDX ───────────────
            AddRoot(new MC6809Instruction(0x80, "SUBA", SUBA, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0x81, "CMPA", CMPA, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0x82, "SBCA", SBCA, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0x83, "SUBD", SUBD, MC6809AddressingMode.ImmediateW, 4, 3));
            AddRoot(new MC6809Instruction(0x84, "ANDA", ANDA, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0x85, "BITA", BITA, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0x86, "LDA", LDA, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0x88, "EORA", EORA, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0x89, "ADCA", ADCA, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0x8A, "ORA", ORA, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0x8B, "ADDA", ADDA, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0x8C, "CMPX", CMPX, MC6809AddressingMode.ImmediateW, 4, 3));
            AddRoot(new MC6809Instruction(0x8D, "BSR", BSR, MC6809AddressingMode.Relative, 7, 2));
            AddRoot(new MC6809Instruction(0x8E, "LDX", LDX, MC6809AddressingMode.ImmediateW, 3, 3));

            // ── 0x90-0x9F — Direct A-family + JSR + LDX/STX ──────────────
            AddRoot(new MC6809Instruction(0x90, "SUBA", SUBA, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0x91, "CMPA", CMPA, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0x92, "SBCA", SBCA, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0x93, "SUBD", SUBD, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0x94, "ANDA", ANDA, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0x95, "BITA", BITA, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0x96, "LDA", LDA, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0x97, "STA", STA, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0x98, "EORA", EORA, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0x99, "ADCA", ADCA, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0x9A, "ORA", ORA, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0x9B, "ADDA", ADDA, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0x9C, "CMPX", CMPX, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0x9D, "JSR", JSR, MC6809AddressingMode.Direct, 7, 2));
            AddRoot(new MC6809Instruction(0x9E, "LDX", LDX, MC6809AddressingMode.Direct, 5, 2));
            AddRoot(new MC6809Instruction(0x9F, "STX", STX, MC6809AddressingMode.Direct, 5, 2));

            // ── 0xA0-0xAF — Indexed A-family + JSR + LDX/STX ─────────────
            AddRoot(new MC6809Instruction(0xA0, "SUBA", SUBA, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xA1, "CMPA", CMPA, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xA2, "SBCA", SBCA, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xA3, "SUBD", SUBD, MC6809AddressingMode.IndexedW, 6, 2));
            AddRoot(new MC6809Instruction(0xA4, "ANDA", ANDA, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xA5, "BITA", BITA, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xA6, "LDA", LDA, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xA7, "STA", STA, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xA8, "EORA", EORA, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xA9, "ADCA", ADCA, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xAA, "ORA", ORA, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xAB, "ADDA", ADDA, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xAC, "CMPX", CMPX, MC6809AddressingMode.IndexedW, 6, 2));
            AddRoot(new MC6809Instruction(0xAD, "JSR", JSR, MC6809AddressingMode.Indexed, 7, 2));
            AddRoot(new MC6809Instruction(0xAE, "LDX", LDX, MC6809AddressingMode.IndexedW, 5, 2));
            AddRoot(new MC6809Instruction(0xAF, "STX", STX, MC6809AddressingMode.Indexed, 5, 2));

            // ── 0xB0-0xBF — Extended A-family + JSR + LDX/STX ────────────
            AddRoot(new MC6809Instruction(0xB0, "SUBA", SUBA, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xB1, "CMPA", CMPA, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xB2, "SBCA", SBCA, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xB3, "SUBD", SUBD, MC6809AddressingMode.ExtendedW, 7, 3));
            AddRoot(new MC6809Instruction(0xB4, "ANDA", ANDA, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xB5, "BITA", BITA, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xB6, "LDA", LDA, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xB7, "STA", STA, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xB8, "EORA", EORA, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xB9, "ADCA", ADCA, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xBA, "ORA", ORA, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xBB, "ADDA", ADDA, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xBC, "CMPX", CMPX, MC6809AddressingMode.ExtendedW, 7, 3));
            AddRoot(new MC6809Instruction(0xBD, "JSR", JSR, MC6809AddressingMode.Extended, 8, 3));
            AddRoot(new MC6809Instruction(0xBE, "LDX", LDX, MC6809AddressingMode.ExtendedW, 6, 3));
            AddRoot(new MC6809Instruction(0xBF, "STX", STX, MC6809AddressingMode.Extended, 6, 3));

            // ── 0xC0-0xCF — Immediate B-family + LDD + LDU ───────────────
            AddRoot(new MC6809Instruction(0xC0, "SUBB", SUBB, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0xC1, "CMPB", CMPB, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0xC2, "SBCB", SBCB, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0xC3, "ADDD", ADDD, MC6809AddressingMode.ImmediateW, 4, 3));
            AddRoot(new MC6809Instruction(0xC4, "ANDB", ANDB, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0xC5, "BITB", BITB, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0xC6, "LDB", LDB, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0xC8, "EORB", EORB, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0xC9, "ADCB", ADCB, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0xCA, "ORB", ORB, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0xCB, "ADDB", ADDB, MC6809AddressingMode.Immediate, 2, 2));
            AddRoot(new MC6809Instruction(0xCC, "LDD", LDD, MC6809AddressingMode.ImmediateW, 3, 3));
            AddRoot(new MC6809Instruction(0xCD, "HCF", HaltAndCatchFire, MC6809AddressingMode.Inherent, 5, 1, illegal: true));
            AddRoot(new MC6809Instruction(0xCE, "LDU", LDU, MC6809AddressingMode.ImmediateW, 3, 3));

            // ── 0xD0-0xDF — Direct B-family + LDD/STD + LDU/STU ──────────
            AddRoot(new MC6809Instruction(0xD0, "SUBB", SUBB, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0xD1, "CMPB", CMPB, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0xD2, "SBCB", SBCB, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0xD3, "ADDD", ADDD, MC6809AddressingMode.Direct, 6, 2));
            AddRoot(new MC6809Instruction(0xD4, "ANDB", ANDB, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0xD5, "BITB", BITB, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0xD6, "LDB", LDB, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0xD7, "STB", STB, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0xD8, "EORB", EORB, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0xD9, "ADCB", ADCB, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0xDA, "ORB", ORB, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0xDB, "ADDB", ADDB, MC6809AddressingMode.Direct, 4, 2));
            AddRoot(new MC6809Instruction(0xDC, "LDD", LDD, MC6809AddressingMode.Direct, 5, 2));
            AddRoot(new MC6809Instruction(0xDD, "STD", STD, MC6809AddressingMode.Direct, 5, 2));
            AddRoot(new MC6809Instruction(0xDE, "LDU", LDU, MC6809AddressingMode.Direct, 5, 2));
            AddRoot(new MC6809Instruction(0xDF, "STU", STU, MC6809AddressingMode.Direct, 5, 2));

            // ── 0xE0-0xEF — Indexed B-family + LDD/STD + LDU/STU ─────────
            AddRoot(new MC6809Instruction(0xE0, "SUBB", SUBB, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xE1, "CMPB", CMPB, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xE2, "SBCB", SBCB, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xE3, "ADDD", ADDD, MC6809AddressingMode.IndexedW, 6, 2));
            AddRoot(new MC6809Instruction(0xE4, "ANDB", ANDB, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xE5, "BITB", BITB, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xE6, "LDB", LDB, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xE7, "STB", STB, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xE8, "EORB", EORB, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xE9, "ADCB", ADCB, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xEA, "ORB", ORB, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xEB, "ADDB", ADDB, MC6809AddressingMode.Indexed, 4, 2));
            AddRoot(new MC6809Instruction(0xEC, "LDD", LDD, MC6809AddressingMode.IndexedW, 5, 2));
            AddRoot(new MC6809Instruction(0xED, "STD", STD, MC6809AddressingMode.Indexed, 5, 2));
            AddRoot(new MC6809Instruction(0xEE, "LDU", LDU, MC6809AddressingMode.IndexedW, 5, 2));
            AddRoot(new MC6809Instruction(0xEF, "STU", STU, MC6809AddressingMode.Indexed, 5, 2));

            // ── 0xF0-0xFF — Extended B-family + LDD/STD + LDU/STU ────────
            AddRoot(new MC6809Instruction(0xF0, "SUBB", SUBB, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xF1, "CMPB", CMPB, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xF2, "SBCB", SBCB, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xF3, "ADDD", ADDD, MC6809AddressingMode.ExtendedW, 7, 3));
            AddRoot(new MC6809Instruction(0xF4, "ANDB", ANDB, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xF5, "BITB", BITB, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xF6, "LDB", LDB, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xF7, "STB", STB, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xF8, "EORB", EORB, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xF9, "ADCB", ADCB, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xFA, "ORB", ORB, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xFB, "ADDB", ADDB, MC6809AddressingMode.Extended, 5, 3));
            AddRoot(new MC6809Instruction(0xFC, "LDD", LDD, MC6809AddressingMode.ExtendedW, 6, 3));
            AddRoot(new MC6809Instruction(0xFD, "STD", STD, MC6809AddressingMode.Extended, 6, 3));
            AddRoot(new MC6809Instruction(0xFE, "LDU", LDU, MC6809AddressingMode.ExtendedW, 6, 3));
            AddRoot(new MC6809Instruction(0xFF, "STU", STU, MC6809AddressingMode.Extended, 6, 3));
        }

        private void Add10Table()
        {
            // Long branches — paired with short branches in the root table. All 10xx long
            // branches use 16-bit relative addressing.
            Add10(new MC6809Instruction(0x21, "LBRN", LBRN, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x22, "LBHI", LBHI, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x23, "LBLS", LBLS, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x24, "LBCC", LBCC, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x25, "LBCS", LBCS, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x26, "LBNE", LBNE, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x27, "LBEQ", LBEQ, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x28, "LBVC", LBVC, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x29, "LBVS", LBVS, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x2A, "LBPL", LBPL, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x2B, "LBMI", LBMI, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x2C, "LBGE", LBGE, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x2D, "LBLT", LBLT, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x2E, "LBGT", LBGT, MC6809AddressingMode.RelativeW, 5, 4));
            Add10(new MC6809Instruction(0x2F, "LBLE", LBLE, MC6809AddressingMode.RelativeW, 5, 4));

            Add10(new MC6809Instruction(0x3F, "SWI2", SWI2, MC6809AddressingMode.Inherent, 20, 2));

            Add10(new MC6809Instruction(0x83, "CMPD", CMPD, MC6809AddressingMode.ImmediateW, 5, 4));
            Add10(new MC6809Instruction(0x8C, "CMPY", CMPY, MC6809AddressingMode.ImmediateW, 5, 4));
            Add10(new MC6809Instruction(0x8E, "LDY", LDY, MC6809AddressingMode.ImmediateW, 4, 4));

            Add10(new MC6809Instruction(0x93, "CMPD", CMPD, MC6809AddressingMode.Direct, 7, 3));
            Add10(new MC6809Instruction(0x9C, "CMPY", CMPY, MC6809AddressingMode.Direct, 7, 3));
            Add10(new MC6809Instruction(0x9E, "LDY", LDY, MC6809AddressingMode.Direct, 6, 3));
            Add10(new MC6809Instruction(0x9F, "STY", STY, MC6809AddressingMode.Direct, 6, 3));

            Add10(new MC6809Instruction(0xA3, "CMPD", CMPD, MC6809AddressingMode.IndexedW, 7, 3));
            Add10(new MC6809Instruction(0xAC, "CMPY", CMPY, MC6809AddressingMode.IndexedW, 7, 3));
            Add10(new MC6809Instruction(0xAE, "LDY", LDY, MC6809AddressingMode.IndexedW, 6, 3));
            Add10(new MC6809Instruction(0xAF, "STY", STY, MC6809AddressingMode.Indexed, 6, 3));

            Add10(new MC6809Instruction(0xB3, "CMPD", CMPD, MC6809AddressingMode.ExtendedW, 8, 4));
            Add10(new MC6809Instruction(0xBC, "CMPY", CMPY, MC6809AddressingMode.ExtendedW, 8, 4));
            Add10(new MC6809Instruction(0xBE, "LDY", LDY, MC6809AddressingMode.ExtendedW, 7, 4));
            Add10(new MC6809Instruction(0xBF, "STY", STY, MC6809AddressingMode.Extended, 7, 4));

            Add10(new MC6809Instruction(0xCE, "LDS", LDS, MC6809AddressingMode.ImmediateW, 4, 4));
            Add10(new MC6809Instruction(0xDE, "LDS", LDS, MC6809AddressingMode.Direct, 6, 3));
            Add10(new MC6809Instruction(0xDF, "STS", STS, MC6809AddressingMode.Direct, 6, 3));
            Add10(new MC6809Instruction(0xEE, "LDS", LDS, MC6809AddressingMode.IndexedW, 6, 3));
            Add10(new MC6809Instruction(0xEF, "STS", STS, MC6809AddressingMode.Indexed, 6, 3));
            Add10(new MC6809Instruction(0xFE, "LDS", LDS, MC6809AddressingMode.ExtendedW, 7, 4));
            Add10(new MC6809Instruction(0xFF, "STS", STS, MC6809AddressingMode.Extended, 7, 4));
        }

        private void Add11Table()
        {
            Add11(new MC6809Instruction(0x3F, "SWI3", SWI3, MC6809AddressingMode.Inherent, 20, 2));

            Add11(new MC6809Instruction(0x83, "CMPU", CMPU, MC6809AddressingMode.ImmediateW, 5, 4));
            Add11(new MC6809Instruction(0x8C, "CMPS", CMPS, MC6809AddressingMode.ImmediateW, 5, 4));

            Add11(new MC6809Instruction(0x93, "CMPU", CMPU, MC6809AddressingMode.Direct, 7, 3));
            Add11(new MC6809Instruction(0x9C, "CMPS", CMPS, MC6809AddressingMode.Direct, 7, 3));

            Add11(new MC6809Instruction(0xA3, "CMPU", CMPU, MC6809AddressingMode.IndexedW, 7, 3));
            Add11(new MC6809Instruction(0xAC, "CMPS", CMPS, MC6809AddressingMode.IndexedW, 7, 3));

            Add11(new MC6809Instruction(0xB3, "CMPU", CMPU, MC6809AddressingMode.ExtendedW, 8, 4));
            Add11(new MC6809Instruction(0xBC, "CMPS", CMPS, MC6809AddressingMode.ExtendedW, 8, 4));
        }
    }
}
