//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol I section 2.6 "Load and Store Instructions".
//

using static RetroCore.CPU.RiscV.FieldExtract;
using static RetroCore.CPU.RiscV.RegisterAccess;

namespace RetroCore.CPU.RiscV
{
    internal static partial class Instructions
    {
        // Effective address = rs1 + sign-extended offset, wrapped to XLEN: an RV32 address stays in 32 bits.
        private static ulong LoadAddress<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen => X.Zext(ReadX(ref cpu, Rs1(ir)) + (ulong)(long)ImmI(ir));

        private static ulong StoreAddress<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen => X.Zext(ReadX(ref cpu, Rs1(ir)) + (ulong)(long)ImmS(ir));

        // A load that faulted leaves rd unchanged (the trap is entered after the handler returns).
        private static void WriteLoaded(ref CpuStateRiscV cpu, uint ir, ulong value)
        {
            if (cpu.TrapPending != 0) return;
            WriteX(ref cpu, Rd(ir), value);
        }

        // ── Loads (opcode 0000011) ───────────────────────────────────

        // LB  imm[11:0] rs1 000 rd 0000011 (signed byte)
        [Opcode(Mask = 0x0000707F, Match = 0x00000003, Mnemonic = "lb", Format = OpcodeFormat.Load)]
        internal static void OpLB<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong addr = LoadAddress<X>(ref cpu, ir);
            WriteLoaded(ref cpu, ir, (ulong)(long)(sbyte)MemoryAccess.ReadByte(ref cpu, addr));
        }

        // LH  imm[11:0] rs1 001 rd 0000011 (signed half)
        [Opcode(Mask = 0x0000707F, Match = 0x00001003, Mnemonic = "lh", Format = OpcodeFormat.Load)]
        internal static void OpLH<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong addr = LoadAddress<X>(ref cpu, ir);
            WriteLoaded(ref cpu, ir, (ulong)(long)(short)MemoryAccess.ReadHalf(ref cpu, addr));
        }

        // LW  imm[11:0] rs1 010 rd 0000011 (sign-extended to XLEN)
        [Opcode(Mask = 0x0000707F, Match = 0x00002003, Mnemonic = "lw", Format = OpcodeFormat.Load)]
        internal static void OpLW<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong addr = LoadAddress<X>(ref cpu, ir);
            WriteLoaded(ref cpu, ir, (ulong)(long)(int)MemoryAccess.ReadWord(ref cpu, addr));
        }

        // LBU  imm[11:0] rs1 100 rd 0000011 (zero-extended byte)
        [Opcode(Mask = 0x0000707F, Match = 0x00004003, Mnemonic = "lbu", Format = OpcodeFormat.Load)]
        internal static void OpLBU<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong addr = LoadAddress<X>(ref cpu, ir);
            WriteLoaded(ref cpu, ir, MemoryAccess.ReadByte(ref cpu, addr));
        }

        // LHU  imm[11:0] rs1 101 rd 0000011 (zero-extended half)
        [Opcode(Mask = 0x0000707F, Match = 0x00005003, Mnemonic = "lhu", Format = OpcodeFormat.Load)]
        internal static void OpLHU<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong addr = LoadAddress<X>(ref cpu, ir);
            WriteLoaded(ref cpu, ir, MemoryAccess.ReadHalf(ref cpu, addr));
        }

        // ── Stores (opcode 0100011) ──────────────────────────────────

        // SB  imm[11:5] rs2 rs1 000 imm[4:0] 0100011
        [Opcode(Mask = 0x0000707F, Match = 0x00000023, Mnemonic = "sb", Format = OpcodeFormat.Store)]
        internal static void OpSB<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong addr = StoreAddress<X>(ref cpu, ir);
            MemoryAccess.WriteByte(ref cpu, addr, (byte)ReadX(ref cpu, Rs2(ir)));
        }

        // SH  imm[11:5] rs2 rs1 001 imm[4:0] 0100011
        [Opcode(Mask = 0x0000707F, Match = 0x00001023, Mnemonic = "sh", Format = OpcodeFormat.Store)]
        internal static void OpSH<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong addr = StoreAddress<X>(ref cpu, ir);
            MemoryAccess.WriteHalf(ref cpu, addr, (ushort)ReadX(ref cpu, Rs2(ir)));
        }

        // SW  imm[11:5] rs2 rs1 010 imm[4:0] 0100011
        [Opcode(Mask = 0x0000707F, Match = 0x00002023, Mnemonic = "sw", Format = OpcodeFormat.Store)]
        internal static void OpSW<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            ulong addr = StoreAddress<X>(ref cpu, ir);
            MemoryAccess.WriteWord(ref cpu, addr, (uint)ReadX(ref cpu, Rs2(ir)));
        }
    }
}
