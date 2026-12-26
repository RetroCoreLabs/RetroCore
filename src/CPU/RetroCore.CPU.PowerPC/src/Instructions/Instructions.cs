// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// PowerPC instruction handlers. All methods are static, taking ref CpuState.
/// Partial class split across multiple files by category.
/// </summary>
internal static partial class Instructions
{
    /// <summary>Illegal/unimplemented instruction handler.</summary>
    internal static void OpILLEGAL(ref CpuState cpu, uint instr)
    {
        ExceptionHandling.ProgramException(ref cpu);
    }
}
