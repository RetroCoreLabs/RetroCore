//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

internal static partial class Instructions
{
    // ── RD/WR Y and ASR (op=10, op3=101000/110000) ──────────────────

    [Opcode(Op = 2, Op3 = 0x28, Mnemonic = "RDASR")]
    internal static void OpRDASR(ref CpuState cpu, uint instr)
    {
        int rs1 = FieldExtract.RS1(instr);
        int rd = FieldExtract.RD(instr);

        if (rs1 == 0)
        {
            // RDY: read Y register
            RegisterAccess.WriteReg(ref cpu, rd, cpu.Y);
        }
        else if (rs1 == 15 && rd == 0)
        {
            // v7/v8: STBAR, v9 with i=1: MEMBAR
            // Both are no-ops in software emulation (single CPU, no memory reordering)
        }
        else if (cpu.Version < 9)
        {
            // Any other ASR. SPARC V8 B.28: rs1 1-14 "produces undefined results", and for
            // rs1 16-31 the meaning, whether it is privileged and whether it traps are all
            // implementation-dependent. The L64801 data sheet (Table 2.2) lists only RDY at
            // op3 0x28 and does not say what a non-zero rs1 does. Not modelled.
            throw new InvalidOperationException(
                $"RDASR %asr{rs1} (instruction 0x{instr:X8} at PC 0x{cpu.PC:X8}): implementation-dependent, not modelled");
        }
        else
        {
            // v9 ASRs (CCR, ASI, TICK, PC, FPRS, ...) are not modelled here: they read 0
            // after a privilege check. Recorded in Nuget/BUGS.md.
            if (!RegisterAccess.IsSupervisor(ref cpu))
            {
                ExceptionHandling.PrivilegedInstruction(ref cpu);
                return;
            }
            RegisterAccess.WriteReg(ref cpu, rd, 0);
        }
    }

    [Opcode(Op = 2, Op3 = 0x30, Mnemonic = "WRASR")]
    internal static void OpWRASR(ref CpuState cpu, uint instr)
    {
        int rd = FieldExtract.RD(instr);
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 ^ src2; // WRY uses XOR

        if (rd == 0)
        {
            // WRY: write Y register
            cpu.Y = result;
        }
        else if (cpu.Version < 9)
        {
            // Any other ASR. SPARC V8 B.29: rd 1-15 "produces undefined results", and for
            // rd 16-31 the operation, whether it is privileged and whether it traps are all
            // implementation-dependent. The L64801 data sheet (Table 2.2) lists only WRY at
            // op3 0x30 and does not say what a non-zero rd does. Not modelled.
            throw new InvalidOperationException(
                $"WRASR %asr{rd} (instruction 0x{instr:X8} at PC 0x{cpu.PC:X8}): implementation-dependent, not modelled");
        }
        else
        {
            // v9 ASRs are not modelled here: the write is dropped after a privilege
            // check. Recorded in Nuget/BUGS.md.
            if (!RegisterAccess.IsSupervisor(ref cpu))
            {
                ExceptionHandling.PrivilegedInstruction(ref cpu);
            }
        }
    }

    // ── RDPSR (privileged) ──────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x29, Mnemonic = "RDPSR")]
    internal static void OpRDPSR(ref CpuState cpu, uint instr)
    {
        if (!RegisterAccess.IsSupervisor(ref cpu))
        {
            ExceptionHandling.PrivilegedInstruction(ref cpu);
            return;
        }

        // Sync ICC fields into PSR before reading
        RegisterAccess.SyncPSRFromICC(ref cpu);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), cpu.PSR);
    }

    // ── WRPSR (privileged) ──────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x31, Mnemonic = "WRPSR")]
    internal static void OpWRPSR(ref CpuState cpu, uint instr)
    {
        if (!RegisterAccess.IsSupervisor(ref cpu))
        {
            ExceptionHandling.PrivilegedInstruction(ref cpu);
            return;
        }

        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint newPSR = src1 ^ src2;

        // Per SPARC v8 spec: if CWP field points to unimplemented window, trap
        int newCWP = (int)(newPSR & CpuState.PSR_CWP);
        if (newCWP >= cpu.NWindows)
        {
            ExceptionHandling.IllegalInstruction(ref cpu);
            return;
        }

        // Preserve IMPL and VER fields
        cpu.PSR = (cpu.PSR & (CpuState.PSR_IMPL | CpuState.PSR_VER))
                | (newPSR & ~(CpuState.PSR_IMPL | CpuState.PSR_VER));

        // Update CWP
        cpu.CWP = newCWP;
        RegisterAccess.UpdateWindowBase(ref cpu);

        // Sync ICC
        RegisterAccess.SyncICCFromPSR(ref cpu);
    }

    // ── RDWIM (privileged) ──────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x2A, Mnemonic = "RDWIM")]
    internal static void OpRDWIM(ref CpuState cpu, uint instr)
    {
        if (!RegisterAccess.IsSupervisor(ref cpu))
        {
            ExceptionHandling.PrivilegedInstruction(ref cpu);
            return;
        }

        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), cpu.WIM);
    }

    // ── WRWIM (privileged) ──────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x32, Mnemonic = "WRWIM")]
    internal static void OpWRWIM(ref CpuState cpu, uint instr)
    {
        if (!RegisterAccess.IsSupervisor(ref cpu))
        {
            ExceptionHandling.PrivilegedInstruction(ref cpu);
            return;
        }

        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        cpu.WIM = (src1 ^ src2) & ((1u << cpu.NWindows) - 1);
    }

    // ── RDTBR (privileged) ──────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x2B, Mnemonic = "RDTBR")]
    internal static void OpRDTBR(ref CpuState cpu, uint instr)
    {
        if (!RegisterAccess.IsSupervisor(ref cpu))
        {
            ExceptionHandling.PrivilegedInstruction(ref cpu);
            return;
        }

        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), cpu.TBR);
    }

    // ── WRTBR (privileged) ──────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x33, Mnemonic = "WRTBR")]
    internal static void OpWRTBR(ref CpuState cpu, uint instr)
    {
        if (!RegisterAccess.IsSupervisor(ref cpu))
        {
            ExceptionHandling.PrivilegedInstruction(ref cpu);
            return;
        }

        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        // Only TBA field (bits 31-12) is writable; TT (bits 11-4) is preserved from old TBR
        cpu.TBR = ((src1 ^ src2) & 0xFFFFF000) | (cpu.TBR & 0x00000FF0);
    }
}
