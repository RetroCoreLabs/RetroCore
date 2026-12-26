// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Numerics;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

internal static partial class Instructions
{
    // ── ORI (opcode 24): RA = RS | UIMM ───────────────────────────────────
    [Opcode(PrimaryOpcode = 24, Mnemonic = "ORI", Form = InstructionForm.D)]
    internal static void OpORI(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr); // RS uses same bits as RT
        int ra = FieldExtract.RA(instr);
        uint result = RegisterAccess.ReadGPR(ref cpu, rs) | (uint)FieldExtract.UIMM(instr);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
    }

    // ── ORIS (opcode 25): RA = RS | (UIMM << 16) ─────────────────────────
    [Opcode(PrimaryOpcode = 25, Mnemonic = "ORIS", Form = InstructionForm.D)]
    internal static void OpORIS(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint result = RegisterAccess.ReadGPR(ref cpu, rs) | ((uint)FieldExtract.UIMM(instr) << 16);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
    }

    // ── XORI (opcode 26): RA = RS ^ UIMM ──────────────────────────────────
    [Opcode(PrimaryOpcode = 26, Mnemonic = "XORI", Form = InstructionForm.D)]
    internal static void OpXORI(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint result = RegisterAccess.ReadGPR(ref cpu, rs) ^ (uint)FieldExtract.UIMM(instr);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
    }

    // ── XORIS (opcode 27): RA = RS ^ (UIMM << 16) ────────────────────────
    [Opcode(PrimaryOpcode = 27, Mnemonic = "XORIS", Form = InstructionForm.D)]
    internal static void OpXORIS(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint result = RegisterAccess.ReadGPR(ref cpu, rs) ^ ((uint)FieldExtract.UIMM(instr) << 16);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
    }

    // ── ANDI. (opcode 28): RA = RS & UIMM, set CR0 ───────────────────────
    [Opcode(PrimaryOpcode = 28, Mnemonic = "ANDI.", Form = InstructionForm.D)]
    internal static void OpANDI_Dot(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint result = RegisterAccess.ReadGPR(ref cpu, rs) & (uint)FieldExtract.UIMM(instr);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── ANDIS. (opcode 29): RA = RS & (UIMM << 16), set CR0 ──────────────
    [Opcode(PrimaryOpcode = 29, Mnemonic = "ANDIS.", Form = InstructionForm.D)]
    internal static void OpANDIS_Dot(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint result = RegisterAccess.ReadGPR(ref cpu, rs) & ((uint)FieldExtract.UIMM(instr) << 16);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── OR (opcode 31/444): RA = RS | RB ──────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 444, Mnemonic = "OR", Form = InstructionForm.X)]
    internal static void OpOR(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint result = RegisterAccess.ReadGPR(ref cpu, rs) | RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── AND (opcode 31/28): RA = RS & RB ──────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 28, Mnemonic = "AND", Form = InstructionForm.X)]
    internal static void OpAND(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint result = RegisterAccess.ReadGPR(ref cpu, rs) & RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── XOR (opcode 31/316): RA = RS ^ RB ─────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 316, Mnemonic = "XOR", Form = InstructionForm.X)]
    internal static void OpXOR(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint result = RegisterAccess.ReadGPR(ref cpu, rs) ^ RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── NOR (opcode 31/124): RA = ~(RS | RB) ──────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 124, Mnemonic = "NOR", Form = InstructionForm.X)]
    internal static void OpNOR(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint result = ~(RegisterAccess.ReadGPR(ref cpu, rs) | RegisterAccess.ReadGPR(ref cpu, rb));
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── ANDC (opcode 31/60): RA = RS & ~RB ─────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 60, Mnemonic = "ANDC", Form = InstructionForm.X)]
    internal static void OpANDC(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint result = RegisterAccess.ReadGPR(ref cpu, rs) & ~RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── ORC (opcode 31/412): RA = RS | ~RB ─────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 412, Mnemonic = "ORC", Form = InstructionForm.X)]
    internal static void OpORC(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint result = RegisterAccess.ReadGPR(ref cpu, rs) | ~RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── NAND (opcode 31/476): RA = ~(RS & RB) ─────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 476, Mnemonic = "NAND", Form = InstructionForm.X)]
    internal static void OpNAND(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint result = ~(RegisterAccess.ReadGPR(ref cpu, rs) & RegisterAccess.ReadGPR(ref cpu, rb));
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── EQV (opcode 31/284): RA = ~(RS ^ RB) ──────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 284, Mnemonic = "EQV", Form = InstructionForm.X)]
    internal static void OpEQV(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint result = ~(RegisterAccess.ReadGPR(ref cpu, rs) ^ RegisterAccess.ReadGPR(ref cpu, rb));
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── CNTLZW (opcode 31/26): RA = count leading zeros of RS ─────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 26, Mnemonic = "CNTLZW", Form = InstructionForm.X)]
    internal static void OpCNTLZW(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint result = (uint)BitOperations.LeadingZeroCount(RegisterAccess.ReadGPR(ref cpu, rs));
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── EXTSB (opcode 31/954): RA = sign-extend byte of RS ────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 954, Mnemonic = "EXTSB", Form = InstructionForm.X)]
    internal static void OpEXTSB(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint result = (uint)(int)(sbyte)RegisterAccess.ReadGPR(ref cpu, rs);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── EXTSH (opcode 31/922): RA = sign-extend halfword of RS ────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 922, Mnemonic = "EXTSH", Form = InstructionForm.X)]
    internal static void OpEXTSH(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint result = (uint)(int)(short)RegisterAccess.ReadGPR(ref cpu, rs);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }
}
