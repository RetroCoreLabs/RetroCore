// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

internal static partial class Instructions
{
    // ── RLWINM (opcode 21): RA = ROTL(RS, SH) & MASK(MB, ME) ─────────────
    [Opcode(PrimaryOpcode = 21, Mnemonic = "RLWINM", Form = InstructionForm.M)]
    internal static void OpRLWINM(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int sh = FieldExtract.SH(instr);
        int mb = FieldExtract.MB(instr);
        int me = FieldExtract.ME(instr);
        uint val = RegisterAccess.ReadGPR(ref cpu, rs);
        uint rotated = (val << sh) | (val >> (32 - sh));
        uint mask = FieldExtract.ComputeMask(mb, me);
        uint result = rotated & mask;
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── RLWIMI (opcode 20): RA = (ROTL(RS, SH) & MASK) | (RA & ~MASK) ────
    [Opcode(PrimaryOpcode = 20, Mnemonic = "RLWIMI", Form = InstructionForm.M)]
    internal static void OpRLWIMI(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int sh = FieldExtract.SH(instr);
        int mb = FieldExtract.MB(instr);
        int me = FieldExtract.ME(instr);
        uint val = RegisterAccess.ReadGPR(ref cpu, rs);
        uint rotated = (val << sh) | (val >> (32 - sh));
        uint mask = FieldExtract.ComputeMask(mb, me);
        uint prev = RegisterAccess.ReadGPR(ref cpu, ra);
        uint result = (rotated & mask) | (prev & ~mask);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── RLWNM (opcode 23): RA = ROTL(RS, RB) & MASK(MB, ME) ──────────────
    [Opcode(PrimaryOpcode = 23, Mnemonic = "RLWNM", Form = InstructionForm.M)]
    internal static void OpRLWNM(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        int mb = FieldExtract.MB(instr);
        int me = FieldExtract.ME(instr);
        uint val = RegisterAccess.ReadGPR(ref cpu, rs);
        int sh = (int)(RegisterAccess.ReadGPR(ref cpu, rb) & 0x1F);
        uint rotated = (val << sh) | (val >> (32 - sh));
        uint mask = FieldExtract.ComputeMask(mb, me);
        uint result = rotated & mask;
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── SLW (opcode 31/24): RA = RS << (RB & 0x3F) ───────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 24, Mnemonic = "SLW", Form = InstructionForm.X)]
    internal static void OpSLW(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        int shift = (int)(RegisterAccess.ReadGPR(ref cpu, rb) & 0x3F);
        uint result = shift >= 32 ? 0 : RegisterAccess.ReadGPR(ref cpu, rs) << shift;
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── SRW (opcode 31/536): RA = RS >> (RB & 0x3F) logical ──────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 536, Mnemonic = "SRW", Form = InstructionForm.X)]
    internal static void OpSRW(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        int shift = (int)(RegisterAccess.ReadGPR(ref cpu, rb) & 0x3F);
        // C# uint >> 32 is undefined (shift count masked to 5 bits); must handle explicitly
        uint val = RegisterAccess.ReadGPR(ref cpu, rs);
        uint result = (shift >= 32) ? 0u : (val >> shift);
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── SRAW (opcode 31/792): RA = RS >> (RB & 0x3F) arithmetic, set CA ──
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 792, Mnemonic = "SRAW", Form = InstructionForm.X)]
    internal static void OpSRAW(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        int shift = (int)(RegisterAccess.ReadGPR(ref cpu, rb) & 0x3F);
        int val = (int)RegisterAccess.ReadGPR(ref cpu, rs);
        uint result;
        if (shift >= 32)
        {
            result = (val < 0) ? 0xFFFFFFFF : 0;
            cpu.XER_CA = (val < 0) ? 1 : 0;
        }
        else if (shift == 0)
        {
            result = (uint)val;
            cpu.XER_CA = 0;
        }
        else
        {
            result = (uint)(val >> shift);
            // CA set if negative and any shifted-out bits were 1
            cpu.XER_CA = (val < 0 && (val & ((1 << shift) - 1)) != 0) ? 1 : 0;
        }
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }

    // ── SRAWI (opcode 31/824): RA = RS >> SH arithmetic, set CA ───────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 824, Mnemonic = "SRAWI", Form = InstructionForm.X)]
    internal static void OpSRAWI(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int sh = FieldExtract.RB(instr); // SH in bits 16-20 (RB position for SRAWI)
        int val = (int)RegisterAccess.ReadGPR(ref cpu, rs);
        uint result;
        if (sh == 0)
        {
            result = (uint)val;
            cpu.XER_CA = 0;
        }
        else
        {
            result = (uint)(val >> sh);
            cpu.XER_CA = (val < 0 && (val & ((1 << sh) - 1)) != 0) ? 1 : 0;
        }
        RegisterAccess.WriteGPR(ref cpu, ra, result);
        if (FieldExtract.Rc(instr) != 0) ConditionCodes.RecordCR0(ref cpu, result);
    }
}
