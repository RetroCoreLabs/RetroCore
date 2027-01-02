//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Hot-path state of the Zilog Z80: a mutable struct with public fields.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It is the fast one of two views of the registers. <see cref="Z80Registers"/> is the slow one, with
    /// <c>[Register]</c>-decorated properties that forward to these fields: debugger reflection still enumerates every
    /// architectural register, while the instruction handlers read and write <c>_regs.State.A</c> directly at zero
    /// accessor cost.
    /// </para>
    /// Compared to the Intel 8080, the Z80 adds:
    ///  - A full shadow register set (A', F', B', C', D', E', H', L') swapped in and out by <c>EX AF,AF'</c> and
    ///    <c>EXX</c>.
    ///  - Index registers <see cref="IX"/> and <see cref="IY"/>, used by DD- and FD-prefixed addressing.
    ///  - The interrupt-vector register I and the memory-refresh counter R.
    ///  - Two interrupt flip-flops, <see cref="IFF1"/> and <see cref="IFF2"/>, and three interrupt modes (see
    ///    <see cref="InterruptMode"/>).
    ///  - The internal register MEMPTR (WZ), which influences the undocumented flag bits 3 and 5 on certain
    ///    instructions.
    /// </remarks>
    public struct CpuStateZ80
    {
        // ── Main registers ─────────────────────────────────────────────────

        /// <summary>
        /// Accumulator.
        /// </summary>
        public byte A;

        /// <summary>
        /// Flag register — bit layout matches <see cref="Z80Flags"/>.
        /// </summary>
        public Z80Flags F;

        /// <summary>
        /// General-purpose register B. Pairs with C to form BC.
        /// </summary>
        public byte B;

        /// <summary>
        /// General-purpose register C. Pairs with B to form BC.
        /// </summary>
        public byte C;

        /// <summary>
        /// General-purpose register D. Pairs with E to form DE.
        /// </summary>
        public byte D;

        /// <summary>
        /// General-purpose register E. Pairs with D to form DE.
        /// </summary>
        public byte E;

        /// <summary>
        /// General-purpose register H. Pairs with L to form HL — the default 16-bit memory pointer.
        /// </summary>
        public byte H;

        /// <summary>
        /// General-purpose register L. Pairs with H to form HL.
        /// </summary>
        public byte L;

        // ── Shadow registers (swapped by EX AF,AF' and EXX) ────────────────

        /// <summary>
        /// Shadow accumulator. Swapped with <see cref="A"/> by <c>EX AF,AF'</c>.
        /// </summary>
        public byte A1;

        /// <summary>
        /// Shadow flags. Swapped with <see cref="F"/> by <c>EX AF,AF'</c>.
        /// </summary>
        public Z80Flags F1;

        /// <summary>
        /// Shadow B. Swapped with <see cref="B"/> by <c>EXX</c>.
        /// </summary>
        public byte B1;

        /// <summary>
        /// Shadow C. Swapped with <see cref="C"/> by <c>EXX</c>.
        /// </summary>
        public byte C1;

        /// <summary>
        /// Shadow D. Swapped with <see cref="D"/> by <c>EXX</c>.
        /// </summary>
        public byte D1;

        /// <summary>
        /// Shadow E. Swapped with <see cref="E"/> by <c>EXX</c>.
        /// </summary>
        public byte E1;

        /// <summary>
        /// Shadow H. Swapped with <see cref="H"/> by <c>EXX</c>.
        /// </summary>
        public byte H1;

        /// <summary>
        /// Shadow L. Swapped with <see cref="L"/> by <c>EXX</c>.
        /// </summary>
        public byte L1;

        // ── Index + control registers ──────────────────────────────────────

        /// <summary>
        /// Index register X — used by the <c>DD</c>-prefix addressing mode (e.g., <c>LD A,(IX+d)</c>).
        /// </summary>
        public ushort IX;

        /// <summary>
        /// Index register Y — used by the <c>FD</c>-prefix addressing mode.
        /// </summary>
        public ushort IY;

        /// <summary>
        /// Stack pointer — grows downward on push.
        /// </summary>
        public ushort SP;

        /// <summary>
        /// Program counter (16-bit).
        /// </summary>
        public ushort PC;

        // ── Special-purpose registers ──────────────────────────────────────

        /// <summary>
        /// Interrupt-vector register. In IM2, supplies the high byte of the interrupt jump-table address.
        /// </summary>
        public byte I;

        /// <summary>
        /// Memory-refresh counter. Incremented on every M1 cycle (opcode fetch).
        /// </summary>
        public byte R;

        /// <summary>
        /// MEMPTR (also known as WZ). Internal register that tracks the effective address of the last memory op —
        /// influences bits 3 and 5 of F on some instructions.
        /// </summary>
        public ushort MEMPTR;

        /// <summary>
        /// Q register — holds the flags that were just written, used by the undocumented bit-3 / bit-5 behaviour of
        /// <c>SCF</c> / <c>CCF</c>.
        /// </summary>
        public Z80Flags Q;

        // ── Interrupt state ────────────────────────────────────────────────

        /// <summary>
        /// Interrupt flip-flop 1 — controls whether maskable interrupts are accepted.
        /// </summary>
        public bool IFF1;

        /// <summary>
        /// Interrupt flip-flop 2 — snapshot of IFF1 at the time of a non-maskable interrupt; restored by <c>RETN</c>.
        /// </summary>
        public bool IFF2;

        /// <summary>
        /// True while the CPU is halted (executed <c>HALT</c>, waiting for an interrupt to resume).
        /// </summary>
        public bool IsHalted;

        /// <summary>
        /// Current interrupt mode — 0 / 1 / 2. Selected by the <c>IM n</c> instruction.
        /// </summary>
        public InterruptMode InterruptMode;

        // ── Instruction pipeline + housekeeping ────────────────────────────

        /// <summary>
        /// Cycles remaining on the current instruction — ticked down by cycle-accurate schedulers.
        /// </summary>
        public int Cycles;

        /// <summary>
        /// Monotonic retired-instruction counter since last reset.
        /// </summary>
        public long TotalInstructionsExecuted;

        /// <summary>
        /// CPU-wide stop/halt latch bits. <c>HALT</c> sets <see cref="StopMode.WAIT"/> here.
        /// </summary>
        public StopMode StopMode;

        // ── Interrupt latches (raised by external peripherals, sampled between instructions) ─

        /// <summary>
        /// Non-maskable interrupt latched — set by <c>SetNMI()</c>, cleared when the CPU services it. Always vectors to
        /// 0x0066.
        /// </summary>
        public bool NmiPending;

        /// <summary>
        /// Maskable interrupt latched — set by <c>SetINT()</c>, cleared by the interrupt-acknowledge cycle (only when
        /// IFF1 is true).
        /// </summary>
        public bool IntPending;

        /// <summary>
        /// The INT line as a level: true while a device holds it low, set by
        /// <c>SetIntLine()</c>. Accepting the interrupt does not end it; only the device does.
        /// </summary>
        public bool IntLineActive;

        /// <summary>
        /// The next instruction runs before a maskable interrupt can be accepted.
        /// </summary>
        /// <remarks>
        /// Set by <c>EI</c> (Zilog, Z80 CPU User Manual, UM008011-0816, p. 18) and by a DD or FD prefix that is lost
        /// because another prefix follows it.
        /// </remarks>
        public bool IntHeldForOneInstruction;

        /// <summary>
        /// Byte the external interrupt controller places on the data bus during the IM 0 / IM 2 interrupt-acknowledge
        /// cycle.
        /// </summary>
        /// <remarks>
        /// IM 1 ignores it. Typically <c>0xFF</c> (which decodes as RST 38H under IM 0, matching IM 1 behaviour).
        /// </remarks>
        public byte IntDataBus;
    }
}
