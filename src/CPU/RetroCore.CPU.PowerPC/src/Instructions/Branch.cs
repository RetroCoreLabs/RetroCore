// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

internal static partial class Instructions
{
    // ── B (opcode 18): Branch unconditional ────────────────────────────────
    [Opcode(PrimaryOpcode = 18, Mnemonic = "B", Form = InstructionForm.I)]
    internal static void OpB(ref CpuState cpu, uint instr)
    {
        int li = FieldExtract.LI(instr);
        if (FieldExtract.LK(instr) != 0)
            cpu.LR = cpu.PC;
        if (FieldExtract.AA(instr) != 0)
            cpu.PC = (uint)li;
        else
            cpu.PC = (uint)((int)cpu.PPC + li);
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── BC (opcode 16): Branch conditional ─────────────────────────────────
    [Opcode(PrimaryOpcode = 16, Mnemonic = "BC", Form = InstructionForm.B)]
    internal static void OpBC(ref CpuState cpu, uint instr)
    {
        int bo = FieldExtract.BO(instr);
        int bi = FieldExtract.BI(instr);
        int bd = FieldExtract.BD(instr);

        if (FieldExtract.LK(instr) != 0)
            cpu.LR = cpu.PC;

        if (ConditionCodes.EvaluateBranchCondition(ref cpu, bo, bi))
        {
            if (FieldExtract.AA(instr) != 0)
                cpu.PC = (uint)bd;
            else
                cpu.PC = (uint)((int)cpu.PPC + bd);
        }
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── BCLR (opcode 19/16): Branch conditional to LR ──────────────────────
    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 16, Mnemonic = "BCLR", Form = InstructionForm.XL)]
    internal static void OpBCLR(ref CpuState cpu, uint instr)
    {
        int bo = FieldExtract.BO(instr);
        int bi = FieldExtract.BI(instr);
        uint target = cpu.LR & 0xFFFFFFFC;

        if (FieldExtract.LK(instr) != 0)
            cpu.LR = cpu.PC;

        if (ConditionCodes.EvaluateBranchCondition(ref cpu, bo, bi))
            cpu.PC = target;
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── BCCTR (opcode 19/528): Branch conditional to CTR ───────────────────
    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 528, Mnemonic = "BCCTR", Form = InstructionForm.XL)]
    internal static void OpBCCTR(ref CpuState cpu, uint instr)
    {
        int bo = FieldExtract.BO(instr);
        int bi = FieldExtract.BI(instr);
        uint target = cpu.CTR & 0xFFFFFFFC;

        if (FieldExtract.LK(instr) != 0)
            cpu.LR = cpu.PC;

        // Note: BCCTR cannot decrement CTR (BO bit 2 must be 1)
        if ((bo & 0x10) != 0 || (((bo & 0x08) != 0) == (RegisterAccess.ReadCRBit(ref cpu, bi) != 0)))
            cpu.PC = target;
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── SC (opcode 17): System Call ────────────────────────────────────────
    [Opcode(PrimaryOpcode = 17, Mnemonic = "SC", Form = InstructionForm.SC)]
    internal static void OpSC(ref CpuState cpu, uint instr)
    {
        ExceptionHandling.SystemCall(ref cpu);
#if CYCLE_ACCURATE
        cpu.Cycles += 3;
#endif
    }

    // ── Compare Instructions ───────────────────────────────────────────────

    // CMP (opcode 31/0): Compare signed
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 0, Mnemonic = "CMP", Form = InstructionForm.X)]
    internal static void OpCMP(ref CpuState cpu, uint instr)
    {
        int bf = FieldExtract.BF(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        ConditionCodes.SetCRField_Signed(ref cpu, bf,
            (int)RegisterAccess.ReadGPR(ref cpu, ra),
            (int)RegisterAccess.ReadGPR(ref cpu, rb));
    }

    // CMPI (opcode 11): Compare signed immediate
    [Opcode(PrimaryOpcode = 11, Mnemonic = "CMPI", Form = InstructionForm.D)]
    internal static void OpCMPI(ref CpuState cpu, uint instr)
    {
        int bf = FieldExtract.BF(instr);
        int ra = FieldExtract.RA(instr);
        int simm = FieldExtract.SIMM(instr);
        ConditionCodes.SetCRField_Signed(ref cpu, bf,
            (int)RegisterAccess.ReadGPR(ref cpu, ra), simm);
    }

    // CMPL (opcode 31/32): Compare unsigned
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 32, Mnemonic = "CMPL", Form = InstructionForm.X)]
    internal static void OpCMPL(ref CpuState cpu, uint instr)
    {
        int bf = FieldExtract.BF(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        ConditionCodes.SetCRField_Unsigned(ref cpu, bf,
            RegisterAccess.ReadGPR(ref cpu, ra),
            RegisterAccess.ReadGPR(ref cpu, rb));
    }

    // CMPLI (opcode 10): Compare unsigned immediate
    [Opcode(PrimaryOpcode = 10, Mnemonic = "CMPLI", Form = InstructionForm.D)]
    internal static void OpCMPLI(ref CpuState cpu, uint instr)
    {
        int bf = FieldExtract.BF(instr);
        int ra = FieldExtract.RA(instr);
        uint uimm = (uint)FieldExtract.UIMM(instr);
        ConditionCodes.SetCRField_Unsigned(ref cpu, bf,
            RegisterAccess.ReadGPR(ref cpu, ra), uimm);
    }
}
