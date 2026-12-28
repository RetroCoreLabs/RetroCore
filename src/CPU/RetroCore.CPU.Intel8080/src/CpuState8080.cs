//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.Intel8080
{
    /// <summary>
    /// Hot-path CPU state for the Intel 8080 / 8085 — a <b>mutable struct</b> with
    /// <b>public fields</b>. Deliberately not <c>readonly struct</c> because every
    /// field mutates on every instruction. Fields are accessed by the dispatch
    /// loop and the instruction handlers with zero accessor overhead: a
    /// <c>_regs.State.A = value</c> compiles down to a single <c>mov</c>.
    ///
    /// <para>This is the <b>fast surface</b> of the Musashi-style dual-surface
    /// register pattern (PACKAGE-STANDARD.md §6.12, retrocore-csharp skill §7).
    /// The <b>slow surface</b> is <see cref="Intel8080Registers"/>, which wraps
    /// this struct with <c>[Register]</c>-decorated properties that the debugger
    /// UI / register-info reflection reads. Both surfaces are kept in sync
    /// because the properties are thin pass-throughs that read/write the struct
    /// fields directly.</para>
    ///
    /// <para><b>Why public fields, not properties</b>: an auto-property compiles
    /// to a private backing field + two method calls (get/set). The JIT usually
    /// inlines those, but not always (NRT-annotated types, nullability checks,
    /// tiered compilation quirks). Direct field access is guaranteed zero-cost.
    /// For a register-heavy instruction loop retiring 10⁷–10⁸ instructions per
    /// second, the difference adds up.</para>
    ///
    /// <para><b>No heap references</b>: this struct must stay GC-root-free so
    /// the GC never has to scan the hot state. The only reference-typed fields
    /// on an 8080 machine are the bus and the instruction table — those live on
    /// <see cref="Cpu8080"/>, not here.</para>
    /// </summary>
    public struct CpuState8080
    {
        // ── Main registers ─────────────────────────────────────────────────

        /// <summary>Accumulator — primary arithmetic/logic register.</summary>
        public byte A;
        /// <summary>General register B. Pairs with C to form BC.</summary>
        public byte B;
        /// <summary>General register C. Pairs with B to form BC.</summary>
        public byte C;
        /// <summary>General register D. Pairs with E to form DE.</summary>
        public byte D;
        /// <summary>General register E. Pairs with D to form DE.</summary>
        public byte E;
        /// <summary>General register H. Pairs with L to form HL (most memory-addressing modes).</summary>
        public byte H;
        /// <summary>General register L. Pairs with H to form HL.</summary>
        public byte L;

        // ── Control registers ──────────────────────────────────────────────

        /// <summary>Stack pointer — grows downward on push.</summary>
        public ushort SP;

        /// <summary>Program counter (16-bit on the 8080).</summary>
        public ushort PC;

        // ── Status flags (individual bool fields — Musashi-style) ──────────

        /// <summary>Sign flag — mirrors bit 7 of the last result.</summary>
        public bool SF;
        /// <summary>Zero flag — set when the last result is zero.</summary>
        public bool ZF;
        /// <summary>Auxiliary carry (half-carry) — carry out of bit 3, used by DAA.</summary>
        public bool AC;
        /// <summary>UI flag — only used on the 8085; always false on the 8080.</summary>
        public bool UIF;
        /// <summary>Parity flag — set when the result has an even number of 1 bits.</summary>
        public bool PF;
        /// <summary>V flag (8085) — always 1 on the 8080 (hardwired).</summary>
        public bool VF;
        /// <summary>Carry flag — set on arithmetic overflow or borrow out of bit 7.</summary>
        public bool CF;

        // ── Instruction pipeline state ─────────────────────────────────────

        /// <summary>Cycles remaining on the current instruction — ticked down by cycle-accurate schedulers.</summary>
        public int Cycles;

        /// <summary>Monotonic retired-instruction counter since last reset.</summary>
        public long TotalInstructionsExecuted;

        /// <summary>CPU-wide stop/halt latch bits. <c>HLT</c> sets <see cref="StopMode.WAIT"/> here.</summary>
        public StopMode stopMode;

        // ── Interrupt controller ───────────────────────────────────────────

        /// <summary>Bitmask of currently masked RST pins (5.5/6.5/7.5). TRAP is never maskable.</summary>
        public int InterruptMask;

        /// <summary>Bitmask of pending interrupts waiting to be serviced.</summary>
        public int InterruptPending;

        /// <summary>Software-controlled interrupt enable (updated by EI / DI).</summary>
        public bool InterruptEnable;

        /// <summary>Delayed-enable latch — EI sets this so the enable takes effect one instruction later (matches silicon).</summary>
        public bool InterruptEnablePending;

        /// <summary>Opcode read off the data bus after an INTR acknowledgement.</summary>
        public byte INTR_Opcode;

        /// <summary>The bytes after that opcode, for an instruction that has more than one, such as the address of a CALL.</summary>
        public ushort INTR_Operand;
    }
}
