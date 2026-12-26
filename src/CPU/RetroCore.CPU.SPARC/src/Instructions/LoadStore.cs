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
    // ── Address Computation Helper ──────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ComputeEA(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        return src1 + src2;
    }

    // ── Precise access traps ────────────────────────────────────────
    // Every handler below checks cpu.AccessTrapTaken after each memory
    // access and returns at once when it is set: the trap has already been
    // entered (the window has moved), so a register write now would land in
    // the trap window, and SPARC V8 §7.1-7.2 (pp. 69-71) requires the
    // trapping instruction to change nothing. Multi-access instructions read
    // their source registers before the first access and do all reads before
    // any write.

    // ── Load Word (LD) ──────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x00, Mnemonic = "LD", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLD(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x3) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        uint value = MemoryAccess.ReadWord(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), value);
    }

    // ── Load Unsigned Byte (LDUB) ───────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x01, Mnemonic = "LDUB", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDUB(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        byte value = MemoryAccess.ReadByte(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), value);
    }

    // ── Load Unsigned Halfword (LDUH) ───────────────────────────────

    [Opcode(Op = 3, Op3 = 0x02, Mnemonic = "LDUH", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDUH(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x1) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        ushort value = MemoryAccess.ReadHalf(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), value);
    }

    // ── Load Doubleword (LDD) ───────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x03, Mnemonic = "LDD", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDD(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x7) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        int rd = FieldExtract.RD(instr) & 0x1E; // Must be even
        // Both words are read before either register is written, so a fault on
        // the second word leaves rd unchanged too.
        uint hi = MemoryAccess.ReadWord(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return;
        uint lo = MemoryAccess.ReadWord(ref cpu, ea + 4);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, rd, hi);
        RegisterAccess.WriteReg(ref cpu, rd + 1, lo);
    }

    // ── Load Signed Byte (LDSB) ─────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x09, Mnemonic = "LDSB", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDSB(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        int val = (sbyte)MemoryAccess.ReadByte(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), (uint)val);
    }

    // ── Load Signed Halfword (LDSH) ─────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x0A, Mnemonic = "LDSH", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDSH(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x1) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        int val = (short)MemoryAccess.ReadHalf(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), (uint)val);
    }

    // ── Store Word (ST) ─────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x04, Mnemonic = "ST", Format = InstructionFormat.Format3_Memory)]
    internal static void OpST(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x3) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        MemoryAccess.WriteWord(ref cpu, ea, RegisterAccess.ReadReg(ref cpu, FieldExtract.RD(instr)));
    }

    // ── Store Byte (STB) ────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x05, Mnemonic = "STB", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTB(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        MemoryAccess.WriteByte(ref cpu, ea, (byte)RegisterAccess.ReadReg(ref cpu, FieldExtract.RD(instr)));
    }

    // ── Store Halfword (STH) ────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x06, Mnemonic = "STH", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTH(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x1) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        MemoryAccess.WriteHalf(ref cpu, ea, (ushort)RegisterAccess.ReadReg(ref cpu, FieldExtract.RD(instr)));
    }

    // ── Store Doubleword (STD) ──────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x07, Mnemonic = "STD", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTD(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x7) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        int rd = FieldExtract.RD(instr) & 0x1E; // Must be even
        // Both source registers are read before the first access: after a
        // fault the window has moved and rd+1 would come from the trap window.
        uint hi = RegisterAccess.ReadReg(ref cpu, rd);
        uint lo = RegisterAccess.ReadReg(ref cpu, rd + 1);
        MemoryAccess.WriteWord(ref cpu, ea, hi);
        if (cpu.AccessTrapTaken != 0) return;
        MemoryAccess.WriteWord(ref cpu, ea + 4, lo);
    }

    // ── Load-Store Unsigned Byte (LDSTUB) - Atomic ──────────────────

    [Opcode(Op = 3, Op3 = 0x0D, Mnemonic = "LDSTUB", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDSTUB(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        byte oldVal = MemoryAccess.ReadByte(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return;
        MemoryAccess.WriteByte(ref cpu, ea, 0xFF); // Write all 1s
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), oldVal);
    }

    // ── SWAP (v8+, Atomic swap word) ────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x0F, Mnemonic = "SWAP", Cpu = CpuLevel.CY7C601, Format = InstructionFormat.Format3_Memory)]
    internal static void OpSWAP(ref CpuState cpu, uint instr)
    {
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x3) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        int rd = FieldExtract.RD(instr);
        uint regVal = RegisterAccess.ReadReg(ref cpu, rd);
        uint memVal = MemoryAccess.ReadWord(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return;
        MemoryAccess.WriteWord(ref cpu, ea, regVal);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, rd, memVal);
    }
}
