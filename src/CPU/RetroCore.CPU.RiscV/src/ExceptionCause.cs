//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.RiscV;

/// <summary>
/// Synchronous exception cause codes per the RISC-V Privileged ISA spec
/// §3.1.15 ("Machine Cause Register (mcause)"). Bit 31 of <c>mcause</c>
/// distinguishes interrupts (1) from exceptions (0); the values here are the
/// low 31 bits, so handlers OR <c>0x80000000u</c> with the interrupt cause
/// before writing <c>mcause</c>.
/// </summary>
public enum ExceptionCause : uint
{
    /// <summary>Instruction address misaligned (cause 0).</summary>
    InstructionAddressMisaligned = 0,
    /// <summary>Instruction access fault (cause 1).</summary>
    InstructionAccessFault = 1,
    /// <summary>Illegal instruction (cause 2).</summary>
    IllegalInstruction = 2,
    /// <summary>Breakpoint (EBREAK) (cause 3).</summary>
    Breakpoint = 3,
    /// <summary>Load address misaligned (cause 4).</summary>
    LoadAddressMisaligned = 4,
    /// <summary>Load access fault (cause 5).</summary>
    LoadAccessFault = 5,
    /// <summary>Store / AMO address misaligned (cause 6).</summary>
    StoreAddressMisaligned = 6,
    /// <summary>Store / AMO access fault (cause 7).</summary>
    StoreAccessFault = 7,
    /// <summary>Environment call from U-mode (cause 8).</summary>
    EnvironmentCallFromUMode = 8,
    /// <summary>Environment call from S-mode (cause 9).</summary>
    EnvironmentCallFromSMode = 9,
    /// <summary>Environment call from M-mode (cause 11).</summary>
    EnvironmentCallFromMMode = 11,
    /// <summary>Instruction page fault (cause 12).</summary>
    InstructionPageFault = 12,
    /// <summary>Load page fault (cause 13).</summary>
    LoadPageFault = 13,
    /// <summary>Store / AMO page fault (cause 15).</summary>
    StorePageFault = 15,
}
