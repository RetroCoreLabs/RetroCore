// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Floating-point instructions: load/store, arithmetic, move, convert, compare.
/// </summary>
internal static partial class Instructions
{
    // ═══════════════════════════════════════════════════════════════════════
    //  FP LOAD/STORE
    // ═══════════════════════════════════════════════════════════════════════

    // ── LFD (opcode 50): FRT = MEM64[RA_or_0 + D] ────────────────────────
    [Opcode(PrimaryOpcode = 50, Mnemonic = "LFD", Form = InstructionForm.D)]
    internal static void OpLFD(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        ulong hi = (ulong)MemoryAccess.ReadWord(ref cpu, ea) << 32;
        ulong lo = MemoryAccess.ReadWord(ref cpu, ea + 4);
        RegisterAccess.WriteFPR_Bits(ref cpu, frt, hi | lo);
    }

    [Opcode(PrimaryOpcode = 51, Mnemonic = "LFDU", Form = InstructionForm.D)]
    internal static void OpLFDU(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        ulong hi = (ulong)MemoryAccess.ReadWord(ref cpu, ea) << 32;
        ulong lo = MemoryAccess.ReadWord(ref cpu, ea + 4);
        RegisterAccess.WriteFPR_Bits(ref cpu, frt, hi | lo);
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 599, Mnemonic = "LFDX", Form = InstructionForm.X)]
    internal static void OpLFDX(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        ulong hi = (ulong)MemoryAccess.ReadWord(ref cpu, ea) << 32;
        ulong lo = MemoryAccess.ReadWord(ref cpu, ea + 4);
        RegisterAccess.WriteFPR_Bits(ref cpu, frt, hi | lo);
    }

    // ── LFS (opcode 48): FRT = double(MEM32_single[RA_or_0 + D]) ─────────
    [Opcode(PrimaryOpcode = 48, Mnemonic = "LFS", Form = InstructionForm.D)]
    internal static void OpLFS(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        uint bits32 = MemoryAccess.ReadWord(ref cpu, ea);
        float singleVal = Unsafe.As<uint, float>(ref bits32);
        double doubleVal = singleVal;
        RegisterAccess.WriteFPR(ref cpu, frt, doubleVal);
    }

    [Opcode(PrimaryOpcode = 49, Mnemonic = "LFSU", Form = InstructionForm.D)]
    internal static void OpLFSU(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        uint bits32 = MemoryAccess.ReadWord(ref cpu, ea);
        float singleVal = Unsafe.As<uint, float>(ref bits32);
        RegisterAccess.WriteFPR(ref cpu, frt, singleVal);
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    // ── STFD (opcode 54): MEM64[RA_or_0 + D] = FRS ───────────────────────
    [Opcode(PrimaryOpcode = 54, Mnemonic = "STFD", Form = InstructionForm.D)]
    internal static void OpSTFD(ref CpuState cpu, uint instr)
    {
        int frs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        ulong bits = RegisterAccess.ReadFPR_Bits(ref cpu, frs);
        MemoryAccess.WriteWord(ref cpu, ea, (uint)(bits >> 32));
        MemoryAccess.WriteWord(ref cpu, ea + 4, (uint)bits);
    }

    [Opcode(PrimaryOpcode = 55, Mnemonic = "STFDU", Form = InstructionForm.D)]
    internal static void OpSTFDU(ref CpuState cpu, uint instr)
    {
        int frs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        ulong bits = RegisterAccess.ReadFPR_Bits(ref cpu, frs);
        MemoryAccess.WriteWord(ref cpu, ea, (uint)(bits >> 32));
        MemoryAccess.WriteWord(ref cpu, ea + 4, (uint)bits);
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    // ── STFS (opcode 52): MEM32[RA_or_0 + D] = single(FRS) ───────────────
    [Opcode(PrimaryOpcode = 52, Mnemonic = "STFS", Form = InstructionForm.D)]
    internal static void OpSTFS(ref CpuState cpu, uint instr)
    {
        int frs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        float singleVal = (float)RegisterAccess.ReadFPR(ref cpu, frs);
        uint bits32 = Unsafe.As<float, uint>(ref singleVal);
        MemoryAccess.WriteWord(ref cpu, ea, bits32);
    }

    [Opcode(PrimaryOpcode = 53, Mnemonic = "STFSU", Form = InstructionForm.D)]
    internal static void OpSTFSU(ref CpuState cpu, uint instr)
    {
        int frs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        float singleVal = (float)RegisterAccess.ReadFPR(ref cpu, frs);
        uint bits32 = Unsafe.As<float, uint>(ref singleVal);
        MemoryAccess.WriteWord(ref cpu, ea, bits32);
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  FP ARITHMETIC (Double precision - opcode 63)
    // ═══════════════════════════════════════════════════════════════════════

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 21, ExtendedBits = 5, Mnemonic = "FADD", Form = InstructionForm.A)]
    internal static void OpFADD(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        double result = RegisterAccess.ReadFPR(ref cpu, fra) + RegisterAccess.ReadFPR(ref cpu, frb);
        RegisterAccess.WriteFPR(ref cpu, frt, result);
        if (FieldExtract.Rc(instr) != 0) { /* TODO: set CR1 from FPSCR */ }
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 20, ExtendedBits = 5, Mnemonic = "FSUB", Form = InstructionForm.A)]
    internal static void OpFSUB(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        double result = RegisterAccess.ReadFPR(ref cpu, fra) - RegisterAccess.ReadFPR(ref cpu, frb);
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 25, ExtendedBits = 5, Mnemonic = "FMUL", Form = InstructionForm.A)]
    internal static void OpFMUL(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frc = FieldExtract.RC(instr);
        double result = RegisterAccess.ReadFPR(ref cpu, fra) * RegisterAccess.ReadFPR(ref cpu, frc);
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 18, ExtendedBits = 5, Mnemonic = "FDIV", Form = InstructionForm.A)]
    internal static void OpFDIV(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        double result = RegisterAccess.ReadFPR(ref cpu, fra) / RegisterAccess.ReadFPR(ref cpu, frb);
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 29, ExtendedBits = 5, Mnemonic = "FMADD", Form = InstructionForm.A)]
    internal static void OpFMADD(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        int frc = FieldExtract.RC(instr);
        double result = RegisterAccess.ReadFPR(ref cpu, fra) * RegisterAccess.ReadFPR(ref cpu, frc) +
                        RegisterAccess.ReadFPR(ref cpu, frb);
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 28, ExtendedBits = 5, Mnemonic = "FMSUB", Form = InstructionForm.A)]
    internal static void OpFMSUB(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        int frc = FieldExtract.RC(instr);
        double result = RegisterAccess.ReadFPR(ref cpu, fra) * RegisterAccess.ReadFPR(ref cpu, frc) -
                        RegisterAccess.ReadFPR(ref cpu, frb);
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 31, ExtendedBits = 5, Mnemonic = "FNMADD", Form = InstructionForm.A)]
    internal static void OpFNMADD(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        int frc = FieldExtract.RC(instr);
        double result = -(RegisterAccess.ReadFPR(ref cpu, fra) * RegisterAccess.ReadFPR(ref cpu, frc) +
                          RegisterAccess.ReadFPR(ref cpu, frb));
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 30, ExtendedBits = 5, Mnemonic = "FNMSUB", Form = InstructionForm.A)]
    internal static void OpFNMSUB(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        int frc = FieldExtract.RC(instr);
        double result = -(RegisterAccess.ReadFPR(ref cpu, fra) * RegisterAccess.ReadFPR(ref cpu, frc) -
                          RegisterAccess.ReadFPR(ref cpu, frb));
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  FP SINGLE PRECISION (opcode 59)
    // ═══════════════════════════════════════════════════════════════════════

    [Opcode(PrimaryOpcode = 59, ExtendedOpcode = 21, ExtendedBits = 5, Mnemonic = "FADDS", Form = InstructionForm.A)]
    internal static void OpFADDS(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        double result = (float)(RegisterAccess.ReadFPR(ref cpu, fra) + RegisterAccess.ReadFPR(ref cpu, frb));
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 59, ExtendedOpcode = 20, ExtendedBits = 5, Mnemonic = "FSUBS", Form = InstructionForm.A)]
    internal static void OpFSUBS(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        double result = (float)(RegisterAccess.ReadFPR(ref cpu, fra) - RegisterAccess.ReadFPR(ref cpu, frb));
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 59, ExtendedOpcode = 25, ExtendedBits = 5, Mnemonic = "FMULS", Form = InstructionForm.A)]
    internal static void OpFMULS(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frc = FieldExtract.RC(instr);
        double result = (float)(RegisterAccess.ReadFPR(ref cpu, fra) * RegisterAccess.ReadFPR(ref cpu, frc));
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 59, ExtendedOpcode = 18, ExtendedBits = 5, Mnemonic = "FDIVS", Form = InstructionForm.A)]
    internal static void OpFDIVS(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        double result = (float)(RegisterAccess.ReadFPR(ref cpu, fra) / RegisterAccess.ReadFPR(ref cpu, frb));
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  FP MOVE / CONVERT / COMPARE (opcode 63, X-form)
    // ═══════════════════════════════════════════════════════════════════════

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 72, Mnemonic = "FMR", Form = InstructionForm.X)]
    internal static void OpFMR(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int frb = FieldExtract.RB(instr);
        RegisterAccess.WriteFPR_Bits(ref cpu, frt, RegisterAccess.ReadFPR_Bits(ref cpu, frb));
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 264, Mnemonic = "FABS", Form = InstructionForm.X)]
    internal static void OpFABS(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int frb = FieldExtract.RB(instr);
        ulong bits = RegisterAccess.ReadFPR_Bits(ref cpu, frb) & 0x7FFFFFFFFFFFFFFF; // Clear sign
        RegisterAccess.WriteFPR_Bits(ref cpu, frt, bits);
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 40, Mnemonic = "FNEG", Form = InstructionForm.X)]
    internal static void OpFNEG(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int frb = FieldExtract.RB(instr);
        ulong bits = RegisterAccess.ReadFPR_Bits(ref cpu, frb) ^ 0x8000000000000000; // Toggle sign
        RegisterAccess.WriteFPR_Bits(ref cpu, frt, bits);
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 136, Mnemonic = "FNABS", Form = InstructionForm.X)]
    internal static void OpFNABS(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int frb = FieldExtract.RB(instr);
        ulong bits = RegisterAccess.ReadFPR_Bits(ref cpu, frb) | 0x8000000000000000; // Set sign
        RegisterAccess.WriteFPR_Bits(ref cpu, frt, bits);
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 12, Mnemonic = "FRSP", Form = InstructionForm.X)]
    internal static void OpFRSP(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int frb = FieldExtract.RB(instr);
        double val = RegisterAccess.ReadFPR(ref cpu, frb);
        double result = (float)val; // Round to single then back to double
        RegisterAccess.WriteFPR(ref cpu, frt, result);
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 14, Mnemonic = "FCTIW", Form = InstructionForm.X)]
    internal static void OpFCTIW(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int frb = FieldExtract.RB(instr);
        double val = RegisterAccess.ReadFPR(ref cpu, frb);
        int intVal;
        if (double.IsNaN(val)) intVal = 0;
        else if (val >= int.MaxValue) intVal = int.MaxValue;
        else if (val <= int.MinValue) intVal = int.MinValue;
        else intVal = (int)Math.Round(val, MidpointRounding.ToEven);
        RegisterAccess.WriteFPR_Bits(ref cpu, frt, (ulong)(uint)intVal);
    }

    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 15, Mnemonic = "FCTIWZ", Form = InstructionForm.X)]
    internal static void OpFCTIWZ(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int frb = FieldExtract.RB(instr);
        double val = RegisterAccess.ReadFPR(ref cpu, frb);
        int intVal;
        if (double.IsNaN(val)) intVal = 0;
        else if (val >= int.MaxValue) intVal = int.MaxValue;
        else if (val <= int.MinValue) intVal = int.MinValue;
        else intVal = (int)val; // Truncate toward zero
        RegisterAccess.WriteFPR_Bits(ref cpu, frt, (ulong)(uint)intVal);
    }

    // ── FSEL (63/23): FRT = (FRA >= 0) ? FRC : FRB ───────────────────────
    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 23, ExtendedBits = 5, Mnemonic = "FSEL", Form = InstructionForm.A)]
    internal static void OpFSEL(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        int frc = FieldExtract.RC(instr);
        double a = RegisterAccess.ReadFPR(ref cpu, fra);
        RegisterAccess.WriteFPR(ref cpu, frt,
            a >= 0.0 ? RegisterAccess.ReadFPR(ref cpu, frc) : RegisterAccess.ReadFPR(ref cpu, frb));
    }

    // ── FCMPU (63/0): Compare unordered ───────────────────────────────────
    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 0, Mnemonic = "FCMPU", Form = InstructionForm.X)]
    internal static void OpFCMPU(ref CpuState cpu, uint instr)
    {
        int bf = FieldExtract.BF(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        double a = RegisterAccess.ReadFPR(ref cpu, fra);
        double b = RegisterAccess.ReadFPR(ref cpu, frb);
        int cr;
        if (double.IsNaN(a) || double.IsNaN(b))
            cr = 1; // FU (unordered)
        else if (a < b)
            cr = 8; // FL (less than)
        else if (a > b)
            cr = 4; // FG (greater than)
        else
            cr = 2; // FE (equal)
        RegisterAccess.WriteCRField(ref cpu, bf, cr);
    }

    // ── FCMPO (63/32): Compare ordered ────────────────────────────────────
    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 32, Mnemonic = "FCMPO", Form = InstructionForm.X)]
    internal static void OpFCMPO(ref CpuState cpu, uint instr)
    {
        // Same as FCMPU but signals VXVC on NaN
        int bf = FieldExtract.BF(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        double a = RegisterAccess.ReadFPR(ref cpu, fra);
        double b = RegisterAccess.ReadFPR(ref cpu, frb);
        int cr;
        if (double.IsNaN(a) || double.IsNaN(b))
        {
            cr = 1;
            cpu.FPSCR |= 0x00000080; // VXVC
        }
        else if (a < b) cr = 8;
        else if (a > b) cr = 4;
        else cr = 2;
        RegisterAccess.WriteCRField(ref cpu, bf, cr);
    }

    // ── MFFS (63/583): FRT = FPSCR (as double low 32) ────────────────────
    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 583, Mnemonic = "MFFS", Form = InstructionForm.X)]
    internal static void OpMFFS(ref CpuState cpu, uint instr)
    {
        int frt = FieldExtract.RT(instr);
        RegisterAccess.WriteFPR_Bits(ref cpu, frt, cpu.FPSCR);
    }

    // ── MTFSF (63/711): FPSCR fields = FRB (selected by FM) ──────────────
    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 711, Mnemonic = "MTFSF", Form = InstructionForm.XFL)]
    internal static void OpMTFSF(ref CpuState cpu, uint instr)
    {
        int fm = FieldExtract.FM(instr);
        int frb = FieldExtract.RB(instr);
        uint val = (uint)RegisterAccess.ReadFPR_Bits(ref cpu, frb);
        uint mask = 0;
        for (int i = 0; i < 8; i++)
        {
            if ((fm & (0x80 >> i)) != 0)
                mask |= (0xFu << (28 - (i << 2)));
        }
        cpu.FPSCR = (cpu.FPSCR & ~mask) | (val & mask);
    }

    // ── MTFSB0 (63/70): FPSCR[BT] = 0 ───────────────────────────────────
    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 70, Mnemonic = "MTFSB0", Form = InstructionForm.X)]
    internal static void OpMTFSB0(ref CpuState cpu, uint instr)
    {
        int bt = FieldExtract.RT(instr);
        cpu.FPSCR &= ~(1u << (31 - bt));
    }

    // ── MTFSB1 (63/38): FPSCR[BT] = 1 ───────────────────────────────────
    [Opcode(PrimaryOpcode = 63, ExtendedOpcode = 38, Mnemonic = "MTFSB1", Form = InstructionForm.X)]
    internal static void OpMTFSB1(ref CpuState cpu, uint instr)
    {
        int bt = FieldExtract.RT(instr);
        cpu.FPSCR |= (1u << (31 - bt));
    }
}
