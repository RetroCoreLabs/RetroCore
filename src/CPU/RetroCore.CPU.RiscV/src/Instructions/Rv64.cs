//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol I chapter "RV64I Base Integer Instruction Set"
//   (sections "Integer Computational Instructions" and "Load and Store Instructions"), the
//   "RV64M" section of the M chapter, and the RV64I / RV64M opcode listing.
//

using static RetroCore.CPU.RiscV.FieldExtract;
using static RetroCore.CPU.RiscV.RegisterAccess;

namespace RetroCore.CPU.RiscV
{
    // The instructions RV64 adds. The W ("word") forms work on the low 32 bits of their
    // operands and sign-extend the 32-bit result to 64 bits, whatever was in the upper bits.
    internal static partial class Instructions
    {
        // Sign-extends a 32-bit result to 64 bits: the rule of every W instruction.
        private static ulong Sext32(uint value) => (ulong)(long)(int)value;

        // ── Loads and stores (opcodes 0000011 and 0100011) ──────────

        // LWU  imm[11:0] rs1 110 rd 0000011 (zero-extended word)
        [Opcode(Mask = 0x0000707F, Match = 0x00006003, Mnemonic = "lwu", Format = OpcodeFormat.Load, Xlen = Xlen.Rv64)]
        internal static void OpLWU(ref CpuStateRiscV cpu, uint ir)
        {
            ulong addr = LoadAddress<Rv64>(ref cpu, ir);
            WriteLoaded(ref cpu, ir, MemoryAccess.ReadWord(ref cpu, addr));
        }

        // LD  imm[11:0] rs1 011 rd 0000011
        [Opcode(Mask = 0x0000707F, Match = 0x00003003, Mnemonic = "ld", Format = OpcodeFormat.Load, Xlen = Xlen.Rv64)]
        internal static void OpLD(ref CpuStateRiscV cpu, uint ir)
        {
            ulong addr = LoadAddress<Rv64>(ref cpu, ir);
            WriteLoaded(ref cpu, ir, MemoryAccess.ReadDouble(ref cpu, addr));
        }

        // SD  imm[11:5] rs2 rs1 011 imm[4:0] 0100011
        [Opcode(Mask = 0x0000707F, Match = 0x00003023, Mnemonic = "sd", Format = OpcodeFormat.Store, Xlen = Xlen.Rv64)]
        internal static void OpSD(ref CpuStateRiscV cpu, uint ir)
        {
            ulong addr = StoreAddress<Rv64>(ref cpu, ir);
            MemoryAccess.WriteDouble(ref cpu, addr, ReadX(ref cpu, Rs2(ir)));
        }

        // ── Register-immediate, word (opcode 0011011) ────────────────

        // ADDIW  imm[11:0] rs1 000 rd 0011011. Overflow is ignored; ADDIW rd, rs1, 0 is SEXT.W.
        [Opcode(Mask = 0x0000707F, Match = 0x0000001B, Mnemonic = "addiw", Format = OpcodeFormat.I, Xlen = Xlen.Rv64)]
        internal static void OpADDIW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), Sext32((uint)ReadX(ref cpu, Rs1(ir)) + (uint)ImmI(ir)));
        }

        // SLLIW  0000000 shamt rs1 001 rd 0011011. shamt is 5 bits; imm[5] = 1 is reserved,
        // so bit 25 is part of the pattern.
        [Opcode(Mask = 0xFE00707F, Match = 0x0000101B, Mnemonic = "slliw", Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpSLLIW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), Sext32((uint)ReadX(ref cpu, Rs1(ir)) << Shamt(ir)));
        }

        // SRLIW  0000000 shamt rs1 101 rd 0011011
        [Opcode(Mask = 0xFE00707F, Match = 0x0000501B, Mnemonic = "srliw", Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpSRLIW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), Sext32((uint)ReadX(ref cpu, Rs1(ir)) >> Shamt(ir)));
        }

        // SRAIW  0100000 shamt rs1 101 rd 0011011
        [Opcode(Mask = 0xFE00707F, Match = 0x4000501B, Mnemonic = "sraiw", Format = OpcodeFormat.Shift, Xlen = Xlen.Rv64)]
        internal static void OpSRAIW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), Sext32((uint)((int)ReadX(ref cpu, Rs1(ir)) >> Shamt(ir))));
        }

        // ── Register-register, word (opcode 0111011) ─────────────────
        // The shifts take their amount from rs2[4:0].

        // ADDW  0000000 rs2 rs1 000 rd 0111011
        [Opcode(Mask = 0xFE00707F, Match = 0x0000003B, Mnemonic = "addw", Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpADDW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), Sext32((uint)ReadX(ref cpu, Rs1(ir)) + (uint)ReadX(ref cpu, Rs2(ir))));
        }

        // SUBW  0100000 rs2 rs1 000 rd 0111011
        [Opcode(Mask = 0xFE00707F, Match = 0x4000003B, Mnemonic = "subw", Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpSUBW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), Sext32((uint)ReadX(ref cpu, Rs1(ir)) - (uint)ReadX(ref cpu, Rs2(ir))));
        }

        // SLLW  0000000 rs2 rs1 001 rd 0111011
        [Opcode(Mask = 0xFE00707F, Match = 0x0000103B, Mnemonic = "sllw", Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpSLLW(ref CpuStateRiscV cpu, uint ir)
        {
            int shamt = (int)ReadX(ref cpu, Rs2(ir)) & 0x1F;
            WriteX(ref cpu, Rd(ir), Sext32((uint)ReadX(ref cpu, Rs1(ir)) << shamt));
        }

        // SRLW  0000000 rs2 rs1 101 rd 0111011
        [Opcode(Mask = 0xFE00707F, Match = 0x0000503B, Mnemonic = "srlw", Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpSRLW(ref CpuStateRiscV cpu, uint ir)
        {
            int shamt = (int)ReadX(ref cpu, Rs2(ir)) & 0x1F;
            WriteX(ref cpu, Rd(ir), Sext32((uint)ReadX(ref cpu, Rs1(ir)) >> shamt));
        }

        // SRAW  0100000 rs2 rs1 101 rd 0111011
        [Opcode(Mask = 0xFE00707F, Match = 0x4000503B, Mnemonic = "sraw", Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpSRAW(ref CpuStateRiscV cpu, uint ir)
        {
            int shamt = (int)ReadX(ref cpu, Rs2(ir)) & 0x1F;
            WriteX(ref cpu, Rd(ir), Sext32((uint)((int)ReadX(ref cpu, Rs1(ir)) >> shamt)));
        }

        // ── RV64M, word (opcode 0111011, funct7 = 0000001) ───────────
        // Same special cases as the XLEN forms, at 32 bits: divide by zero gives all ones
        // (quotient) or the dividend (remainder); -2^31 / -1 gives -2^31 and remainder 0.

        // MULW  0000001 rs2 rs1 000 rd 0111011: the low 32 bits of the product, sign-extended.
        [Opcode(Mask = 0xFE00707F, Match = 0x0200003B, Mnemonic = "mulw", Ext = IsaExtensions.M, Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpMULW(ref CpuStateRiscV cpu, uint ir)
        {
            WriteX(ref cpu, Rd(ir), Sext32((uint)ReadX(ref cpu, Rs1(ir)) * (uint)ReadX(ref cpu, Rs2(ir))));
        }

        // DIVW  0000001 rs2 rs1 100 rd 0111011
        [Opcode(Mask = 0xFE00707F, Match = 0x0200403B, Mnemonic = "divw", Ext = IsaExtensions.M, Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpDIVW(ref CpuStateRiscV cpu, uint ir)
        {
            int a = (int)ReadX(ref cpu, Rs1(ir));
            int b = (int)ReadX(ref cpu, Rs2(ir));
            int result;
            if (b == 0) result = -1;
            else if (a == int.MinValue && b == -1) result = a;
            else result = a / b;
            WriteX(ref cpu, Rd(ir), (ulong)(long)result);
        }

        // DIVUW  0000001 rs2 rs1 101 rd 0111011. The 32-bit quotient is sign-extended too.
        [Opcode(Mask = 0xFE00707F, Match = 0x0200503B, Mnemonic = "divuw", Ext = IsaExtensions.M, Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpDIVUW(ref CpuStateRiscV cpu, uint ir)
        {
            uint a = (uint)ReadX(ref cpu, Rs1(ir));
            uint b = (uint)ReadX(ref cpu, Rs2(ir));
            WriteX(ref cpu, Rd(ir), Sext32(b == 0 ? uint.MaxValue : a / b));
        }

        // REMW  0000001 rs2 rs1 110 rd 0111011
        [Opcode(Mask = 0xFE00707F, Match = 0x0200603B, Mnemonic = "remw", Ext = IsaExtensions.M, Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpREMW(ref CpuStateRiscV cpu, uint ir)
        {
            int a = (int)ReadX(ref cpu, Rs1(ir));
            int b = (int)ReadX(ref cpu, Rs2(ir));
            int result;
            if (b == 0) result = a;
            else if (a == int.MinValue && b == -1) result = 0;
            else result = a % b;
            WriteX(ref cpu, Rd(ir), (ulong)(long)result);
        }

        // REMUW  0000001 rs2 rs1 111 rd 0111011. The 32-bit remainder is sign-extended too.
        [Opcode(Mask = 0xFE00707F, Match = 0x0200703B, Mnemonic = "remuw", Ext = IsaExtensions.M, Format = OpcodeFormat.R, Xlen = Xlen.Rv64)]
        internal static void OpREMUW(ref CpuStateRiscV cpu, uint ir)
        {
            uint a = (uint)ReadX(ref cpu, Rs1(ir));
            uint b = (uint)ReadX(ref cpu, Rs2(ir));
            WriteX(ref cpu, Rd(ir), Sext32(b == 0 ? a : a % b));
        }
    }
}
