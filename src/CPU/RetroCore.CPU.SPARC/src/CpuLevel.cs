//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

/// <summary>
/// SPARC CPU variant level for feature gating.
/// </summary>
public enum CpuLevel
{
    /// <summary>Fujitsu MB86900, SPARC v7, 7 register windows (SPARCstation 1)</summary>
    MB86900 = 0,

    /// <summary>Cypress CY7C601, SPARC v8, 8 register windows (SPARCstation 2)</summary>
    CY7C601 = 1,

    /// <summary>Sun STP1030, UltraSPARC I, SPARC v9 64-bit (Ultra-1)</summary>
    STP1030 = 2,

    /// <summary>Sun STP1031, UltraSPARC II, SPARC v9 64-bit (Ultra-1)</summary>
    STP1031 = 3,
}

/// <summary>
/// SPARC instruction format.
/// </summary>
public enum InstructionFormat
{
    /// <summary>Format 1: CALL (op=01)</summary>
    Format1_Call,

    /// <summary>Format 2: Branch/SETHI (op=00)</summary>
    Format2_Branch,

    /// <summary>Format 3a: ALU (op=10)</summary>
    Format3_ALU,

    /// <summary>Format 3b: Memory (op=11)</summary>
    Format3_Memory,
}
