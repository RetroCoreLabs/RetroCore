// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Remaining FP instructions: indexed load/store, single-precision fused multiply-add,
/// reciprocal estimates, STFIWX, MCRFS, MTFSFI, indexed FP load/store.
/// </summary>
internal static partial class Instructions
{
    // ═══════════════════════════════════════════════════════════════════════
    //  FP INDEXED LOAD/STORE (missing variants)
    // ═══════════════════════════════════════════════════════════════════════

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 631, Mnemonic = "LFDUX", Form = InstructionForm.X)]
    internal static void OpLFDUX(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        ulong hi = (ulong)MemoryAccess.ReadWord(ref cpu, ea) << 32;
        ulong lo = MemoryAccess.ReadWord(ref cpu, ea + 4);
        RegisterAccess.WriteFPR_Bits(ref cpu, frt, hi | lo);
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 535, Mnemonic = "LFSX", Form = InstructionForm.X)]
    internal static void OpLFSX(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        uint bits32 = MemoryAccess.ReadWord(ref cpu, ea);
        float singleVal = Unsafe.As<uint, float>(ref bits32);
        RegisterAccess.WriteFPR(ref cpu, frt, singleVal);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 567, Mnemonic = "LFSUX", Form = InstructionForm.X)]
    internal static void OpLFSUX(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        uint bits32 = MemoryAccess.ReadWord(ref cpu, ea);
        float singleVal = Unsafe.As<uint, float>(ref bits32);
        RegisterAccess.WriteFPR(ref cpu, frt, singleVal);
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 727, Mnemonic = "STFDX", Form = InstructionForm.X)]
    internal static void OpSTFDX(ref CpuState cpu, uint instr)
    {
        int frs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        ulong bits = RegisterAccess.ReadFPR_Bits(ref cpu, frs);
        MemoryAccess.WriteWord(ref cpu, ea, (uint)(bits >> 32));
        MemoryAccess.WriteWord(ref cpu, ea + 4, (uint)bits);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 759, Mnemonic = "STFDUX", Form = InstructionForm.X)]
    internal static void OpSTFDUX(ref CpuState cpu, uint instr)
    {
        int frs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        ulong bits = RegisterAccess.ReadFPR_Bits(ref cpu, frs);
        MemoryAccess.WriteWord(ref cpu, ea, (uint)(bits >> 32));
        MemoryAccess.WriteWord(ref cpu, ea + 4, (uint)bits);
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 663, Mnemonic = "STFSX", Form = InstructionForm.X)]
    internal static void OpSTFSX(ref CpuState cpu, uint instr)
    {
        int frs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        float singleVal = (float)RegisterAccess.ReadFPR(ref cpu, frs);
        uint bits32 = Unsafe.As<float, uint>(ref singleVal);
        MemoryAccess.WriteWord(ref cpu, ea, bits32);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 695, Mnemonic = "STFSUX", Form = InstructionForm.X)]
    internal static void OpSTFSUX(ref CpuState cpu, uint instr)
    {
        int frs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        float singleVal = (float)RegisterAccess.ReadFPR(ref cpu, frs);
        uint bits32 = Unsafe.As<float, uint>(ref singleVal);
        MemoryAccess.WriteWord(ref cpu, ea, bits32);
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    // ── STFIWX (31/983): Store FP as integer word (low 32 bits) ───────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 983, Mnemonic = "STFIWX", Form = InstructionForm.X)]
    internal static void OpSTFIWX(ref CpuState cpu, uint instr)
    {
        int frs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        MemoryAccess.WriteWord(ref cpu, ea, (uint)RegisterAccess.ReadFPR_Bits(ref cpu, frs));
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  FP SINGLE-PRECISION FUSED MULTIPLY-ADD (opcode 59)
    // ═══════════════════════════════════════════════════════════════════════

    [Opcode(PrimaryOpcode = 59, ExtendedOpcode = 29, ExtendedBits = 5, Mnemonic = "FMADDS", Form = InstructionForm.A)]
    internal static void OpFMADDS(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        int frc = FieldExtract.RC(instr);
        double result = (float)(RegisterAccess.ReadFPR(ref cpu, fra) * RegisterAccess.ReadFPR(ref cpu, frc) +
                                RegisterAccess.ReadFPR(ref cpu, frb));
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 59, ExtendedOpcode = 28, ExtendedBits = 5, Mnemonic = "FMSUBS", Form = InstructionForm.A)]
    internal static void OpFMSUBS(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        int frc = FieldExtract.RC(instr);
        double result = (float)(RegisterAccess.ReadFPR(ref cpu, fra) * RegisterAccess.ReadFPR(ref cpu, frc) -
                                RegisterAccess.ReadFPR(ref cpu, frb));
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 59, ExtendedOpcode = 31, ExtendedBits = 5, Mnemonic = "FNMADDS", Form = InstructionForm.A)]
    internal static void OpFNMADDS(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        int frc = FieldExtract.RC(instr);
        double result = (float)(-(RegisterAccess.ReadFPR(ref cpu, fra) * RegisterAccess.ReadFPR(ref cpu, frc) +
                                   RegisterAccess.ReadFPR(ref cpu, frb)));
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 59, ExtendedOpcode = 30, ExtendedBits = 5, Mnemonic = "FNMSUBS", Form = InstructionForm.A)]
    internal static void OpFNMSUBS(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        int frc = FieldExtract.RC(instr);
        double result = (float)(-(RegisterAccess.ReadFPR(ref cpu, fra) * RegisterAccess.ReadFPR(ref cpu, frc) -
                                   RegisterAccess.ReadFPR(ref cpu, frb)));
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  FP RECIPROCAL ESTIMATES
    // ═══════════════════════════════════════════════════════════════════════

    // ── FRES (59/24): FRT = 1/FRB (reciprocal estimate, single precision) ─
    [Opcode(PrimaryOpcode = 59, ExtendedOpcode = 24, ExtendedBits = 5, Mnemonic = "FRES", Form = InstructionForm.A)]
    internal static void OpFRES(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int frb = FieldExtract.RB(instr);
        double b = RegisterAccess.ReadFPR(ref cpu, frb);
        double result = (float)(1.0 / b);
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    // ── FRSQRTE (63/26): FRT = 1/sqrt(FRB) (reciprocal square root estimate) ─
    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 26, ExtendedBits = 5, Mnemonic = "FRSQRTE", Form = InstructionForm.A)]
    internal static void OpFRSQRTE(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int frb = FieldExtract.RB(instr);
        double b = RegisterAccess.ReadFPR(ref cpu, frb);
        double result = 1.0 / Math.Sqrt(b);
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  FP STATUS: MCRFS, MTFSFI
    // ═══════════════════════════════════════════════════════════════════════

    // ── MCRFS (63/64): CRn = FPSCR field, clear exception bits ───────────
    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 64, Mnemonic = "MCRFS", Form = InstructionForm.X)]
    internal static void OpMCRFS(ref CpuState cpu, uint instr)
    {
        int bf = FieldExtract.BF(instr);
        int bfa = (FieldExtract.RA(instr) >> 2) & 7;
        int shift = 28 - (bfa << 2);
        int fpscr_field = (int)((cpu.FPSCR >> shift) & 0xF);
        RegisterAccess.WriteCRField(ref cpu, bf, fpscr_field);
        // Clear exception bits in the source FPSCR field (fields 0-4 contain exception bits)
        if (bfa < 5)
            cpu.FPSCR &= ~(0xFu << shift);
    }

    // ── MTFSFI (63/134): FPSCR field = 4-bit immediate ───────────────────
    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 134, Mnemonic = "MTFSFI", Form = InstructionForm.X)]
    internal static void OpMTFSFI(ref CpuState cpu, uint instr)
    {
        int bf = FieldExtract.BF(instr);
        int imm = (int)((instr >> 12) & 0xF); // W field at bits 16-19
        int shift = 28 - (bf << 2);
        cpu.FPSCR = (cpu.FPSCR & ~(0xFu << shift)) | ((uint)(imm & 0xF) << shift);
    }
}
