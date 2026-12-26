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
    // ── Alternate Space Load/Store ──────────────────────────────────
    // These are privileged (supervisor only) in v7/v8.
    // The ASI field (bits 12-5) selects the address space when i=0.
    // Currently we route through the normal bus (ASI ignored for now).
    // Full ASI/MMU handling will be added when machine integration requires it.

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CheckAltSpacePriv(ref CpuState cpu)
    {
        if (!RegisterAccess.IsSupervisor(ref cpu))
        {
            ExceptionHandling.PrivilegedInstruction(ref cpu);
            return false;
        }
        return true;
    }

    /// <summary>
    /// Set ActiveASI to the explicit ASI from the instruction and read via the
    /// machine's ASI hook (when wired) or the normal ISystemBus.
    /// <para>
    /// The machine-level <see cref="CpuState.AsiRead"/> callback gives the host
    /// machine first refusal on every alt-space access — Sun-4c uses it to
    /// route ASI 0x02 control-space reads to chip registers (System Enable,
    /// IDPROM, MMU control) that don't live on the regular flat-bus path.
    /// When the callback is unset, every alt-space access falls through to the
    /// bus, which is the behaviour the 940 CPU-only tests rely on.
    /// </para>
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ReadAsi(ref CpuState cpu, uint address, int asi, int sizeBytes)
    {
        cpu.ActiveASI = asi;
        if (cpu.AsiRead != null) return cpu.AsiRead(address, asi, sizeBytes);
        return sizeBytes switch
        {
            1 => cpu.Bus.ReadMemory(address),
            2 => cpu.Bus.ReadMemory16(address),
            4 => cpu.Bus.ReadMemory32(address),
            _ => 0
        };
    }

    /// <summary>
    /// Set ActiveASI and write via the machine's ASI hook (when wired) or the
    /// normal ISystemBus. See <see cref="ReadAsi"/> for the routing rule.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteAsi(ref CpuState cpu, uint address, int asi, int sizeBytes, uint value)
    {
        cpu.ActiveASI = asi;
        if (cpu.AsiWrite != null)
        {
            cpu.AsiWrite(address, asi, sizeBytes, value);
            return;
        }
        switch (sizeBytes)
        {
            case 1: cpu.Bus.WriteMemory(address, (byte)value); break;
            case 2: cpu.Bus.WriteMemory16(address, (ushort)value); break;
            case 4: cpu.Bus.WriteMemory32(address, value); break;
        }
    }

    /// <summary>
    /// Extract ASI field from instruction (bits 12-5 when i=0).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetASI(uint instr)
    {
        return FieldExtract.ASI(instr);
    }

    // ── LDA (Load Word from Alternate space) ────────────────────────

    [Opcode(Op = 3, Op3 = 0x10, Mnemonic = "LDA", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDA(ref CpuState cpu, uint instr)
    {
        if (!CheckAltSpacePriv(ref cpu)) return;
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x3) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        int asi = GetASI(instr);
        uint value = ReadAsi(ref cpu, ea, asi, 4);
        if (cpu.AccessTrapTaken != 0) return; // precise trap — see the note in LoadStore.cs
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), value);
    }

    // ── LDUBA ───────────────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x11, Mnemonic = "LDUBA", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDUBA(ref CpuState cpu, uint instr)
    {
        if (!CheckAltSpacePriv(ref cpu)) return;
        uint ea = ComputeEA(ref cpu, instr);
        int asi = GetASI(instr);
        uint value = ReadAsi(ref cpu, ea, asi, 1);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), value);
    }

    // ── LDUHA ───────────────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x12, Mnemonic = "LDUHA", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDUHA(ref CpuState cpu, uint instr)
    {
        if (!CheckAltSpacePriv(ref cpu)) return;
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x1) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        int asi = GetASI(instr);
        uint value = ReadAsi(ref cpu, ea, asi, 2);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), value);
    }

    // ── LDDA ────────────────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x13, Mnemonic = "LDDA", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDDA(ref CpuState cpu, uint instr)
    {
        if (!CheckAltSpacePriv(ref cpu)) return;
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x7) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        int asi = GetASI(instr);
        int rd = FieldExtract.RD(instr) & 0x1E;
        uint hi = ReadAsi(ref cpu, ea, asi, 4);
        if (cpu.AccessTrapTaken != 0) return;
        uint lo = ReadAsi(ref cpu, ea + 4, asi, 4);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, rd, hi);
        RegisterAccess.WriteReg(ref cpu, rd + 1, lo);
    }

    // ── STA ─────────────────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x14, Mnemonic = "STA", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTA(ref CpuState cpu, uint instr)
    {
        if (!CheckAltSpacePriv(ref cpu)) return;
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x3) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        int asi = GetASI(instr);
        WriteAsi(ref cpu, ea, asi, 4, RegisterAccess.ReadReg(ref cpu, FieldExtract.RD(instr)));
    }

    // ── STBA ────────────────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x15, Mnemonic = "STBA", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTBA(ref CpuState cpu, uint instr)
    {
        if (!CheckAltSpacePriv(ref cpu)) return;
        uint ea = ComputeEA(ref cpu, instr);
        int asi = GetASI(instr);
        WriteAsi(ref cpu, ea, asi, 1, RegisterAccess.ReadReg(ref cpu, FieldExtract.RD(instr)));
    }

    // ── STHA ────────────────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x16, Mnemonic = "STHA", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTHA(ref CpuState cpu, uint instr)
    {
        if (!CheckAltSpacePriv(ref cpu)) return;
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x1) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        int asi = GetASI(instr);
        WriteAsi(ref cpu, ea, asi, 2, RegisterAccess.ReadReg(ref cpu, FieldExtract.RD(instr)));
    }

    // ── STDA ────────────────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x17, Mnemonic = "STDA", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTDA(ref CpuState cpu, uint instr)
    {
        if (!CheckAltSpacePriv(ref cpu)) return;
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x7) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        int asi = GetASI(instr);
        int rd = FieldExtract.RD(instr) & 0x1E;
        uint hi = RegisterAccess.ReadReg(ref cpu, rd);
        uint lo = RegisterAccess.ReadReg(ref cpu, rd + 1);
        WriteAsi(ref cpu, ea, asi, 4, hi);
        if (cpu.AccessTrapTaken != 0) return;
        WriteAsi(ref cpu, ea + 4, asi, 4, lo);
    }

    // ── LDSBA ───────────────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x19, Mnemonic = "LDSBA", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDSBA(ref CpuState cpu, uint instr)
    {
        if (!CheckAltSpacePriv(ref cpu)) return;
        uint ea = ComputeEA(ref cpu, instr);
        int asi = GetASI(instr);
        int val = (sbyte)(byte)ReadAsi(ref cpu, ea, asi, 1);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), (uint)val);
    }

    // ── LDSHA ───────────────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x1A, Mnemonic = "LDSHA", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDSHA(ref CpuState cpu, uint instr)
    {
        if (!CheckAltSpacePriv(ref cpu)) return;
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x1) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        int asi = GetASI(instr);
        int val = (short)(ushort)ReadAsi(ref cpu, ea, asi, 2);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), (uint)val);
    }

    // ── LDSTUBA ─────────────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x1D, Mnemonic = "LDSTUBA", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDSTUBA(ref CpuState cpu, uint instr)
    {
        if (!CheckAltSpacePriv(ref cpu)) return;
        uint ea = ComputeEA(ref cpu, instr);
        int asi = GetASI(instr);
        byte oldVal = (byte)ReadAsi(ref cpu, ea, asi, 1);
        if (cpu.AccessTrapTaken != 0) return;
        WriteAsi(ref cpu, ea, asi, 1, 0xFF);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), oldVal);
    }

    // ── SWAPA (v8+) ─────────────────────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x1F, Mnemonic = "SWAPA", Cpu = CpuLevel.CY7C601, Format = InstructionFormat.Format3_Memory)]
    internal static void OpSWAPA(ref CpuState cpu, uint instr)
    {
        if (!CheckAltSpacePriv(ref cpu)) return;
        uint ea = ComputeEA(ref cpu, instr);
        if ((ea & 0x3) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }
        int asi = GetASI(instr);
        int rd = FieldExtract.RD(instr);
        uint regVal = RegisterAccess.ReadReg(ref cpu, rd);
        uint memVal = ReadAsi(ref cpu, ea, asi, 4);
        if (cpu.AccessTrapTaken != 0) return;
        WriteAsi(ref cpu, ea, asi, 4, regVal);
        if (cpu.AccessTrapTaken != 0) return;
        RegisterAccess.WriteReg(ref cpu, rd, memVal);
    }

    // ── Coprocessor instructions (no coprocessor present: cp_disabled) ──
    // SPARC V8: section 2.1 "If a CP is not present, or the enable_coprocessor (EC) bit in
    // the PSR is 0, a coprocessor instruction generates a cp_disabled trap"; trap lists of
    // B.3, B.6, B.34; Appendix C. L64801 data sheet Table 2.2: "Coprocessor Instructions
    // cause a Coprocessor_Disabled trap and are implemented in the trap handler."

    [Opcode(Op = 2, Op3 = 0x36, Mnemonic = "CPop1")]
    internal static void OpCPop1(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9)
            ExceptionHandling.CpDisabled(ref cpu);
    }

    [Opcode(Op = 2, Op3 = 0x37, Mnemonic = "CPop2")]
    internal static void OpCPop2(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9)
            ExceptionHandling.CpDisabled(ref cpu);
    }

    // ── Coprocessor loads and stores ────────────────────────────────

    [Opcode(Op = 3, Op3 = 0x30, Mnemonic = "LDC", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDC(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9)
            ExceptionHandling.CpDisabled(ref cpu);
    }

    [Opcode(Op = 3, Op3 = 0x31, Mnemonic = "LDCSR", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDCSR(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9)
            ExceptionHandling.CpDisabled(ref cpu);
    }

    [Opcode(Op = 3, Op3 = 0x33, Mnemonic = "LDDC", Format = InstructionFormat.Format3_Memory)]
    internal static void OpLDDC(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9)
            ExceptionHandling.CpDisabled(ref cpu);
    }

    [Opcode(Op = 3, Op3 = 0x34, Mnemonic = "STC", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTC(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9)
            ExceptionHandling.CpDisabled(ref cpu);
    }

    [Opcode(Op = 3, Op3 = 0x35, Mnemonic = "STCSR", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTCSR(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9)
            ExceptionHandling.CpDisabled(ref cpu);
    }

    [Opcode(Op = 3, Op3 = 0x36, Mnemonic = "STDCQ", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTDCQ(ref CpuState cpu, uint instr)
    {
        // STDCQ is privileged, and the privilege check comes first: SPARC V8 Appendix C,
        // "Store Instructions", tests S = 0 before the cp_disabled test; B.6 trap list.
        // The L64801 sheet marks it both privileged and Coprocessor_Disabled (Table 2.2).
        if (!RegisterAccess.IsSupervisor(ref cpu))
        {
            ExceptionHandling.PrivilegedInstruction(ref cpu);
            return;
        }
        ExceptionHandling.CpDisabled(ref cpu);
    }

    [Opcode(Op = 3, Op3 = 0x37, Mnemonic = "STDC", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTDC(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9)
            ExceptionHandling.CpDisabled(ref cpu);
    }

    // ── STDFQ (Store FP Deferred-trap Queue) ────────────────────────

    [Opcode(Op = 3, Op3 = 0x26, Mnemonic = "STDFQ", Format = InstructionFormat.Format3_Memory)]
    internal static void OpSTDFQ(ref CpuState cpu, uint instr)
    {
        // FP queue is empty in software emulation - this is a no-op or trap
        if (!RegisterAccess.IsSupervisor(ref cpu))
        {
            ExceptionHandling.PrivilegedInstruction(ref cpu);
            return;
        }
        // A microSPARC FPU has a 1-entry queue (microSPARC Reference Guide 3.0.3).
        if (cpu.FpuModel != (int)SparcFpuModel.HostFloat)
        {
            if (cpu.Version < 9 && (cpu.PSR & CpuState.PSR_EF) == 0)
            {
                ExceptionHandling.FPDisabled(ref cpu);
                return;
            }
            MicroSparcFpu.StoreQueue(ref cpu, ComputeEA(ref cpu, instr));
            return;
        }
        // No pending FP operations in software emulation
    }
}
