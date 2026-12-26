//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// Hot-path CPU state for the MOS 6502 / WDC 65C02 — a <b>mutable struct</b> with
    /// <b>public fields</b>. Deliberately not <c>readonly struct</c> because every field
    /// mutates on every instruction. Fields are accessed by the dispatch loop and the
    /// instruction handlers with zero accessor overhead: a <c>_regs.State.A = value</c>
    /// compiles down to a single <c>mov</c>.
    ///
    /// <para>This is the <b>fast surface</b> of the Musashi-style dual-surface register
    /// pattern (PACKAGE-STANDARD.md §6.12a, retrocore-csharp skill §7). The <b>slow
    /// surface</b> is <c>MOS6502Registers</c>, which wraps this struct with
    /// <c>[Register]</c>-decorated properties the debugger UI / register-info reflection
    /// reads. Both surfaces stay in sync because the properties are thin pass-throughs
    /// that read/write the struct fields directly.</para>
    ///
    /// <para><b>Why public fields, not properties</b>: an auto-property compiles to a
    /// private backing field + two method calls (get/set). The JIT usually inlines those,
    /// but not always (NRT-annotated types, nullability checks, tiered-compilation
    /// quirks). Direct field access is guaranteed zero-cost. For a register-heavy
    /// instruction loop retiring 10⁷–10⁸ instructions per second the difference adds up —
    /// on the 8080 port this gave +66% dispatch throughput (22.3M → 37.1M instr/sec
    /// Release).</para>
    ///
    /// <para><b>No heap references</b>: this struct must stay GC-root-free so the GC
    /// never has to scan hot state. The only reference-typed fields on a 6502 CPU are
    /// the bus and the instruction table — those live on <c>CpuMOS6502</c>, not
    /// here.</para>
    ///
    /// <para><b>Variant coverage</b>: field widths are sized for NMOS 6502 and CMOS 65C02
    /// (8-bit A / X / Y, 8-bit stack pointer with the <c>$0100</c> high byte implicit,
    /// 16-bit PC). The WDC 65C816 (16-bit A / X / Y, 24-bit PBR+PC, direct-page register,
    /// bank register) is reserved as a future <see cref="CpuLevel6502"/> value but is not
    /// implemented in this drop.</para>
    /// </summary>
    public struct CpuState6502
    {
        // ── Main registers ────────────────────────────────────────────────────

        /// <summary>Accumulator — primary arithmetic / logic register.</summary>
        public byte A;

        /// <summary>Index register X — used for indexed addressing (ZeroPageX, AbsoluteX, IndirectX) and the <c>TAX / TXA / TSX / TXS</c> family.</summary>
        public byte X;

        /// <summary>Index register Y — used for indexed addressing (ZeroPageY, AbsoluteY, IndirectY) and the <c>TAY / TYA</c> pair.</summary>
        public byte Y;

        // ── Control registers ─────────────────────────────────────────────────

        /// <summary>
        /// Stack pointer — the 6502 stack always lives in page 1 so <c>SP</c> is only the
        /// low byte; the effective address is <c>0x0100 | SP</c>. Grows downward on push.
        /// </summary>
        public byte SP;

        /// <summary>
        /// Program counter — 16 bits on the NMOS 6502 and 65C02. <c>RegistersBase.PC</c>
        /// is <c>uint</c> so every CPU has a common surface; the property wrapper in
        /// <c>MOS6502Registers</c> masks to 16 bits on write.
        /// </summary>
        public ushort PC;

        // ── Status register bits (individual bool fields — Musashi-style) ─────

        /// <summary>
        /// N — negative flag, status register bit 7. Mirrors bit 7 of the last ALU
        /// result.
        /// </summary>
        public bool N;

        /// <summary>
        /// V — overflow flag, status register bit 6. Set when a signed arithmetic
        /// operation wraps around the signed range.
        /// </summary>
        public bool V;

        /// <summary>
        /// B — break flag, status register bit 4. Not a real flag on silicon: it only
        /// ever exists in the value pushed onto the stack by BRK / IRQ / NMI. The field
        /// is retained here so instruction handlers can set it before the push.
        /// </summary>
        public bool B;

        /// <summary>
        /// D — decimal-mode flag, status register bit 3. When set, ADC / SBC interpret
        /// operands as packed-BCD on the NMOS and the CMOS 65C02 (the CMOS variant also
        /// sets N / V / Z after decimal adjustment).
        /// </summary>
        public bool D;

        /// <summary>
        /// I — interrupt-disable flag, status register bit 2. When set, IRQ is masked;
        /// NMI and RESET are never masked.
        /// </summary>
        public bool I;

        /// <summary>
        /// Z — zero flag, status register bit 1. Set when the last ALU result was zero.
        /// </summary>
        public bool Z;

        /// <summary>
        /// C — carry flag, status register bit 0. Set on arithmetic carry-out, shifted
        /// into by <c>ASL / LSR / ROL / ROR</c>, and tested by <c>BCC / BCS</c>.
        /// </summary>
        public bool C;

        // ── Instruction pipeline state ────────────────────────────────────────

        /// <summary>
        /// Cycles consumed by the most recently dispatched instruction. The base cycle
        /// count comes from the <c>MOS6502Instruction</c> table; branch-taken /
        /// page-crossing handlers bump it post-dispatch and the execute loop reads the
        /// final value to increment the monotonic counters on <see cref="CpuBase"/>.
        /// </summary>
        public int Cycles;

        /// <summary>
        /// Monotonic retired-instruction counter since the last <c>CpuMOS6502.Reset</c>.
        /// Mirrors <see cref="CpuBase.TotalInstructionsExecuted"/> so legacy handler code
        /// that reads <c>_regs.TotalInstructionsExecuted</c> sees the same value.
        /// </summary>
        public long TotalInstructionsExecuted;

        /// <summary>
        /// CPU-wide stop/halt latch bits. <c>BRK</c> without an IRQ vector, an illegal
        /// JAM opcode on NMOS, or the CMOS <c>STP</c> instruction can set
        /// <see cref="StopMode.STOP"/> here; CMOS <c>WAI</c> sets <see cref="StopMode.WAIT"/>.
        /// </summary>
        public StopMode stopMode;

        // ── Silicon-variant selector ──────────────────────────────────────────

        /// <summary>
        /// Selects which silicon variant's dispatch table (and addressing-mode quirks)
        /// this CPU instance emulates. Immutable after construction — the concrete
        /// <c>CpuMOS6502</c> wires it once and reads it via the register surface.
        /// </summary>
        public CpuLevel6502 CpuLevel;
    }
}
