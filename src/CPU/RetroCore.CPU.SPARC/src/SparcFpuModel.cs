//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Which floating-point unit executes the FPops, FP loads and stores, FBfcc and STDFQ.
/// </summary>
/// <remarks>
/// The FPU is a separate part on most SPARC boards, and the V8 architecture leaves several
/// things to it: the NaN it returns, which instructions it implements, how deep its deferred
/// trap queue is, and its FSR version number. A machine selects the FPU on its board.
/// </remarks>
public enum SparcFpuModel
{
    /// <summary>
    /// The original path: each FPop computes its result with a host float or double.
    /// </summary>
    /// <remarks>
    /// It keeps no IEEE exceptions (cexc, aexc, TEM and ftt are never touched), always rounds
    /// to nearest, returns the host's NaN, and STDFQ stores nothing. BUGS.md lists it.
    /// </remarks>
    HostFloat = 0,

    /// <summary>
    /// The FPU of the TI TMS390S10 microSPARC (the Meiko design), as the microSPARC Reference
    /// Guide section 3.0 describes it.
    /// </summary>
    /// <remarks>
    /// Software IEEE 754 arithmetic in all four rounding directions with the five exceptions,
    /// the microSPARC NaN results (Figures 3.1 and 3.2), fsmuld and quad precision trapping as
    /// unimplemented, a 1-entry deferred trap queue with the three states of section 3.0.3,
    /// and FSR version 4 (Table 3.0).
    /// </remarks>
    MicroSparc = 1,

    /// <summary>
    /// The FPU of the microSPARC-II (Swift), as chapter 4 of the microSPARC-II User's Manual
    /// (Rev 1.1, July 1994) describes it.
    /// </summary>
    /// <remarks>
    /// It is the Meiko core again, and the manual gives the same rules as for
    /// <see cref="MicroSparc"/>: the NaN results of Figures 4.8 and 4.9 match Figures 3.1 and
    /// 3.2 of the microSPARC guide cell for cell, ME_NaN is the same, the three FPU states of
    /// section 4.4 are the same, FSR version is 4 (Table 6, page 59), and quad precision traps
    /// as unimplemented. Two differences:
    ///  - FsMULd is executed in hardware (4.1), but it is the one FPop that "could" end
    ///    unfinished, and the manual does not say for which operands. The model throws on it.
    ///  - The deferred trap queue has 3 entries (4.4). The model finishes each FPop before the
    ///    next instruction, so the queue never holds more than the FPop that raised the
    ///    exception, as with the 1-entry queue.
    /// </remarks>
    MicroSparc2 = 2,

    /// <summary>
    /// The Cypress CY7C602, the FPU that belongs to the CY7C601 processor, as chapter 3 of the
    /// Cypress SPARC RISC User's Guide (February 1990) describes it.
    /// </summary>
    /// <remarks>
    /// The same three states and deferred trap as <see cref="MicroSparc"/>. Different: an FPop
    /// with a denormalized or NaN operand or a denormalized result, and a conversion to integer
    /// that overflows, traps as unfinished for software to do (page 3-22); it never raises
    /// underflow; the NS bit turns denormalized numbers into zero (page 3-14); FSR version 3.
    /// </remarks>
    Cy7C602 = 3,

    /// <summary>
    /// The FPU of the SuperSPARC (TMS390Z50), as section 4.6 (pages 65 to 68) of the Viking User
    /// Documentation (Sun 800-4510-02) describes it.
    /// </summary>
    /// <remarks>
    /// The same deferred trap as <see cref="MicroSparc"/>. Different: every NaN result is one fixed
    /// value (Table 4-4) and a NaN converted to an integer gives 0 (4.6.2.1); underflow is looked
    /// for after rounding (4.6.2.3); FsMULd is built (4.6.6); a sequence_error traps at the
    /// instruction that causes it (4.6.4); STDFQ outside exception mode stores the last completed
    /// FPop without a trap (4.6.3); LDFSR loads NS, which has no effect (4.6.5); FSR version 0.
    /// </remarks>
    SuperSparc = 4,
}
