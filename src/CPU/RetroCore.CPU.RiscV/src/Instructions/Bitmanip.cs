//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol I chapter 29 "B Extension for Bit Manipulation":
//   section 29.1 (Zba, Zbb, Zbs) and the per-instruction encodings in 29.1.9.
//

using System.Buffers.Binary;
using System.Numerics;
using static RetroCore.CPU.RiscV.FieldExtract;
using static RetroCore.CPU.RiscV.RegisterAccess;

namespace RetroCore.CPU.RiscV
{
    // Zba (address generation), Zbb (basic bit manipulation), Zbs (single-bit). An RV32 value
    // is kept sign-extended from bit 31, so every result that can change bit 31 goes through
    // X.Fix, and every operation that looks at the bits as unsigned reads X.Zext first.
    internal static partial class Instructions
    {
        // ── Zba ──────────────────────────────────────────────────────

        // SH1ADD / SH2ADD / SH3ADD  0010000 rs2 rs1 {010,100,110} rd 0110011: rd = (rs1 << n) + rs2
        [Opcode(Mask = 0xFE00707F, Match = 0x20002033, Mnemonic = "sh1add", Ext = IsaExtensions.Zba, Format = OpcodeFormat.R)]
        internal static void OpSH1ADD<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen => ShAdd<X>(ref cpu, ir, 1);

        [Opcode(Mask = 0xFE00707F, Match = 0x20004033, Mnemonic = "sh2add", Ext = IsaExtensions.Zba, Format = OpcodeFormat.R)]
        internal static void OpSH2ADD<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen => ShAdd<X>(ref cpu, ir, 2);

        [Opcode(Mask = 0xFE00707F, Match = 0x20006033, Mnemonic = "sh3add", Ext = IsaExtensions.Zba, Format = OpcodeFormat.R)]
        internal static void OpSH3ADD<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen => ShAdd<X>(ref cpu, ir, 3);

        // ADD.UW  0000100 rs2 rs1 000 rd 0111011 (RV64): rd = zext32(rs1) + rs2. zext.w is add.uw rd, rs1, x0.
        [Opcode(Mask = 0xFE00707F, Match = 0x0800003B, Mnemonic = "add.uw", Ext = IsaExtensions.Zba, Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpADDUW(ref CpuStateRiscV cpu, uint ir) => ShAddUw(ref cpu, ir, 0);

        // SH1ADD.UW / SH2ADD.UW / SH3ADD.UW  0010000 rs2 rs1 {010,100,110} rd 0111011 (RV64): rd = (zext32(rs1) << n) + rs2
        [Opcode(Mask = 0xFE00707F, Match = 0x2000203B, Mnemonic = "sh1add.uw", Ext = IsaExtensions.Zba, Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpSH1ADDUW(ref CpuStateRiscV cpu, uint ir) => ShAddUw(ref cpu, ir, 1);

        [Opcode(Mask = 0xFE00707F, Match = 0x2000403B, Mnemonic = "sh2add.uw", Ext = IsaExtensions.Zba, Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpSH2ADDUW(ref CpuStateRiscV cpu, uint ir) => ShAddUw(ref cpu, ir, 2);

        [Opcode(Mask = 0xFE00707F, Match = 0x2000603B, Mnemonic = "sh3add.uw", Ext = IsaExtensions.Zba, Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpSH3ADDUW(ref CpuStateRiscV cpu, uint ir) => ShAddUw(ref cpu, ir, 3);

        // SLLI.UW  000010 shamt rs1 001 rd 0011011 (RV64): rd = zext32(rs1) << shamt
        [Opcode(Mask = 0xFC00707F, Match = 0x0800101B, Mnemonic = "slli.uw", Ext = IsaExtensions.Zba, Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpSLLIUW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), (ulong)(uint)ReadX(ref cpu, Rs1(ir)) << Shamt(ir));
        }

        // ── Zbb: logic with negate ───────────────────────────────────

        // ANDN / ORN / XNOR  0100000 rs2 rs1 {111,110,100} rd 0110011. Bitwise operations keep an
        // RV32 value sign-extended, so no Fix.
        [Opcode(Mask = 0xFE00707F, Match = 0x40007033, Mnemonic = "andn", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.R)]
        internal static void OpANDN(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), ReadX(ref cpu, Rs1(ir)) & ~ReadX(ref cpu, Rs2(ir)));
        }

        [Opcode(Mask = 0xFE00707F, Match = 0x40006033, Mnemonic = "orn", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.R)]
        internal static void OpORN(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), ReadX(ref cpu, Rs1(ir)) | ~ReadX(ref cpu, Rs2(ir)));
        }

        [Opcode(Mask = 0xFE00707F, Match = 0x40004033, Mnemonic = "xnor", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.R)]
        internal static void OpXNOR(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), ~(ReadX(ref cpu, Rs1(ir)) ^ ReadX(ref cpu, Rs2(ir))));
        }

        // ── Zbb: counting ────────────────────────────────────────────

        // CLZ  0110000 00000 rs1 001 rd 0010011: leading zeros in XLEN bits (XLEN when rs1 = 0)
        [Opcode(Mask = 0xFFF0707F, Match = 0x60001013, Mnemonic = "clz", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary)]
        internal static void OpCLZ<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), (ulong)(BitOperations.LeadingZeroCount(X.Zext(ReadX(ref cpu, Rs1(ir)))) - (64 - X.Bits)));
        }

        // CTZ  0110000 00001 rs1 001 rd 0010011: trailing zeros (XLEN when rs1 = 0)
        [Opcode(Mask = 0xFFF0707F, Match = 0x60101013, Mnemonic = "ctz", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary)]
        internal static void OpCTZ<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            int count = BitOperations.TrailingZeroCount(X.Zext(ReadX(ref cpu, Rs1(ir))));
            WriteX(ref cpu, Rd(ir), (ulong)(count < X.Bits ? count : X.Bits));
        }

        // CPOP  0110000 00010 rs1 001 rd 0010011: number of set bits
        [Opcode(Mask = 0xFFF0707F, Match = 0x60201013, Mnemonic = "cpop", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary)]
        internal static void OpCPOP<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), (ulong)BitOperations.PopCount(X.Zext(ReadX(ref cpu, Rs1(ir)))));
        }

        // CLZW / CTZW / CPOPW  0110000 0000{0,1,2} rs1 001 rd 0011011 (RV64): the same on the low word
        [Opcode(Mask = 0xFFF0707F, Match = 0x6000101B, Mnemonic = "clzw", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary, Xlen = Xlen.Rv64)]
        internal static void OpCLZW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), (ulong)BitOperations.LeadingZeroCount((uint)ReadX(ref cpu, Rs1(ir))));
        }

        [Opcode(Mask = 0xFFF0707F, Match = 0x6010101B, Mnemonic = "ctzw", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary, Xlen = Xlen.Rv64)]
        internal static void OpCTZW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), (ulong)BitOperations.TrailingZeroCount((uint)ReadX(ref cpu, Rs1(ir))));
        }

        [Opcode(Mask = 0xFFF0707F, Match = 0x6020101B, Mnemonic = "cpopw", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary, Xlen = Xlen.Rv64)]
        internal static void OpCPOPW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), (ulong)BitOperations.PopCount((uint)ReadX(ref cpu, Rs1(ir))));
        }

        // ── Zbb: minimum and maximum ─────────────────────────────────

        // MAX / MAXU / MIN / MINU  0000101 rs2 rs1 {110,111,100,101} rd 0110011. The result is one
        // of the sources, already in legal form. Sign-extending an RV32 value keeps the unsigned
        // order, so MAXU and MINU compare the stored values directly.
        [Opcode(Mask = 0xFE00707F, Match = 0x0A006033, Mnemonic = "max", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.R)]
        internal static void OpMAX(ref CpuStateRiscV cpu, uint ir)
        {
            long a = (long)ReadX(ref cpu, Rs1(ir)), b = (long)ReadX(ref cpu, Rs2(ir));
            WriteX(ref cpu, Rd(ir), (ulong)(a < b ? b : a));
        }

        [Opcode(Mask = 0xFE00707F, Match = 0x0A007033, Mnemonic = "maxu", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.R)]
        internal static void OpMAXU(ref CpuStateRiscV cpu, uint ir)
        {
            ulong a = ReadX(ref cpu, Rs1(ir)), b = ReadX(ref cpu, Rs2(ir));
            WriteX(ref cpu, Rd(ir), a < b ? b : a);
        }

        [Opcode(Mask = 0xFE00707F, Match = 0x0A004033, Mnemonic = "min", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.R)]
        internal static void OpMIN(ref CpuStateRiscV cpu, uint ir)
        {
            long a = (long)ReadX(ref cpu, Rs1(ir)), b = (long)ReadX(ref cpu, Rs2(ir));
            WriteX(ref cpu, Rd(ir), (ulong)(a < b ? a : b));
        }

        [Opcode(Mask = 0xFE00707F, Match = 0x0A005033, Mnemonic = "minu", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.R)]
        internal static void OpMINU(ref CpuStateRiscV cpu, uint ir)
        {
            ulong a = ReadX(ref cpu, Rs1(ir)), b = ReadX(ref cpu, Rs2(ir));
            WriteX(ref cpu, Rd(ir), a < b ? a : b);
        }

        // ── Zbb: sign and zero extension ─────────────────────────────

        // SEXT.B / SEXT.H  0110000 0010{0,1} rs1 001 rd 0010011
        [Opcode(Mask = 0xFFF0707F, Match = 0x60401013, Mnemonic = "sext.b", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary)]
        internal static void OpSEXTB(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), (ulong)(long)(sbyte)ReadX(ref cpu, Rs1(ir)));
        }

        [Opcode(Mask = 0xFFF0707F, Match = 0x60501013, Mnemonic = "sext.h", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary)]
        internal static void OpSEXTH(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), (ulong)(long)(short)ReadX(ref cpu, Rs1(ir)));
        }

        // ZEXT.H  0000100 00000 rs1 100 rd 0110011 (RV32) / 0111011 (RV64)
        [Opcode(Mask = 0xFFF0707F, Match = 0x08004033, Mnemonic = "zext.h", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary, Xlen = Xlen.Rv32)]
        [Opcode(Mask = 0xFFF0707F, Match = 0x0800403B, Mnemonic = "zext.h", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary, Xlen = Xlen.Rv64)]
        internal static void OpZEXTH(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), ReadX(ref cpu, Rs1(ir)) & 0xFFFFul);
        }

        // ── Zbb: rotation ────────────────────────────────────────────

        // ROL / ROR  0110000 rs2 rs1 {001,101} rd 0110011: rotate by the low log2(XLEN) bits of rs2
        [Opcode(Mask = 0xFE00707F, Match = 0x60001033, Mnemonic = "rol", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.R)]
        internal static void OpROL<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), RotateRight<X>(ReadX(ref cpu, Rs1(ir)), X.Bits - ((int)ReadX(ref cpu, Rs2(ir)) & X.ShiftMask)));
        }

        [Opcode(Mask = 0xFE00707F, Match = 0x60005033, Mnemonic = "ror", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.R)]
        internal static void OpROR<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), RotateRight<X>(ReadX(ref cpu, Rs1(ir)), (int)ReadX(ref cpu, Rs2(ir)) & X.ShiftMask));
        }

        // RORI  0110000 shamt rs1 101 rd 0010011 (RV64: 011000 shamt[5:0])
        [Opcode(Mask = 0xFE00707F, Match = 0x60005013, Mnemonic = "rori", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Shift, Xlen = Xlen.Rv32)]
        [Opcode(Mask = 0xFC00707F, Match = 0x60005013, Mnemonic = "rori", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpRORI<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), RotateRight<X>(ReadX(ref cpu, Rs1(ir)), Shamt(ir)));
        }

        // ROLW / RORW  0110000 rs2 rs1 {001,101} rd 0111011 (RV64): rotate the low word, sign-extend
        [Opcode(Mask = 0xFE00707F, Match = 0x6000103B, Mnemonic = "rolw", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpROLW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), Sext32(BitOperations.RotateLeft((uint)ReadX(ref cpu, Rs1(ir)), (int)ReadX(ref cpu, Rs2(ir)) & 0x1F)));
        }

        [Opcode(Mask = 0xFE00707F, Match = 0x6000503B, Mnemonic = "rorw", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpRORW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), Sext32(BitOperations.RotateRight((uint)ReadX(ref cpu, Rs1(ir)), (int)ReadX(ref cpu, Rs2(ir)) & 0x1F)));
        }

        // RORIW  0110000 shamt rs1 101 rd 0011011 (RV64, 5-bit shamt)
        [Opcode(Mask = 0xFE00707F, Match = 0x6000501B, Mnemonic = "roriw", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpRORIW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), Sext32(BitOperations.RotateRight((uint)ReadX(ref cpu, Rs1(ir)), Shamt(ir))));
        }

        // ── Zbb: byte operations ─────────────────────────────────────

        // ORC.B  001010000111 rs1 101 rd 0010011: each byte becomes 0xFF if any of its bits is set, else 0
        [Opcode(Mask = 0xFFF0707F, Match = 0x28705013, Mnemonic = "orc.b", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary)]
        internal static void OpORCB<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong value = X.Zext(ReadX(ref cpu, Rs1(ir)));
            ulong result = 0;
            for (int shift = 0; shift < X.Bits; shift += 8)
            {
                if (((value >> shift) & 0xFFul) != 0) result |= 0xFFul << shift;
            }
            WriteX(ref cpu, Rd(ir), X.Fix(result));
        }

        // REV8  011010011000 rs1 101 rd 0010011 (RV32) / 011010111000 (RV64): reverse the byte order
        [Opcode(Mask = 0xFFF0707F, Match = 0x69805013, Mnemonic = "rev8", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary, Xlen = Xlen.Rv32)]
        [Opcode(Mask = 0xFFF0707F, Match = 0x6B805013, Mnemonic = "rev8", Ext = IsaExtensions.Zbb, Format = OpcodeFormat.Unary, Xlen = Xlen.Rv64)]
        internal static void OpREV8<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong value = ReadX(ref cpu, Rs1(ir));
            WriteX(ref cpu, Rd(ir), X.Bits == 32
                ? Sext32(BinaryPrimitives.ReverseEndianness((uint)value))
                : BinaryPrimitives.ReverseEndianness(value));
        }

        // ── Zbs ──────────────────────────────────────────────────────
        // The bit index is rs2 (or shamt) modulo XLEN. RV32 shift-immediate patterns fix bit 25 to 0.

        // BCLR / BCLRI  0100100 rs2/shamt rs1 001 rd 0110011 / 0010011 (RV64 immediate: 010010 shamt[5:0])
        [Opcode(Mask = 0xFE00707F, Match = 0x48001033, Mnemonic = "bclr", Ext = IsaExtensions.Zbs, Format = OpcodeFormat.R)]
        internal static void OpBCLR<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) & ~(1ul << ((int)ReadX(ref cpu, Rs2(ir)) & X.ShiftMask))));
        }

        [Opcode(Mask = 0xFE00707F, Match = 0x48001013, Mnemonic = "bclri", Ext = IsaExtensions.Zbs, Format = OpcodeFormat.Shift, Xlen = Xlen.Rv32)]
        [Opcode(Mask = 0xFC00707F, Match = 0x48001013, Mnemonic = "bclri", Ext = IsaExtensions.Zbs, Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpBCLRI<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) & ~(1ul << Shamt(ir))));
        }

        // BEXT / BEXTI  0100100 rs2/shamt rs1 101 rd 0110011 / 0010011: rd = bit n of rs1
        [Opcode(Mask = 0xFE00707F, Match = 0x48005033, Mnemonic = "bext", Ext = IsaExtensions.Zbs, Format = OpcodeFormat.R)]
        internal static void OpBEXT<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), (ReadX(ref cpu, Rs1(ir)) >> ((int)ReadX(ref cpu, Rs2(ir)) & X.ShiftMask)) & 1ul);
        }

        [Opcode(Mask = 0xFE00707F, Match = 0x48005013, Mnemonic = "bexti", Ext = IsaExtensions.Zbs, Format = OpcodeFormat.Shift, Xlen = Xlen.Rv32)]
        [Opcode(Mask = 0xFC00707F, Match = 0x48005013, Mnemonic = "bexti", Ext = IsaExtensions.Zbs, Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpBEXTI(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), (ReadX(ref cpu, Rs1(ir)) >> Shamt(ir)) & 1ul);
        }

        // BINV / BINVI  0110100 rs2/shamt rs1 001 rd 0110011 / 0010011 (RV64 immediate: 011010 shamt[5:0])
        [Opcode(Mask = 0xFE00707F, Match = 0x68001033, Mnemonic = "binv", Ext = IsaExtensions.Zbs, Format = OpcodeFormat.R)]
        internal static void OpBINV<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) ^ (1ul << ((int)ReadX(ref cpu, Rs2(ir)) & X.ShiftMask))));
        }

        [Opcode(Mask = 0xFE00707F, Match = 0x68001013, Mnemonic = "binvi", Ext = IsaExtensions.Zbs, Format = OpcodeFormat.Shift, Xlen = Xlen.Rv32)]
        [Opcode(Mask = 0xFC00707F, Match = 0x68001013, Mnemonic = "binvi", Ext = IsaExtensions.Zbs, Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpBINVI<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) ^ (1ul << Shamt(ir))));
        }

        // BSET / BSETI  0010100 rs2/shamt rs1 001 rd 0110011 / 0010011 (RV64 immediate: 001010 shamt[5:0])
        [Opcode(Mask = 0xFE00707F, Match = 0x28001033, Mnemonic = "bset", Ext = IsaExtensions.Zbs, Format = OpcodeFormat.R)]
        internal static void OpBSET<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) | (1ul << ((int)ReadX(ref cpu, Rs2(ir)) & X.ShiftMask))));
        }

        [Opcode(Mask = 0xFE00707F, Match = 0x28001013, Mnemonic = "bseti", Ext = IsaExtensions.Zbs, Format = OpcodeFormat.Shift, Xlen = Xlen.Rv32)]
        [Opcode(Mask = 0xFC00707F, Match = 0x28001013, Mnemonic = "bseti", Ext = IsaExtensions.Zbs, Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpBSETI<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix(ReadX(ref cpu, Rs1(ir)) | (1ul << Shamt(ir))));
        }

        // ── Helpers ──────────────────────────────────────────────────

        private static void ShAdd<X>(ref CpuStateRiscV cpu, uint ir, int n) where X : struct, IXlen
        {
            WriteX(ref cpu, Rd(ir), X.Fix((ReadX(ref cpu, Rs1(ir)) << n) + ReadX(ref cpu, Rs2(ir))));
        }

        private static void ShAddUw(ref CpuStateRiscV cpu, uint ir, int n)
        {
            WriteX(ref cpu, Rd(ir), ((ulong)(uint)ReadX(ref cpu, Rs1(ir)) << n) + ReadX(ref cpu, Rs2(ir)));
        }

        // Rotates the XLEN-bit value right by amount (0 to XLEN; XLEN is the same as 0).
        private static ulong RotateRight<X>(ulong value, int amount) where X : struct, IXlen
        {
            return X.Bits == 32
                ? Sext32(BitOperations.RotateRight((uint)value, amount))
                : BitOperations.RotateRight(value, amount);
        }
    }
}
