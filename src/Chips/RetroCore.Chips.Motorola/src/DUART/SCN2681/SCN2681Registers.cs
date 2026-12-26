//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.DUART.SCN2681
{
    /// <summary>
    /// SCN2681 register map, as seen at consecutive byte offsets 0x0-0xF.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Nearly every offset is dual-purpose: a different register on read than on
    /// write. The names below lead with the READ function because that is what the
    /// Cli <c>chip.read</c> surface shows; the write function is named in the
    /// description.
    /// </para>
    /// <para>
    /// Offsets 0x0E and 0x0F are commands whose <b>read</b> is the side effect —
    /// reading 0x0E starts the counter/timer, reading 0x0F stops it. The ACCP
    /// firmware relies on this: <c>DuartInit</c> reads 0x0F to stop the counter and
    /// throws the value away.
    /// </para>
    /// <para>
    /// A host wired at a strided address (the ACCP puts register N at
    /// <c>0xDD0000 + 2N + 1</c>) should wrap this chip in
    /// <c>GappedAddressDecoder</c> rather than teach the chip about the gaps.
    /// </para>
    /// </remarks>
    public enum SCN2681Register
    {
        /// <summary>0x0 — MR1A/MR2A. Both read and write go through the auto-advancing MR pointer.</summary>
        [Description("MR1A/MR2A — mode register A. First access after a 'reset MR pointer' command hits MR1A, the next and all later ones hit MR2A.")]
        [ChipRegisterBits(typeof(SCN2681Mr1Bits), Access = RegisterAccess.ReadHasSideEffects)]
        MrA = 0x0,

        /// <summary>0x1 — SRA (read) / CSRA (write).</summary>
        [Description("SRA status (read) / CSRA clock-select (write). Status carries RxRDY/FFULL/TxRDY/TxEMT and the four error bits.")]
        [ChipRegisterBits(typeof(SCN2681StatusBits))]
        SrA = 0x1,

        /// <summary>0x2 — reserved (read) / CRA command (write).</summary>
        [Description("Reserved (read, returns 0xFF) / CRA command (write). Upper nibble is a command, lower nibble enables/disables RX and TX.")]
        [ChipRegisterBits(typeof(SCN2681CommandBits))]
        CrA = 0x2,

        /// <summary>0x3 — RHRA receive holding (read) / THRA transmit holding (write).</summary>
        [Description("RHRA (read) / THRA (write). Reading pops one byte from the 3-deep receive FIFO — use chip.read --live for the real side-effecting read.")]
        [ChipRegisterBits(null, Access = RegisterAccess.ReadHasSideEffects)]
        RhrA = 0x3,

        /// <summary>0x4 — IPCR input port change (read) / ACR auxiliary control (write).</summary>
        [Description("IPCR input-port-change (read, clears the change bits) / ACR auxiliary control (write): bit 7 selects the baud-rate set, bits 6-4 the counter/timer mode.")]
        [ChipRegisterBits(null, Access = RegisterAccess.ReadHasSideEffects)]
        Ipcr = 0x4,

        /// <summary>0x5 — ISR interrupt status (read) / IMR interrupt mask (write).</summary>
        [Description("ISR interrupt status (read) / IMR interrupt mask (write). IMR is write-only; the chip keeps a shadow so a debugger can still see it.")]
        [ChipRegisterBits(typeof(SCN2681InterruptBits))]
        Isr = 0x5,

        /// <summary>0x6 — CUR counter upper (read) / CTUR counter/timer upper preload (write).</summary>
        [Description("CUR current-counter high byte (read) / CTUR preload high byte (write).")]
        Ctur = 0x6,

        /// <summary>0x7 — CLR counter lower (read) / CTLR counter/timer lower preload (write).</summary>
        [Description("CLR current-counter low byte (read) / CTLR preload low byte (write).")]
        Ctlr = 0x7,

        /// <summary>0x8 — MR1B/MR2B, via the channel B MR pointer.</summary>
        [Description("MR1B/MR2B — mode register B, same auto-advancing pointer behaviour as channel A.")]
        [ChipRegisterBits(typeof(SCN2681Mr1Bits), Access = RegisterAccess.ReadHasSideEffects)]
        MrB = 0x8,

        /// <summary>0x9 — SRB (read) / CSRB (write).</summary>
        [Description("SRB status (read) / CSRB clock-select (write).")]
        [ChipRegisterBits(typeof(SCN2681StatusBits))]
        SrB = 0x9,

        /// <summary>0xA — 1X/16X test (read) / CRB command (write).</summary>
        [Description("1X/16X test register (read, returns 0x61 as the real part does) / CRB command (write).")]
        [ChipRegisterBits(typeof(SCN2681CommandBits))]
        CrB = 0xA,

        /// <summary>0xB — RHRB receive holding (read) / THRB transmit holding (write).</summary>
        [Description("RHRB (read) / THRB (write). Reading pops the channel B receive FIFO.")]
        [ChipRegisterBits(null, Access = RegisterAccess.ReadHasSideEffects)]
        RhrB = 0xB,

        /// <summary>0xC — interrupt vector register.</summary>
        [Description("IVR — interrupt vector register. Read and written directly; the ACCP firmware does not use vectored interrupts.")]
        Ivr = 0xC,

        /// <summary>0xD — IP input port (read) / OPCR output port configuration (write).</summary>
        [Description("IP input port (read, bit 7 always set) / OPCR output-port configuration (write).")]
        Opcr = 0xD,

        /// <summary>0xE — START COUNTER command (read) / set output-port bits (write).</summary>
        [Description("START COUNTER command (READ is the side effect) / set output-port bits (write).")]
        [ChipRegisterBits(null, Access = RegisterAccess.ReadHasSideEffects)]
        StartCounter = 0xE,

        /// <summary>0xF — STOP COUNTER command (read) / clear output-port bits (write).</summary>
        [Description("STOP COUNTER command (READ is the side effect) / clear output-port bits (write). ACCP DuartInit reads this to stop the timer.")]
        [ChipRegisterBits(null, Access = RegisterAccess.ReadHasSideEffects)]
        StopCounter = 0xF,
    }

    /// <summary>Bit decode for the SCN2681 per-channel status register (SRA / SRB).</summary>
    [Flags]
    public enum SCN2681StatusBits : byte
    {
        /// <summary>Bit 0 — receiver has at least one byte available.</summary>
        [Description("RxRDY — receive FIFO holds at least one character")]
        RxRdy = 1 << 0,

        /// <summary>Bit 1 — receive FIFO is full (3 characters).</summary>
        [Description("FFULL — receive FIFO full (3 characters)")]
        FFull = 1 << 1,

        /// <summary>Bit 2 — transmit holding register is free.</summary>
        [Description("TxRDY — transmit holding register empty, ready for the next character")]
        TxRdy = 1 << 2,

        /// <summary>Bit 3 — transmitter completely idle (holding register and shifter both empty).</summary>
        [Description("TxEMT — transmitter empty: holding register AND shift register idle")]
        TxEmt = 1 << 3,

        /// <summary>Bit 4 — a character arrived while the FIFO was full.</summary>
        [Description("OVERRUN — a character was lost because the FIFO was full")]
        Overrun = 1 << 4,

        /// <summary>Bit 5 — parity error on the character at the top of the FIFO.</summary>
        [Description("PARITY ERROR")]
        ParityError = 1 << 5,

        /// <summary>Bit 6 — framing error on the character at the top of the FIFO.</summary>
        [Description("FRAMING ERROR")]
        FramingError = 1 << 6,

        /// <summary>Bit 7 — a break condition was received.</summary>
        [Description("RECEIVED BREAK")]
        ReceivedBreak = 1 << 7,
    }

    /// <summary>
    /// Bit decode for the interrupt status register (ISR) and the interrupt mask
    /// register (IMR) — the two share a layout.
    /// </summary>
    /// <remarks>
    /// The ACCP firmware writes IMR = <c>0x22</c>, i.e. <see cref="RxRdyA"/> +
    /// <see cref="RxRdyB"/> only. TX is polled through SR bit 2, so a model that
    /// asserts an interrupt on TxRDY will interrupt firmware that is not expecting
    /// it.
    /// </remarks>
    [Flags]
    public enum SCN2681InterruptBits : byte
    {
        /// <summary>Bit 0 — channel A transmitter ready.</summary>
        [Description("TxRDY A — channel A transmit holding register empty")]
        TxRdyA = 1 << 0,

        /// <summary>Bit 1 — channel A receiver ready or FIFO full.</summary>
        [Description("RxRDY/FFULL A — channel A receiver ready (or FIFO full, per MR1A bit 6)")]
        RxRdyA = 1 << 1,

        /// <summary>Bit 2 — channel A break-state change.</summary>
        [Description("DELTA BREAK A — channel A break state changed")]
        DeltaBreakA = 1 << 2,

        /// <summary>Bit 3 — counter/timer reached terminal count.</summary>
        [Description("COUNTER READY — counter/timer reached terminal count")]
        CounterReady = 1 << 3,

        /// <summary>Bit 4 — channel B transmitter ready.</summary>
        [Description("TxRDY B — channel B transmit holding register empty")]
        TxRdyB = 1 << 4,

        /// <summary>Bit 5 — channel B receiver ready or FIFO full.</summary>
        [Description("RxRDY/FFULL B — channel B receiver ready (or FIFO full, per MR1B bit 6)")]
        RxRdyB = 1 << 5,

        /// <summary>Bit 6 — channel B break-state change.</summary>
        [Description("DELTA BREAK B — channel B break state changed")]
        DeltaBreakB = 1 << 6,

        /// <summary>Bit 7 — input port change.</summary>
        [Description("INPUT PORT CHANGE — one of the IP pins changed state")]
        InputPortChange = 1 << 7,
    }

    /// <summary>Bit decode for MR1A / MR1B (the first mode register of each channel).</summary>
    [Flags]
    public enum SCN2681Mr1Bits : byte
    {
        /// <summary>Bits 1-0 = 00 — 5 data bits.</summary>
        [Description("BITS 1-0 — character length: 00=5, 01=6, 10=7, 11=8 data bits")]
        CharLength5 = 0,

        /// <summary>Bits 1-0 = 01 — 6 data bits.</summary>
        [Description("character length 6 (bits 1-0 = 01)")]
        CharLength6 = 1 << 0,

        /// <summary>Bits 1-0 = 10 — 7 data bits. The ACCP console (channel A) uses this.</summary>
        [Description("character length 7 (bits 1-0 = 10) — the ACCP console setting")]
        CharLength7 = 1 << 1,

        /// <summary>Bits 1-0 = 11 — 8 data bits. The ACCP channel B (data link) uses this.</summary>
        [Description("character length 8 (bits 1-0 = 11) — the ACCP channel-B data setting")]
        CharLength8 = (1 << 1) | (1 << 0),

        /// <summary>Bit 2 — parity type: 0 = even, 1 = odd (when parity mode selects 'with parity').</summary>
        [Description("PARITY TYPE — 0=even, 1=odd")]
        ParityTypeOdd = 1 << 2,

        /// <summary>Bits 4-3 = 00 — with parity.</summary>
        [Description("BITS 4-3 — parity mode: 00=with parity, 01=force parity, 10=no parity, 11=multidrop")]
        ParityModeWith = 0,

        /// <summary>Bits 4-3 = 01 — force parity.</summary>
        [Description("parity mode: force parity (bits 4-3 = 01)")]
        ParityModeForce = 1 << 3,

        /// <summary>Bits 4-3 = 10 — no parity.</summary>
        [Description("parity mode: no parity (bits 4-3 = 10)")]
        ParityModeNone = 1 << 4,

        /// <summary>Bit 5 — error mode: 0 = per character, 1 = per block.</summary>
        [Description("ERROR MODE — 0=character, 1=block")]
        ErrorModeBlock = 1 << 5,

        /// <summary>Bit 6 — RxRDY/FFULL select: 0 = RxRDY drives the interrupt, 1 = FFULL does.</summary>
        [Description("RxINT SELECT — 0=interrupt on RxRDY, 1=interrupt on FFULL")]
        RxIntOnFifoFull = 1 << 6,

        /// <summary>Bit 7 — receiver request-to-send control.</summary>
        [Description("RxRTS — receiver controls the RTS output")]
        RxRts = 1 << 7,
    }

    /// <summary>
    /// Bit decode for the per-channel command register (CRA / CRB).
    /// </summary>
    /// <remarks>
    /// Bits 6-4 are a command code, not independent flags — the enum lists them as
    /// discrete values so a debugger can name them. Bits 3-0 are genuine flags and
    /// may be combined with a command in the same write, which the ACCP firmware
    /// does (e.g. <c>0x1A</c> = reset MR pointer + disable RX + disable TX).
    /// </remarks>
    [Flags]
    public enum SCN2681CommandBits : byte
    {
        /// <summary>Bit 0 — enable receiver.</summary>
        [Description("ENABLE RX")]
        EnableRx = 1 << 0,

        /// <summary>Bit 1 — disable receiver (wins over enable).</summary>
        [Description("DISABLE RX — takes precedence over ENABLE RX")]
        DisableRx = 1 << 1,

        /// <summary>Bit 2 — enable transmitter.</summary>
        [Description("ENABLE TX")]
        EnableTx = 1 << 2,

        /// <summary>Bit 3 — disable transmitter (wins over enable).</summary>
        [Description("DISABLE TX — takes precedence over ENABLE TX")]
        DisableTx = 1 << 3,

        /// <summary>Bits 6-4 = 1 — reset the MR pointer back to MR1.</summary>
        [Description("CMD 1 — reset MR pointer to MR1")]
        CmdResetMrPointer = 1 << 4,

        /// <summary>Bits 6-4 = 2 — reset the receiver and flush its FIFO.</summary>
        [Description("CMD 2 — reset receiver, flush FIFO")]
        CmdResetReceiver = 2 << 4,

        /// <summary>Bits 6-4 = 3 — reset the transmitter.</summary>
        [Description("CMD 3 — reset transmitter")]
        CmdResetTransmitter = 3 << 4,

        /// <summary>Bits 6-4 = 4 — clear the sticky error bits in SR.</summary>
        [Description("CMD 4 — reset error status (clears overrun/parity/framing/break)")]
        CmdResetErrorStatus = 4 << 4,

        /// <summary>Bits 6-4 = 5 — clear the break-change interrupt.</summary>
        [Description("CMD 5 — reset break-change interrupt")]
        CmdResetBreakChange = 5 << 4,

        /// <summary>Bits 6-4 = 6 — start transmitting a break.</summary>
        [Description("CMD 6 — start TX break")]
        CmdStartBreak = 6 << 4,

        /// <summary>Bits 6-4 = 7 — stop transmitting a break.</summary>
        [Description("CMD 7 — stop TX break")]
        CmdStopBreak = 7 << 4,
    }
}
