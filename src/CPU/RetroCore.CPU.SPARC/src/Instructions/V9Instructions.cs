//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Numerics;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// SPARC v9 specific instructions (64-bit operations, BPcc, MOVcc, etc.)
/// These are registered with Cpu = CpuLevel.STP1030 so they are only
/// included in the dispatch table for v9 CPUs.
/// </summary>
internal static partial class Instructions
{
    // ── BPcc (op=00, op2=001): Branch on condition with prediction ──
    // Format: a(1) | cond(4) | 001 | cc(2) | p(1) | disp19

    [Opcode(Op = 0, Op3 = 0x1, Mnemonic = "BPcc", Cpu = CpuLevel.STP1030, Format = InstructionFormat.Format2_Branch)]
    internal static void OpBPcc(ref CpuState cpu, uint instr)
    {
        int cond = FieldExtract.Cond(instr);
        int annul = FieldExtract.Annul(instr);
        int cc = FieldExtract.CC(instr);
        int disp = FieldExtract.Disp19(instr);

        bool taken = ConditionCodes.EvaluateBPcc(ref cpu, cond, cc);

        if (taken)
        {
            uint target = cpu.PC + (uint)disp;
            cpu.PC = cpu.NPC;
            cpu.NPC = target;

            if (annul != 0 && cond == ConditionCodes.COND_A)
            {
                cpu.Annulled = 1;
            }
        }
        else
        {
            if (annul != 0)
            {
                cpu.Annulled = 1;
            }
        }
    }

    // ── BPr (op=00, op2=011): Branch on register value ──────────────
    // Format: a(1) | 0 | rcond(3) | 011 | d16hi(2) | p(1) | rs1(5) | d16lo(10)

    [Opcode(Op = 0, Op3 = 0x3, Mnemonic = "BPr", Cpu = CpuLevel.STP1030, Format = InstructionFormat.Format2_Branch)]
    internal static void OpBPr(ref CpuState cpu, uint instr)
    {
        int annul = FieldExtract.Annul(instr);
        int rcond = (int)((instr >> 25) & 0x7);
        int rs1 = FieldExtract.RS1(instr);

        // Displacement: d16hi (bits 21-20) | d16lo (bits 13-0) = 16-bit signed, shifted left 2
        int d16hi = (int)((instr >> 20) & 0x3);
        int d16lo = (int)(instr & 0x3FFF);
        int disp = ((d16hi << 14) | d16lo);
        // Sign extend from 16 bits
        if ((disp & 0x8000) != 0) disp |= unchecked((int)0xFFFF0000);
        disp <<= 2;

        long regVal = (long)RegisterAccess.ReadReg64(ref cpu, rs1);
        bool taken = ConditionCodes.EvaluateRegCondition(regVal, rcond);

        if (taken)
        {
            uint target = cpu.PC + (uint)disp;
            cpu.PC = cpu.NPC;
            cpu.NPC = target;
        }
        else
        {
            if (annul != 0)
            {
                cpu.Annulled = 1;
            }
        }
    }

    // ── FBPfcc (op=00, op2=101): Branch on FP condition with prediction (v9) ──

    [Opcode(Op = 0, Op3 = 0x5, Mnemonic = "FBPfcc", Cpu = CpuLevel.STP1030, Format = InstructionFormat.Format2_Branch)]
    internal static void OpFBPfcc(ref CpuState cpu, uint instr)
    {
        // Similar to FBfcc but with 19-bit displacement and cc field
        int cond = FieldExtract.Cond(instr);
        int annul = FieldExtract.Annul(instr);
        int disp = FieldExtract.Disp19(instr);

        // For now, use fcc0 (same as v8)
        bool taken = ConditionCodes.EvaluateFCC(ref cpu, cond);

        if (taken)
        {
            uint target = cpu.PC + (uint)disp;
            cpu.PC = cpu.NPC;
            cpu.NPC = target;
        }
        else
        {
            if (annul != 0)
            {
                cpu.Annulled = 1;
            }
        }
    }

    // ── MULX (64-bit multiply, no Y register) ──────────────────────
    // In v9, MULX replaces UMUL/SMUL for 64-bit: rd = rs1 * rs2 (64-bit result)
    // MULX is op3=001001 in op=10, but only for v9.
    // Per SPARC v9 spec, MULX is op=10, op3=001001 (0x09)

    [Opcode(Op = 2, Op3 = 0x09, Mnemonic = "MULX", Cpu = CpuLevel.STP1030)]
    internal static void OpMULX(ref CpuState cpu, uint instr)
    {
        ulong src1 = RegisterAccess.ReadReg64(ref cpu, FieldExtract.RS1(instr));
        ulong src2 = FieldExtract.GetOperand2_64(ref cpu, instr);
        ulong result = src1 * src2;
        RegisterAccess.WriteReg64(ref cpu, FieldExtract.RD(instr), result);
    }

    // ── SDIVX (signed 64-bit divide) ────────────────────────────────
    // op=10, op3=101101 (0x2D)

    [Opcode(Op = 2, Op3 = 0x2D, Mnemonic = "SDIVX", Cpu = CpuLevel.STP1030)]
    internal static void OpSDIVX(ref CpuState cpu, uint instr)
    {
        long src1 = (long)RegisterAccess.ReadReg64(ref cpu, FieldExtract.RS1(instr));
        long src2 = (long)FieldExtract.GetOperand2_64(ref cpu, instr);

        if (src2 == 0)
        {
            ExceptionHandling.DivisionByZero(ref cpu);
            return;
        }

        long result = src1 / src2;
        RegisterAccess.WriteReg64(ref cpu, FieldExtract.RD(instr), (ulong)result);
    }

    // ── UDIVX (unsigned 64-bit divide) ──────────────────────────────
    // op=10, op3=001101 (0x0D)

    [Opcode(Op = 2, Op3 = 0x0D, Mnemonic = "UDIVX", Cpu = CpuLevel.STP1030)]
    internal static void OpUDIVX(ref CpuState cpu, uint instr)
    {
        ulong src1 = RegisterAccess.ReadReg64(ref cpu, FieldExtract.RS1(instr));
        ulong src2 = FieldExtract.GetOperand2_64(ref cpu, instr);

        if (src2 == 0)
        {
            ExceptionHandling.DivisionByZero(ref cpu);
            return;
        }

        ulong result = src1 / src2;
        RegisterAccess.WriteReg64(ref cpu, FieldExtract.RD(instr), result);
    }

    // ── POPC (Population Count) ─────────────────────────────────────
    // op=10, op3=101110 (0x2E), rs1 must be 0

    [Opcode(Op = 2, Op3 = 0x2E, Mnemonic = "POPC", Cpu = CpuLevel.STP1030)]
    internal static void OpPOPC(ref CpuState cpu, uint instr)
    {
        // SPARC v9 spec: rs1 must be 0, otherwise illegal_instruction
        if (FieldExtract.RS1(instr) != 0)
        {
            ExceptionHandling.IllegalInstruction(ref cpu);
            return;
        }

        ulong src2 = FieldExtract.GetOperand2_64(ref cpu, instr);
        uint count = (uint)BitOperations.PopCount(src2);
        RegisterAccess.WriteReg64(ref cpu, FieldExtract.RD(instr), count);
    }

    // ── MOVcc (Conditional Move based on condition codes) ────────────
    // op=10, op3=101100 (0x2C)
    // Format: rd(5) | 101100 | cc2(1) | cond(4) | i | cc1-cc0(2) | simm11/rs2

    [Opcode(Op = 2, Op3 = 0x2C, Mnemonic = "MOVcc", Cpu = CpuLevel.STP1030)]
    internal static void OpMOVcc(ref CpuState cpu, uint instr)
    {
        int rd = FieldExtract.RD(instr);
        int cond = (int)((instr >> 14) & 0xF);
        int cc2 = (int)((instr >> 18) & 1);
        int cc10 = (int)((instr >> 11) & 0x3);
        int cc = (cc2 << 2) | cc10;

        bool taken;
        if (cc < 4)
        {
            // Integer condition codes: 0=icc, 2=xcc
            taken = ConditionCodes.EvaluateBPcc(ref cpu, cond, cc);
        }
        else
        {
            // FP condition codes: 4=fcc0, 5=fcc1, 6=fcc2, 7=fcc3
            taken = ConditionCodes.EvaluateFCC(ref cpu, cond);
        }

        if (taken)
        {
            ulong value;
            if (FieldExtract.I(instr) != 0)
            {
                // Signed 11-bit immediate
                int simm11 = (int)(instr & 0x7FF);
                if ((simm11 & 0x400) != 0) simm11 |= unchecked((int)0xFFFFF800);
                value = (ulong)(long)simm11;
            }
            else
            {
                value = RegisterAccess.ReadReg64(ref cpu, FieldExtract.RS2(instr));
            }

            if (cpu.Version < 9)
                RegisterAccess.WriteReg(ref cpu, rd, (uint)value);
            else
                RegisterAccess.WriteReg64(ref cpu, rd, value);
        }
    }

    // ── MOVr (Conditional Move based on register value) ──────────────
    // op=10, op3=101111 (0x2F)
    // Format: rd(5) | 101111 | rs1(5) | i | rcond(3) | simm10/rs2

    [Opcode(Op = 2, Op3 = 0x2F, Mnemonic = "MOVr", Cpu = CpuLevel.STP1030)]
    internal static void OpMOVr(ref CpuState cpu, uint instr)
    {
        int rd = FieldExtract.RD(instr);
        int rs1 = FieldExtract.RS1(instr);
        int rcond = (int)((instr >> 10) & 0x7);

        long regVal = (long)RegisterAccess.ReadReg64(ref cpu, rs1);

        if (ConditionCodes.EvaluateRegCondition(regVal, rcond))
        {
            ulong value;
            if (FieldExtract.I(instr) != 0)
            {
                int simm10 = (int)(instr & 0x3FF);
                if ((simm10 & 0x200) != 0) simm10 |= unchecked((int)0xFFFFFC00);
                value = (ulong)(long)simm10;
            }
            else
            {
                value = RegisterAccess.ReadReg64(ref cpu, FieldExtract.RS2(instr));
            }

            RegisterAccess.WriteReg64(ref cpu, rd, value);
        }
    }

    // ── LDX (64-bit load, v9) ───────────────────────────────────────
    // op=11, op3=001011 (0x0B)

    [Opcode(Op = 3, Op3 = 0x0B, Mnemonic = "LDX", Cpu = CpuLevel.STP1030, Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDX(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x7) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        ulong value = MemoryAccess.ReadDoubleWord(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return; // precise trap — see the note in LoadStore.cs
        RegisterAccess.WriteReg64(ref cpu, FieldExtract.RD(instr), value);
    }

    // ── STX (64-bit store, v9) ──────────────────────────────────────
    // op=11, op3=001110 (0x0E)

    [Opcode(Op = 3, Op3 = 0x0E, Mnemonic = "STX", Cpu = CpuLevel.STP1030, Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTX(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x7) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        ulong value = RegisterAccess.ReadReg64(ref cpu, FieldExtract.RD(instr));
        MemoryAccess.WriteDoubleWord(ref cpu, ea, value);
    }

    // ── CASA (Compare and Swap Word, v9) ────────────────────────────
    // op=11, op3=111100 (0x3C)

    [Opcode(Op = 3, Op3 = 0x3C, Mnemonic = "CASA", Cpu = CpuLevel.STP1030, Format = InstructionFormat.Format3_Memory)]
    internal static void OpCASA(ref CpuState cpu, uint instr)
    {
        uint ea = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        if ((ea & 0x3) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }

        int rd = FieldExtract.RD(instr);
        uint compareVal = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS2(instr));
        uint rdVal = RegisterAccess.ReadReg(ref cpu, rd);
        uint memVal = MemoryAccess.ReadWord(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return;

        if (memVal == compareVal)
        {
            MemoryAccess.WriteWord(ref cpu, ea, rdVal);
            if (cpu.AccessTrapTaken != 0) return;
        }

        RegisterAccess.WriteReg(ref cpu, rd, memVal);
    }

    // ── MEMBAR (Memory Barrier, v9) ─────────────────────────────────
    // Encoded as RDASR with rs1=15, rd=0, i=1 (same opcode slot as STBAR in v8)
    // This is a no-op in software emulation (single-threaded CPU)

    // ── FLUSHW (Flush Register Windows, v9) ─────────────────────────
    // Encoded as SAVE with rd=0, rs1=0 variant (or special encoding)
    // For now handled by existing FLUSH handler

    // ── PREFETCH (v9) ───────────────────────────────────────────────
    // op=11, op3=101101 (0x2D) - this is a no-op in software emulation

    [Opcode(Op = 3, Op3 = 0x2D, Mnemonic = "PREFETCH", Cpu = CpuLevel.STP1030, Format = InstructionFormat.Format3_Memory)]
    internal static void OpPREFETCH(ref CpuState cpu, uint instr)
    {
        // No-op in software emulation - no cache to prefetch into
    }
}
