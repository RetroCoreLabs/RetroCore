//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

internal static partial class Instructions
{
    // ── SLL / SLLX (op3=0x25) ─────────────────────────────────────
    // v7/v8: SLL — 32-bit shift left, 5-bit shift count (bits [4:0])
    // v9 with x-bit (bit 12) = 1: SLLX — 64-bit shift left, 6-bit count (bits [5:0])

    [Opcode(Op = 2, Op3 = 0x25, Mnemonic = "SLL")]
    internal static void OpSLL(ref CpuState cpu, uint instr)
    {
        if (cpu.Version >= 9 && (instr & (1u << 12)) != 0)
        {
            // SLLX: 64-bit shift, 6-bit count
            ulong src1 = RegisterAccess.ReadReg64(ref cpu, FieldExtract.RS1(instr));
            int shift = (int)(FieldExtract.GetOperand2_64(ref cpu, instr) & 0x3F);
            RegisterAccess.WriteReg64(ref cpu, FieldExtract.RD(instr), src1 << shift);
            return;
        }

        // SLL: 32-bit shift, 5-bit count
        uint src1_32 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        int shift32 = (int)(FieldExtract.GetOperand2(ref cpu, instr) & 0x1F);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), src1_32 << shift32);
    }

    // ── SRL / SRLX (op3=0x26) ─────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x26, Mnemonic = "SRL")]
    internal static void OpSRL(ref CpuState cpu, uint instr)
    {
        if (cpu.Version >= 9 && (instr & (1u << 12)) != 0)
        {
            // SRLX: 64-bit logical shift right, 6-bit count
            ulong src1 = RegisterAccess.ReadReg64(ref cpu, FieldExtract.RS1(instr));
            int shift = (int)(FieldExtract.GetOperand2_64(ref cpu, instr) & 0x3F);
            RegisterAccess.WriteReg64(ref cpu, FieldExtract.RD(instr), src1 >> shift);
            return;
        }

        // SRL: 32-bit logical shift right, 5-bit count
        uint src1_32 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        int shift32 = (int)(FieldExtract.GetOperand2(ref cpu, instr) & 0x1F);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), src1_32 >> shift32);
    }

    // ── SRA / SRAX (op3=0x27) ─────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x27, Mnemonic = "SRA")]
    internal static void OpSRA(ref CpuState cpu, uint instr)
    {
        if (cpu.Version >= 9 && (instr & (1u << 12)) != 0)
        {
            // SRAX: 64-bit arithmetic shift right, 6-bit count
            long src1 = (long)RegisterAccess.ReadReg64(ref cpu, FieldExtract.RS1(instr));
            int shift = (int)(FieldExtract.GetOperand2_64(ref cpu, instr) & 0x3F);
            RegisterAccess.WriteReg64(ref cpu, FieldExtract.RD(instr), (ulong)(src1 >> shift));
            return;
        }

        // SRA: 32-bit arithmetic shift right, 5-bit count
        uint src1_32 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        int shift32 = (int)(FieldExtract.GetOperand2(ref cpu, instr) & 0x1F);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), (uint)((int)src1_32 >> shift32));
    }
}
