//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

/// <summary>
/// SPARC instruction handlers. All methods are static, taking ref CpuState.
/// Partial class split across multiple files by category.
/// </summary>
internal static partial class Instructions
{
    /// <summary>Illegal/unimplemented instruction handler.</summary>
    internal static void OpILLEGAL(ref CpuState cpu, uint instr)
    {
        ExceptionHandling.IllegalInstruction(ref cpu);
    }

    /// <summary>CALL instruction (Format 1, op=01). Saves PC to o7, jumps to PC + disp30*4.</summary>
    internal static void OpCALL(ref CpuState cpu, uint instr)
    {
        uint target = cpu.PC + (uint)FieldExtract.Disp30(instr);

        // Save return address (current PC) to %o7
        RegisterAccess.WriteReg(ref cpu, 15, cpu.PC); // o7 = r15

        // Branch: set PC = nPC, nPC = target (delay slot will execute first)
        uint callerPc = cpu.PC;
        cpu.PC = cpu.NPC;
        cpu.NPC = target;
        cpu.Owner?.ReportCall(callerPc, target);

#if CYCLE_ACCURATE
        cpu.Cycles += 1;
#endif
    }
}
