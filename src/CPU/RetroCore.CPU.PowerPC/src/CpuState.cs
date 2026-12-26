// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using RetroCore.Abstractions;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Mutable PowerPC CPU state. Passed by ref for zero-allocation hot path.
/// All fields are public for direct access - no properties on the hot path.
/// </summary>
public struct CpuState
{
    // ── General Purpose Registers (contiguous for Unsafe.Add) ──────────────
    // Declared in numeric order so the 32 GPRs are memory-contiguous and can be
    // indexed at runtime via Unsafe.Add(ref GPR0, n) on the hot path.
    /// <summary>
    /// General-purpose register 0 (r0). 32-bit integer register; in many instruction forms r0 reads as the literal value 0 rather than the register contents.
    /// </summary>
    public uint GPR0;
    /// <summary>
    /// General-purpose register 1 (r1). 32-bit integer register; by software convention this is the stack pointer.
    /// </summary>
    public uint GPR1;
    /// <summary>
    /// General-purpose register 2 (r2). 32-bit integer register; by software convention this is the TOC / small-data base pointer.
    /// </summary>
    public uint GPR2;
    /// <summary>
    /// General-purpose register 3 (r3). 32-bit integer register; first argument / primary return value by ABI convention.
    /// </summary>
    public uint GPR3;
    /// <summary>
    /// General-purpose register 4 (r4). 32-bit integer register.
    /// </summary>
    public uint GPR4;
    /// <summary>
    /// General-purpose register 5 (r5). 32-bit integer register.
    /// </summary>
    public uint GPR5;
    /// <summary>
    /// General-purpose register 6 (r6). 32-bit integer register.
    /// </summary>
    public uint GPR6;
    /// <summary>
    /// General-purpose register 7 (r7). 32-bit integer register.
    /// </summary>
    public uint GPR7;
    /// <summary>
    /// General-purpose register 8 (r8). 32-bit integer register.
    /// </summary>
    public uint GPR8;
    /// <summary>
    /// General-purpose register 9 (r9). 32-bit integer register.
    /// </summary>
    public uint GPR9;
    /// <summary>
    /// General-purpose register 10 (r10). 32-bit integer register.
    /// </summary>
    public uint GPR10;
    /// <summary>
    /// General-purpose register 11 (r11). 32-bit integer register.
    /// </summary>
    public uint GPR11;
    /// <summary>
    /// General-purpose register 12 (r12). 32-bit integer register.
    /// </summary>
    public uint GPR12;
    /// <summary>
    /// General-purpose register 13 (r13). 32-bit integer register.
    /// </summary>
    public uint GPR13;
    /// <summary>
    /// General-purpose register 14 (r14). 32-bit integer register.
    /// </summary>
    public uint GPR14;
    /// <summary>
    /// General-purpose register 15 (r15). 32-bit integer register.
    /// </summary>
    public uint GPR15;
    /// <summary>
    /// General-purpose register 16 (r16). 32-bit integer register.
    /// </summary>
    public uint GPR16;
    /// <summary>
    /// General-purpose register 17 (r17). 32-bit integer register.
    /// </summary>
    public uint GPR17;
    /// <summary>
    /// General-purpose register 18 (r18). 32-bit integer register.
    /// </summary>
    public uint GPR18;
    /// <summary>
    /// General-purpose register 19 (r19). 32-bit integer register.
    /// </summary>
    public uint GPR19;
    /// <summary>
    /// General-purpose register 20 (r20). 32-bit integer register.
    /// </summary>
    public uint GPR20;
    /// <summary>
    /// General-purpose register 21 (r21). 32-bit integer register.
    /// </summary>
    public uint GPR21;
    /// <summary>
    /// General-purpose register 22 (r22). 32-bit integer register.
    /// </summary>
    public uint GPR22;
    /// <summary>
    /// General-purpose register 23 (r23). 32-bit integer register.
    /// </summary>
    public uint GPR23;
    /// <summary>
    /// General-purpose register 24 (r24). 32-bit integer register.
    /// </summary>
    public uint GPR24;
    /// <summary>
    /// General-purpose register 25 (r25). 32-bit integer register.
    /// </summary>
    public uint GPR25;
    /// <summary>
    /// General-purpose register 26 (r26). 32-bit integer register.
    /// </summary>
    public uint GPR26;
    /// <summary>
    /// General-purpose register 27 (r27). 32-bit integer register.
    /// </summary>
    public uint GPR27;
    /// <summary>
    /// General-purpose register 28 (r28). 32-bit integer register.
    /// </summary>
    public uint GPR28;
    /// <summary>
    /// General-purpose register 29 (r29). 32-bit integer register.
    /// </summary>
    public uint GPR29;
    /// <summary>
    /// General-purpose register 30 (r30). 32-bit integer register.
    /// </summary>
    public uint GPR30;
    /// <summary>
    /// General-purpose register 31 (r31). 32-bit integer register.
    /// </summary>
    public uint GPR31;

    // ── Floating-Point Registers (contiguous for Unsafe.Add) ───────────────
    // Stored as ulong for bit-exact access; use Unsafe.As<ulong,double> for FP ops
    /// <summary>
    /// Floating-point register 0 (f0). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR0;
    /// <summary>
    /// Floating-point register 1 (f1). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR1;
    /// <summary>
    /// Floating-point register 2 (f2). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR2;
    /// <summary>
    /// Floating-point register 3 (f3). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR3;
    /// <summary>
    /// Floating-point register 4 (f4). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR4;
    /// <summary>
    /// Floating-point register 5 (f5). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR5;
    /// <summary>
    /// Floating-point register 6 (f6). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR6;
    /// <summary>
    /// Floating-point register 7 (f7). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR7;
    /// <summary>
    /// Floating-point register 8 (f8). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR8;
    /// <summary>
    /// Floating-point register 9 (f9). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR9;
    /// <summary>
    /// Floating-point register 10 (f10). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR10;
    /// <summary>
    /// Floating-point register 11 (f11). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR11;
    /// <summary>
    /// Floating-point register 12 (f12). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR12;
    /// <summary>
    /// Floating-point register 13 (f13). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR13;
    /// <summary>
    /// Floating-point register 14 (f14). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR14;
    /// <summary>
    /// Floating-point register 15 (f15). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR15;
    /// <summary>
    /// Floating-point register 16 (f16). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR16;
    /// <summary>
    /// Floating-point register 17 (f17). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR17;
    /// <summary>
    /// Floating-point register 18 (f18). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR18;
    /// <summary>
    /// Floating-point register 19 (f19). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR19;
    /// <summary>
    /// Floating-point register 20 (f20). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR20;
    /// <summary>
    /// Floating-point register 21 (f21). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR21;
    /// <summary>
    /// Floating-point register 22 (f22). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR22;
    /// <summary>
    /// Floating-point register 23 (f23). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR23;
    /// <summary>
    /// Floating-point register 24 (f24). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR24;
    /// <summary>
    /// Floating-point register 25 (f25). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR25;
    /// <summary>
    /// Floating-point register 26 (f26). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR26;
    /// <summary>
    /// Floating-point register 27 (f27). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR27;
    /// <summary>
    /// Floating-point register 28 (f28). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR28;
    /// <summary>
    /// Floating-point register 29 (f29). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR29;
    /// <summary>
    /// Floating-point register 30 (f30). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR30;
    /// <summary>
    /// Floating-point register 31 (f31). Holds a 64-bit double-precision value, stored as raw bits in a <see langword="ulong"/> for bit-exact access.
    /// </summary>
    public ulong FPR31;

    // ── Program Counter ────────────────────────────────────────────────────
    /// <summary>
    /// Program counter — address of the instruction currently being fetched/executed.
    /// </summary>
    public uint PC;
    /// <summary>
    /// Previous program counter — address of the instruction executed before <see cref="PC"/>, retained to support exception handling.
    /// </summary>
    public uint PPC; // Previous PC (for exception handling)

    // ── Special Purpose Registers ──────────────────────────────────────────
    /// <summary>
    /// Link Register (SPR <c>0x08</c>) — holds the return address set by branch-and-link instructions and the target of <c>bclr</c> (branch to LR).
    /// </summary>
    public uint LR;     // Link Register (SPR 8)
    /// <summary>
    /// Count Register (SPR <c>0x09</c>) — loop counter decremented by branch-conditional forms, and the target of <c>bcctr</c> (branch to CTR).
    /// </summary>
    public uint CTR;    // Count Register (SPR 9)

    // ── Condition Register (8 x 4-bit fields) ─────────────────────────────
    /// <summary>
    /// Condition Register — eight 4-bit fields CR0..CR7, each holding the LT, GT, EQ and SO bits that record the result of the most recent compare or record-form (Rc=1) instruction.
    /// </summary>
    public uint CR;

    // ── XER: Fixed-point exception register ────────────────────────────────
    // Individual fields for branch-free access
    /// <summary>
    /// XER Summary Overflow (SO) bit — sticky flag that is set whenever OV is set and stays set until explicitly cleared. Non-zero means set.
    /// </summary>
    public int XER_SO;       // Summary Overflow (sticky) — non-zero = set
    /// <summary>
    /// XER Overflow (OV) bit — records signed overflow of the most recent OE=1 fixed-point instruction. Non-zero means set.
    /// </summary>
    public int XER_OV;       // Overflow (last OE=1 instruction)
    /// <summary>
    /// XER Carry (CA) bit — carry-out of the most recent carry-generating add/subtract or shift instruction. Non-zero means set.
    /// </summary>
    public int XER_CA;       // Carry
    /// <summary>
    /// XER byte count (bits 25-31) — number of bytes transferred by load/store string instructions such as <c>lswx</c>/<c>stswx</c>.
    /// </summary>
    public int XER_ByteCount; // String instruction byte count (bits 25-31)

    // ── FPSCR ──────────────────────────────────────────────────────────────
    /// <summary>
    /// Floating-Point Status and Control Register — holds the IEEE-754 exception status/sticky bits, the FP condition code (FPCC), enable bits and the rounding-mode control field.
    /// </summary>
    public uint FPSCR;

    // ── Machine State Register ─────────────────────────────────────────────
    /// <summary>
    /// Machine State Register — controls processor state including privilege (PR), external/decrementer interrupt enable (EE), instruction/data address translation (IR/DR) and the exception prefix (IP).
    /// </summary>
    public uint MSR;

    // ── Exception Registers ────────────────────────────────────────────────
    /// <summary>
    /// Save/Restore Register 0 (SPR <c>0x1A</c>) — on an exception it captures the PC to resume at; <c>rfi</c> restores the PC from it.
    /// </summary>
    public uint SRR0;   // Save/Restore Register 0 (exception PC)
    /// <summary>
    /// Save/Restore Register 1 (SPR <c>0x1B</c>) — on an exception it captures the relevant MSR bits; <c>rfi</c> restores the MSR from it.
    /// </summary>
    public uint SRR1;   // Save/Restore Register 1 (exception MSR)

    // ── Misc SPRs ──────────────────────────────────────────────────────────
    /// <summary>
    /// Special Purpose Register General 0 (SPRG0, SPR <c>0x110</c>) — scratch register reserved for operating-system / exception-handler use.
    /// </summary>
    public uint SPRG0;
    /// <summary>
    /// Special Purpose Register General 1 (SPRG1, SPR <c>0x111</c>) — scratch register reserved for operating-system / exception-handler use.
    /// </summary>
    public uint SPRG1;
    /// <summary>
    /// Special Purpose Register General 2 (SPRG2, SPR <c>0x112</c>) — scratch register reserved for operating-system / exception-handler use.
    /// </summary>
    public uint SPRG2;
    /// <summary>
    /// Special Purpose Register General 3 (SPRG3, SPR <c>0x113</c>) — scratch register reserved for operating-system / exception-handler use.
    /// </summary>
    public uint SPRG3;
    /// <summary>
    /// Storage Description Register 1 (SDR1, SPR <c>0x19</c>) — holds the physical base address and size mask of the hashed page table used by address translation.
    /// </summary>
    public uint SDR1;   // Page table base
    /// <summary>
    /// Time Base Lower (TBL) — low 32 bits of the 64-bit free-running time base counter.
    /// </summary>
    public uint TBL;    // Time Base Lower
    /// <summary>
    /// Time Base Upper (TBU) — high 32 bits of the 64-bit free-running time base counter.
    /// </summary>
    public uint TBU;    // Time Base Upper
    /// <summary>
    /// Processor Version Register (PVR, SPR <c>0x11F</c>) — read-only identifier giving the processor type and revision.
    /// </summary>
    public uint PVR;    // Processor Version Register (read-only)
    /// <summary>
    /// Decrementer (DEC, SPR <c>0x16</c>) — 32-bit counter that decrements with the time base and raises a decrementer interrupt when it passes through zero.
    /// </summary>
    public uint DEC;    // Decrementer
    /// <summary>
    /// Data Address Register (DAR, SPR <c>0x13</c>) — on a data storage / alignment exception it holds the effective address that caused the fault.
    /// </summary>
    public uint DAR;    // Data Address Register
    /// <summary>
    /// Data Storage Interrupt Status Register (DSISR, SPR <c>0x12</c>) — encodes the cause of the most recent data storage or alignment exception.
    /// </summary>
    public uint DSISR;  // Data Storage Interrupt Status

    // ── Execution State ────────────────────────────────────────────────────
    /// <summary>
    /// Instruction register — the raw 32-bit instruction word currently being decoded and executed.
    /// </summary>
    public uint IR;     // Current instruction word
    /// <summary>
    /// Special-flags bitmask used by the dispatch loop to signal pending asynchronous events (interrupt pending, decrementer, syscall, halt). See the <c>SPC_*</c> constants.
    /// </summary>
    public int SpcFlags; // Special flags (interrupt pending, halt, etc.)

    // ── Reservation (for lwarx/stwcx.) ─────────────────────────────────────
    /// <summary>
    /// Reservation address — effective address tagged by <c>lwarx</c> for the atomic read-modify-write pair; <c>stwcx.</c> only stores if this reservation is still valid.
    /// </summary>
    public uint ReservationAddr;
    /// <summary>
    /// Reservation valid flag — non-zero while a <c>lwarx</c> reservation is outstanding; cleared by a matching <c>stwcx.</c> or by an intervening write.
    /// </summary>
    public int ReservationValid; // non-zero = reservation active

    // ── Cycle Counting ─────────────────────────────────────────────────────
#if CYCLE_ACCURATE
    /// <summary>
    /// Cycle budget for the current dispatch step (cycle-accurate builds only).
    /// </summary>
    public int Cycles;
#endif
    /// <summary>
    /// Running total of CPU clock cycles executed since reset.
    /// </summary>
    public long TotalCycles;

    // ── CPU Level ──────────────────────────────────────────────────────────
    /// <summary>
    /// Architecture / model level being emulated, selecting which instructions and features are available.
    /// </summary>
    public CpuLevel Level;

    // ── System Bus (single heap reference - documented exception) ──────────
    /// <summary>
    /// System bus used for all memory and memory-mapped I/O accesses. This is the single heap reference held in the otherwise value-type state (a documented exception to the zero-allocation rule).
    /// </summary>
    public ISystemBus Bus;

    // ── Halt/Stop State ────────────────────────────────────────────────────
    /// <summary>
    /// Halt flag — non-zero when the core is stopped and not executing instructions.
    /// </summary>
    public int HaltedFlag;

    // ── SpcFlags bit definitions ───────────────────────────────────────────
    /// <summary>
    /// <see cref="SpcFlags"/> bit (<c>0x01</c>) indicating that an external interrupt is pending.
    /// </summary>
    public const int SPC_INTERRUPT = 1;
    /// <summary>
    /// <see cref="SpcFlags"/> bit (<c>0x02</c>) indicating that a decrementer interrupt is pending.
    /// </summary>
    public const int SPC_DECREMENTER = 2;
    /// <summary>
    /// <see cref="SpcFlags"/> bit (<c>0x04</c>) indicating that a system-call (<c>sc</c>) exception is pending.
    /// </summary>
    public const int SPC_SYSCALL = 4;
}
