//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol I section 2.5 "Control Transfer Instructions".
//

using static RetroCore.CPU.RiscV.FieldExtract;
using static RetroCore.CPU.RiscV.RegisterAccess;

namespace RetroCore.CPU.RiscV
{
    internal static partial class Instructions
    {
        // Offsets count from the branch's own address. X.Zext keeps an RV32 PC inside 32 bits.
        // A target must be 4-byte aligned, or 2-byte with C (Csrs.IalignMask).
        private static void TakeBranch<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong target = X.Zext(cpu.InstrPc + (ulong)(long)ImmB(ir));
            if ((target & cpu.Csrs.IalignMask) != 0)
            {
                TrapHandling.RaiseException(ref cpu, ExceptionCause.InstructionAddressMisaligned, target);
                return;
            }
            cpu.PC = target;
        }

        // ── Branches (opcode 1100011) ────────────────────────────────

        // BEQ  imm rs2 rs1 000 imm 1100011
        [Opcode(Mask = 0x0000707F, Match = 0x00000063, Mnemonic = "beq", Format = OpcodeFormat.Branch)]
        internal static void OpBEQ<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (ReadX(ref cpu, Rs1(ir)) == ReadX(ref cpu, Rs2(ir))) TakeBranch<X>(ref cpu, ir);
        }

        // BNE  imm rs2 rs1 001 imm 1100011
        [Opcode(Mask = 0x0000707F, Match = 0x00001063, Mnemonic = "bne", Format = OpcodeFormat.Branch)]
        internal static void OpBNE<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (ReadX(ref cpu, Rs1(ir)) != ReadX(ref cpu, Rs2(ir))) TakeBranch<X>(ref cpu, ir);
        }

        // BLT  imm rs2 rs1 100 imm 1100011 (signed)
        [Opcode(Mask = 0x0000707F, Match = 0x00004063, Mnemonic = "blt", Format = OpcodeFormat.Branch)]
        internal static void OpBLT<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if ((long)ReadX(ref cpu, Rs1(ir)) < (long)ReadX(ref cpu, Rs2(ir))) TakeBranch<X>(ref cpu, ir);
        }

        // BGE  imm rs2 rs1 101 imm 1100011 (signed)
        [Opcode(Mask = 0x0000707F, Match = 0x00005063, Mnemonic = "bge", Format = OpcodeFormat.Branch)]
        internal static void OpBGE<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if ((long)ReadX(ref cpu, Rs1(ir)) >= (long)ReadX(ref cpu, Rs2(ir))) TakeBranch<X>(ref cpu, ir);
        }

        // BLTU  imm rs2 rs1 110 imm 1100011
        [Opcode(Mask = 0x0000707F, Match = 0x00006063, Mnemonic = "bltu", Format = OpcodeFormat.Branch)]
        internal static void OpBLTU<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (ReadX(ref cpu, Rs1(ir)) < ReadX(ref cpu, Rs2(ir))) TakeBranch<X>(ref cpu, ir);
        }

        // BGEU  imm rs2 rs1 111 imm 1100011
        [Opcode(Mask = 0x0000707F, Match = 0x00007063, Mnemonic = "bgeu", Format = OpcodeFormat.Branch)]
        internal static void OpBGEU<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (ReadX(ref cpu, Rs1(ir)) >= ReadX(ref cpu, Rs2(ir))) TakeBranch<X>(ref cpu, ir);
        }

        // ── Jumps ────────────────────────────────────────────────────

        // JAL  imm[20|10:1|11|19:12] rd 1101111
        [Opcode(Mask = 0x0000007F, Match = 0x0000006F, Mnemonic = "jal", Format = OpcodeFormat.Jal)]
        internal static void OpJAL<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong linkPc = cpu.PC;                   // PC already advanced: pc+4, or pc+2 for C.JAL
            ulong target = X.Zext(cpu.InstrPc + (ulong)(long)ImmJ(ir));
            if ((target & cpu.Csrs.IalignMask) != 0)
            {
                TrapHandling.RaiseException(ref cpu, ExceptionCause.InstructionAddressMisaligned, target);
                return;
            }
            WriteX(ref cpu, Rd(ir), X.Fix(linkPc));
            cpu.PC = target;
        }

        // JALR  imm[11:0] rs1 000 rd 1100111 (funct3 must be 0)
        [Opcode(Mask = 0x0000707F, Match = 0x00000067, Mnemonic = "jalr", Format = OpcodeFormat.Jalr)]
        internal static void OpJALR<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong linkPc = cpu.PC;                   // PC already advanced past JALR (or C.JALR)
            // Target read before rd is written: rd may equal rs1. Spec: LSB cleared.
            ulong target = X.Zext(ReadX(ref cpu, Rs1(ir)) + (ulong)(long)ImmI(ir)) & ~1ul;
            if ((target & cpu.Csrs.IalignMask) != 0)
            {
                TrapHandling.RaiseException(ref cpu, ExceptionCause.InstructionAddressMisaligned, target);
                return;
            }
            WriteX(ref cpu, Rd(ir), X.Fix(linkPc));
            cpu.PC = target;
        }
    }
}
