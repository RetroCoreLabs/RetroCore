//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual (riscv-isa-manual, unprivileged), chapter "F" Standard Extension for
//   Single-Precision Floating-Point: "Floating-Point Control and Status Register" (rm encodings,
//   the reserved modes 5 and 6, DYN 7, the accrued flags), "Single-Precision Floating-Point
//   Computational Instructions" (FADD to FMAX, the fused forms), "Single-Precision
//   Floating-Point Conversion and Move Instructions" (FCVT, the results for out-of-range and
//   NaN inputs), "Single-Precision Floating-Point Compare Instructions" (FEQ quiet, FLT/FLE
//   signaling). Chapter "D": the same instructions on binary64, FCVT.S.D and FCVT.D.S.
//   IEEE 754-2008, minimumNumber/maximumNumber as the F chapter describes them for FMIN/FMAX.
//
// The arithmetic runs in Common.SoftFloat (Berkeley SoftFloat-3e with the RISC-V
// specialization: canonical NaN results, RISC-V's integer results for invalid conversions,
// tininess detected after rounding). No host floating point is used anywhere here: every value
// is a raw bit pattern from the f registers.
//

using RetroCore.Common.SoftFloat;
using static RetroCore.CPU.RiscV.FieldExtract;
using static RetroCore.CPU.RiscV.RegisterAccess;

namespace RetroCore.CPU.RiscV
{
    internal static partial class Instructions
    {
        // The sign bits of binary32 and binary64.
        private const uint Sign32 = 0x8000_0000u;
        private const ulong Sign64 = 0x8000_0000_0000_0000ul;

        // The rounding mode for one instruction: rm, or frm when rm is 7 (DYN). Returns false,
        // with illegal instruction raised, for the reserved encodings: rm 5 or 6, or DYN while
        // frm holds 5, 6 or 7. The F chapter makes this check part of every instruction that has
        // an rm field, including the ones whose result is always exact (FCVT.D.S, FCVT.D.W).
        private static bool TryRounding(ref CpuStateRiscV cpu, uint ir, out SoftFloatState state)
        {
            uint rm = (uint)Rm(ir);
            if (rm == 7)
            {
                rm = cpu.Csrs.Frm;
            }
            if (rm > 4)
            {
                state = default;
                TrapHandling.RaiseException(ref cpu, ExceptionCause.IllegalInstruction, ir);
                return false;
            }
            // SoftFloat's numbering of the five modes is the frm encoding (RoundingMode.cs).
            state = new SoftFloatState((RoundingMode)rm);
            return true;
        }

        // ORs the instruction's exception flags into fflags. fflags is floating-point state, so a
        // change to it makes mstatus.FS Dirty, as a write to an f register does.
        private static void Accrue(ref CpuStateRiscV cpu, in SoftFloatState state)
        {
            if (state.ExceptionFlags == ExceptionFlags.None)
            {
                return;
            }
            // ExceptionFlags uses the fflags bit order: NX 0, UF 1, OF 2, DZ 3, NV 4.
            cpu.Csrs.Fflags |= (byte)state.ExceptionFlags;
            cpu.Csrs.Mstatus |= CSRFile.MSTATUS_FS;
        }

        // ── Single precision: OP-FP 1010011, fmt 00 ──────────────────

        // FADD.S  0000000 rs2 rs1 rm rd 1010011
        [Opcode(Mask = 0xFE00007F, Match = 0x00000053, Mnemonic = "fadd.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR)]
        internal static void OpFADD_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.Add(ReadF32(ref cpu, Rs1(ir)), ReadF32(ref cpu, Rs2(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FSUB.S  0000100 rs2 rs1 rm rd 1010011
        [Opcode(Mask = 0xFE00007F, Match = 0x08000053, Mnemonic = "fsub.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR)]
        internal static void OpFSUB_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.Sub(ReadF32(ref cpu, Rs1(ir)), ReadF32(ref cpu, Rs2(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FMUL.S  0001000 rs2 rs1 rm rd 1010011
        [Opcode(Mask = 0xFE00007F, Match = 0x10000053, Mnemonic = "fmul.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR)]
        internal static void OpFMUL_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.Mul(ReadF32(ref cpu, Rs1(ir)), ReadF32(ref cpu, Rs2(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FDIV.S  0001100 rs2 rs1 rm rd 1010011
        [Opcode(Mask = 0xFE00007F, Match = 0x18000053, Mnemonic = "fdiv.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR)]
        internal static void OpFDIV_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.Div(ReadF32(ref cpu, Rs1(ir)), ReadF32(ref cpu, Rs2(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FSQRT.S  0101100 00000 rs1 rm rd 1010011
        [Opcode(Mask = 0xFFF0007F, Match = 0x58000053, Mnemonic = "fsqrt.s", Ext = IsaExtensions.F, Format = OpcodeFormat.F2)]
        internal static void OpFSQRT_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.Sqrt(ReadF32(ref cpu, Rs1(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FMIN.S  0010100 rs2 rs1 000 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0x28000053, Mnemonic = "fmin.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR)]
        internal static void OpFMIN_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            SoftFloatState fs = default;
            WriteF32(ref cpu, Rd(ir), MinMax32(ReadF32(ref cpu, Rs1(ir)), ReadF32(ref cpu, Rs2(ir)), false, ref fs));
            Accrue(ref cpu, fs);
        }

        // FMAX.S  0010100 rs2 rs1 001 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0x28001053, Mnemonic = "fmax.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR)]
        internal static void OpFMAX_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            SoftFloatState fs = default;
            WriteF32(ref cpu, Rd(ir), MinMax32(ReadF32(ref cpu, Rs1(ir)), ReadF32(ref cpu, Rs2(ir)), true, ref fs));
            Accrue(ref cpu, fs);
        }

        // ── Fused multiply-add, single precision (R4 format, fmt 00) ─
        // One rounding for the whole expression. FMSUB is rs1×rs2−rs3, FNMSUB −(rs1×rs2)+rs3,
        // FNMADD −(rs1×rs2)−rs3 (F chapter): the negations apply to the product and to rs3, both
        // exact, so the fused multiply-add of the negated inputs is that expression with its one
        // rounding. The result's NaN is canonical whatever the inputs' signs.

        // FMADD.S  rs3 00 rs2 rs1 rm rd 1000011
        [Opcode(Mask = 0x0600007F, Match = 0x00000043, Mnemonic = "fmadd.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR4)]
        internal static void OpFMADD_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.MulAdd(ReadF32(ref cpu, Rs1(ir)), ReadF32(ref cpu, Rs2(ir)), ReadF32(ref cpu, Rs3(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FMSUB.S  rs3 00 rs2 rs1 rm rd 1000111
        [Opcode(Mask = 0x0600007F, Match = 0x00000047, Mnemonic = "fmsub.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR4)]
        internal static void OpFMSUB_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.MulAdd(ReadF32(ref cpu, Rs1(ir)), ReadF32(ref cpu, Rs2(ir)), ReadF32(ref cpu, Rs3(ir)) ^ Sign32, ref fs));
            Accrue(ref cpu, fs);
        }

        // FNMSUB.S  rs3 00 rs2 rs1 rm rd 1001011
        [Opcode(Mask = 0x0600007F, Match = 0x0000004B, Mnemonic = "fnmsub.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR4)]
        internal static void OpFNMSUB_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.MulAdd(ReadF32(ref cpu, Rs1(ir)) ^ Sign32, ReadF32(ref cpu, Rs2(ir)), ReadF32(ref cpu, Rs3(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FNMADD.S  rs3 00 rs2 rs1 rm rd 1001111
        [Opcode(Mask = 0x0600007F, Match = 0x0000004F, Mnemonic = "fnmadd.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR4)]
        internal static void OpFNMADD_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.MulAdd(ReadF32(ref cpu, Rs1(ir)) ^ Sign32, ReadF32(ref cpu, Rs2(ir)), ReadF32(ref cpu, Rs3(ir)) ^ Sign32, ref fs));
            Accrue(ref cpu, fs);
        }

        // ── Compares, single precision: 1 or 0 in rd ─────────────────
        // FEQ is quiet (NV only for a signaling NaN); FLT and FLE signal (NV for any NaN).

        // FEQ.S  1010000 rs2 rs1 010 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0xA0002053, Mnemonic = "feq.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FCmp)]
        internal static void OpFEQ_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            SoftFloatState fs = default;
            bool r = F32.Eq(ReadF32(ref cpu, Rs1(ir)), ReadF32(ref cpu, Rs2(ir)), ref fs);
            WriteX(ref cpu, Rd(ir), r ? 1ul : 0ul);
            Accrue(ref cpu, fs);
        }

        // FLT.S  1010000 rs2 rs1 001 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0xA0001053, Mnemonic = "flt.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FCmp)]
        internal static void OpFLT_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            SoftFloatState fs = default;
            bool r = F32.Lt(ReadF32(ref cpu, Rs1(ir)), ReadF32(ref cpu, Rs2(ir)), ref fs);
            WriteX(ref cpu, Rd(ir), r ? 1ul : 0ul);
            Accrue(ref cpu, fs);
        }

        // FLE.S  1010000 rs2 rs1 000 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0xA0000053, Mnemonic = "fle.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FCmp)]
        internal static void OpFLE_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            SoftFloatState fs = default;
            bool r = F32.Le(ReadF32(ref cpu, Rs1(ir)), ReadF32(ref cpu, Rs2(ir)), ref fs);
            WriteX(ref cpu, Rd(ir), r ? 1ul : 0ul);
            Accrue(ref cpu, fs);
        }

        // ── Conversions, single precision ────────────────────────────
        // To an integer: rounded by rm, NX when inexact, NV and the RISC-V limit value when out of
        // range or NaN. The 32-bit results, WU included, are sign-extended into rd (F chapter).

        // FCVT.W.S  1100000 00000 rs1 rm rd 1010011
        [Opcode(Mask = 0xFFF0007F, Match = 0xC0000053, Mnemonic = "fcvt.w.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FToX)]
        internal static void OpFCVT_W_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            int r = F32.ToI32(ReadF32(ref cpu, Rs1(ir)), fs.RoundingMode, true, ref fs);
            WriteX(ref cpu, Rd(ir), (ulong)(long)r);
            Accrue(ref cpu, fs);
        }

        // FCVT.WU.S  1100000 00001 rs1 rm rd 1010011
        [Opcode(Mask = 0xFFF0007F, Match = 0xC0100053, Mnemonic = "fcvt.wu.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FToX)]
        internal static void OpFCVT_WU_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            uint r = F32.ToUI32(ReadF32(ref cpu, Rs1(ir)), fs.RoundingMode, true, ref fs);
            WriteX(ref cpu, Rd(ir), (ulong)(long)(int)r);
            Accrue(ref cpu, fs);
        }

        // FCVT.L.S  1100000 00010 rs1 rm rd 1010011 (RV64)
        [Opcode(Mask = 0xFFF0007F, Match = 0xC0200053, Mnemonic = "fcvt.l.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FToX, Xlen = Xlen.Rv64)]
        internal static void OpFCVT_L_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            long r = F32.ToI64(ReadF32(ref cpu, Rs1(ir)), fs.RoundingMode, true, ref fs);
            WriteX(ref cpu, Rd(ir), (ulong)r);
            Accrue(ref cpu, fs);
        }

        // FCVT.LU.S  1100000 00011 rs1 rm rd 1010011 (RV64)
        [Opcode(Mask = 0xFFF0007F, Match = 0xC0300053, Mnemonic = "fcvt.lu.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FToX, Xlen = Xlen.Rv64)]
        internal static void OpFCVT_LU_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            ulong r = F32.ToUI64(ReadF32(ref cpu, Rs1(ir)), fs.RoundingMode, true, ref fs);
            WriteX(ref cpu, Rd(ir), r);
            Accrue(ref cpu, fs);
        }

        // FCVT.S.W  1101000 00000 rs1 rm rd 1010011
        [Opcode(Mask = 0xFFF0007F, Match = 0xD0000053, Mnemonic = "fcvt.s.w", Ext = IsaExtensions.F, Format = OpcodeFormat.XToF)]
        internal static void OpFCVT_S_W(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.FromI32((int)ReadX(ref cpu, Rs1(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FCVT.S.WU  1101000 00001 rs1 rm rd 1010011
        [Opcode(Mask = 0xFFF0007F, Match = 0xD0100053, Mnemonic = "fcvt.s.wu", Ext = IsaExtensions.F, Format = OpcodeFormat.XToF)]
        internal static void OpFCVT_S_WU(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.FromUI32((uint)ReadX(ref cpu, Rs1(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FCVT.S.L  1101000 00010 rs1 rm rd 1010011 (RV64)
        [Opcode(Mask = 0xFFF0007F, Match = 0xD0200053, Mnemonic = "fcvt.s.l", Ext = IsaExtensions.F, Format = OpcodeFormat.XToF, Xlen = Xlen.Rv64)]
        internal static void OpFCVT_S_L(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.FromI64((long)ReadX(ref cpu, Rs1(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FCVT.S.LU  1101000 00011 rs1 rm rd 1010011 (RV64)
        [Opcode(Mask = 0xFFF0007F, Match = 0xD0300053, Mnemonic = "fcvt.s.lu", Ext = IsaExtensions.F, Format = OpcodeFormat.XToF, Xlen = Xlen.Rv64)]
        internal static void OpFCVT_S_LU(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F32.FromUI64(ReadX(ref cpu, Rs1(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // ── Double precision: OP-FP 1010011, fmt 01 ──────────────────

        // FADD.D  0000001 rs2 rs1 rm rd 1010011
        [Opcode(Mask = 0xFE00007F, Match = 0x02000053, Mnemonic = "fadd.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR)]
        internal static void OpFADD_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF(ref cpu, Rd(ir), F64.Add(ReadF(ref cpu, Rs1(ir)), ReadF(ref cpu, Rs2(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FSUB.D  0000101 rs2 rs1 rm rd 1010011
        [Opcode(Mask = 0xFE00007F, Match = 0x0A000053, Mnemonic = "fsub.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR)]
        internal static void OpFSUB_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF(ref cpu, Rd(ir), F64.Sub(ReadF(ref cpu, Rs1(ir)), ReadF(ref cpu, Rs2(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FMUL.D  0001001 rs2 rs1 rm rd 1010011
        [Opcode(Mask = 0xFE00007F, Match = 0x12000053, Mnemonic = "fmul.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR)]
        internal static void OpFMUL_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF(ref cpu, Rd(ir), F64.Mul(ReadF(ref cpu, Rs1(ir)), ReadF(ref cpu, Rs2(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FDIV.D  0001101 rs2 rs1 rm rd 1010011
        [Opcode(Mask = 0xFE00007F, Match = 0x1A000053, Mnemonic = "fdiv.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR)]
        internal static void OpFDIV_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF(ref cpu, Rd(ir), F64.Div(ReadF(ref cpu, Rs1(ir)), ReadF(ref cpu, Rs2(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FSQRT.D  0101101 00000 rs1 rm rd 1010011
        [Opcode(Mask = 0xFFF0007F, Match = 0x5A000053, Mnemonic = "fsqrt.d", Ext = IsaExtensions.D, Format = OpcodeFormat.F2)]
        internal static void OpFSQRT_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF(ref cpu, Rd(ir), F64.Sqrt(ReadF(ref cpu, Rs1(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FMIN.D  0010101 rs2 rs1 000 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0x2A000053, Mnemonic = "fmin.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR)]
        internal static void OpFMIN_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            SoftFloatState fs = default;
            WriteF(ref cpu, Rd(ir), MinMax64(ReadF(ref cpu, Rs1(ir)), ReadF(ref cpu, Rs2(ir)), false, ref fs));
            Accrue(ref cpu, fs);
        }

        // FMAX.D  0010101 rs2 rs1 001 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0x2A001053, Mnemonic = "fmax.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR)]
        internal static void OpFMAX_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            SoftFloatState fs = default;
            WriteF(ref cpu, Rd(ir), MinMax64(ReadF(ref cpu, Rs1(ir)), ReadF(ref cpu, Rs2(ir)), true, ref fs));
            Accrue(ref cpu, fs);
        }

        // ── Fused multiply-add, double precision (R4 format, fmt 01) ─
        // The same four forms as single precision, above.

        // FMADD.D  rs3 01 rs2 rs1 rm rd 1000011
        [Opcode(Mask = 0x0600007F, Match = 0x02000043, Mnemonic = "fmadd.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR4)]
        internal static void OpFMADD_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF(ref cpu, Rd(ir), F64.MulAdd(ReadF(ref cpu, Rs1(ir)), ReadF(ref cpu, Rs2(ir)), ReadF(ref cpu, Rs3(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FMSUB.D  rs3 01 rs2 rs1 rm rd 1000111
        [Opcode(Mask = 0x0600007F, Match = 0x02000047, Mnemonic = "fmsub.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR4)]
        internal static void OpFMSUB_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF(ref cpu, Rd(ir), F64.MulAdd(ReadF(ref cpu, Rs1(ir)), ReadF(ref cpu, Rs2(ir)), ReadF(ref cpu, Rs3(ir)) ^ Sign64, ref fs));
            Accrue(ref cpu, fs);
        }

        // FNMSUB.D  rs3 01 rs2 rs1 rm rd 1001011
        [Opcode(Mask = 0x0600007F, Match = 0x0200004B, Mnemonic = "fnmsub.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR4)]
        internal static void OpFNMSUB_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF(ref cpu, Rd(ir), F64.MulAdd(ReadF(ref cpu, Rs1(ir)) ^ Sign64, ReadF(ref cpu, Rs2(ir)), ReadF(ref cpu, Rs3(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FNMADD.D  rs3 01 rs2 rs1 rm rd 1001111
        [Opcode(Mask = 0x0600007F, Match = 0x0200004F, Mnemonic = "fnmadd.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR4)]
        internal static void OpFNMADD_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF(ref cpu, Rd(ir), F64.MulAdd(ReadF(ref cpu, Rs1(ir)) ^ Sign64, ReadF(ref cpu, Rs2(ir)), ReadF(ref cpu, Rs3(ir)) ^ Sign64, ref fs));
            Accrue(ref cpu, fs);
        }

        // ── Compares, double precision ───────────────────────────────

        // FEQ.D  1010001 rs2 rs1 010 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0xA2002053, Mnemonic = "feq.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FCmp)]
        internal static void OpFEQ_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            SoftFloatState fs = default;
            bool r = F64.Eq(ReadF(ref cpu, Rs1(ir)), ReadF(ref cpu, Rs2(ir)), ref fs);
            WriteX(ref cpu, Rd(ir), r ? 1ul : 0ul);
            Accrue(ref cpu, fs);
        }

        // FLT.D  1010001 rs2 rs1 001 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0xA2001053, Mnemonic = "flt.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FCmp)]
        internal static void OpFLT_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            SoftFloatState fs = default;
            bool r = F64.Lt(ReadF(ref cpu, Rs1(ir)), ReadF(ref cpu, Rs2(ir)), ref fs);
            WriteX(ref cpu, Rd(ir), r ? 1ul : 0ul);
            Accrue(ref cpu, fs);
        }

        // FLE.D  1010001 rs2 rs1 000 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0xA2000053, Mnemonic = "fle.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FCmp)]
        internal static void OpFLE_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            SoftFloatState fs = default;
            bool r = F64.Le(ReadF(ref cpu, Rs1(ir)), ReadF(ref cpu, Rs2(ir)), ref fs);
            WriteX(ref cpu, Rd(ir), r ? 1ul : 0ul);
            Accrue(ref cpu, fs);
        }

        // ── Conversions, double precision ────────────────────────────

        // FCVT.S.D  0100000 00001 rs1 rm rd 1010011: rounded to single precision.
        [Opcode(Mask = 0xFFF0007F, Match = 0x40100053, Mnemonic = "fcvt.s.d", Ext = IsaExtensions.D, Format = OpcodeFormat.F2)]
        internal static void OpFCVT_S_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF32(ref cpu, Rd(ir), F64.ToF32(ReadF(ref cpu, Rs1(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FCVT.D.S  0100001 00000 rs1 rm rd 1010011: always exact; NV for a signaling NaN.
        [Opcode(Mask = 0xFFF0007F, Match = 0x42000053, Mnemonic = "fcvt.d.s", Ext = IsaExtensions.D, Format = OpcodeFormat.F2)]
        internal static void OpFCVT_D_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF(ref cpu, Rd(ir), F32.ToF64(ReadF32(ref cpu, Rs1(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FCVT.W.D  1100001 00000 rs1 rm rd 1010011
        [Opcode(Mask = 0xFFF0007F, Match = 0xC2000053, Mnemonic = "fcvt.w.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FToX)]
        internal static void OpFCVT_W_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            int r = F64.ToI32(ReadF(ref cpu, Rs1(ir)), fs.RoundingMode, true, ref fs);
            WriteX(ref cpu, Rd(ir), (ulong)(long)r);
            Accrue(ref cpu, fs);
        }

        // FCVT.WU.D  1100001 00001 rs1 rm rd 1010011
        [Opcode(Mask = 0xFFF0007F, Match = 0xC2100053, Mnemonic = "fcvt.wu.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FToX)]
        internal static void OpFCVT_WU_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            uint r = F64.ToUI32(ReadF(ref cpu, Rs1(ir)), fs.RoundingMode, true, ref fs);
            WriteX(ref cpu, Rd(ir), (ulong)(long)(int)r);
            Accrue(ref cpu, fs);
        }

        // FCVT.L.D  1100001 00010 rs1 rm rd 1010011 (RV64)
        [Opcode(Mask = 0xFFF0007F, Match = 0xC2200053, Mnemonic = "fcvt.l.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FToX, Xlen = Xlen.Rv64)]
        internal static void OpFCVT_L_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            long r = F64.ToI64(ReadF(ref cpu, Rs1(ir)), fs.RoundingMode, true, ref fs);
            WriteX(ref cpu, Rd(ir), (ulong)r);
            Accrue(ref cpu, fs);
        }

        // FCVT.LU.D  1100001 00011 rs1 rm rd 1010011 (RV64)
        [Opcode(Mask = 0xFFF0007F, Match = 0xC2300053, Mnemonic = "fcvt.lu.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FToX, Xlen = Xlen.Rv64)]
        internal static void OpFCVT_LU_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            ulong r = F64.ToUI64(ReadF(ref cpu, Rs1(ir)), fs.RoundingMode, true, ref fs);
            WriteX(ref cpu, Rd(ir), r);
            Accrue(ref cpu, fs);
        }

        // FCVT.D.W  1101001 00000 rs1 rm rd 1010011: always exact.
        [Opcode(Mask = 0xFFF0007F, Match = 0xD2000053, Mnemonic = "fcvt.d.w", Ext = IsaExtensions.D, Format = OpcodeFormat.XToF)]
        internal static void OpFCVT_D_W(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out _)) return;
            WriteF(ref cpu, Rd(ir), F64.FromI32((int)ReadX(ref cpu, Rs1(ir))));
        }

        // FCVT.D.WU  1101001 00001 rs1 rm rd 1010011: always exact.
        [Opcode(Mask = 0xFFF0007F, Match = 0xD2100053, Mnemonic = "fcvt.d.wu", Ext = IsaExtensions.D, Format = OpcodeFormat.XToF)]
        internal static void OpFCVT_D_WU(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out _)) return;
            WriteF(ref cpu, Rd(ir), F64.FromUI32((uint)ReadX(ref cpu, Rs1(ir))));
        }

        // FCVT.D.L  1101001 00010 rs1 rm rd 1010011 (RV64)
        [Opcode(Mask = 0xFFF0007F, Match = 0xD2200053, Mnemonic = "fcvt.d.l", Ext = IsaExtensions.D, Format = OpcodeFormat.XToF, Xlen = Xlen.Rv64)]
        internal static void OpFCVT_D_L(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF(ref cpu, Rd(ir), F64.FromI64((long)ReadX(ref cpu, Rs1(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // FCVT.D.LU  1101001 00011 rs1 rm rd 1010011 (RV64)
        [Opcode(Mask = 0xFFF0007F, Match = 0xD2300053, Mnemonic = "fcvt.d.lu", Ext = IsaExtensions.D, Format = OpcodeFormat.XToF, Xlen = Xlen.Rv64)]
        internal static void OpFCVT_D_LU(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            if (!TryRounding(ref cpu, ir, out SoftFloatState fs)) return;
            WriteF(ref cpu, Rd(ir), F64.FromUI64(ReadX(ref cpu, Rs1(ir)), ref fs));
            Accrue(ref cpu, fs);
        }

        // ── FMIN / FMAX ──────────────────────────────────────────────
        // The F chapter (version 2.2 of the F extension on): the smaller or larger operand, with
        // -0.0 below +0.0. One NaN operand gives the other operand; two give the canonical NaN.
        // A signaling NaN operand raises NV; a quiet one raises nothing.

        private static uint MinMax32(uint a, uint b, bool max, ref SoftFloatState fs)
        {
            bool aNaN = (a & 0x7FFF_FFFFu) > 0x7F80_0000u;
            bool bNaN = (b & 0x7FFF_FFFFu) > 0x7F80_0000u;
            if (F32.IsSignalingNaN(a) || F32.IsSignalingNaN(b))
            {
                fs.ExceptionFlags |= ExceptionFlags.Invalid;
            }
            if (aNaN && bNaN) return CanonicalNaN32;
            if (aNaN) return b;
            if (bNaN) return a;
            // Two zeros compare equal, so the sign decides: min takes -0 if either is, max +0.
            if (((a | b) & 0x7FFF_FFFFu) == 0)
            {
                return max ? a & b : a | b;
            }
            bool aLess = F32.LtQuiet(a, b, ref fs);
            return aLess != max ? a : b;
        }

        private static ulong MinMax64(ulong a, ulong b, bool max, ref SoftFloatState fs)
        {
            bool aNaN = (a & 0x7FFF_FFFF_FFFF_FFFFul) > 0x7FF0_0000_0000_0000ul;
            bool bNaN = (b & 0x7FFF_FFFF_FFFF_FFFFul) > 0x7FF0_0000_0000_0000ul;
            if (F64.IsSignalingNaN(a) || F64.IsSignalingNaN(b))
            {
                fs.ExceptionFlags |= ExceptionFlags.Invalid;
            }
            if (aNaN && bNaN) return CanonicalNaN64;
            if (aNaN) return b;
            if (bNaN) return a;
            if (((a | b) & 0x7FFF_FFFF_FFFF_FFFFul) == 0)
            {
                return max ? a & b : a | b;
            }
            bool aLess = F64.LtQuiet(a, b, ref fs);
            return aLess != max ? a : b;
        }
    }
}
