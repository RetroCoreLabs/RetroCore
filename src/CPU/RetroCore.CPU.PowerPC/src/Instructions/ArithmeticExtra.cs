// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Remaining arithmetic instructions: ADDME, ADDZE, SUBFE, SUBFME, SUBFZE, MCRXR.
/// </summary>
internal static partial class Instructions
{
    // ── ADDME (31/234): RT = RA + CA - 1 ───────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 234, ExtendedBits = 9, Mnemonic = "ADDME",
            Form = InstructionForm.XO)]
    internal static void OpADDME(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint carry = (uint)cpu.XER_CA;
        ulong result64 = (ulong)a + carry + 0xFFFFFFFF; // + CA - 1
        uint result = (uint)result64;
        cpu.XER_CA = (result64 > 0xFFFFFFFF) ? 1 : 0;

        if (FieldExtract.OE(instr) != 0)
        {
            bool overflow = ((a ^ 0xFFFFFFFF) & (a ^ result) & 0x80000000) == 0 &&
                            ((a ^ result) & 0x80000000) != 0;
            ConditionCodes.SetOverflow(ref cpu, overflow);
        }

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── ADDZE (31/202): RT = RA + CA ───────────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 202, ExtendedBits = 9, Mnemonic = "ADDZE",
            Form = InstructionForm.XO)]
    internal static void OpADDZE(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint carry = (uint)cpu.XER_CA;
        ulong result64 = (ulong)a + carry;
        uint result = (uint)result64;
        cpu.XER_CA = (result64 > 0xFFFFFFFF) ? 1 : 0;

        if (FieldExtract.OE(instr) != 0)
        {
            bool overflow = ((a ^ result) & 0x80000000) != 0 && (a & 0x80000000) == 0;
            ConditionCodes.SetOverflow(ref cpu, overflow);
        }

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── SUBFE (31/136): RT = ~RA + RB + CA ─────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 136, ExtendedBits = 9, Mnemonic = "SUBFE",
            Form = InstructionForm.XO)]
    internal static void OpSUBFE(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint b = RegisterAccess.ReadGPR(ref cpu, rb);
        uint carry = (uint)cpu.XER_CA;
        ulong result64 = (ulong)(~a) + (ulong)b + carry;
        uint result = (uint)result64;
        cpu.XER_CA = (result64 > 0xFFFFFFFF) ? 1 : 0;

        if (FieldExtract.OE(instr) != 0)
        {
            bool overflow = (((a ^ b)) & (~a ^ result) & 0x80000000) != 0;
            ConditionCodes.SetOverflow(ref cpu, overflow);
        }

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── SUBFME (31/232): RT = ~RA + CA - 1 ─────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 232, ExtendedBits = 9, Mnemonic = "SUBFME",
            Form = InstructionForm.XO)]
    internal static void OpSUBFME(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint carry = (uint)cpu.XER_CA;
        ulong result64 = (ulong)(~a) + carry + 0xFFFFFFFF;
        uint result = (uint)result64;
        cpu.XER_CA = (result64 > 0xFFFFFFFF) ? 1 : 0;

        if (FieldExtract.OE(instr) != 0)
        {
            bool overflow = ((a ^ result) & (~a ^ result) & 0x80000000) != 0;
            ConditionCodes.SetOverflow(ref cpu, overflow);
        }

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── SUBFZE (31/200): RT = ~RA + CA ─────────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 200, ExtendedBits = 9, Mnemonic = "SUBFZE",
            Form = InstructionForm.XO)]
    internal static void OpSUBFZE(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint a = RegisterAccess.ReadGPR(ref cpu, ra);
        uint carry = (uint)cpu.XER_CA;
        ulong result64 = (ulong)(~a) + carry;
        uint result = (uint)result64;
        cpu.XER_CA = (result64 > 0xFFFFFFFF) ? 1 : 0;

        if (FieldExtract.OE(instr) != 0)
        {
            bool overflow = ((~a ^ result) & 0x80000000) != 0 && (~a & 0x80000000) == 0;
            ConditionCodes.SetOverflow(ref cpu, overflow);
        }

        RegisterAccess.WriteGPR(ref cpu, rt, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── MCRXR (31/512): CRn = XER[SO:OV:CA:0], clear XER SO/OV/CA ────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 512, Mnemonic = "MCRXR", Form = InstructionForm.X)]
    internal static void OpMCRXR(ref CpuState cpu, uint instr)
    {
        int bf = FieldExtract.BF(instr);
        int cr = 0;
        if (cpu.XER_SO != 0) cr |= 8;
        if (cpu.XER_OV != 0) cr |= 4;
        if (cpu.XER_CA != 0) cr |= 2;
        RegisterAccess.WriteCRField(ref cpu, bf, cr);
        cpu.XER_SO = 0;
        cpu.XER_OV = 0;
        cpu.XER_CA = 0;
    }
}
