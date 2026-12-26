//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.SPARC;

internal static partial class Instructions
{
    // ── FPop1 (op=10, op3=110100): FP Operate group 1 ───────────────

    [Opcode(Op = 2, Op3 = 0x34, Mnemonic = "FPop1")]
    internal static void OpFPop1(ref CpuState cpu, uint instr)
    {
        // Check FPU enabled
        if (cpu.Version < 9 && (cpu.PSR & CpuState.PSR_EF) == 0)
        {
            ExceptionHandling.FPDisabled(ref cpu);
            return;
        }

        // A microSPARC FPU does the whole FPop itself: IEEE exceptions, rounding direction,
        // its own NaN results and the deferred trap (MicroSparcFpu).
        if (cpu.FpuModel != (int)SparcFpuModel.HostFloat)
        {
            MicroSparcFpu.FPop1(ref cpu, instr);
            return;
        }

        int opf = FieldExtract.OPF(instr);
        int rs1 = FieldExtract.RS1(instr);
        int rs2 = FieldExtract.RS2(instr);
        int rd = FieldExtract.RD(instr);

        switch (opf)
        {
            case 0x01: // FMOVs
                RegisterAccess.WriteFReg(ref cpu, rd, RegisterAccess.ReadFReg(ref cpu, rs2));
                break;

            case 0x05: // FNEGs
            {
                uint bits = RegisterAccess.ReadFReg(ref cpu, rs2);
                RegisterAccess.WriteFReg(ref cpu, rd, bits ^ 0x80000000u); // Toggle sign bit
                break;
            }

            case 0x09: // FABSs
            {
                uint bits = RegisterAccess.ReadFReg(ref cpu, rs2);
                RegisterAccess.WriteFReg(ref cpu, rd, bits & 0x7FFFFFFFu); // Clear sign bit
                break;
            }

            case 0x29: // FSQRTs
            {
                float val = ReadFRegSingle(ref cpu, rs2);
                WriteFRegSingle(ref cpu, rd, (float)System.Math.Sqrt(val));
                break;
            }

            case 0x2A: // FSQRTd
            {
                double val = ReadFRegDouble(ref cpu, rs2);
                WriteFRegDouble(ref cpu, rd, System.Math.Sqrt(val));
                break;
            }

            case 0x41: // FADDs
            {
                float a = ReadFRegSingle(ref cpu, rs1);
                float b = ReadFRegSingle(ref cpu, rs2);
                WriteFRegSingle(ref cpu, rd, a + b);
                break;
            }

            case 0x42: // FADDd
            {
                double a = ReadFRegDouble(ref cpu, rs1);
                double b = ReadFRegDouble(ref cpu, rs2);
                WriteFRegDouble(ref cpu, rd, a + b);
                break;
            }

            case 0x45: // FSUBs
            {
                float a = ReadFRegSingle(ref cpu, rs1);
                float b = ReadFRegSingle(ref cpu, rs2);
                WriteFRegSingle(ref cpu, rd, a - b);
                break;
            }

            case 0x46: // FSUBd
            {
                double a = ReadFRegDouble(ref cpu, rs1);
                double b = ReadFRegDouble(ref cpu, rs2);
                WriteFRegDouble(ref cpu, rd, a - b);
                break;
            }

            case 0x49: // FMULs
            {
                float a = ReadFRegSingle(ref cpu, rs1);
                float b = ReadFRegSingle(ref cpu, rs2);
                WriteFRegSingle(ref cpu, rd, a * b);
                break;
            }

            case 0x4A: // FMULd
            {
                double a = ReadFRegDouble(ref cpu, rs1);
                double b = ReadFRegDouble(ref cpu, rs2);
                WriteFRegDouble(ref cpu, rd, a * b);
                break;
            }

            case 0x4D: // FDIVs
            {
                float a = ReadFRegSingle(ref cpu, rs1);
                float b = ReadFRegSingle(ref cpu, rs2);
                WriteFRegSingle(ref cpu, rd, a / b);
                break;
            }

            case 0x4E: // FDIVd
            {
                double a = ReadFRegDouble(ref cpu, rs1);
                double b = ReadFRegDouble(ref cpu, rs2);
                WriteFRegDouble(ref cpu, rd, a / b);
                break;
            }

            case 0x69: // FsMULd: single * single -> double
            {
                float a = ReadFRegSingle(ref cpu, rs1);
                float b = ReadFRegSingle(ref cpu, rs2);
                WriteFRegDouble(ref cpu, rd, (double)a * (double)b);
                break;
            }

            case 0xC4: // FiTOs: int -> single
            {
                int ival = (int)RegisterAccess.ReadFReg(ref cpu, rs2);
                WriteFRegSingle(ref cpu, rd, (float)ival);
                break;
            }

            case 0xC8: // FiTOd: int -> double
            {
                int ival = (int)RegisterAccess.ReadFReg(ref cpu, rs2);
                WriteFRegDouble(ref cpu, rd, (double)ival);
                break;
            }

            case 0xD1: // FsTOi: single -> int
            {
                float fval = ReadFRegSingle(ref cpu, rs2);
                RegisterAccess.WriteFReg(ref cpu, rd, (uint)(int)fval);
                break;
            }

            case 0xD2: // FdTOi: double -> int
            {
                double dval = ReadFRegDouble(ref cpu, rs2);
                RegisterAccess.WriteFReg(ref cpu, rd, (uint)(int)dval);
                break;
            }

            case 0xC6: // FdTOs: double -> single
            {
                double dval = ReadFRegDouble(ref cpu, rs2);
                WriteFRegSingle(ref cpu, rd, (float)dval);
                break;
            }

            case 0xC9: // FsTOd: single -> double
            {
                float fval = ReadFRegSingle(ref cpu, rs2);
                WriteFRegDouble(ref cpu, rd, (double)fval);
                break;
            }

            default:
                ExceptionHandling.IllegalInstruction(ref cpu);
                break;
        }
    }

    // ── FPop2 (op=10, op3=110101): FP Operate group 2 (compare) ────

    [Opcode(Op = 2, Op3 = 0x35, Mnemonic = "FPop2")]
    internal static void OpFPop2(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9 && (cpu.PSR & CpuState.PSR_EF) == 0)
        {
            ExceptionHandling.FPDisabled(ref cpu);
            return;
        }

        if (cpu.FpuModel != (int)SparcFpuModel.HostFloat)
        {
            MicroSparcFpu.FPop2(ref cpu, instr);
            return;
        }

        int opf = FieldExtract.OPF(instr);
        int rs1 = FieldExtract.RS1(instr);
        int rs2 = FieldExtract.RS2(instr);

        switch (opf)
        {
            case 0x51: // FCMPs
            {
                float a = ReadFRegSingle(ref cpu, rs1);
                float b = ReadFRegSingle(ref cpu, rs2);
                SetFCC(ref cpu, a, b);
                break;
            }

            case 0x52: // FCMPd
            {
                double a = ReadFRegDouble(ref cpu, rs1);
                double b = ReadFRegDouble(ref cpu, rs2);
                SetFCCDouble(ref cpu, a, b);
                break;
            }

            case 0x55: // FCMPEs (exception if unordered)
            {
                float a = ReadFRegSingle(ref cpu, rs1);
                float b = ReadFRegSingle(ref cpu, rs2);
                if (float.IsNaN(a) || float.IsNaN(b))
                {
                    // Set FCC to unordered and raise FP exception
                    cpu.FSR = (cpu.FSR & ~0x00000C00u) | 0x00000C00u; // FCC = UN
                    ExceptionHandling.Trap32(ref cpu, ExceptionHandling.TT_FP_EXCEPTION);
                    return;
                }
                SetFCC(ref cpu, a, b);
                break;
            }

            case 0x56: // FCMPEd
            {
                double a = ReadFRegDouble(ref cpu, rs1);
                double b = ReadFRegDouble(ref cpu, rs2);
                if (double.IsNaN(a) || double.IsNaN(b))
                {
                    cpu.FSR = (cpu.FSR & ~0x00000C00u) | 0x00000C00u;
                    ExceptionHandling.Trap32(ref cpu, ExceptionHandling.TT_FP_EXCEPTION);
                    return;
                }
                SetFCCDouble(ref cpu, a, b);
                break;
            }

            default:
                // v9 FMOVcc/FMOVr are encoded in FPop2 with specific opf ranges
                if (cpu.Version >= 9)
                {
                    if (HandleFMOVcc(ref cpu, instr, opf, rs1, rs2))
                        break;
                }
                ExceptionHandling.IllegalInstruction(ref cpu);
                break;
        }
    }

    /// <summary>
    /// Handle v9 FMOVcc (FP conditional move) and FMOVr (FP register-conditional move).
    /// FMOVcc single: opf = 0b00 cc cond 01 (bits 8-5 = cc+cond, bits 1-0 = 01)
    /// FMOVcc double: opf = 0b00 cc cond 10
    /// FMOVr single:  opf = 0b0 rcond 001 01
    /// FMOVr double:  opf = 0b0 rcond 001 10
    /// Returns true if handled.
    /// </summary>
    private static bool HandleFMOVcc(ref CpuState cpu, uint instr, int opf, int rs1, int rs2)
    {
        int rd = FieldExtract.RD(instr);
        int opc = opf & 0x3; // 01=single, 10=double

        // FMOVcc: opf bits 8-2 encode cc(2)+cond(4)+0, bits 1-0 encode size
        // FMOVs on icc: opf = 0_01_cccc_01 => 0x040..0x07F range
        // FMOVs on xcc: opf = 0_10_cccc_01 => 0x080..0x0BF range
        // FMOVs on fcc: opf = 0_00_cccc_01 => 0x000..0x03F range

        // Check if this looks like FMOVcc (opf bit 0 is size flag)
        if (opc == 1 || opc == 2)
        {
            int condCC = (opf >> 2) & 0x3F; // cc(2) + cond(4)
            int cond = condCC & 0xF;
            int ccField = (condCC >> 4) & 0x3;

            // Determine cc type from bit pattern
            // opf bits 8-7: 00=fcc0, 01=icc, 10=xcc, 11=fcc1-3
            int ccType = (opf >> 6) & 0x3;

            bool taken;
            if (ccType == 0)
            {
                // fcc0
                taken = ConditionCodes.EvaluateFCC(ref cpu, cond);
            }
            else if (ccType == 1)
            {
                // icc
                taken = ConditionCodes.EvaluateICC(ref cpu, cond);
            }
            else if (ccType == 2)
            {
                // xcc
                taken = ConditionCodes.EvaluateXCC(ref cpu, cond);
            }
            else
            {
                return false; // Not a recognized FMOVcc
            }

            if (taken)
            {
                if (opc == 1) // single
                    RegisterAccess.WriteFReg(ref cpu, rd, RegisterAccess.ReadFReg(ref cpu, rs2));
                else // double
                    RegisterAccess.WriteFRegDouble(ref cpu, rd & 0x1E,
                        RegisterAccess.ReadFRegDouble(ref cpu, rs2 & 0x1E));
            }
            return true;
        }

        return false;
    }

    // ── FP Load/Store ───────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x20, Mnemonic = "LDF", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDF(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9 && (cpu.PSR & CpuState.PSR_EF) == 0)
        {
            ExceptionHandling.FPDisabled(ref cpu);
            return;
        }

        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x3) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        // A pending microSPARC FP trap comes after the alignment check and before the memory
        // access: mem_address_not_aligned (priority 10) outranks fp_exception (11), which
        // outranks data_access_exception (13) (V8 Table 7-1). The LX PROM's "FPU SP Trap
        // Priority" self-tests check both sides.
        if (cpu.FpuModel != (int)SparcFpuModel.HostFloat && !MicroSparcFpu.BeginOperateOrLoad(ref cpu))
        {
            return;
        }
        uint value = MemoryAccess.ReadWord(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return; // precise trap — see the note in LoadStore.cs
        RegisterAccess.WriteFReg(ref cpu, FieldExtract.RD(instr), value);
    }

    [Opcode(Op = 3, Op3 = 0x23, Mnemonic = "LDDF", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDDF(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9 && (cpu.PSR & CpuState.PSR_EF) == 0)
        {
            ExceptionHandling.FPDisabled(ref cpu);
            return;
        }

        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x7) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        // A pending microSPARC FP trap comes after the alignment check and before the memory
        // access: mem_address_not_aligned (priority 10) outranks fp_exception (11), which
        // outranks data_access_exception (13) (V8 Table 7-1). The LX PROM's "FPU SP Trap
        // Priority" self-tests check both sides.
        if (cpu.FpuModel != (int)SparcFpuModel.HostFloat && !MicroSparcFpu.BeginOperateOrLoad(ref cpu))
        {
            return;
        }
        int rd = FieldExtract.RD(instr) & 0x1E; // Must be even
        uint hi = MemoryAccess.ReadWord(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return;
        uint lo = MemoryAccess.ReadWord(ref cpu, ea + 4);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteFReg(ref cpu, rd, hi);
        RegisterAccess.WriteFReg(ref cpu, rd + 1, lo);
    }

    [Opcode(Op = 3, Op3 = 0x21, Mnemonic = "LDFSR", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDFSR(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9 && (cpu.PSR & CpuState.PSR_EF) == 0)
        {
            ExceptionHandling.FPDisabled(ref cpu);
            return;
        }

        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x3) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        // A pending microSPARC FP trap comes after the alignment check and before the memory
        // access: mem_address_not_aligned (priority 10) outranks fp_exception (11), which
        // outranks data_access_exception (13) (V8 Table 7-1). The LX PROM's "FPU SP Trap
        // Priority" self-tests check both sides.
        if (cpu.FpuModel != (int)SparcFpuModel.HostFloat && !MicroSparcFpu.BeginOperateOrLoad(ref cpu))
        {
            return;
        }
        uint fsr = MemoryAccess.ReadWord(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return;
        if (cpu.FpuModel != (int)SparcFpuModel.HostFloat)
        {
            // Only RD, TEM, fcc, aexc and cexc are writable (microSPARC Reference Guide
            // Table 3.0); ver, ftt, qne and the reserved bits keep their value.
            cpu.FSR = (cpu.FSR & ~MicroSparcFpu.LdfsrMask) | (fsr & MicroSparcFpu.LdfsrMask);
            return;
        }
        cpu.FSR = fsr;
    }

    [Opcode(Op = 3, Op3 = 0x24, Mnemonic = "STF", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTF(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9 && (cpu.PSR & CpuState.PSR_EF) == 0)
        {
            ExceptionHandling.FPDisabled(ref cpu);
            return;
        }

        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x3) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        // A pending microSPARC FP trap comes after the alignment check and before the memory
        // access: mem_address_not_aligned (priority 10) outranks fp_exception (11), which
        // outranks data_access_exception (13) (V8 Table 7-1). The LX PROM's "FPU SP Trap
        // Priority" self-tests check both sides.
        if (cpu.FpuModel != (int)SparcFpuModel.HostFloat && !MicroSparcFpu.BeginStoreOrBranch(ref cpu))
        {
            return;
        }
        MemoryAccess.WriteWord(ref cpu, ea, RegisterAccess.ReadFReg(ref cpu, FieldExtract.RD(instr)));
    }

    [Opcode(Op = 3, Op3 = 0x27, Mnemonic = "STDF", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTDF(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9 && (cpu.PSR & CpuState.PSR_EF) == 0)
        {
            ExceptionHandling.FPDisabled(ref cpu);
            return;
        }

        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x7) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        // A pending microSPARC FP trap comes after the alignment check and before the memory
        // access: mem_address_not_aligned (priority 10) outranks fp_exception (11), which
        // outranks data_access_exception (13) (V8 Table 7-1). The LX PROM's "FPU SP Trap
        // Priority" self-tests check both sides.
        if (cpu.FpuModel != (int)SparcFpuModel.HostFloat && !MicroSparcFpu.BeginStoreOrBranch(ref cpu))
        {
            return;
        }
        int rd = FieldExtract.RD(instr) & 0x1E;
        uint hi = RegisterAccess.ReadFReg(ref cpu, rd);
        uint lo = RegisterAccess.ReadFReg(ref cpu, rd + 1);
        MemoryAccess.WriteWord(ref cpu, ea, hi);
        if (cpu.AccessTrapTaken != 0) return;
        MemoryAccess.WriteWord(ref cpu, ea + 4, lo);
    }

    [Opcode(Op = 3, Op3 = 0x25, Mnemonic = "STFSR", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTFSR(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9 && (cpu.PSR & CpuState.PSR_EF) == 0)
        {
            ExceptionHandling.FPDisabled(ref cpu);
            return;
        }

        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x3) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        // A pending microSPARC FP trap comes after the alignment check and before the memory
        // access: mem_address_not_aligned (priority 10) outranks fp_exception (11), which
        // outranks data_access_exception (13) (V8 Table 7-1). The LX PROM's "FPU SP Trap
        // Priority" self-tests check both sides.
        if (cpu.FpuModel != (int)SparcFpuModel.HostFloat && !MicroSparcFpu.BeginStoreOrBranch(ref cpu))
        {
            return;
        }
        MemoryAccess.WriteWord(ref cpu, ea, cpu.FSR);
    }

    // ── FP helpers ──────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ReadFRegSingle(ref CpuState cpu, int reg)
    {
        uint bits = RegisterAccess.ReadFReg(ref cpu, reg);
        return Unsafe.As<uint, float>(ref bits);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteFRegSingle(ref CpuState cpu, int reg, float value)
    {
        RegisterAccess.WriteFReg(ref cpu, reg, Unsafe.As<float, uint>(ref value));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double ReadFRegDouble(ref CpuState cpu, int reg)
    {
        // Double is stored in two consecutive single-precision registers (big-endian)
        ulong bits = RegisterAccess.ReadFRegDouble(ref cpu, reg & 0x1E);
        return Unsafe.As<ulong, double>(ref bits);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteFRegDouble(ref CpuState cpu, int reg, double value)
    {
        ulong bits = Unsafe.As<double, ulong>(ref value);
        RegisterAccess.WriteFRegDouble(ref cpu, reg & 0x1E, bits);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SetFCC(ref CpuState cpu, float a, float b)
    {
        uint fcc;
        if (float.IsNaN(a) || float.IsNaN(b))
            fcc = 3; // Unordered
        else if (a == b)
            fcc = 0; // Equal
        else if (a < b)
            fcc = 1; // Less
        else
            fcc = 2; // Greater

        cpu.FSR = (cpu.FSR & ~0x00000C00u) | (fcc << 10);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SetFCCDouble(ref CpuState cpu, double a, double b)
    {
        uint fcc;
        if (double.IsNaN(a) || double.IsNaN(b))
            fcc = 3;
        else if (a == b)
            fcc = 0;
        else if (a < b)
            fcc = 1;
        else
            fcc = 2;

        cpu.FSR = (cpu.FSR & ~0x00000C00u) | (fcc << 10);
    }
}
