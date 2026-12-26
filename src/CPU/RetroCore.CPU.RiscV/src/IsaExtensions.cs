//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.RiscV;

/// <summary>
/// RISC-V instruction-set extensions, one flag each.
/// </summary>
/// <remarks>
/// <para>
/// The decode table, <c>misa</c> and the set of CSRs that exist all come from the same flags:
/// <see cref="RiscVInstructionset"/> builds a table with only the enabled extensions'
/// instructions, so a disabled one costs nothing per instruction and its encodings are illegal.
/// </para>
/// <para>
/// The base integer set I and Zicsr are always present and have no flag: there is no E base,
/// and machine mode cannot work without CSRs.
/// </para>
/// <para>
/// Only the flags in <see cref="Implemented"/> can be enabled today. The CPU constructor throws
/// for any other, so a CPU never runs without an extension it was asked for.
/// </para>
/// </remarks>
[Flags]
public enum IsaExtensions : ulong
{
    /// <summary>
    /// Only the base: I and Zicsr.
    /// </summary>
    None = 0,

    /// <summary>
    /// M — integer multiply and divide.
    /// </summary>
    M = 1ul << 0,

    /// <summary>
    /// A — atomics: LR/SC (Zalrsc) and the AMOs (Zaamo).
    /// </summary>
    A = 1ul << 1,

    /// <summary>
    /// C — 16-bit compressed instructions.
    /// </summary>
    /// <remarks>
    /// Without F and D, the floating-point loads and stores (C.FLW, C.FLD and their kin) are illegal.
    /// </remarks>
    C = 1ul << 2,

    /// <summary>
    /// F — single-precision floating point: f0-f31, fcsr, mstatus.FS, arithmetic through
    /// Common.SoftFloat.
    /// </summary>
    F = 1ul << 3,

    /// <summary>
    /// D — double-precision floating point. Needs F: the CPU constructor throws for D without F.
    /// </summary>
    D = 1ul << 4,

    /// <summary>
    /// Zifencei — FENCE.I.
    /// </summary>
    Zifencei = 1ul << 5,

    /// <summary>
    /// Zicntr — the cycle, time and instret CSRs (and their high halves on RV32).
    /// </summary>
    /// <remarks>
    /// mcycle and minstret are machine CSRs and exist without it. time also needs a platform timer.
    /// </remarks>
    Zicntr = 1ul << 6,

    /// <summary>
    /// Zihpm — the hpmcounter3-31 CSRs, read-only views of mhpmcounter3-31. On this hart no event
    /// can be selected, so no counter counts, which the spec allows; <see cref="CpuRiscV.HpmCounters"/>
    /// sets how many of them hold what software writes, the others read 0.
    /// </summary>
    Zihpm = 1ul << 7,

    /// <summary>
    /// Zba — address-generation bit manipulation (sh1add and kin; add.uw and the .uw forms on RV64).
    /// </summary>
    Zba = 1ul << 8,

    /// <summary>
    /// Zbb — basic bit manipulation: andn/orn/xnor, clz/ctz/cpop, min/max, sext/zext, rotates, orc.b, rev8.
    /// </summary>
    Zbb = 1ul << 9,

    /// <summary>
    /// Zbc — carry-less multiply. Not implemented.
    /// </summary>
    Zbc = 1ul << 10,

    /// <summary>
    /// Zbs — single-bit instructions: bclr, bext, binv, bset and their immediate forms.
    /// </summary>
    Zbs = 1ul << 11,

    /// <summary>
    /// Zicond — integer conditional operations. Not implemented.
    /// </summary>
    Zicond = 1ul << 12,

    /// <summary>
    /// Zicbom — cache-block management. Not implemented.
    /// </summary>
    Zicbom = 1ul << 13,

    /// <summary>
    /// Zicboz — cache-block zero. Not implemented.
    /// </summary>
    Zicboz = 1ul << 14,

    /// <summary>
    /// Sstc — supervisor timer compare: the stimecmp CSR drives STIP once menvcfg.STCE is set.
    /// Needs S.
    /// </summary>
    Sstc = 1ul << 15,

    /// <summary>
    /// Svinval — fine-grained address-translation cache invalidation. Not implemented.
    /// </summary>
    Svinval = 1ul << 16,

    /// <summary>
    /// Zfh — half-precision floating point. Not implemented.
    /// </summary>
    Zfh = 1ul << 17,

    /// <summary>
    /// V — vector. Not implemented.
    /// </summary>
    V = 1ul << 18,

    /// <summary>
    /// H — hypervisor. Not implemented.
    /// </summary>
    H = 1ul << 19,

    /// <summary>
    /// S — supervisor mode: the S-mode CSRs, trap delegation, SRET and SFENCE.VMA.
    /// </summary>
    /// <remarks>
    /// A privilege mode, not an instruction set, but misa names it with a letter the same way.
    /// Without it the hart has M- and U-mode only.
    /// </remarks>
    S = 1ul << 20,

    /// <summary>
    /// The flags this CPU can enable today.
    /// </summary>
    Implemented = M | A | C | S | F | D | Zifencei | Zicntr | Zihpm | Zba | Zbb | Zbs | Sstc,

    /// <summary>
    /// Every flag, so the disassembler can name any encoding it sees.
    /// </summary>
    All = M | A | C | S | F | D | Zifencei | Zicntr | Zihpm | Zba | Zbb | Zbc | Zbs | Zicond
        | Zicbom | Zicboz | Sstc | Svinval | Zfh | V | H,
}
