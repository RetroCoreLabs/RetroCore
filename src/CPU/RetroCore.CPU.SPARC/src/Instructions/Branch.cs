//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

internal static partial class Instructions
{
    // ── SETHI / NOP (op=00, op2=100) ────────────────────────────────

    // ── UNIMP (op=00, op2=000): Unimplemented instruction ──────────

    [Opcode(Op = 0, Op3 = 0x0, Mnemonic = "UNIMP", Format = InstructionFormat.Format2_Branch)]
    internal static void OpUNIMP(ref CpuState cpu, uint instr)
    {
        ExceptionHandling.IllegalInstruction(ref cpu);
    }

    // ── CBccc (op=00, op2=111): Branch on Coprocessor condition codes ──

    [Opcode(Op = 0, Op3 = 0x7, Mnemonic = "CBccc", Format = InstructionFormat.Format2_Branch)]
    internal static void OpCBccc(ref CpuState cpu, uint instr)
    {
        // No coprocessor is present: cp_disabled (SPARC V8 B.23 trap list and Appendix C
        // dispatch_instruction; L64801 data sheet Table 2.2 coprocessor footnote).
        ExceptionHandling.CpDisabled(ref cpu);
    }

    // ── SETHI / NOP (op=00, op2=100) ────────────────────────────────

    [Opcode(Op = 0, Op3 = 0x4, Mnemonic = "SETHI", Format = InstructionFormat.Format2_Branch)]
    internal static void OpSETHI(ref CpuState cpu, uint instr)
    {
        int rd = FieldExtract.RD(instr);
        uint imm22 = FieldExtract.Imm22(instr);

        // NOP: rd=0 and imm22=0
        if (rd == 0 && imm22 == 0) return;

        // SETHI: rd = imm22 << 10
        RegisterAccess.WriteReg(ref cpu, rd, imm22 << 10);
    }

    // ── Bicc (op=00, op2=010): Branch on integer condition codes ────

    [Opcode(Op = 0, Op3 = 0x2, Mnemonic = "Bicc", Format = InstructionFormat.Format2_Branch)]
    internal static void OpBicc(ref CpuState cpu, uint instr)
    {
        int cond = FieldExtract.Cond(instr);
        int annul = FieldExtract.Annul(instr);
        int disp = FieldExtract.Disp22(instr);

        bool taken = ConditionCodes.EvaluateICC(ref cpu, cond);

        if (taken)
        {
            uint target = cpu.PC + (uint)disp;
            cpu.PC = cpu.NPC;
            cpu.NPC = target;

            // BA,a: annul the delay slot when taken (unconditional annul)
            if (annul != 0 && cond == ConditionCodes.COND_A)
            {
                cpu.Annulled = 1;
            }
        }
        else
        {
            // Branch not taken
            if (annul != 0)
            {
                // Annul the delay slot instruction
                cpu.Annulled = 1;
            }
            // Normal sequential advance (handled by caller)
        }

#if CYCLE_ACCURATE
        cpu.Cycles += taken ? 2 : 1;
#endif
    }

    // ── FBfcc (op=00, op2=110): Branch on FP condition codes ────────

    [Opcode(Op = 0, Op3 = 0x6, Mnemonic = "FBfcc", Format = InstructionFormat.Format2_Branch)]
    internal static void OpFBfcc(ref CpuState cpu, uint instr)
    {
        // Check FPU enabled
        if (cpu.Version < 9 && (cpu.PSR & CpuState.PSR_EF) == 0)
        {
            ExceptionHandling.FPDisabled(ref cpu);
            return;
        }

        // A microSPARC FPU with a deferred trap pending takes it here: FBfcc counts as a
        // floating-point instruction (microSPARC Reference Guide 3.0.3).
        if (cpu.FpuModel != (int)SparcFpuModel.HostFloat && !SparcFpu.BeginStoreOrBranch(ref cpu))
        {
            return;
        }

        int cond = FieldExtract.Cond(instr);
        int annul = FieldExtract.Annul(instr);
        int disp = FieldExtract.Disp22(instr);

        bool taken = ConditionCodes.EvaluateFCC(ref cpu, cond);

        if (taken)
        {
            uint target = cpu.PC + (uint)disp;
            cpu.PC = cpu.NPC;
            cpu.NPC = target;

            // FBA,a: annul delay slot when taken (like BA,a for integer branches)
            if (annul != 0 && cond == 8) // cond=8 is FBA (always)
            {
                cpu.Annulled = 1;
            }
        }
        else
        {
            if (annul != 0)
            {
                cpu.Annulled = 1;
            }
        }
    }

    // ── JMPL (op=10, op3=111000): Jump and Link ─────────────────────

    [Opcode(Op = 2, Op3 = 0x38, Mnemonic = "JMPL")]
    internal static void OpJMPL(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint target = src1 + src2;

        // Check alignment
        if ((target & 0x3) != 0)
        {
            ExceptionHandling.MemAddressNotAligned(ref cpu);
            return;
        }

        // Save return address to rd
        uint callerPc = cpu.PC;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), callerPc);

        // Branch to target
        cpu.PC = cpu.NPC;
        cpu.NPC = target;

        // Which jumps are calls and returns: SPARC Architecture Manual Version 8, Table A-1.
        if (SPARCCpu.IsCall(instr)) cpu.Owner?.ReportCall(callerPc, target);
        else if (SPARCCpu.IsReturn(instr)) cpu.Owner?.ReportReturn(instr, target);

#if CYCLE_ACCURATE
        cpu.Cycles += 2;
#endif
    }

    // ── RETT (op=10, op3=111001): Return from Trap ──────────────────

    [Opcode(Op = 2, Op3 = 0x39, Mnemonic = "RETT")]
    internal static void OpRETT(ref CpuState cpu, uint instr)
    {
        if (cpu.Version < 9)
        {
            // v7/v8 RETT trap priority per SPARC v8 spec:
            // 1. If ET=1 and S=0: privileged_instruction
            // 2. If ET=1 and S=1: illegal_instruction (RETT only valid with traps disabled)
            // 3. If ET=0 and S=0: error_mode (halt)
            bool et = (cpu.PSR & CpuState.PSR_ET) != 0;
            bool s = (cpu.PSR & CpuState.PSR_S) != 0;

            if (et && !s)
            {
                ExceptionHandling.PrivilegedInstruction(ref cpu);
                return;
            }
            if (et && s)
            {
                ExceptionHandling.IllegalInstruction(ref cpu);
                return;
            }
            if (!et && !s)
            {
                // Error mode - halt
                cpu.HaltedFlag = 1;
                return;
            }
            // ET=0 and S=1: proceed normally
        }
        else
        {
            // v9: RETT replaced by DONE/RETRY
            if (!RegisterAccess.IsSupervisor(ref cpu))
            {
                ExceptionHandling.PrivilegedInstruction(ref cpu);
                return;
            }
        }

        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint target = src1 + src2;

        // Check alignment
        if ((target & 0x3) != 0)
        {
            ExceptionHandling.MemAddressNotAligned(ref cpu);
            return;
        }

        // Restore CWP (increment, wrapping)
        int newCWP = (cpu.CWP + 1) % cpu.NWindows;

        // Check for window underflow
        if ((cpu.WIM & (1u << newCWP)) != 0)
        {
            ExceptionHandling.WindowUnderflow(ref cpu);
            return;
        }

        cpu.CWP = newCWP;
        cpu.PSR = (cpu.PSR & ~CpuState.PSR_CWP) | (uint)newCWP;
        RegisterAccess.UpdateWindowBase(ref cpu);

        // Restore supervisor/user mode from PS
        if ((cpu.PSR & CpuState.PSR_PS) != 0)
            cpu.PSR |= CpuState.PSR_S;
        else
            cpu.PSR &= ~CpuState.PSR_S;

        // Enable traps
        cpu.PSR |= CpuState.PSR_ET;

        // Jump to target
        cpu.PC = cpu.NPC;
        cpu.NPC = target;

        // RETT stands in the delay slot of the handler's JMPL, so what runs next is where that jumps.
        cpu.Owner?.CallStack?.OnReturn(cpu.PC);

#if CYCLE_ACCURATE
        cpu.Cycles += 2;
#endif
    }

    // ── Ticc (op=10, op3=111010): Trap on integer condition codes ────

    [Opcode(Op = 2, Op3 = 0x3A, Mnemonic = "Ticc")]
    internal static void OpTicc(ref CpuState cpu, uint instr)
    {
        int cond = FieldExtract.RD(instr) & 0xF;

        if (ConditionCodes.EvaluateICC(ref cpu, cond))
        {
            uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
            uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
            int trapNum = (int)((src1 + src2) & 0x7F);
            if (cpu.Version < 9)
                ExceptionHandling.SoftwareTrap32(ref cpu, trapNum);
            else
                ExceptionHandling.SoftwareTrap64(ref cpu, trapNum);
        }
    }

    // ── FLUSH (op=10, op3=111011): Flush instruction memory ─────────

    [Opcode(Op = 2, Op3 = 0x3B, Mnemonic = "FLUSH")]
    internal static void OpFLUSH(ref CpuState cpu, uint instr)
    {
        // Nothing to flush unless the machine models an instruction cache.
        CpuState.InstructionFlush? flush = cpu.FlushHandler;
        if (flush != null)
        {
            uint address = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr)) + FieldExtract.GetOperand2(ref cpu, instr);
            flush(address);
        }
    }

    // ── SAVE / RESTORE ──────────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x3C, Mnemonic = "SAVE")]
    internal static void OpSAVE(ref CpuState cpu, uint instr)
    {
        if (cpu.Version >= 9)
        {
            Save_v9(ref cpu, instr);
            return;
        }

        // Read source operands BEFORE changing the window
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 + src2;

        // Decrement CWP
        int newCWP = (cpu.CWP - 1 + cpu.NWindows) % cpu.NWindows;

        // Check for window overflow (WIM bit for new window is set)
        if ((cpu.WIM & (1u << newCWP)) != 0)
        {
            ExceptionHandling.WindowOverflow(ref cpu);
            return;
        }

        cpu.CWP = newCWP;
        cpu.PSR = (cpu.PSR & ~CpuState.PSR_CWP) | (uint)newCWP;
        RegisterAccess.UpdateWindowBase(ref cpu);

        // Write result to rd in the NEW window
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
    }

    [Opcode(Op = 2, Op3 = 0x3D, Mnemonic = "RESTORE")]
    internal static void OpRESTORE(ref CpuState cpu, uint instr)
    {
        if (cpu.Version >= 9)
        {
            Restore_v9(ref cpu, instr);
            return;
        }

        // Read source operands BEFORE changing the window
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 + src2;

        // Increment CWP
        int newCWP = (cpu.CWP + 1) % cpu.NWindows;

        // Check for window underflow
        if ((cpu.WIM & (1u << newCWP)) != 0)
        {
            ExceptionHandling.WindowUnderflow(ref cpu);
            return;
        }

        cpu.CWP = newCWP;
        cpu.PSR = (cpu.PSR & ~CpuState.PSR_CWP) | (uint)newCWP;
        RegisterAccess.UpdateWindowBase(ref cpu);

        // Write result to rd in the NEW window
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
    }
}
