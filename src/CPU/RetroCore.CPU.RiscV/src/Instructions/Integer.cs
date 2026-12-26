//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol I section 2.4 "Integer Computational
//   Instructions" and the RV32I base opcode listing.
//

using static RetroCore.CPU.RiscV.FieldExtract;
using static RetroCore.CPU.RiscV.RegisterAccess;

namespace RetroCore.CPU.RiscV
{
    internal static partial class Instructions
    {
        // ── Upper immediates ─────────────────────────────────────────

        // LUI  imm[31:12] rd 0110111
        [Opcode(Mask = 0x0000007F, Match = 0x00000037, Mnemonic = "lui", Format = OpcodeFormat.U)]
        internal static void OpLUI(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), (ulong)(long)ImmU(ir));
        }

        // AUIPC  imm[31:12] rd 0010111
        [Opcode(Mask = 0x0000007F, Match = 0x00000017, Mnemonic = "auipc", Format = OpcodeFormat.U)]
        internal static void OpAUIPC<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(cpu.InstrPc + (ulong)(long)ImmU(ir)));
        }

        // ── Register-immediate (opcode 0010011) ──────────────────────

        // ADDI  imm[11:0] rs1 000 rd 0010011
        [Opcode(Mask = 0x0000707F, Match = 0x00000013, Mnemonic = "addi", Format = OpcodeFormat.I)]
        internal static void OpADDI<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) + (ulong)(long)ImmI(ir)));
        }

        // SLTI  imm[11:0] rs1 010 rd 0010011 (signed compare)
        [Opcode(Mask = 0x0000707F, Match = 0x00002013, Mnemonic = "slti", Format = OpcodeFormat.I)]
        internal static void OpSLTI(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), (long)ReadX(ref cpu, Rs1(ir)) < ImmI(ir) ? 1ul : 0ul);
        }

        // SLTIU  imm[11:0] rs1 011 rd 0010011. The immediate is sign-extended, then compared unsigned.
        [Opcode(Mask = 0x0000707F, Match = 0x00003013, Mnemonic = "sltiu", Format = OpcodeFormat.I)]
        internal static void OpSLTIU(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), ReadX(ref cpu, Rs1(ir)) < (ulong)(long)ImmI(ir) ? 1ul : 0ul);
        }

        // XORI  imm[11:0] rs1 100 rd 0010011
        [Opcode(Mask = 0x0000707F, Match = 0x00004013, Mnemonic = "xori", Format = OpcodeFormat.I)]
        internal static void OpXORI(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), ReadX(ref cpu, Rs1(ir)) ^ (ulong)(long)ImmI(ir));
        }

        // ORI  imm[11:0] rs1 110 rd 0010011
        [Opcode(Mask = 0x0000707F, Match = 0x00006013, Mnemonic = "ori", Format = OpcodeFormat.I)]
        internal static void OpORI(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), ReadX(ref cpu, Rs1(ir)) | (ulong)(long)ImmI(ir));
        }

        // ANDI  imm[11:0] rs1 111 rd 0010011
        [Opcode(Mask = 0x0000707F, Match = 0x00007013, Mnemonic = "andi", Format = OpcodeFormat.I)]
        internal static void OpANDI(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), ReadX(ref cpu, Rs1(ir)) & (ulong)(long)ImmI(ir));
        }

        // The immediate shifts: RV32 has a 5-bit shamt and funct7 must be 0 or 0100000 (bit 25 = 0
        // is part of the pattern, section 2.4.1); RV64 has a 6-bit shamt and a 6-bit funct6.
        // Shamt reads 6 bits, so one body serves both.

        // SLLI  0000000 shamt rs1 001 rd 0010011 (RV64: 000000 shamt[5:0])
        [Opcode(Mask = 0xFE00707F, Match = 0x00001013, Mnemonic = "slli", Format = OpcodeFormat.Shift, Xlen = Xlen.Rv32)]
        [Opcode(Mask = 0xFC00707F, Match = 0x00001013, Mnemonic = "slli", Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpSLLI<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) << Shamt(ir)));
        }

        // SRLI  0000000 shamt rs1 101 rd 0010011
        [Opcode(Mask = 0xFE00707F, Match = 0x00005013, Mnemonic = "srli", Format = OpcodeFormat.Shift, Xlen = Xlen.Rv32)]
        [Opcode(Mask = 0xFC00707F, Match = 0x00005013, Mnemonic = "srli", Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpSRLI<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(X.Zext(ReadX(ref cpu, Rs1(ir))) >> Shamt(ir)));
        }

        // SRAI  0100000 shamt rs1 101 rd 0010011
        [Opcode(Mask = 0xFE00707F, Match = 0x40005013, Mnemonic = "srai", Format = OpcodeFormat.Shift, Xlen = Xlen.Rv32)]
        [Opcode(Mask = 0xFC00707F, Match = 0x40005013, Mnemonic = "srai", Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpSRAI<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix((ulong)((long)ReadX(ref cpu, Rs1(ir)) >> Shamt(ir))));
        }

        // ── Register-register (opcode 0110011) ───────────────────────

        // ADD  0000000 rs2 rs1 000 rd 0110011
        [Opcode(Mask = 0xFE00707F, Match = 0x00000033, Mnemonic = "add", Format = OpcodeFormat.R)]
        internal static void OpADD<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) + ReadX(ref cpu, Rs2(ir))));
        }

        // SUB  0100000 rs2 rs1 000 rd 0110011
        [Opcode(Mask = 0xFE00707F, Match = 0x40000033, Mnemonic = "sub", Format = OpcodeFormat.R)]
        internal static void OpSUB<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) - ReadX(ref cpu, Rs2(ir))));
        }

        // SLL  0000000 rs2 rs1 001 rd 0110011 (shift amount = low XLEN-log2 bits of rs2)
        [Opcode(Mask = 0xFE00707F, Match = 0x00001033, Mnemonic = "sll", Format = OpcodeFormat.R)]
        internal static void OpSLL<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            int shamt = (int)ReadX(ref cpu, Rs2(ir)) & X.ShiftMask;
            WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) << shamt));
        }

        // SLT  0000000 rs2 rs1 010 rd 0110011 (signed)
        [Opcode(Mask = 0xFE00707F, Match = 0x00002033, Mnemonic = "slt", Format = OpcodeFormat.R)]
        internal static void OpSLT(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), (long)ReadX(ref cpu, Rs1(ir)) < (long)ReadX(ref cpu, Rs2(ir)) ? 1ul : 0ul);
        }

        // SLTU  0000000 rs2 rs1 011 rd 0110011 (unsigned). Sign-extended RV32 values keep their unsigned order.
        [Opcode(Mask = 0xFE00707F, Match = 0x00003033, Mnemonic = "sltu", Format = OpcodeFormat.R)]
        internal static void OpSLTU(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), ReadX(ref cpu, Rs1(ir)) < ReadX(ref cpu, Rs2(ir)) ? 1ul : 0ul);
        }

        // XOR  0000000 rs2 rs1 100 rd 0110011
        [Opcode(Mask = 0xFE00707F, Match = 0x00004033, Mnemonic = "xor", Format = OpcodeFormat.R)]
        internal static void OpXOR(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), ReadX(ref cpu, Rs1(ir)) ^ ReadX(ref cpu, Rs2(ir)));
        }

        // SRL  0000000 rs2 rs1 101 rd 0110011
        [Opcode(Mask = 0xFE00707F, Match = 0x00005033, Mnemonic = "srl", Format = OpcodeFormat.R)]
        internal static void OpSRL<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            int shamt = (int)ReadX(ref cpu, Rs2(ir)) & X.ShiftMask;
            WriteX(ref cpu, Rd(ir), X.Fix(X.Zext(ReadX(ref cpu, Rs1(ir))) >> shamt));
        }

        // SRA  0100000 rs2 rs1 101 rd 0110011
        [Opcode(Mask = 0xFE00707F, Match = 0x40005033, Mnemonic = "sra", Format = OpcodeFormat.R)]
        internal static void OpSRA<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            int shamt = (int)ReadX(ref cpu, Rs2(ir)) & X.ShiftMask;
            WriteX(ref cpu, Rd(ir), X.Fix((ulong)((long)ReadX(ref cpu, Rs1(ir)) >> shamt)));
        }

        // OR  0000000 rs2 rs1 110 rd 0110011
        [Opcode(Mask = 0xFE00707F, Match = 0x00006033, Mnemonic = "or", Format = OpcodeFormat.R)]
        internal static void OpOR(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), ReadX(ref cpu, Rs1(ir)) | ReadX(ref cpu, Rs2(ir)));
        }

        // AND  0000000 rs2 rs1 111 rd 0110011
        [Opcode(Mask = 0xFE00707F, Match = 0x00007033, Mnemonic = "and", Format = OpcodeFormat.R)]
        internal static void OpAND(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), ReadX(ref cpu, Rs1(ir)) & ReadX(ref cpu, Rs2(ir)));
        }
    }
}
