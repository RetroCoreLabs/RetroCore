// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

internal static partial class Instructions
{
    // ── ADDI (opcode 14): RT = RA_or_0 + SIMM ─────────────────────────────
    [Opcode(PrimaryOpcode = 14, Mnemonic = "ADDI", Form = InstructionForm.D, BaseCycles = 1)]
    internal static void OpADDI(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int simm = FieldExtract.SIMM(instr);
        uint result = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)simm;
        RegisterAccess.WriteGPR(ref cpu, rt, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── ADDIS (opcode 15): RT = RA_or_0 + (SIMM << 16) ───────────────────
    [Opcode(PrimaryOpcode = 15, Mnemonic = "ADDIS", Form = InstructionForm.D, BaseCycles = 1)]
    internal static void OpADDIS(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int simm = FieldExtract.SIMM(instr);
        uint result = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)(simm << 16);
        RegisterAccess.WriteGPR(ref cpu, rt, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── ADDIC (opcode 12): RT = RA + SIMM, set CA ─────────────────────────
    [Opcode(PrimaryOpcode = 12, Mnemonic = "ADDIC", Form = InstructionForm.D, BaseCycles = 1)]
    internal static void OpADDIC(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int simm = FieldExtract.SIMM(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint result = a + (uint)simm;
        cpu.XER_CA = (result < a) ? 1 : 0;
        RegisterAccess.WriteGPR(ref cpu, rt, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── ADDIC. (opcode 13): RT = RA + SIMM, set CA, set CR0 ───────────────
    [Opcode(PrimaryOpcode = 13, Mnemonic = "ADDIC.", Form = InstructionForm.D, BaseCycles = 1)]
    internal static void OpADDIC_Dot(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int simm = FieldExtract.SIMM(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint result = a + (uint)simm;
        cpu.XER_CA = (result < a) ? 1 : 0;
        RegisterAccess.WriteGPR(ref cpu, rt, result);
        ConditionCodes.RecordCR0(ref cpu, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── ADD (opcode 31/266): RT = RA + RB ──────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 266, ExtendedBits = 9, Mnemonic = "ADD",
            Form = InstructionForm.XO, BaseCycles = 1)]
    internal static void OpADD(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint b = RegisterAccess.ReadGPR(ref cpu, rb);
        uint result = a + b;

        if (FieldExtract.OE(instr) != 0)
        {
            bool overflow = ((~(a ^ b)) & (a ^ result) & 0x80000000) != 0;
            ConditionCodes.SetOverflow(ref cpu, overflow);
        }

        RegisterAccess.WriteGPR(ref cpu, rt, result);

        if (FieldExtract.Rc(instr) != 0)
            ConditionCodes.RecordCR0(ref cpu, result);

#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── ADDC (opcode 31/10): RT = RA + RB, set CA ─────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 10, ExtendedBits = 9, Mnemonic = "ADDC",
            Form = InstructionForm.XO, BaseCycles = 1)]
    internal static void OpADDC(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint b = RegisterAccess.ReadGPR(ref cpu, rb);
        uint result = a + b;
        cpu.XER_CA = (result < a) ? 1 : 0;

        if (FieldExtract.OE(instr) != 0)
        {
            bool overflow = ((~(a ^ b)) & (a ^ result) & 0x80000000) != 0;
            ConditionCodes.SetOverflow(ref cpu, overflow);
        }

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── ADDE (opcode 31/138): RT = RA + RB + CA ───────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 138, ExtendedBits = 9, Mnemonic = "ADDE",
            Form = InstructionForm.XO, BaseCycles = 1)]
    internal static void OpADDE(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint b = RegisterAccess.ReadGPR(ref cpu, rb);
        uint carry = (uint)cpu.XER_CA;
        ulong result64 = (ulong)a + (ulong)b + carry;
        uint result = (uint)result64;
        cpu.XER_CA = (result64 > 0xFFFFFFFF) ? 1 : 0;

        if (FieldExtract.OE(instr) != 0)
        {
            bool overflow = ((~(a ^ b)) & (a ^ result) & 0x80000000) != 0;
            ConditionCodes.SetOverflow(ref cpu, overflow);
        }

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── SUBFIC (opcode 8): RT = SIMM - RA, set CA ─────────────────────────
    [Opcode(PrimaryOpcode = 8, Mnemonic = "SUBFIC", Form = InstructionForm.D, BaseCycles = 1)]
    internal static void OpSUBFIC(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int simm = FieldExtract.SIMM(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint notA = ~a;
        ulong result64 = (ulong)notA + (uint)simm + 1;
        uint result = (uint)result64;
        cpu.XER_CA = (result64 > 0xFFFFFFFF) ? 1 : 0;
        RegisterAccess.WriteGPR(ref cpu, rt, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── SUBF (opcode 31/40): RT = RB - RA (subtract from) ─────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 40, ExtendedBits = 9, Mnemonic = "SUBF",
            Form = InstructionForm.XO, BaseCycles = 1)]
    internal static void OpSUBF(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint b = RegisterAccess.ReadGPR(ref cpu, rb);
        uint result = b - a;

        if (FieldExtract.OE(instr) != 0)
        {
            bool overflow = (((a ^ b)) & (~a ^ result) & 0x80000000) != 0;
            ConditionCodes.SetOverflow(ref cpu, overflow);
        }

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── SUBFC (opcode 31/8): RT = ~RA + RB + 1, set CA ────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 8, ExtendedBits = 9, Mnemonic = "SUBFC",
            Form = InstructionForm.XO, BaseCycles = 1)]
    internal static void OpSUBFC(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint b = RegisterAccess.ReadGPR(ref cpu, rb);
        ulong result64 = (ulong)(~a) + (ulong)b + 1;
        uint result = (uint)result64;
        cpu.XER_CA = (result64 > 0xFFFFFFFF) ? 1 : 0;

        if (FieldExtract.OE(instr) != 0)
        {
            bool overflow = (((a ^ b)) & (~a ^ result) & 0x80000000) != 0;
            ConditionCodes.SetOverflow(ref cpu, overflow);
        }

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── NEG (opcode 31/104): RT = -RA ──────────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 104, ExtendedBits = 9, Mnemonic = "NEG",
            Form = InstructionForm.XO, BaseCycles = 1)]
    internal static void OpNEG(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint result = ~a + 1;

        if (FieldExtract.OE(instr) != 0)
        {
            ConditionCodes.SetOverflow(ref cpu, a == 0x80000000);
        }

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── MULLI (opcode 7): RT = RA * SIMM (low 32) ─────────────────────────
    [Opcode(PrimaryOpcode = 7, Mnemonic = "MULLI", Form = InstructionForm.D, BaseCycles = 3)]
    internal static void OpMULLI(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int simm = FieldExtract.SIMM(instr);
        long product = (long)(int)RegisterAccess.ReadGPR(ref cpu, ra) * simm;
        RegisterAccess.WriteGPR(ref cpu, rt, (uint)product);
#if CYCLE_ACCURATE
        cpu.Cycles += 3;
#endif
    }

    // ── MULLW (opcode 31/235): RT = RA * RB (low 32) ──────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 235, ExtendedBits = 9, Mnemonic = "MULLW",
            Form = InstructionForm.XO, BaseCycles = 5)]
    internal static void OpMULLW(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        long product = (long)(int)RegisterAccess.ReadGPR(ref cpu, ra) * (int)RegisterAccess.ReadGPR(ref cpu, rb);
        uint result = (uint)product;

        if (FieldExtract.OE(instr) != 0)
        {
            bool overflow = product != (int)result;
            ConditionCodes.SetOverflow(ref cpu, overflow);
        }

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 5;
#endif
    }

    // ── MULHW (opcode 31/75): RT = (RA * RB) >> 32 (signed) ───────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 75, ExtendedBits = 9, Mnemonic = "MULHW",
            Form = InstructionForm.XO, BaseCycles = 5)]
    internal static void OpMULHW(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        long product = (long)(int)RegisterAccess.ReadGPR(ref cpu, ra) * (int)RegisterAccess.ReadGPR(ref cpu, rb);
        uint result = (uint)(product >> 32);
        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 5;
#endif
    }

    // ── MULHWU (opcode 31/11): RT = (RA * RB) >> 32 (unsigned) ────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 11, ExtendedBits = 9, Mnemonic = "MULHWU",
            Form = InstructionForm.XO, BaseCycles = 5)]
    internal static void OpMULHWU(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        ulong product = (ulong)RegisterAccess.ReadGPR(ref cpu, ra) * RegisterAccess.ReadGPR(ref cpu, rb);
        uint result = (uint)(product >> 32);
        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 5;
#endif
    }

    // ── DIVW (opcode 31/491): RT = RA / RB (signed) ───────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 491, ExtendedBits = 9, Mnemonic = "DIVW",
            Form = InstructionForm.XO, BaseCycles = 19)]
    internal static void OpDIVW(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        int a = (int)RegisterAccess.ReadGPR(ref cpu, ra);
        int b = (int)RegisterAccess.ReadGPR(ref cpu, rb);

        uint result;
        bool overflow;
        if (b == 0 || (a == int.MinValue && b == -1))
        {
            result = 0;
            overflow = true;
        }
        else
        {
            result = (uint)(a / b);
            overflow = false;
        }

        if (FieldExtract.OE(instr) != 0)
            ConditionCodes.SetOverflow(ref cpu, overflow);

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 19;
#endif
    }

    // ── DIVWU (opcode 31/459): RT = RA / RB (unsigned) ────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 459, ExtendedBits = 9, Mnemonic = "DIVWU",
            Form = InstructionForm.XO, BaseCycles = 19)]
    internal static void OpDIVWU(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint b = RegisterAccess.ReadGPR(ref cpu, rb);

        uint result;
        bool overflow;
        if (b == 0)
        {
            result = 0;
            overflow = true;
        }
        else
        {
            result = a / b;
            overflow = false;
        }

        if (FieldExtract.OE(instr) != 0)
            ConditionCodes.SetOverflow(ref cpu, overflow);

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
#if CYCLE_ACCURATE
        cpu.Cycles += 19;
#endif
    }
}
