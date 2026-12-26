//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol I chapter 27 "C Extension for Compressed Instructions",
//   section 27.1.8 "RVC Instruction Set Listings" (Figures 1-3: the bit layout of every code point).
//

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// The C extension: one expander per 16-bit instruction, turning it into the 32-bit
    /// instruction the spec says it expands to.
    /// </summary>
    /// <remarks>
    /// The decode table runs every expander once, for every 16-bit code, when it is built. While
    /// instructions run a 16-bit code is one array read away from its 32-bit form, which the
    /// normal handlers execute. The only difference a handler sees is the instruction length:
    /// ExecuteOne advances PC by 2, so JAL and JALR link pc+2 as C.JAL and C.JALR require.
    /// <para>
    /// The F and D forms (C.FLW, C.FSW, C.FLD, C.FSD and their SP forms) exist only when the hart
    /// has that extension; without it their code points are illegal. C.FLW and C.FSW are RV32
    /// only: on RV64 the same code points are C.LD and C.SD.
    /// </para>
    /// </remarks>
    internal static class Compressed
    {
        // Major opcodes and funct3 values of the 32-bit targets.
        private const uint LOAD_FP = 0x07, STORE_FP = 0x27;
        private const uint LOAD = 0x03, STORE = 0x23, OP_IMM = 0x13, OP_IMM_32 = 0x1B, OP = 0x33, OP_32 = 0x3B;
        private const uint LUI = 0x37, BRANCH = 0x63, JALR = 0x67, JAL = 0x6F;
        private const uint EBREAK = 0x00100073;

        // ── Quadrant 0 ───────────────────────────────────────────────

        // C.ADDI4SPN  000 nzuimm[5:4|9:6|2|3] rd' 00 -> addi rd', x2, nzuimm (nzuimm = 0 reserved,
        // which includes the all-zero illegal instruction)
        [Compressed(Mask = 0xE003, Match = 0x0000, Mnemonic = "c.addi4spn")]
        internal static uint C_ADDI4SPN(uint c)
        {
            uint imm = (Bits(c, 12, 11) << 4) | (Bits(c, 10, 7) << 6) | (Bit(c, 6) << 2) | (Bit(c, 5) << 3);
            return imm == 0 ? 0 : EncI(OP_IMM, RegP(c, 2), 0, 2, imm);
        }

        // C.LW  010 uimm[5:3] rs1' uimm[2|6] rd' 00 -> lw rd', uimm(rs1')
        [Compressed(Mask = 0xE003, Match = 0x4000, Mnemonic = "c.lw")]
        internal static uint C_LW(uint c) => EncI(LOAD, RegP(c, 2), 2, RegP(c, 7), UimmW(c));

        // C.FLD  001 uimm[5:3] rs1' uimm[7:6] rd' 00 -> fld rd', uimm(rs1') (D)
        [Compressed(Mask = 0xE003, Match = 0x2000, Mnemonic = "c.fld", Ext = IsaExtensions.D)]
        internal static uint C_FLD(uint c) => EncI(LOAD_FP, RegP(c, 2), 3, RegP(c, 7), UimmD(c));

        // C.FLW  011 uimm[5:3] rs1' uimm[2|6] rd' 00 -> flw rd', uimm(rs1') (RV32, F)
        [Compressed(Mask = 0xE003, Match = 0x6000, Mnemonic = "c.flw", Xlen = Xlen.Rv32, Ext = IsaExtensions.F)]
        internal static uint C_FLW(uint c) => EncI(LOAD_FP, RegP(c, 2), 2, RegP(c, 7), UimmW(c));

        // C.FSD  101 uimm[5:3] rs1' uimm[7:6] rs2' 00 -> fsd rs2', uimm(rs1') (D)
        [Compressed(Mask = 0xE003, Match = 0xA000, Mnemonic = "c.fsd", Ext = IsaExtensions.D)]
        internal static uint C_FSD(uint c) => EncS(STORE_FP, 3, RegP(c, 7), RegP(c, 2), UimmD(c));

        // C.FSW  111 uimm[5:3] rs1' uimm[2|6] rs2' 00 -> fsw rs2', uimm(rs1') (RV32, F)
        [Compressed(Mask = 0xE003, Match = 0xE000, Mnemonic = "c.fsw", Xlen = Xlen.Rv32, Ext = IsaExtensions.F)]
        internal static uint C_FSW(uint c) => EncS(STORE_FP, 2, RegP(c, 7), RegP(c, 2), UimmW(c));

        // C.LD  011 uimm[5:3] rs1' uimm[7:6] rd' 00 -> ld rd', uimm(rs1') (RV64)
        [Compressed(Mask = 0xE003, Match = 0x6000, Mnemonic = "c.ld", Xlen = Xlen.Rv64)]
        internal static uint C_LD(uint c) => EncI(LOAD, RegP(c, 2), 3, RegP(c, 7), UimmD(c));

        // C.SW  110 uimm[5:3] rs1' uimm[2|6] rs2' 00 -> sw rs2', uimm(rs1')
        [Compressed(Mask = 0xE003, Match = 0xC000, Mnemonic = "c.sw")]
        internal static uint C_SW(uint c) => EncS(STORE, 2, RegP(c, 7), RegP(c, 2), UimmW(c));

        // C.SD  111 uimm[5:3] rs1' uimm[7:6] rs2' 00 -> sd rs2', uimm(rs1') (RV64)
        [Compressed(Mask = 0xE003, Match = 0xE000, Mnemonic = "c.sd", Xlen = Xlen.Rv64)]
        internal static uint C_SD(uint c) => EncS(STORE, 3, RegP(c, 7), RegP(c, 2), UimmD(c));

        // ── Quadrant 1 ───────────────────────────────────────────────

        // C.ADDI  000 imm[5] rd imm[4:0] 01 -> addi rd, rd, imm (rd = 0 is C.NOP; HINTs run as no-ops)
        [Compressed(Mask = 0xE003, Match = 0x0001, Mnemonic = "c.addi")]
        internal static uint C_ADDI(uint c) => EncI(OP_IMM, Rd(c), 0, Rd(c), Imm6(c));

        // C.JAL  001 imm[11|4|9:8|10|6|7|3:1|5] 01 -> jal x1, offset (RV32)
        [Compressed(Mask = 0xE003, Match = 0x2001, Mnemonic = "c.jal", Xlen = Xlen.Rv32)]
        internal static uint C_JAL(uint c) => EncJ(1, OffsetJ(c));

        // C.ADDIW  001 imm[5] rd imm[4:0] 01 -> addiw rd, rd, imm (RV64; rd = 0 reserved)
        [Compressed(Mask = 0xE003, Match = 0x2001, Mnemonic = "c.addiw", Xlen = Xlen.Rv64)]
        internal static uint C_ADDIW(uint c) => Rd(c) == 0 ? 0 : EncI(OP_IMM_32, Rd(c), 0, Rd(c), Imm6(c));

        // C.LI  010 imm[5] rd imm[4:0] 01 -> addi rd, x0, imm
        [Compressed(Mask = 0xE003, Match = 0x4001, Mnemonic = "c.li")]
        internal static uint C_LI(uint c) => EncI(OP_IMM, Rd(c), 0, 0, Imm6(c));

        // C.ADDI16SP  011 nzimm[9] 00010 nzimm[4|6|8:7|5] 01 -> addi x2, x2, nzimm (nzimm = 0 reserved)
        [Compressed(Mask = 0xEF83, Match = 0x6101, Mnemonic = "c.addi16sp")]
        internal static uint C_ADDI16SP(uint c)
        {
            uint imm = (Bit(c, 12) << 9) | (Bit(c, 6) << 4) | (Bit(c, 5) << 6) | (Bits(c, 4, 3) << 7) | (Bit(c, 2) << 5);
            return imm == 0 ? 0 : EncI(OP_IMM, 2, 0, 2, Sext(imm, 10));
        }

        // C.LUI  011 nzimm[17] rd nzimm[16:12] 01 -> lui rd, nzimm (rd = 2 is C.ADDI16SP; nzimm = 0 reserved)
        [Compressed(Mask = 0xE003, Match = 0x6001, Mnemonic = "c.lui")]
        internal static uint C_LUI(uint c)
        {
            uint imm = (Bit(c, 12) << 17) | (Bits(c, 6, 2) << 12);
            return imm == 0 ? 0 : (Sext(imm, 18) & 0xFFFFF000u) | (Rd(c) << 7) | LUI;
        }

        // C.SRLI  100 shamt[5] 00 rd' shamt[4:0] 01 -> srli rd', rd', shamt
        // C.SRAI  100 shamt[5] 01 rd' shamt[4:0] 01 -> srai rd', rd', shamt
        // On RV32 shamt[5] = 1 is set aside for custom extensions, so it is illegal here.
        [Compressed(Mask = 0xEC03, Match = 0x8001, Mnemonic = "c.srli", Xlen = Xlen.Rv32)]
        internal static uint C_SRLI_Rv32(uint c) => Bit(c, 12) != 0 ? 0 : ShiftP(c, 5, 0);

        [Compressed(Mask = 0xEC03, Match = 0x8001, Mnemonic = "c.srli", Xlen = Xlen.Rv64)]
        internal static uint C_SRLI_Rv64(uint c) => ShiftP(c, 5, 0);

        [Compressed(Mask = 0xEC03, Match = 0x8401, Mnemonic = "c.srai", Xlen = Xlen.Rv32)]
        internal static uint C_SRAI_Rv32(uint c) => Bit(c, 12) != 0 ? 0 : ShiftP(c, 5, 0x20);

        [Compressed(Mask = 0xEC03, Match = 0x8401, Mnemonic = "c.srai", Xlen = Xlen.Rv64)]
        internal static uint C_SRAI_Rv64(uint c) => ShiftP(c, 5, 0x20);

        // C.ANDI  100 imm[5] 10 rd' imm[4:0] 01 -> andi rd', rd', imm
        [Compressed(Mask = 0xEC03, Match = 0x8801, Mnemonic = "c.andi")]
        internal static uint C_ANDI(uint c) => EncI(OP_IMM, RegP(c, 7), 7, RegP(c, 7), Imm6(c));

        // C.SUB / C.XOR / C.OR / C.AND  100 0 11 rd' funct2 rs2' 01 -> op rd', rd', rs2'
        [Compressed(Mask = 0xFC63, Match = 0x8C01, Mnemonic = "c.sub")]
        internal static uint C_SUB(uint c) => EncRP(OP, 0x20, 0, c);

        [Compressed(Mask = 0xFC63, Match = 0x8C21, Mnemonic = "c.xor")]
        internal static uint C_XOR(uint c) => EncRP(OP, 0, 4, c);

        [Compressed(Mask = 0xFC63, Match = 0x8C41, Mnemonic = "c.or")]
        internal static uint C_OR(uint c) => EncRP(OP, 0, 6, c);

        [Compressed(Mask = 0xFC63, Match = 0x8C61, Mnemonic = "c.and")]
        internal static uint C_AND(uint c) => EncRP(OP, 0, 7, c);

        // C.SUBW / C.ADDW  100 1 11 rd' funct2 rs2' 01 (RV64; funct2 10 and 11 reserved)
        [Compressed(Mask = 0xFC63, Match = 0x9C01, Mnemonic = "c.subw", Xlen = Xlen.Rv64)]
        internal static uint C_SUBW(uint c) => EncRP(OP_32, 0x20, 0, c);

        [Compressed(Mask = 0xFC63, Match = 0x9C21, Mnemonic = "c.addw", Xlen = Xlen.Rv64)]
        internal static uint C_ADDW(uint c) => EncRP(OP_32, 0, 0, c);

        // C.J  101 imm[11|4|9:8|10|6|7|3:1|5] 01 -> jal x0, offset
        [Compressed(Mask = 0xE003, Match = 0xA001, Mnemonic = "c.j")]
        internal static uint C_J(uint c) => EncJ(0, OffsetJ(c));

        // C.BEQZ / C.BNEZ  11x imm[8|4:3] rs1' imm[7:6|2:1|5] 01 -> beq/bne rs1', x0, offset
        [Compressed(Mask = 0xE003, Match = 0xC001, Mnemonic = "c.beqz")]
        internal static uint C_BEQZ(uint c) => EncB(0, RegP(c, 7), OffsetB(c));

        [Compressed(Mask = 0xE003, Match = 0xE001, Mnemonic = "c.bnez")]
        internal static uint C_BNEZ(uint c) => EncB(1, RegP(c, 7), OffsetB(c));

        // ── Quadrant 2 ───────────────────────────────────────────────

        // C.SLLI  000 shamt[5] rd shamt[4:0] 10 -> slli rd, rd, shamt (RV32: shamt[5] = 1 is custom, so illegal)
        [Compressed(Mask = 0xE003, Match = 0x0002, Mnemonic = "c.slli", Xlen = Xlen.Rv32)]
        internal static uint C_SLLI_Rv32(uint c) => Bit(c, 12) != 0 ? 0 : EncI(OP_IMM, Rd(c), 1, Rd(c), Shamt(c));

        [Compressed(Mask = 0xE003, Match = 0x0002, Mnemonic = "c.slli", Xlen = Xlen.Rv64)]
        internal static uint C_SLLI_Rv64(uint c) => EncI(OP_IMM, Rd(c), 1, Rd(c), Shamt(c));

        // C.LWSP  010 uimm[5] rd uimm[4:2|7:6] 10 -> lw rd, uimm(x2) (rd = 0 reserved)
        [Compressed(Mask = 0xE003, Match = 0x4002, Mnemonic = "c.lwsp")]
        internal static uint C_LWSP(uint c)
        {
            uint imm = (Bit(c, 12) << 5) | (Bits(c, 6, 4) << 2) | (Bits(c, 3, 2) << 6);
            return Rd(c) == 0 ? 0 : EncI(LOAD, Rd(c), 2, 2, imm);
        }

        // C.FLDSP  001 uimm[5] rd uimm[4:3|8:6] 10 -> fld rd, uimm(x2) (D; rd = 0 is legal: f0)
        [Compressed(Mask = 0xE003, Match = 0x2002, Mnemonic = "c.fldsp", Ext = IsaExtensions.D)]
        internal static uint C_FLDSP(uint c)
            => EncI(LOAD_FP, Rd(c), 3, 2, (Bit(c, 12) << 5) | (Bits(c, 6, 5) << 3) | (Bits(c, 4, 2) << 6));

        // C.FLWSP  011 uimm[5] rd uimm[4:2|7:6] 10 -> flw rd, uimm(x2) (RV32, F; rd = 0 is legal: f0)
        [Compressed(Mask = 0xE003, Match = 0x6002, Mnemonic = "c.flwsp", Xlen = Xlen.Rv32, Ext = IsaExtensions.F)]
        internal static uint C_FLWSP(uint c)
            => EncI(LOAD_FP, Rd(c), 2, 2, (Bit(c, 12) << 5) | (Bits(c, 6, 4) << 2) | (Bits(c, 3, 2) << 6));

        // C.LDSP  011 uimm[5] rd uimm[4:3|8:6] 10 -> ld rd, uimm(x2) (RV64; rd = 0 reserved)
        [Compressed(Mask = 0xE003, Match = 0x6002, Mnemonic = "c.ldsp", Xlen = Xlen.Rv64)]
        internal static uint C_LDSP(uint c)
        {
            uint imm = (Bit(c, 12) << 5) | (Bits(c, 6, 5) << 3) | (Bits(c, 4, 2) << 6);
            return Rd(c) == 0 ? 0 : EncI(LOAD, Rd(c), 3, 2, imm);
        }

        // C.JR  100 0 rs1 00000 10 -> jalr x0, 0(rs1) (rs1 = 0 reserved)
        [Compressed(Mask = 0xF07F, Match = 0x8002, Mnemonic = "c.jr")]
        internal static uint C_JR(uint c) => Rd(c) == 0 ? 0 : EncI(JALR, 0, 0, Rd(c), 0);

        // C.MV  100 0 rd rs2 10 -> add rd, x0, rs2 (rs2 = 0 is C.JR)
        [Compressed(Mask = 0xF003, Match = 0x8002, Mnemonic = "c.mv")]
        internal static uint C_MV(uint c) => EncR(OP, 0, 0, Rd(c), 0, Rs2(c));

        // C.EBREAK  100 1 00000 00000 10 -> ebreak
        [Compressed(Mask = 0xFFFF, Match = 0x9002, Mnemonic = "c.ebreak")]
        internal static uint C_EBREAK(uint c) => EBREAK;

        // C.JALR  100 1 rs1 00000 10 -> jalr x1, 0(rs1) (rs1 = 0 is C.EBREAK)
        [Compressed(Mask = 0xF07F, Match = 0x9002, Mnemonic = "c.jalr")]
        internal static uint C_JALR(uint c) => EncI(JALR, 1, 0, Rd(c), 0);

        // C.ADD  100 1 rd rs2 10 -> add rd, rd, rs2 (rs2 = 0 is C.JALR / C.EBREAK)
        [Compressed(Mask = 0xF003, Match = 0x9002, Mnemonic = "c.add")]
        internal static uint C_ADD(uint c) => EncR(OP, 0, 0, Rd(c), Rd(c), Rs2(c));

        // C.SWSP  110 uimm[5:2|7:6] rs2 10 -> sw rs2, uimm(x2)
        [Compressed(Mask = 0xE003, Match = 0xC002, Mnemonic = "c.swsp")]
        internal static uint C_SWSP(uint c) => EncS(STORE, 2, 2, Rs2(c), (Bits(c, 12, 9) << 2) | (Bits(c, 8, 7) << 6));

        // C.FSDSP  101 uimm[5:3|8:6] rs2 10 -> fsd rs2, uimm(x2) (D)
        [Compressed(Mask = 0xE003, Match = 0xA002, Mnemonic = "c.fsdsp", Ext = IsaExtensions.D)]
        internal static uint C_FSDSP(uint c) => EncS(STORE_FP, 3, 2, Rs2(c), (Bits(c, 12, 10) << 3) | (Bits(c, 9, 7) << 6));

        // C.FSWSP  111 uimm[5:2|7:6] rs2 10 -> fsw rs2, uimm(x2) (RV32, F)
        [Compressed(Mask = 0xE003, Match = 0xE002, Mnemonic = "c.fswsp", Xlen = Xlen.Rv32, Ext = IsaExtensions.F)]
        internal static uint C_FSWSP(uint c) => EncS(STORE_FP, 2, 2, Rs2(c), (Bits(c, 12, 9) << 2) | (Bits(c, 8, 7) << 6));

        // C.SDSP  111 uimm[5:3|8:6] rs2 10 -> sd rs2, uimm(x2) (RV64)
        [Compressed(Mask = 0xE003, Match = 0xE002, Mnemonic = "c.sdsp", Xlen = Xlen.Rv64)]
        internal static uint C_SDSP(uint c) => EncS(STORE, 3, 2, Rs2(c), (Bits(c, 12, 10) << 3) | (Bits(c, 9, 7) << 6));

        // ── Fields ───────────────────────────────────────────────────

        private static uint Bit(uint c, int n) => (c >> n) & 1u;

        private static uint Bits(uint c, int hi, int lo) => (c >> lo) & ((1u << (hi - lo + 1)) - 1);

        // Sign-extends the low `bits` bits.
        private static uint Sext(uint value, int bits) => (uint)(((int)(value << (32 - bits))) >> (32 - bits));

        private static uint Rd(uint c) => Bits(c, 11, 7);

        private static uint Rs2(uint c) => Bits(c, 6, 2);

        // rd', rs1', rs2': three bits naming x8-x15.
        private static uint RegP(uint c, int lo) => 8 + Bits(c, lo + 2, lo);

        // imm[5] at bit 12, imm[4:0] at bits 6:2, sign-extended.
        private static uint Imm6(uint c) => Sext((Bit(c, 12) << 5) | Bits(c, 6, 2), 6);

        private static uint Shamt(uint c) => (Bit(c, 12) << 5) | Bits(c, 6, 2);

        // C.LW / C.SW offset: uimm[5:3] at 12:10, uimm[2] at 6, uimm[6] at 5.
        private static uint UimmW(uint c) => (Bits(c, 12, 10) << 3) | (Bit(c, 6) << 2) | (Bit(c, 5) << 6);

        // C.LD / C.SD offset: uimm[5:3] at 12:10, uimm[7:6] at 6:5.
        private static uint UimmD(uint c) => (Bits(c, 12, 10) << 3) | (Bits(c, 6, 5) << 6);

        // C.J / C.JAL offset: imm[11|4|9:8|10|6|7|3:1|5] at bits 12:2.
        private static uint OffsetJ(uint c)
        {
            uint imm = (Bit(c, 12) << 11) | (Bit(c, 11) << 4) | (Bits(c, 10, 9) << 8) | (Bit(c, 8) << 10)
                     | (Bit(c, 7) << 6) | (Bit(c, 6) << 7) | (Bits(c, 5, 3) << 1) | (Bit(c, 2) << 5);
            return Sext(imm, 12);
        }

        // C.BEQZ / C.BNEZ offset: imm[8|4:3] at 12:10, imm[7:6|2:1|5] at 6:2.
        private static uint OffsetB(uint c)
        {
            uint imm = (Bit(c, 12) << 8) | (Bits(c, 11, 10) << 3) | (Bits(c, 6, 5) << 6) | (Bits(c, 4, 3) << 1) | (Bit(c, 2) << 5);
            return Sext(imm, 9);
        }

        // ── 32-bit encoders (Vol I section 2.2 "Base Instruction Formats") ──

        private static uint EncI(uint opcode, uint rd, uint funct3, uint rs1, uint imm)
            => (imm << 20) | (rs1 << 15) | (funct3 << 12) | (rd << 7) | opcode;

        private static uint EncS(uint opcode, uint funct3, uint rs1, uint rs2, uint imm)
            => ((imm >> 5 & 0x7Fu) << 25) | (rs2 << 20) | (rs1 << 15) | (funct3 << 12) | ((imm & 0x1Fu) << 7) | opcode;

        private static uint EncR(uint opcode, uint funct7, uint funct3, uint rd, uint rs1, uint rs2)
            => (funct7 << 25) | (rs2 << 20) | (rs1 << 15) | (funct3 << 12) | (rd << 7) | opcode;

        // CB-format shift: op rd', rd', shamt with funct7 above the shift amount.
        private static uint ShiftP(uint c, uint funct3, uint funct7)
            => EncI(OP_IMM, RegP(c, 7), funct3, RegP(c, 7), (funct7 << 5) | Shamt(c));

        // CA format: rd' = rs1' at 9:7, rs2' at 4:2.
        private static uint EncRP(uint opcode, uint funct7, uint funct3, uint c)
            => EncR(opcode, funct7, funct3, RegP(c, 7), RegP(c, 7), RegP(c, 2));

        // beq/bne rs1, x0, imm
        private static uint EncB(uint funct3, uint rs1, uint imm)
            => ((imm >> 12 & 1u) << 31) | ((imm >> 5 & 0x3Fu) << 25) | (rs1 << 15) | (funct3 << 12)
             | ((imm >> 1 & 0xFu) << 8) | ((imm >> 11 & 1u) << 7) | BRANCH;

        // jal rd, imm
        private static uint EncJ(uint rd, uint imm)
            => ((imm >> 20 & 1u) << 31) | ((imm >> 1 & 0x3FFu) << 21) | ((imm >> 11 & 1u) << 20)
             | ((imm >> 12 & 0xFFu) << 12) | (rd << 7) | JAL;
    }
}
