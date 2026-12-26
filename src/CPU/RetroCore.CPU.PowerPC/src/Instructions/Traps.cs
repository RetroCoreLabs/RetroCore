// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Trap, RFI, and MSR manipulation instructions.
/// </summary>
internal static partial class Instructions
{
    // ── RFI (opcode 19/50): Return from interrupt ─────────────────────────
    // Restores MSR from SRR1, PC from SRR0
    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 50, Mnemonic = "RFI", Form = InstructionForm.XL)]
    internal static void OpRFI(ref CpuState cpu, uint instr)
    {
        // MSR bits restored from SRR1 (implementation-dependent which bits)
        // Typically all bits except reserved ones
        cpu.MSR = cpu.SRR1;
        cpu.PC = cpu.SRR0 & 0xFFFFFFFC; // Aligned to word boundary
#if CYCLE_ACCURATE
        cpu.Cycles += 3;
#endif
    }

    // ── MTMSR (opcode 31/146): Move to MSR ────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 146, Mnemonic = "MTMSR", Form = InstructionForm.X)]
    internal static void OpMTMSR(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        cpu.MSR = RegisterAccess.ReadGPR(ref cpu, rs);
#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }

    // ── TW (opcode 31/4): Trap Word ───────────────────────────────────────
    // Compares RA with RB using conditions specified by TO field.
    // If any enabled condition is true, take Program exception.
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 4, Mnemonic = "TW", Form = InstructionForm.X)]
    internal static void OpTW(ref CpuState cpu, uint instr)
    {
        int to = FieldExtract.RT(instr); // TO field in bits 6-10
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        int a = (int)RegisterAccess.ReadGPR(ref cpu, ra);
        int b = (int)RegisterAccess.ReadGPR(ref cpu, rb);

        bool trap = false;
        if ((to & 0x10) != 0 && a < b) trap = true;   // LT (signed)
        if ((to & 0x08) != 0 && a > b) trap = true;   // GT (signed)
        if ((to & 0x04) != 0 && a == b) trap = true;   // EQ
        if ((to & 0x02) != 0 && (uint)a < (uint)b) trap = true; // LLT (unsigned)
        if ((to & 0x01) != 0 && (uint)a > (uint)b) trap = true; // LGT (unsigned)

        if (trap)
        {
            cpu.PC = cpu.PPC; // Point to faulting instruction
            ExceptionHandling.RaiseException(ref cpu, 0x00700);
        }
    }

    // ── TWI (opcode 3): Trap Word Immediate ───────────────────────────────
    [Opcode(PrimaryOpcode = 3, Mnemonic = "TWI", Form = InstructionForm.D)]
    internal static void OpTWI(ref CpuState cpu, uint instr)
    {
        int to = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int simm = FieldExtract.SIMM(instr);
        int a = (int)RegisterAccess.ReadGPR(ref cpu, ra);

        bool trap = false;
        if ((to & 0x10) != 0 && a < simm) trap = true;
        if ((to & 0x08) != 0 && a > simm) trap = true;
        if ((to & 0x04) != 0 && a == simm) trap = true;
        if ((to & 0x02) != 0 && (uint)a < (uint)simm) trap = true;
        if ((to & 0x01) != 0 && (uint)a > (uint)simm) trap = true;

        if (trap)
        {
            cpu.PC = cpu.PPC;
            ExceptionHandling.RaiseException(ref cpu, 0x00700);
        }
    }
}
