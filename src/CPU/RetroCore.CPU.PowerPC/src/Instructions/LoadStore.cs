// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

internal static partial class Instructions
{
    // ═══════════════════════════════════════════════════════════════════════
    //  LOAD INSTRUCTIONS
    // ═══════════════════════════════════════════════════════════════════════

    // ── LBZ (opcode 34): RT = zero-extend(MEM[RA_or_0 + D]) ──────────────
    [Opcode(PrimaryOpcode = 34, Mnemonic = "LBZ", Form = InstructionForm.D)]
    internal static void OpLBZ(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadByte(ref cpu, ea));
    }

    // ── LBZU (opcode 35): LBZ + update RA ─────────────────────────────────
    [Opcode(PrimaryOpcode = 35, Mnemonic = "LBZU", Form = InstructionForm.D)]
    internal static void OpLBZU(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadByte(ref cpu, ea));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    // ── LBZX (opcode 31/87): RT = MEM[RA_or_0 + RB] ──────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 87, Mnemonic = "LBZX", Form = InstructionForm.X)]
    internal static void OpLBZX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadByte(ref cpu, ea));
    }

    // ── LBZUX (opcode 31/119): LBZX + update RA ───────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 119, Mnemonic = "LBZUX", Form = InstructionForm.X)]
    internal static void OpLBZUX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadByte(ref cpu, ea));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    // ── LHZ (opcode 40): RT = zero-extend halfword ────────────────────────
    [Opcode(PrimaryOpcode = 40, Mnemonic = "LHZ", Form = InstructionForm.D)]
    internal static void OpLHZ(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadHalf(ref cpu, ea));
    }

    // ── LHA (opcode 42): RT = sign-extend halfword ────────────────────────
    [Opcode(PrimaryOpcode = 42, Mnemonic = "LHA", Form = InstructionForm.D)]
    internal static void OpLHA(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        RegisterAccess.WriteGPR(ref cpu, rt, (uint)(int)(short)MemoryAccess.ReadHalf(ref cpu, ea));
    }

    // ── LWZ (opcode 32): RT = MEM[RA_or_0 + D] ───────────────────────────
    [Opcode(PrimaryOpcode = 32, Mnemonic = "LWZ", Form = InstructionForm.D)]
    internal static void OpLWZ(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadWord(ref cpu, ea));
    }

    // ── LWZU (opcode 33): LWZ + update RA ─────────────────────────────────
    [Opcode(PrimaryOpcode = 33, Mnemonic = "LWZU", Form = InstructionForm.D)]
    internal static void OpLWZU(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadWord(ref cpu, ea));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    // ── LWZX (opcode 31/23): RT = MEM[RA_or_0 + RB] ──────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 23, Mnemonic = "LWZX", Form = InstructionForm.X)]
    internal static void OpLWZX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadWord(ref cpu, ea));
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  STORE INSTRUCTIONS
    // ═══════════════════════════════════════════════════════════════════════

    // ── STB (opcode 38): MEM[RA_or_0 + D] = RS[24:31] ────────────────────
    [Opcode(PrimaryOpcode = 38, Mnemonic = "STB", Form = InstructionForm.D)]
    internal static void OpSTB(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        MemoryAccess.WriteByte(ref cpu, ea, (byte)RegisterAccess.ReadGPR(ref cpu, rs));
    }

    // ── STBU (opcode 39): STB + update RA ─────────────────────────────────
    [Opcode(PrimaryOpcode = 39, Mnemonic = "STBU", Form = InstructionForm.D)]
    internal static void OpSTBU(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        MemoryAccess.WriteByte(ref cpu, ea, (byte)RegisterAccess.ReadGPR(ref cpu, rs));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    // ── STH (opcode 44): Store halfword ───────────────────────────────────
    [Opcode(PrimaryOpcode = 44, Mnemonic = "STH", Form = InstructionForm.D)]
    internal static void OpSTH(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        MemoryAccess.WriteHalf(ref cpu, ea, (ushort)RegisterAccess.ReadGPR(ref cpu, rs));
    }

    // ── STW (opcode 36): Store word ───────────────────────────────────────
    [Opcode(PrimaryOpcode = 36, Mnemonic = "STW", Form = InstructionForm.D)]
    internal static void OpSTW(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        MemoryAccess.WriteWord(ref cpu, ea, RegisterAccess.ReadGPR(ref cpu, rs));
    }

    // ── STWU (opcode 37): STW + update RA ─────────────────────────────────
    [Opcode(PrimaryOpcode = 37, Mnemonic = "STWU", Form = InstructionForm.D)]
    internal static void OpSTWU(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        MemoryAccess.WriteWord(ref cpu, ea, RegisterAccess.ReadGPR(ref cpu, rs));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    // ── STWX (opcode 31/151): Store word indexed ──────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 151, Mnemonic = "STWX", Form = InstructionForm.X)]
    internal static void OpSTWX(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        MemoryAccess.WriteWord(ref cpu, ea, RegisterAccess.ReadGPR(ref cpu, rs));
    }
}
