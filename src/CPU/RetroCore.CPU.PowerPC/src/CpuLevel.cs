// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.PowerPC;

/// <summary>PowerPC CPU variant — selects which instruction subset and feature flags are enabled at registration time.</summary>
public enum CpuLevel
{
    /// <summary>PowerPC 601 (1992) — first PowerPC, hybrid POWER + PowerPC instruction set.</summary>
    PPC601 = 0,
    /// <summary>PowerPC 603 (1994) — low-power desktop, no L2 cache controller.</summary>
    PPC603 = 1,
    /// <summary>PowerPC 604 (1994) — superscalar workstation chip, larger caches than 603.</summary>
    PPC604 = 2,
    /// <summary>PowerPC G3 750 (1997) — Apple "G3", first to use backside L2 cache.</summary>
    G3_750 = 3,
    /// <summary>PowerPC G4 7400 (1999) — adds AltiVec / VMX SIMD unit.</summary>
    G4_7400 = 4,
    /// <summary>PowerPC G4 7450 (2001) — deeper pipeline, on-chip L2, faster AltiVec.</summary>
    G4_7450 = 5,
}

/// <summary>PowerPC instruction encoding form, as defined in the architecture manual.</summary>
/// <remarks>Each form specifies a fixed bit layout for opcode, registers, and operands. Used by the disassembler and decode tables.</remarks>
public enum InstructionForm
{
    /// <summary>I-form: branch instructions with a 24-bit signed immediate target (e.g. <c>b</c>, <c>bl</c>).</summary>
    I,
    /// <summary>B-form: conditional branches with a 14-bit signed displacement (e.g. <c>bc</c>).</summary>
    B,
    /// <summary>D-form: register + 16-bit signed immediate (e.g. <c>addi</c>, <c>lwz</c>, <c>stw</c>).</summary>
    D,
    /// <summary>DS-form: register + 14-bit signed displacement, low two bits zero (64-bit load/store).</summary>
    DS,
    /// <summary>X-form: three-register operand encoding with a 10-bit secondary opcode.</summary>
    X,
    /// <summary>XL-form: extended branch / system instructions encoded against the link/condition register (e.g. <c>blr</c>, <c>mtcrf</c>).</summary>
    XL,
    /// <summary>XO-form: extended-opcode arithmetic (e.g. <c>add</c>, <c>subf</c>, <c>mullw</c>).</summary>
    XO,
    /// <summary>XFX-form: move to / from special-purpose register (e.g. <c>mtspr</c>, <c>mfspr</c>).</summary>
    XFX,
    /// <summary>XFL-form: move to FPSCR fields.</summary>
    XFL,
    /// <summary>A-form: floating-point three-source instructions (e.g. <c>fmadd</c>).</summary>
    A,
    /// <summary>M-form: rotate-and-mask instructions (e.g. <c>rlwinm</c>).</summary>
    M,
    /// <summary>SC-form: system call (<c>sc</c>).</summary>
    SC,
    /// <summary>VX-form: AltiVec / VMX vector instructions (no Rc, no OE).</summary>
    VX,
    /// <summary>VA-form: AltiVec four-source vector instructions (e.g. <c>vmaddfp</c>).</summary>
    VA,
    /// <summary>VXR-form: AltiVec vector compare instructions, sets the CR6 record bit.</summary>
    VXR,
}
