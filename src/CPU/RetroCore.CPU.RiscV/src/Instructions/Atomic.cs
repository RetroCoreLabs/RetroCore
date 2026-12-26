//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol I chapter "A" Extension for Atomic Instructions
//   (Zalrsc "Load-Reserved/Store-Conditional Instructions", Zaamo "Atomic Memory Operations"),
//   and the RV32A / RV64A opcode listing.
//

using static RetroCore.CPU.RiscV.FieldExtract;
using static RetroCore.CPU.RiscV.RegisterAccess;

namespace RetroCore.CPU.RiscV
{
    // The A extension. All are R-type on opcode 0101111: funct5 in bits 31:27 picks the
    // operation, funct3 the width (010 = word, 011 = doubleword), bits 26:25 are aq and rl.
    // This hart has one hart and does every access in order, so aq and rl change nothing.
    // The W forms exist in RV32 and RV64 and sign-extend the loaded word into rd.
    internal static partial class Instructions
    {
        // Starts an AMO: checks and translates the address, reads the old value and rs2.
        // False when the access trapped; nothing is then written.
        private static bool AmoBegin(ref CpuStateRiscV cpu, uint ir, ulong address, int size, out uint pa, out int space, out ulong old, out ulong rs2, out ulong vaddr)
        {
            vaddr = address;
            rs2 = ReadX(ref cpu, Rs2(ir));
            old = 0;
            if (!MemoryAccess.TranslateAtomic(ref cpu, address, size, AtomicKind.Amo, out pa, out space)) return false;
            old = MemoryAccess.ReadAtomic(ref cpu, pa, space, size, ExceptionCause.StoreAccessFault, address);
            return cpu.TrapPending == 0;
        }

        // Ends a word AMO: stores the new value and puts the old one, sign-extended, in rd.
        // The read already proved memory answers at pa, so the write does not fault; rd is
        // still left alone if it does.
        private static void AmoEndW(ref CpuStateRiscV cpu, uint ir, ulong address, uint pa, int space, ulong old, uint value)
        {
            MemoryAccess.WriteAtomic(ref cpu, pa, space, 4, value, address);
            if (cpu.TrapPending != 0) return;
            WriteX(ref cpu, Rd(ir), Sext32((uint)old));
        }

        // Ends a doubleword AMO: stores the new value and puts the old one in rd.
        private static void AmoEndD(ref CpuStateRiscV cpu, uint ir, ulong address, uint pa, int space, ulong old, ulong value)
        {
            MemoryAccess.WriteAtomic(ref cpu, pa, space, 8, value, address);
            if (cpu.TrapPending != 0) return;
            WriteX(ref cpu, Rd(ir), old);
        }

        // LR: loads and registers a reservation on the bytes it read.
        private static bool LoadReserved(ref CpuStateRiscV cpu, ulong address, int size, out ulong value)
        {
            value = 0;
            if (!MemoryAccess.TranslateAtomic(ref cpu, address, size, AtomicKind.LoadReserved, out uint pa, out int space)) return false;
            value = MemoryAccess.ReadAtomic(ref cpu, pa, space, size, ExceptionCause.LoadAccessFault, address);
            if (cpu.TrapPending != 0) return false;
            cpu.ReservationAddress = pa;
            cpu.ReservationSize = (byte)size;
            return true;
        }

        // SC: stores only when the reservation covers every byte, and then always drops the
        // reservation. Returns the value for rd: 0 on success, 1 on failure. A failed SC is
        // still treated as a store for faults, which the spec allows ("may be treated like a store"):
        // PMP and translation are checked first, and a failed SC aimed where nothing is mapped is
        // a store/AMO access fault, as a store there would be.
        private static bool StoreConditional(ref CpuStateRiscV cpu, ulong address, int size, ulong value, out ulong result)
        {
            result = 1;
            if (!MemoryAccess.TranslateAtomic(ref cpu, address, size, AtomicKind.StoreConditional, out uint pa, out int space)) return false;
            ulong start = cpu.ReservationAddress;
            bool holds = cpu.ReservationSize != 0 && pa >= start && pa + (ulong)size <= start + cpu.ReservationSize;
            cpu.ReservationSize = 0;
            if (holds)
            {
                MemoryAccess.WriteAtomic(ref cpu, pa, space, size, value, address);
                result = 0;
            }
            else if (cpu.MemoryAt != null && !cpu.MemoryAt(pa))
            {
                TrapHandling.RaiseException(ref cpu, ExceptionCause.StoreAccessFault, address);
            }
            return cpu.TrapPending == 0;
        }

        // ── Load-reserved / store-conditional (Zalrsc) ───────────────

        // LR.W  00010 aq rl 00000 rs1 010 rd 0101111
        [Opcode(Mask = 0xF9F0707F, Match = 0x1000202F, Mnemonic = "lr.w", Ext = IsaExtensions.A, Format = OpcodeFormat.LoadReserved)]
        internal static void OpLR_W<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (!LoadReserved(ref cpu, X.Zext(ReadX(ref cpu, Rs1(ir))), 4, out ulong value)) return;
            WriteX(ref cpu, Rd(ir), Sext32((uint)value));
        }

        // SC.W  00011 aq rl rs2 rs1 010 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0x1800202F, Mnemonic = "sc.w", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic)]
        internal static void OpSC_W<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (!StoreConditional(ref cpu, X.Zext(ReadX(ref cpu, Rs1(ir))), 4, ReadX(ref cpu, Rs2(ir)), out ulong result)) return;
            WriteX(ref cpu, Rd(ir), result);
        }

        // LR.D  00010 aq rl 00000 rs1 011 rd 0101111
        [Opcode(Mask = 0xF9F0707F, Match = 0x1000302F, Mnemonic = "lr.d", Ext = IsaExtensions.A, Format = OpcodeFormat.LoadReserved, Xlen = Xlen.Rv64)]
        internal static void OpLR_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (!LoadReserved(ref cpu, ReadX(ref cpu, Rs1(ir)), 8, out ulong value)) return;
            WriteX(ref cpu, Rd(ir), value);
        }

        // SC.D  00011 aq rl rs2 rs1 011 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0x1800302F, Mnemonic = "sc.d", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic, Xlen = Xlen.Rv64)]
        internal static void OpSC_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (!StoreConditional(ref cpu, ReadX(ref cpu, Rs1(ir)), 8, ReadX(ref cpu, Rs2(ir)), out ulong result)) return;
            WriteX(ref cpu, Rd(ir), result);
        }

        // ── Word AMOs (Zaamo), funct3 010 ────────────────────────────

        // AMOSWAP.W  00001 aq rl rs2 rs1 010 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0x0800202F, Mnemonic = "amoswap.w", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic)]
        internal static void OpAMOSWAP_W<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (!AmoBegin(ref cpu, ir, X.Zext(ReadX(ref cpu, Rs1(ir))), 4, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndW(ref cpu, ir, va, pa, space, old, (uint)b);
        }

        // AMOADD.W  00000 aq rl rs2 rs1 010 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0x0000202F, Mnemonic = "amoadd.w", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic)]
        internal static void OpAMOADD_W<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (!AmoBegin(ref cpu, ir, X.Zext(ReadX(ref cpu, Rs1(ir))), 4, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndW(ref cpu, ir, va, pa, space, old, (uint)old + (uint)b);
        }

        // AMOXOR.W  00100 aq rl rs2 rs1 010 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0x2000202F, Mnemonic = "amoxor.w", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic)]
        internal static void OpAMOXOR_W<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (!AmoBegin(ref cpu, ir, X.Zext(ReadX(ref cpu, Rs1(ir))), 4, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndW(ref cpu, ir, va, pa, space, old, (uint)old ^ (uint)b);
        }

        // AMOAND.W  01100 aq rl rs2 rs1 010 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0x6000202F, Mnemonic = "amoand.w", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic)]
        internal static void OpAMOAND_W<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (!AmoBegin(ref cpu, ir, X.Zext(ReadX(ref cpu, Rs1(ir))), 4, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndW(ref cpu, ir, va, pa, space, old, (uint)old & (uint)b);
        }

        // AMOOR.W  01000 aq rl rs2 rs1 010 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0x4000202F, Mnemonic = "amoor.w", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic)]
        internal static void OpAMOOR_W<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (!AmoBegin(ref cpu, ir, X.Zext(ReadX(ref cpu, Rs1(ir))), 4, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndW(ref cpu, ir, va, pa, space, old, (uint)old | (uint)b);
        }

        // AMOMIN.W  10000 aq rl rs2 rs1 010 rd 0101111 (signed)
        [Opcode(Mask = 0xF800707F, Match = 0x8000202F, Mnemonic = "amomin.w", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic)]
        internal static void OpAMOMIN_W<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (!AmoBegin(ref cpu, ir, X.Zext(ReadX(ref cpu, Rs1(ir))), 4, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndW(ref cpu, ir, va, pa, space, old, (int)old < (int)b ? (uint)old : (uint)b);
        }

        // AMOMAX.W  10100 aq rl rs2 rs1 010 rd 0101111 (signed)
        [Opcode(Mask = 0xF800707F, Match = 0xA000202F, Mnemonic = "amomax.w", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic)]
        internal static void OpAMOMAX_W<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (!AmoBegin(ref cpu, ir, X.Zext(ReadX(ref cpu, Rs1(ir))), 4, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndW(ref cpu, ir, va, pa, space, old, (int)old > (int)b ? (uint)old : (uint)b);
        }

        // AMOMINU.W  11000 aq rl rs2 rs1 010 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0xC000202F, Mnemonic = "amominu.w", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic)]
        internal static void OpAMOMINU_W<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (!AmoBegin(ref cpu, ir, X.Zext(ReadX(ref cpu, Rs1(ir))), 4, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndW(ref cpu, ir, va, pa, space, old, (uint)old < (uint)b ? (uint)old : (uint)b);
        }

        // AMOMAXU.W  11100 aq rl rs2 rs1 010 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0xE000202F, Mnemonic = "amomaxu.w", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic)]
        internal static void OpAMOMAXU_W<X>(ref CpuStateRiscV cpu, uint ir) where X : struct, IXlen
        {
            if (!AmoBegin(ref cpu, ir, X.Zext(ReadX(ref cpu, Rs1(ir))), 4, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndW(ref cpu, ir, va, pa, space, old, (uint)old > (uint)b ? (uint)old : (uint)b);
        }

        // ── Doubleword AMOs (Zaamo, RV64 only), funct3 011 ───────────

        // AMOSWAP.D  00001 aq rl rs2 rs1 011 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0x0800302F, Mnemonic = "amoswap.d", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic, Xlen = Xlen.Rv64)]
        internal static void OpAMOSWAP_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (!AmoBegin(ref cpu, ir, ReadX(ref cpu, Rs1(ir)), 8, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndD(ref cpu, ir, va, pa, space, old, b);
        }

        // AMOADD.D  00000 aq rl rs2 rs1 011 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0x0000302F, Mnemonic = "amoadd.d", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic, Xlen = Xlen.Rv64)]
        internal static void OpAMOADD_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (!AmoBegin(ref cpu, ir, ReadX(ref cpu, Rs1(ir)), 8, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndD(ref cpu, ir, va, pa, space, old, old + b);
        }

        // AMOXOR.D  00100 aq rl rs2 rs1 011 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0x2000302F, Mnemonic = "amoxor.d", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic, Xlen = Xlen.Rv64)]
        internal static void OpAMOXOR_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (!AmoBegin(ref cpu, ir, ReadX(ref cpu, Rs1(ir)), 8, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndD(ref cpu, ir, va, pa, space, old, old ^ b);
        }

        // AMOAND.D  01100 aq rl rs2 rs1 011 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0x6000302F, Mnemonic = "amoand.d", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic, Xlen = Xlen.Rv64)]
        internal static void OpAMOAND_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (!AmoBegin(ref cpu, ir, ReadX(ref cpu, Rs1(ir)), 8, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndD(ref cpu, ir, va, pa, space, old, old & b);
        }

        // AMOOR.D  01000 aq rl rs2 rs1 011 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0x4000302F, Mnemonic = "amoor.d", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic, Xlen = Xlen.Rv64)]
        internal static void OpAMOOR_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (!AmoBegin(ref cpu, ir, ReadX(ref cpu, Rs1(ir)), 8, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndD(ref cpu, ir, va, pa, space, old, old | b);
        }

        // AMOMIN.D  10000 aq rl rs2 rs1 011 rd 0101111 (signed)
        [Opcode(Mask = 0xF800707F, Match = 0x8000302F, Mnemonic = "amomin.d", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic, Xlen = Xlen.Rv64)]
        internal static void OpAMOMIN_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (!AmoBegin(ref cpu, ir, ReadX(ref cpu, Rs1(ir)), 8, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndD(ref cpu, ir, va, pa, space, old, (long)old < (long)b ? old : b);
        }

        // AMOMAX.D  10100 aq rl rs2 rs1 011 rd 0101111 (signed)
        [Opcode(Mask = 0xF800707F, Match = 0xA000302F, Mnemonic = "amomax.d", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic, Xlen = Xlen.Rv64)]
        internal static void OpAMOMAX_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (!AmoBegin(ref cpu, ir, ReadX(ref cpu, Rs1(ir)), 8, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndD(ref cpu, ir, va, pa, space, old, (long)old > (long)b ? old : b);
        }

        // AMOMINU.D  11000 aq rl rs2 rs1 011 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0xC000302F, Mnemonic = "amominu.d", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic, Xlen = Xlen.Rv64)]
        internal static void OpAMOMINU_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (!AmoBegin(ref cpu, ir, ReadX(ref cpu, Rs1(ir)), 8, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndD(ref cpu, ir, va, pa, space, old, old < b ? old : b);
        }

        // AMOMAXU.D  11100 aq rl rs2 rs1 011 rd 0101111
        [Opcode(Mask = 0xF800707F, Match = 0xE000302F, Mnemonic = "amomaxu.d", Ext = IsaExtensions.A, Format = OpcodeFormat.Atomic, Xlen = Xlen.Rv64)]
        internal static void OpAMOMAXU_D(ref CpuStateRiscV cpu, uint ir)
        {
            if (!AmoBegin(ref cpu, ir, ReadX(ref cpu, Rs1(ir)), 8, out uint pa, out int space, out ulong old, out ulong b, out ulong va)) return;
            AmoEndD(ref cpu, ir, va, pa, space, old, old > b ? old : b);
        }
    }
}
