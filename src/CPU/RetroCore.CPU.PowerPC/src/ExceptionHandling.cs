// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// PowerPC exception/interrupt processing.
/// </summary>
internal static class ExceptionHandling
{
    /// <summary>
    /// Raise a PowerPC exception at the given vector offset.
    /// Saves PC to SRR0, MSR to SRR1, enters supervisor mode.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void RaiseException(ref CpuState cpu, uint vector)
    {
        cpu.SRR0 = cpu.PC;
        cpu.SRR1 = cpu.MSR;

        // Enter supervisor mode, disable interrupts and translation
        // Clear: EE (bit 15), PR (bit 14), IR (bit 5), DR (bit 4), RI (bit 1)
        cpu.MSR &= ~(0x0000C032u); // Clear PR, EE, IR, DR, RI
        cpu.MSR &= ~(0x00008000u); // Clear EE (External interrupt enable)

        cpu.PC = vector;

#if CYCLE_ACCURATE
        cpu.Cycles += 3; // Exception overhead
#endif
    }

    /// <summary>
    /// System call exception (SC instruction) at vector 0xC00.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SystemCall(ref CpuState cpu)
    {
        RaiseException(ref cpu, 0x00C00);
    }

    /// <summary>
    /// Program exception at vector 0x700 (illegal instruction, privilege violation, trap).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ProgramException(ref CpuState cpu)
    {
        cpu.PC = cpu.PPC; // Point to the faulting instruction
        RaiseException(ref cpu, 0x00700);
    }
}
