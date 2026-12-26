//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Hot-path CPU state for the Motorola 6809 — a <b>mutable struct</b> with
    /// <b>public fields</b>. The fast surface of the dual-register pattern
    /// (PACKAGE-STANDARD.md §6.12a). <see cref="MC6809Registers"/> is the slow
    /// surface with <c>[Register]</c>-decorated properties that forward to
    /// these fields; debugger reflection still enumerates every architectural
    /// register, but instruction handlers read/write <c>_regs.State.A</c>
    /// directly at zero accessor cost.
    /// </summary>
    /// <remarks>
    /// <para>The 6809 register file is small but dense:</para>
    /// <list type="bullet">
    ///   <item><description><b>Accumulators</b>: <see cref="A"/>, <see cref="B"/> (8-bit), concatenated into the 16-bit <c>D</c> view (<see cref="MC6809Registers.D"/>).</description></item>
    ///   <item><description><b>Index registers</b>: <see cref="X"/>, <see cref="Y"/> (16-bit).</description></item>
    ///   <item><description><b>Stack pointers</b>: <see cref="S"/> (system / hardware), <see cref="U"/> (user / software).</description></item>
    ///   <item><description><b>Direct page</b>: <see cref="DP"/> (supplies the high byte for direct addressing).</description></item>
    ///   <item><description><b>Program counter</b>: <see cref="PC"/> (16-bit).</description></item>
    ///   <item><description><b>Condition code</b>: <see cref="CC"/> — <see cref="CCFlags"/> enum cast to a byte.</description></item>
    ///   <item><description><b>Wait states</b>: <see cref="WaitingForSync"/> (after <c>SYNC</c>), <see cref="WaitingForCwai"/> (after <c>CWAI</c>).</description></item>
    ///   <item><description><b>Interrupt latches</b>: <see cref="NmiPending"/>, <see cref="IrqPending"/>, <see cref="FirqPending"/> — raised by external peripherals, sampled at instruction boundaries.</description></item>
    /// </list>
    /// </remarks>
    public struct CpuState6809
    {
        // ── Main accumulators ────────────────────────────────────────────────

        /// <summary>Accumulator A — primary 8-bit arithmetic / logic register. Upper byte of the 16-bit <c>D</c> view.</summary>
        public byte A;

        /// <summary>Accumulator B — secondary 8-bit arithmetic / logic register. Lower byte of the 16-bit <c>D</c> view.</summary>
        public byte B;

        // ── Index registers ──────────────────────────────────────────────────

        /// <summary>Index register X — 16-bit addressing register.</summary>
        public ushort X;

        /// <summary>Index register Y — 16-bit addressing register.</summary>
        public ushort Y;

        // ── Stack pointers ───────────────────────────────────────────────────

        /// <summary>System (hardware) stack pointer. Used by interrupts, <c>JSR</c> / <c>BSR</c> / <c>RTS</c>, and <c>PSHS</c> / <c>PULS</c>.</summary>
        public ushort S;

        /// <summary>User (software) stack pointer. Manipulated by <c>PSHU</c> / <c>PULU</c>.</summary>
        public ushort U;

        // ── Special registers ────────────────────────────────────────────────

        /// <summary>Direct-page register — supplies the high byte of the effective address for <c>Direct</c>-mode opcodes.</summary>
        public byte DP;

        /// <summary>Program counter (16-bit).</summary>
        public ushort PC;

        /// <summary>Condition Code register. Bit layout matches <see cref="CCFlags"/>.</summary>
        public CCFlags CC;

        // ── Wait states ──────────────────────────────────────────────────────

        /// <summary>True while the CPU is halted by the <c>SYNC</c> instruction — resumes when any unmasked interrupt is seen.</summary>
        public bool WaitingForSync;

        /// <summary>True while the CPU is halted by the <c>CWAI</c> instruction — the CC mask byte has already been cleared and the full register set was pushed onto <c>S</c>.</summary>
        public bool WaitingForCwai;

        /// <summary>True on the instruction after an NMI was serviced, used by the <c>SYNC</c> wake-up logic to suppress re-servicing the same interrupt.</summary>
        public bool NmiWasPrevious;

        // ── External HALT line ───────────────────────────────────────────────

        /// <summary>
        /// External HALT input. While asserted the CPU is frozen at the
        /// instruction boundary: it fetches nothing, PC is held, and each
        /// <c>ExecuteOne</c> is a 1-cycle idle. Maskable interrupts (IRQ / FIRQ)
        /// are deferred while halted — their latches persist and are serviced
        /// once the line releases — matching the real 6809, which tri-states the
        /// bus on HALT and only resumes when the line is driven high again.
        /// </summary>
        /// <remarks>
        /// Driven by an external device, not by an instruction. On the Tandy
        /// CoCo the Disk BASIC floppy controller asserts HALT between data bytes
        /// in a HALT-mode sector read (DSKREG bit 7 = halt-enable, released per
        /// /DRQ); the controller's /INTRQ clears the halt-enable bit at
        /// command-complete, releasing the line so the completion NMI runs.
        /// </remarks>
        public bool HaltLine;

        // ── Interrupt latches (raised by external peripherals) ───────────────

        /// <summary>Non-maskable interrupt latched — set by <see cref="MC6809Registers"/>.SetNMI(), cleared when serviced. Always vectors to <c>0xFFFC</c>.</summary>
        public bool NmiPending;

        /// <summary>Maskable IRQ latched — set by external peripherals, serviced only when <see cref="CCFlags.I"/> is clear. Vectors to <c>0xFFF8</c>.</summary>
        public bool IrqPending;

        /// <summary>Fast (FIRQ) interrupt latched — serviced only when <see cref="CCFlags.F"/> is clear. Saves PC+CC only (not entire state). Vectors to <c>0xFFF6</c>.</summary>
        public bool FirqPending;

        // ── Interrupt-recognition delay (one-instruction synchroniser) ───────
        // The real 6809 samples its IRQ / FIRQ / NMI pins through internal
        // synchronising flip-flops, so a freshly-asserted line is not acted on
        // until the next instruction boundary (6809 datasheet, interrupt timing
        // "figure 15"). We model that with a single delayed flip-flop over the
        // pending-line bitmask: each instruction boundary clocks the current
        // line state into <see cref="IrqLatchD"/> and promotes the previous
        // <see cref="IrqLatchD"/> to <see cref="IrqLatchQ"/>. The CPU acts only
        // on the delayed <see cref="IrqLatchQ"/>. Only SYNC / CWAI wake-ups
        // latch immediately (datasheet: "unless a SYNC or CWAI condition is
        // present"); NMI goes through the same delay as IRQ / FIRQ, which the
        // CoCo Disk BASIC HALT-mode read depends on (see
        // CpuMC6809.RaiseInterrupt). Without this delay we recognise
        // interrupts one instruction early, which lands them inside the brief
        // MMU-remap / task-switch windows NitrOS-9 relies on being interrupt-safe.
        /// <summary>
        /// Interrupt synchroniser flip-flop data input — the most recently sampled
        /// pending-line bitmask. Promoted to <see cref="IrqLatchQ"/> on the next clock.
        /// </summary>
        public byte IrqLatchD;

        /// <summary>
        /// Interrupt synchroniser flip-flop output — the one-instruction-delayed
        /// pending-line bitmask the CPU actually services from.
        /// </summary>
        public byte IrqLatchQ;

        // ── Instruction pipeline + housekeeping ──────────────────────────────

        /// <summary>Cycles consumed by the current instruction — base count comes from <see cref="MC6809Instruction"/>.<see cref="InstructionBase.Cycles"/>; indexed / branch-taken / interrupt paths bump it.</summary>
        public int Cycles;

        /// <summary>Monotonic retired-instruction counter since the last reset. Mirrors <see cref="CpuBase.TotalInstructionsExecuted"/>.</summary>
        public long TotalInstructionsExecuted;

        /// <summary>CPU-wide stop / halt latch bits. <c>SYNC</c> / <c>CWAI</c> set <see cref="StopMode.WAIT"/> here.</summary>
        public StopMode stopMode;

        // ── Debug / scratch populated during fetch/execute ───────────────────
        // These used to be auto-properties on MC6809Registers — moving them
        // here removes 5 property writes per NOP from the hot path. The
        // Registers class still exposes the same names via forwarding
        // properties so [Register]-reflection (debugger UI) is unchanged.

        /// <summary>Fetched value for the current instruction. Populated before <c>Execute</c> fires; handlers read it via <c>Fetch()</c> or directly.</summary>
        public ushort FetchedValue;

        /// <summary>Effective memory address computed for the current instruction's access. <c>0xFFFF</c> after reset; written only by addressing modes that need one.</summary>
        public uint AddressAbsolute;

        /// <summary>Relative offset following a branch instruction (before PC fold). Debug aid — not read on the hot path.</summary>
        public ushort AddressRelative;

        /// <summary>Last effective address calculated — snapshot for the disassembler / debugger display so it can show EA without recalculating. Debug-gated on the hot path.</summary>
        public ushort LastExecutedEA;

        /// <summary>Extra cycles added by the current instruction variant (e.g., indexed 5-bit vs 8-bit vs 16-bit). Accumulated by <c>CalculateIndexedEA</c>.</summary>
        public byte extraCycles;

        /// <summary>Post-byte for indexed addressing (legacy scratch field — kept for disassembler compatibility).</summary>
        public byte post;

        /// <summary>Flag set if the current instruction actually fetched something from memory (not just an immediate). Debug aid.</summary>
        public bool FetchedFlag;

        /// <summary>Flag set if the current instruction actually stored something to memory. Debug aid.</summary>
        public bool StoredFlag;

        /// <summary>The stored value (debugging aid — populated after <c>Store()</c>).</summary>
        public ushort StoredValue;

        // ── IRQ latch mirror ─────────────────────────────────────────────────

        /// <summary>
        /// Single-byte mirror of the <c>RegistersBase.IrqFlags</c> bitmask,
        /// maintained by <c>MC6809Registers.OnIrqFlagsChanged</c>. Sampled in
        /// <c>ExecuteOne</c> as a single non-zero check — replaces three
        /// per-instruction <c>ReadIrqFlag</c> method calls.
        /// </summary>
        public byte PendingIrqMask;
    }
}
