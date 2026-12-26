//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

/// <summary>
/// SPARC v9 system instructions: RDPR, WRPR, DONE, RETRY, FLUSHW,
/// MEMBAR, LDXFSR, STXFSR, CASXA, FMOVcc, FMOVr.
/// </summary>
internal static partial class Instructions
{
    // ── RDPR (Read Privileged Register, v9) ─────────────────────────
    // In v9, RDPSR/RDWIM/RDTBR (op3=0x29/0x2A/0x2B) are replaced by RDPR
    // which uses rs1 to select the privileged register.
    // However, for v9 the op3=0x2A slot is reused for RDPR.
    // SPARC v9 spec: RDPR is op=10, op3=101010 (0x2A), rs1 selects the register.
    // We register this for v9 only - for v7/v8 the existing RDWIM handler covers op3=0x2A.

    // Note: The existing RDPSR/RDWIM/RDTBR handlers check IsSupervisor and work for v7/v8.
    // For v9, we need separate RDPR/WRPR. Since the dispatch table uses CpuLevel gating,
    // v9 handlers at the same op3 values will override v7/v8 handlers.

    // For clean v9 handling, we override the system register slots:

    [Opcode(Op = 2, Op3 = 0x29, Mnemonic = "RDPR_PSR", Cpu = CpuLevel.STP1030)]
    internal static void OpRDPR_v9(ref CpuState cpu, uint instr)
    {
        if (!RegisterAccess.IsSupervisor(ref cpu))
        {
            ExceptionHandling.PrivilegedInstruction(ref cpu);
            return;
        }

        int rs1 = FieldExtract.RS1(instr); // Selects the privileged register
        int rd = FieldExtract.RD(instr);
        ulong value = ReadPrivReg(ref cpu, rs1);
        RegisterAccess.WriteReg64(ref cpu, rd, value);
    }

    [Opcode(Op = 2, Op3 = 0x2A, Mnemonic = "RDPR_WIM", Cpu = CpuLevel.STP1030)]
    internal static void OpRDPR_2A_v9(ref CpuState cpu, uint instr)
    {
        // In v9, op3=0x2A is also RDPR (different rs1 range)
        OpRDPR_v9(ref cpu, instr);
    }

    [Opcode(Op = 2, Op3 = 0x2B, Mnemonic = "RDPR_TBR", Cpu = CpuLevel.STP1030)]
    internal static void OpRDPR_2B_v9(ref CpuState cpu, uint instr)
    {
        OpRDPR_v9(ref cpu, instr);
    }

    // ── WRPR (Write Privileged Register, v9) ────────────────────────

    [Opcode(Op = 2, Op3 = 0x31, Mnemonic = "WRPR_PSR", Cpu = CpuLevel.STP1030)]
    internal static void OpWRPR_v9_31(ref CpuState cpu, uint instr)
    {
        if (!RegisterAccess.IsSupervisor(ref cpu))
        {
            ExceptionHandling.PrivilegedInstruction(ref cpu);
            return;
        }

        int rd = FieldExtract.RD(instr); // Selects the privileged register
        ulong src1 = RegisterAccess.ReadReg64(ref cpu, FieldExtract.RS1(instr));
        ulong src2 = FieldExtract.GetOperand2_64(ref cpu, instr);
        ulong value = src1 ^ src2;
        WritePrivReg(ref cpu, rd, value);
    }

    [Opcode(Op = 2, Op3 = 0x32, Mnemonic = "WRPR_WIM", Cpu = CpuLevel.STP1030)]
    internal static void OpWRPR_v9_32(ref CpuState cpu, uint instr)
    {
        OpWRPR_v9_31(ref cpu, instr);
    }

    [Opcode(Op = 2, Op3 = 0x33, Mnemonic = "WRPR_TBR", Cpu = CpuLevel.STP1030)]
    internal static void OpWRPR_v9_33(ref CpuState cpu, uint instr)
    {
        OpWRPR_v9_31(ref cpu, instr);
    }

    private static unsafe ulong ReadPrivReg(ref CpuState cpu, int reg)
    {
        // SPARC v9 privileged register numbers per spec Table 5-6:
        // pr#0=TPC, pr#1=TNPC, pr#2=TSTATE, pr#3=TT, pr#4=TICK,
        // pr#5=TBA, pr#6=PSTATE, pr#7=TL, pr#8=PIL, pr#9=CWP,
        // pr#10=CANSAVE, pr#11=CANRESTORE, pr#12=CLEANWIN, pr#13=OTHERWIN,
        // pr#14=WSTATE, pr#31=VER
        switch (reg)
        {
            case 0: return cpu.TL > 0 ? cpu.TPC[cpu.TL - 1] : 0;     // TPC
            case 1: return cpu.TL > 0 ? cpu.TNPC[cpu.TL - 1] : 0;    // TNPC
            case 2: return cpu.TL > 0 ? cpu.TSTATE[cpu.TL - 1] : 0;  // TSTATE
            case 3: return cpu.TL > 0 ? cpu.TT[cpu.TL - 1] : 0u;     // TT (9-bit)
            case 4: return cpu.TICK;                  // TICK
            case 5: return cpu.TBA64;                 // TBA
            case 6: return cpu.PSTATE;                // PSTATE
            case 7: return (ulong)cpu.TL;             // TL
            case 8: return cpu.PIL_V9;                // PIL
            case 9: return (ulong)cpu.CWP;            // CWP
            case 10: return cpu.CANSAVE;              // CANSAVE
            case 11: return cpu.CANRESTORE;           // CANRESTORE
            case 12: return cpu.CLEANWIN;             // CLEANWIN
            case 13: return cpu.OTHERWIN;             // OTHERWIN
            case 14: return cpu.WSTATE;               // WSTATE
            case 31: return cpu.VER;                  // VER (read-only)
            default: return 0;
        }
    }

    private static unsafe void WritePrivReg(ref CpuState cpu, int reg, ulong value)
    {
        // SPARC v9 privileged register numbers (same as ReadPrivReg)
        switch (reg)
        {
            case 0: // TPC
                if (cpu.TL > 0) cpu.TPC[cpu.TL - 1] = value;
                break;
            case 1: // TNPC
                if (cpu.TL > 0) cpu.TNPC[cpu.TL - 1] = value;
                break;
            case 2: // TSTATE
                if (cpu.TL > 0) cpu.TSTATE[cpu.TL - 1] = value;
                break;
            case 3: // TT (9-bit trap type)
                if (cpu.TL > 0) cpu.TT[cpu.TL - 1] = (ushort)(value & 0x1FF);
                break;
            case 4: // TICK (writable bits)
                cpu.TICK = value;
                break;
            case 5: // TBA
                cpu.TBA64 = value & ~0x7FFFUL; // Low 15 bits must be zero
                break;
            case 6: // PSTATE
                cpu.PSTATE = (uint)(value & 0xFFF);
                break;
            case 7: // TL
                cpu.TL = (int)(value & 0x7);
                if (cpu.TL > cpu.MaxTL) cpu.TL = cpu.MaxTL;
                break;
            case 8: // PIL
                cpu.PIL_V9 = (byte)(value & 0xF);
                break;
            case 9: // CWP
                cpu.CWP = (int)(value % (uint)cpu.NWindows);
                RegisterAccess.UpdateWindowBase64(ref cpu);
                break;
            case 10: // CANSAVE
                cpu.CANSAVE = (byte)(value & 0x1F);
                break;
            case 11: // CANRESTORE
                cpu.CANRESTORE = (byte)(value & 0x1F);
                break;
            case 12: // CLEANWIN
                cpu.CLEANWIN = (byte)(value & 0x1F);
                break;
            case 13: // OTHERWIN
                cpu.OTHERWIN = (byte)(value & 0x1F);
                break;
            case 14: // WSTATE
                cpu.WSTATE = (byte)(value & 0x3F);
                break;
                // VER (31) is read-only
        }
    }

    // ── DONE / RETRY (v9, return from trap) ─────────────────────────
    // Encoded as op=10, op3=111110 (0x3E), fcn field in rd:
    //   fcn=0: DONE, fcn=1: RETRY

    [Opcode(Op = 2, Op3 = 0x3E, Mnemonic = "DONE/RETRY", Cpu = CpuLevel.STP1030)]
    internal static void OpDONE_RETRY(ref CpuState cpu, uint instr)
    {
        if (!RegisterAccess.IsSupervisor(ref cpu))
        {
            ExceptionHandling.PrivilegedInstruction(ref cpu);
            return;
        }

        int fcn = FieldExtract.RD(instr);

        if (fcn == 0)
        {
            // DONE: skip the trapping instruction
            ExceptionHandling.ReturnFromTrap64(ref cpu, isDone: true);
        }
        else if (fcn == 1)
        {
            // RETRY: re-execute the trapping instruction
            ExceptionHandling.ReturnFromTrap64(ref cpu, isDone: false);
        }
        else
        {
            ExceptionHandling.IllegalInstruction(ref cpu);
        }
    }

    // ── FLUSHW (Flush Register Windows, v9) ─────────────────────────
    // Encoded as op=10, op3=101011 (0x2B) with i=1 and specific encoding
    // Actually in v9, FLUSHW is a special SAVE that triggers spill traps
    // until all windows are flushed. For now, it's a no-op since we
    // don't have an OS handling spill traps yet.

    // ── MEMBAR (Memory Barrier, v9) ─────────────────────────────────
    // Encoded within RDASR (op3=0x28) with rs1=15
    // Already handled by OpRDASR as STBAR/no-op

    // ── LDXFSR (Load Extended FSR, v9) ──────────────────────────────
    // op=11, op3=100001 (0x21) with rd=1 (distinguished from LDFSR by rd)
    // The existing LDFSR handler loads 32-bit FSR; for v9 with rd=1 it would
    // load 64-bit XFSR. Currently handled by LDFSR since we only use 32-bit FSR.

    // ── STXFSR (Store Extended FSR, v9) ─────────────────────────────
    // op=11, op3=100101 (0x25) with rd=1
    // Same as STFSR for now.

    // ── CASXA (Compare and Swap Extended, v9) ───────────────────────
    // op=11, op3=111110 (0x3E)

    [Opcode(Op = 3, Op3 = 0x3E, Mnemonic = "CASXA", Cpu = CpuLevel.STP1030, Format = InstructionFormat.Format3_Memory)]
    internal static void OpCASXA(ref CpuState cpu, uint instr)
    {
        uint ea = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        if ((ea & 0x7) != 0) { ExceptionHandling.MemAddressNotAligned(ref cpu); return; }

        int rd = FieldExtract.RD(instr);
        ulong compareVal = RegisterAccess.ReadReg64(ref cpu, FieldExtract.RS2(instr));
        ulong rdVal = RegisterAccess.ReadReg64(ref cpu, rd);
        ulong memVal = MemoryAccess.ReadDoubleWord(ref cpu, ea);
        if (cpu.AccessTrapTaken != 0) return; // precise trap — see the note in LoadStore.cs

        if (memVal == compareVal)
        {
            MemoryAccess.WriteDoubleWord(ref cpu, ea, rdVal);
            if (cpu.AccessTrapTaken != 0) return;
        }

        RegisterAccess.WriteReg64(ref cpu, rd, memVal);
    }

    // ── FMOVcc (FP Conditional Move, v9) ────────────────────────────
    // Encoded within FPop2 (op3=0x35) with specific opf values
    // opf = 00 cc2 cond(4) opc(2) where opc selects single/double/quad
    // For simplicity, handle within the existing FPop2 dispatcher.
    // This requires extending OpFPop2 - done below.

    // ── v9 SAVE with CANSAVE/CANRESTORE model ──────────────────────
    // Override SAVE/RESTORE for v9 to use CANSAVE/CANRESTORE instead of WIM

    /// <summary>
    /// v9 SAVE: decrements CWP, checks CANSAVE.
    /// If CANSAVE == 0, generates spill trap.
    /// </summary>
    internal static void Save_v9(ref CpuState cpu, uint instr)
    {
        ulong src1 = RegisterAccess.ReadReg64(ref cpu, FieldExtract.RS1(instr));
        ulong src2 = FieldExtract.GetOperand2_64(ref cpu, instr);
        ulong result = src1 + src2;

        if (cpu.CANSAVE == 0)
        {
            ExceptionHandling.WindowOverflow(ref cpu);
            return;
        }

        // Decrement CWP
        cpu.CWP = (cpu.CWP - 1 + cpu.NWindows) % cpu.NWindows;
        RegisterAccess.UpdateWindowBase64(ref cpu);

        // Update window state
        cpu.CANSAVE--;
        cpu.CANRESTORE++;

        // Check clean window
        if (cpu.CLEANWIN == 0)
        {
            // clean_window trap
            ExceptionHandling.Trap64(ref cpu, ExceptionHandling.TT64_CLEAN_WINDOW);
            return;
        }
        cpu.CLEANWIN--;

        RegisterAccess.WriteReg64(ref cpu, FieldExtract.RD(instr), result);
    }

    /// <summary>
    /// v9 RESTORE: increments CWP, checks CANRESTORE.
    /// If CANRESTORE == 0, generates fill trap.
    /// </summary>
    internal static void Restore_v9(ref CpuState cpu, uint instr)
    {
        ulong src1 = RegisterAccess.ReadReg64(ref cpu, FieldExtract.RS1(instr));
        ulong src2 = FieldExtract.GetOperand2_64(ref cpu, instr);
        ulong result = src1 + src2;

        if (cpu.CANRESTORE == 0)
        {
            ExceptionHandling.WindowUnderflow(ref cpu);
            return;
        }

        // Increment CWP
        cpu.CWP = (cpu.CWP + 1) % cpu.NWindows;
        RegisterAccess.UpdateWindowBase64(ref cpu);

        // Update window state
        cpu.CANRESTORE--;
        cpu.CANSAVE++;

        RegisterAccess.WriteReg64(ref cpu, FieldExtract.RD(instr), result);
    }
}
