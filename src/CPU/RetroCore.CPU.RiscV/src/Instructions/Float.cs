//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual (riscv-isa-manual, unprivileged), chapter "F" Standard Extension for
//   Single-Precision Floating-Point and chapter "D" Standard Extension for Double-Precision
//   Floating-Point: loads and stores, sign injection, moves, classify, NaN boxing.
//   Vol II "Extension Context Status in mstatus Register": FS Off makes every F/D instruction illegal.
//
// This file holds the F and D instructions that move or inspect bits without arithmetic. The
// ones that round go through Common.SoftFloat (FloatArith.cs).
//

using static RetroCore.CPU.RiscV.FieldExtract;
using static RetroCore.CPU.RiscV.RegisterAccess;

namespace RetroCore.CPU.RiscV
{
    internal static partial class Instructions
    {
        // True (and illegal instruction raised) when mstatus.FS is Off. Every F and D
        // instruction checks this first; the CSR instructions on fflags, frm and fcsr check it in
        // CSRFile.TryAccess.
        private static bool FpOff(ref CpuStateRiscV cpu, uint ir)
        {
            if ((cpu.Csrs.Mstatus & CSRFile.MSTATUS_FS) != 0)
            {
                return false;
            }
            TrapHandling.RaiseException(ref cpu, ExceptionCause.IllegalInstruction, ir);
            return true;
        }

        // ── Loads and stores (LOAD-FP 0000111, STORE-FP 0100111) ──────
        // The bits move unchanged: a NaN keeps its payload. A faulting load leaves fd unchanged.

        // FLW  imm[11:0] rs1 010 rd 0000111. The value is NaN-boxed in the 64-bit register.
        [Opcode(Mask = 0x0000707F, Match = 0x00002007, Mnemonic = "flw", Ext = IsaExtensions.F, Format = OpcodeFormat.FLoad)]
        internal static void OpFLW<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (FpOff(ref cpu, ir)) return;
            uint value = MemoryAccess.ReadWord(ref cpu, X.Zext(ReadX(ref cpu, Rs1(ir)) + (ulong)(long)ImmI(ir)));
            if (cpu.TrapPending != 0) return;
            WriteF32(ref cpu, Rd(ir), value);
        }

        // FLD  imm[11:0] rs1 011 rd 0000111
        [Opcode(Mask = 0x0000707F, Match = 0x00003007, Mnemonic = "fld", Ext = IsaExtensions.D, Format = OpcodeFormat.FLoad)]
        internal static void OpFLD<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (FpOff(ref cpu, ir)) return;
            ulong value = MemoryAccess.ReadDouble(ref cpu, X.Zext(ReadX(ref cpu, Rs1(ir)) + (ulong)(long)ImmI(ir)));
            if (cpu.TrapPending != 0) return;
            WriteF(ref cpu, Rd(ir), value);
        }

        // FSW  imm[11:5] rs2 rs1 010 imm[4:0] 0100111. Stores the low 32 bits as they are, boxed or not.
        [Opcode(Mask = 0x0000707F, Match = 0x00002027, Mnemonic = "fsw", Ext = IsaExtensions.F, Format = OpcodeFormat.FStore)]
        internal static void OpFSW<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (FpOff(ref cpu, ir)) return;
            MemoryAccess.WriteWord(ref cpu, X.Zext(ReadX(ref cpu, Rs1(ir)) + (ulong)(long)ImmS(ir)), (uint)ReadF(ref cpu, Rs2(ir)));
        }

        // FSD  imm[11:5] rs2 rs1 011 imm[4:0] 0100111
        [Opcode(Mask = 0x0000707F, Match = 0x00003027, Mnemonic = "fsd", Ext = IsaExtensions.D, Format = OpcodeFormat.FStore)]
        internal static void OpFSD<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (FpOff(ref cpu, ir)) return;
            MemoryAccess.WriteDouble(ref cpu, X.Zext(ReadX(ref cpu, Rs1(ir)) + (ulong)(long)ImmS(ir)), ReadF(ref cpu, Rs2(ir)));
        }

        // ── Sign injection (OP-FP, funct7 001000f) ───────────────────
        // All bits but the sign from rs1; the sign from rs2, its inverse, or the XOR of both.
        // No flags, no canonical NaN; a single-precision operand that is not NaN-boxed reads as
        // the canonical NaN (ReadF32).

        // FSGNJ.S  0010000 rs2 rs1 000 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0x20000053, Mnemonic = "fsgnj.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR)]
        internal static void OpFSGNJ_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            uint a = ReadF32(ref cpu, Rs1(ir));
            uint b = ReadF32(ref cpu, Rs2(ir));
            WriteF32(ref cpu, Rd(ir), (a & 0x7FFF_FFFFu) | (b & 0x8000_0000u));
        }

        // FSGNJN.S  0010000 rs2 rs1 001 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0x20001053, Mnemonic = "fsgnjn.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR)]
        internal static void OpFSGNJN_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            uint a = ReadF32(ref cpu, Rs1(ir));
            uint b = ReadF32(ref cpu, Rs2(ir));
            WriteF32(ref cpu, Rd(ir), (a & 0x7FFF_FFFFu) | (~b & 0x8000_0000u));
        }

        // FSGNJX.S  0010000 rs2 rs1 010 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0x20002053, Mnemonic = "fsgnjx.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FR)]
        internal static void OpFSGNJX_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            uint a = ReadF32(ref cpu, Rs1(ir));
            uint b = ReadF32(ref cpu, Rs2(ir));
            WriteF32(ref cpu, Rd(ir), a ^ (b & 0x8000_0000u));
        }

        // FSGNJ.D  0010001 rs2 rs1 000 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0x22000053, Mnemonic = "fsgnj.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR)]
        internal static void OpFSGNJ_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            ulong a = ReadF(ref cpu, Rs1(ir));
            ulong b = ReadF(ref cpu, Rs2(ir));
            WriteF(ref cpu, Rd(ir), (a & 0x7FFF_FFFF_FFFF_FFFFul) | (b & 0x8000_0000_0000_0000ul));
        }

        // FSGNJN.D  0010001 rs2 rs1 001 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0x22001053, Mnemonic = "fsgnjn.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR)]
        internal static void OpFSGNJN_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            ulong a = ReadF(ref cpu, Rs1(ir));
            ulong b = ReadF(ref cpu, Rs2(ir));
            WriteF(ref cpu, Rd(ir), (a & 0x7FFF_FFFF_FFFF_FFFFul) | (~b & 0x8000_0000_0000_0000ul));
        }

        // FSGNJX.D  0010001 rs2 rs1 010 rd 1010011
        [Opcode(Mask = 0xFE00707F, Match = 0x22002053, Mnemonic = "fsgnjx.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FR)]
        internal static void OpFSGNJX_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            ulong a = ReadF(ref cpu, Rs1(ir));
            ulong b = ReadF(ref cpu, Rs2(ir));
            WriteF(ref cpu, Rd(ir), a ^ (b & 0x8000_0000_0000_0000ul));
        }

        // ── Moves between x and f registers ──────────────────────────
        // The bits move unchanged and no flags are set.

        // FMV.X.W  1110000 00000 rs1 000 rd 1010011: the low 32 bits of rs1, sign-extended to XLEN.
        // No NaN-boxing check: the bits are copied as they are.
        [Opcode(Mask = 0xFFF0707F, Match = 0xE0000053, Mnemonic = "fmv.x.w", Ext = IsaExtensions.F, Format = OpcodeFormat.FToX)]
        internal static void OpFMV_X_W(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            WriteX(ref cpu, Rd(ir), (ulong)(long)(int)(uint)ReadF(ref cpu, Rs1(ir)));
        }

        // FMV.W.X  1111000 00000 rs1 000 rd 1010011: the low 32 bits of x[rs1], NaN-boxed.
        [Opcode(Mask = 0xFFF0707F, Match = 0xF0000053, Mnemonic = "fmv.w.x", Ext = IsaExtensions.F, Format = OpcodeFormat.XToF)]
        internal static void OpFMV_W_X(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            WriteF32(ref cpu, Rd(ir), (uint)ReadX(ref cpu, Rs1(ir)));
        }

        // FMV.X.D  1110001 00000 rs1 000 rd 1010011 (RV64)
        [Opcode(Mask = 0xFFF0707F, Match = 0xE2000053, Mnemonic = "fmv.x.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FToX, Xlen = Xlen.Rv64)]
        internal static void OpFMV_X_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            WriteX(ref cpu, Rd(ir), ReadF(ref cpu, Rs1(ir)));
        }

        // FMV.D.X  1111001 00000 rs1 000 rd 1010011 (RV64)
        [Opcode(Mask = 0xFFF0707F, Match = 0xF2000053, Mnemonic = "fmv.d.x", Ext = IsaExtensions.D, Format = OpcodeFormat.XToF, Xlen = Xlen.Rv64)]
        internal static void OpFMV_D_X(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            WriteF(ref cpu, Rd(ir), ReadX(ref cpu, Rs1(ir)));
        }

        // ── Classify ─────────────────────────────────────────────────
        // A 10-bit mask in rd with exactly one bit set (F chapter, "Format of result of FCLASS"):
        //  0 -inf, 1 negative normal, 2 negative subnormal, 3 -0, 4 +0, 5 positive subnormal,
        //  6 positive normal, 7 +inf, 8 signaling NaN, 9 quiet NaN.

        // FCLASS.S  1110000 00000 rs1 001 rd 1010011
        [Opcode(Mask = 0xFFF0707F, Match = 0xE0001053, Mnemonic = "fclass.s", Ext = IsaExtensions.F, Format = OpcodeFormat.FToX)]
        internal static void OpFCLASS_S(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            uint a = ReadF32(ref cpu, Rs1(ir));
            WriteX(ref cpu, Rd(ir), Classify(a >> 31 != 0, (a >> 23) & 0xFFu, 0xFFu, a & 0x7F_FFFFu, 1u << 22));
        }

        // FCLASS.D  1110001 00000 rs1 001 rd 1010011
        [Opcode(Mask = 0xFFF0707F, Match = 0xE2001053, Mnemonic = "fclass.d", Ext = IsaExtensions.D, Format = OpcodeFormat.FToX)]
        internal static void OpFCLASS_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (FpOff(ref cpu, ir)) return;
            ulong a = ReadF(ref cpu, Rs1(ir));
            WriteX(ref cpu, Rd(ir), Classify(a >> 63 != 0, (uint)(a >> 52) & 0x7FFu, 0x7FFu, a & 0xF_FFFF_FFFF_FFFFul, 1ul << 51));
        }

        // One FCLASS result from the sign, the biased exponent, the all-ones exponent of the
        // format, the fraction, and the fraction's top bit (the quiet bit of a NaN).
        private static ulong Classify(bool negative, uint exponent, uint maxExponent, ulong fraction, ulong quietBit)
        {
            if (exponent == maxExponent)
            {
                if (fraction == 0)
                {
                    return negative ? 1ul << 0 : 1ul << 7;
                }
                return (fraction & quietBit) != 0 ? 1ul << 9 : 1ul << 8;
            }
            if (exponent == 0)
            {
                if (fraction == 0)
                {
                    return negative ? 1ul << 3 : 1ul << 4;
                }
                return negative ? 1ul << 2 : 1ul << 5;
            }
            return negative ? 1ul << 1 : 1ul << 6;
        }
    }
}
