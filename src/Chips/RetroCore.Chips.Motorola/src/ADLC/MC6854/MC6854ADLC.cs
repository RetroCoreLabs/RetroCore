//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Based in part on MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/mc6854.cpp
//   license:BSD-3-Clause, copyright-holders:Antoine Mine
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

/*
 * Motorola MC6854 ADLC (Advanced Data Link Controller)
 * ----------------------------------------------------
 * HDLC/ADCCP frame controller. On the BBC Micro (and Acorn Atom, Master, etc.) it is
 * the heart of ECONET: the CPU hands the ADLC whole frames (address + control + data),
 * the ADLC serialises them onto the two-wire Econet bus with flag delimiters + bit
 * stuffing + CRC, and de-serialises inbound frames back into bytes for the CPU.
 *
 * This is a clean-room FRAME-LEVEL (HLE) model derived from the behavioural spec in
 * MAME src/devices/machine/mc6854.cpp (cited inline as mc6854.cpp:line). It models the
 * CPU-visible register surface (CR1-CR4, SR1-SR2, the Tx/Rx FIFOs) and the IRQ, and
 * exposes a frame in / frame out interface (OnFrameTransmitted / InjectFrame) — exactly
 * MAME's out_frame_cb / send_frame() shortcut. The bit-level serial path (TxD/RxC,
 * zero-insertion, CRC-CCITT, the 3-byte FIFO bit timing) is deliberately DEFERRED to a
 * later LLE pass: the Acorn NFS/ANFS ROM runs the Econet four-way handshake itself and
 * only needs the byte/frame + status/IRQ behaviour, not bit timing.
 *
 * Datasheet: https://github.com/...  (Motorola MC6854 ADLC)
 */
namespace RetroCore.Chips.Motorola.ADLC.MC6854
{
    /// <summary>
    /// Raised when the guest has written a complete frame to the transmit FIFO (closed by
    /// a write to the Tx-last register or the CR2 TxLast bit). The span is valid only for
    /// the duration of the call — a consumer that needs to keep the bytes must copy them.
    /// </summary>
    /// <param name="frame">The frame payload (address + control + data); no flags or CRC.</param>
    public delegate void AdlcFrameTransmitted(ReadOnlySpan<byte> frame);

    /// <summary>
    /// Raised when the ADLC IRQ output changes state. True = asserted (active LOW on the
    /// real pin — the event carries the logical asserted/released state), false = released.
    /// </summary>
    /// <param name="asserted">New IRQ state.</param>
    public delegate void AdlcInterruptHandler(bool asserted);

    /// <summary>
    /// Diagnostic trace of a single CPU register access (after it was applied). Lets a debugger
    /// follow the Econet driver's exact CR/SR handshake.
    /// </summary>
    /// <param name="write"><c>true</c> for a write, <c>false</c> for a read.</param>
    /// <param name="offset">Register offset 0-3 (RS1/RS0).</param>
    /// <param name="value">The byte written, or the byte the read returned.</param>
    /// <param name="sr1">Status Register 1 after the access.</param>
    /// <param name="sr2">Status Register 2 after the access.</param>
    public delegate void AdlcRegisterAccessHandler(bool write, int offset, byte value, byte sr1, byte sr2);

    /// <summary>
    /// MC6854 register layout — two address lines (RS0/RS1) select four locations; the
    /// <c>CR1.AC</c> bit further multiplexes offsets 1 and 3 (see the per-offset comments).
    /// Reads return status / Rx FIFO; writes land on the control registers / Tx FIFO.
    /// </summary>
    public enum MC6854Register
    {
        /// <summary>Offset 0 — Status Register 1 (read) / Control Register 1 (write).</summary>
        [System.ComponentModel.Description("Status 1 (read) / Control 1 (write). SR1: RDA/S2RQ/FD/CTS/TxU/TDRA/IRQ.")]
        [ChipRegisterBits(typeof(MC6854Status1Bits), Access = RegisterAccess.ReadHasSideEffects)]
        Status1OrControl1 = 0,

        /// <summary>Offset 1 — Status Register 2 (read) / Control Register 2 (AC=0) or 3 (AC=1) (write).</summary>
        [System.ComponentModel.Description("Status 2 (read) / Control 2 (AC=0) or Control 3 (AC=1) (write). SR2: AP/FV/RxIdle/RxAbort/Err/DCD/Ovrn/RDA.")]
        [ChipRegisterBits(typeof(MC6854Status2Bits), Access = RegisterAccess.ReadOnly)]
        Status2OrControl23 = 1,

        /// <summary>Offset 2 — Receive FIFO (read, pops a byte) / Transmit FIFO continue (write).</summary>
        [System.ComponentModel.Description("Rx FIFO (read, pops a byte) / Tx FIFO continue-data (write).")]
        FifoContinue = 2,

        /// <summary>Offset 3 — Receive FIFO (read) / Transmit FIFO last-data (AC=0) or Control Register 4 (AC=1) (write).</summary>
        [System.ComponentModel.Description("Rx FIFO (read) / Tx FIFO last-data, closes frame (AC=0) or Control 4 (AC=1) (write).")]
        FifoLastOrControl4 = 3,
    }

    /// <summary>Bit decode for MC6854 Status Register 1 (read side of offset 0).</summary>
    [Flags]
    public enum MC6854Status1Bits : byte
    {
        /// <summary>Bit 0 — Receiver Data Available: a byte is ready to read from the Rx FIFO.</summary>
        [System.ComponentModel.Description("RDA — Receiver Data Available")]
        RDA = 1 << 0,
        /// <summary>Bit 1 — Status #2 Read Request: a bit is set in SR2 (read SR2 at offset 1).</summary>
        [System.ComponentModel.Description("S2RQ — Status Register 2 Read Request")]
        S2RQ = 1 << 1,
        /// <summary>Bit 2 — Flag Detected on the receive line (when CR3 FDSE is enabled).</summary>
        [System.ComponentModel.Description("FD — Flag Detected")]
        FD = 1 << 2,
        /// <summary>Bit 4 — Clear To Send (modem input).</summary>
        [System.ComponentModel.Description("CTS — Clear To Send")]
        CTS = 1 << 4,
        /// <summary>Bit 5 — Transmitter Underrun (Tx FIFO ran dry mid-frame).</summary>
        [System.ComponentModel.Description("TxU — Transmitter Underrun")]
        TxU = 1 << 5,
        /// <summary>Bit 6 — Transmitter Data Register Available: the Tx FIFO can accept a byte.</summary>
        [System.ComponentModel.Description("TDRA — Transmitter Data Register Available")]
        TDRA = 1 << 6,
        /// <summary>Bit 7 — Interrupt Request asserted (mirrors the IRQ output pin).</summary>
        [System.ComponentModel.Description("IRQ — Interrupt Request asserted")]
        IRQ = 1 << 7,
    }

    /// <summary>Bit decode for MC6854 Status Register 2 (read side of offset 1, also flagged via SR1.S2RQ).</summary>
    [Flags]
    public enum MC6854Status2Bits : byte
    {
        /// <summary>Bit 0 — Address Present: the byte currently at the head of the Rx FIFO is an address field.</summary>
        [System.ComponentModel.Description("AP — Address Present")]
        AP = 1 << 0,
        /// <summary>Bit 1 — Frame Valid: the last byte of a received frame has reached the FIFO head (frame complete).</summary>
        [System.ComponentModel.Description("FV — Frame Valid (end of frame)")]
        FV = 1 << 1,
        /// <summary>Bit 2 — Receiver Idle.</summary>
        [System.ComponentModel.Description("RxIdle — Receiver Idle")]
        RxIdle = 1 << 2,
        /// <summary>Bit 3 — Receiver Abort (7+ ones seen).</summary>
        [System.ComponentModel.Description("RxAbort — Receiver Abort")]
        RxAbort = 1 << 3,
        /// <summary>Bit 4 — Error (CRC / frame error).</summary>
        [System.ComponentModel.Description("Err — CRC / frame error")]
        Err = 1 << 4,
        /// <summary>Bit 5 — Data Carrier Detect (modem input).</summary>
        [System.ComponentModel.Description("DCD — Data Carrier Detect")]
        DCD = 1 << 5,
        /// <summary>Bit 6 — Receiver Overrun (Rx FIFO overflowed).</summary>
        [System.ComponentModel.Description("Ovrn — Receiver Overrun")]
        Ovrn = 1 << 6,
        /// <summary>Bit 7 — Receiver Data Available (copy of SR1.RDA).</summary>
        [System.ComponentModel.Description("RDA — Receiver Data Available (copy)")]
        RDA = 1 << 7,
    }

    /// <summary>Bit decode for MC6854 Control Register 1 (write side of offset 0).</summary>
    [Flags]
    public enum MC6854Control1Bits : byte
    {
        /// <summary>Bit 0 — Address Control: multiplexes offsets 1 and 3 between CR2/CR3 and Tx-last/CR4.</summary>
        [System.ComponentModel.Description("AC — Address Control")]
        Ac = 1 << 0,
        /// <summary>Bit 1 — Receiver Interrupt Enable.</summary>
        [System.ComponentModel.Description("RIE — Receiver Interrupt Enable")]
        Rie = 1 << 1,
        /// <summary>Bit 2 — Transmitter Interrupt Enable.</summary>
        [System.ComponentModel.Description("TIE — Transmitter Interrupt Enable")]
        Tie = 1 << 2,
        /// <summary>Bit 3 — Rx DMA / status-suppress mode (suppresses the RDA interrupt).</summary>
        [System.ComponentModel.Description("RDSR — Rx DMA request mode")]
        Rdsr = 1 << 3,
        /// <summary>Bit 4 — Tx DMA / status-suppress mode (suppresses the TDRA interrupt).</summary>
        [System.ComponentModel.Description("TDSR — Tx DMA request mode")]
        Tdsr = 1 << 4,
        /// <summary>Bit 5 — Receiver Frame Discontinue: abort the current Rx frame.</summary>
        [System.ComponentModel.Description("DISC — Receiver Frame Discontinue")]
        Disc = 1 << 5,
        /// <summary>Bit 6 — Receiver Reset.</summary>
        [System.ComponentModel.Description("RxRS — Receiver Reset")]
        RxReset = 1 << 6,
        /// <summary>Bit 7 — Transmitter Reset.</summary>
        [System.ComponentModel.Description("TxRS — Transmitter Reset")]
        TxReset = 1 << 7,
    }

    /// <summary>Bit decode for MC6854 Control Register 2 (write side of offset 1 when CR1.AC = 0).</summary>
    [Flags]
    public enum MC6854Control2Bits : byte
    {
        /// <summary>Bit 0 — Prioritized Status Enable: present one SR2 Rx priority at a time, advanced by Clear-Rx-Status.</summary>
        [System.ComponentModel.Description("PSE — Prioritized Status Enable")]
        Pse = 1 << 0,
        /// <summary>Bit 1 — 2-byte transfer mode: RDA/TDRA assert only with two FIFO bytes of space/data.</summary>
        [System.ComponentModel.Description("2-byte — Two-byte transfer mode")]
        TwoByteTransfer = 1 << 1,
        /// <summary>Bit 2 — Flag / Mark idle select (what is transmitted when the Tx line is idle).</summary>
        [System.ComponentModel.Description("F/M IDLE — Flag/Mark idle select")]
        FlagMarkIdle = 1 << 2,
        /// <summary>Bit 3 — SR1 b6 select: 0 = TDRA (data-register available), 1 = FC (frame complete).</summary>
        [System.ComponentModel.Description("TDRA/FC — SR1 b6 select")]
        TdraSelect = 1 << 3,
        /// <summary>Bit 4 — Transmit Last Data: the most-recent Tx byte is the frame's last → close the frame.</summary>
        [System.ComponentModel.Description("TxLast — Transmit Last Data")]
        TxLast = 1 << 4,
        /// <summary>Bit 5 — Clear Receiver Status: clear the SR2 Rx bits (and advance PSE).</summary>
        [System.ComponentModel.Description("CLR RxST — Clear Receiver Status")]
        ClearRxStatus = 1 << 5,
        /// <summary>Bit 6 — Clear Transmitter Status: clear the SR1 Tx bits.</summary>
        [System.ComponentModel.Description("CLR TxST — Clear Transmitter Status")]
        ClearTxStatus = 1 << 6,
        /// <summary>Bit 7 — Request To Send.</summary>
        [System.ComponentModel.Description("RTS — Request To Send")]
        Rts = 1 << 7,
    }

    /// <summary>
    /// Emulates the Motorola MC6854 ADLC at the frame level for Acorn Econet. Models the
    /// CPU register surface (CR1-CR4 / SR1-SR2 / Tx+Rx FIFOs) + IRQ, with a whole-frame
    /// transmit/receive interface (the bit-serial path is deferred — see the file header).
    /// </summary>
    [Chip(1_000_000,
        Name = "MC6854 ADLC",
        Description = "Advanced Data Link Controller — HDLC frame controller (Acorn Econet)",
        Manufacturer = "Motorola",
        PartNumber = "MC6854",
        Year = 1977)]
    [ChipRegisterMap(typeof(MC6854Register))]
    public class MC6854ADLC : ChipBase, IMemoryDevice
    {
        // ── CR1 bits (mc6854.cpp:66-75) — single source of truth = MC6854Control1Bits ──
        private const byte Cr1Ac = (byte)MC6854Control1Bits.Ac;            // Address Control — multiplexes offsets 1 and 3
        private const byte Cr1Rie = (byte)MC6854Control1Bits.Rie;         // Receiver Interrupt Enable
        private const byte Cr1Tie = (byte)MC6854Control1Bits.Tie;         // Transmitter Interrupt Enable
        private const byte Cr1Rdsr = (byte)MC6854Control1Bits.Rdsr;       // Rx DMA request (suppresses RDA IRQ)
        private const byte Cr1Tdsr = (byte)MC6854Control1Bits.Tdsr;       // Tx DMA request (suppresses TDRA IRQ)
        private const byte Cr1Disc = (byte)MC6854Control1Bits.Disc;       // Discontinue receive (abort the Rx FIFO)
        private const byte Cr1RxReset = (byte)MC6854Control1Bits.RxReset; // Receiver reset
        private const byte Cr1TxReset = (byte)MC6854Control1Bits.TxReset; // Transmitter reset

        // ── CR2 bits (mc6854.cpp:78-88 / BeebEm Econet.cpp:90-98) — source of truth = MC6854Control2Bits ──
        private const byte Cr2Pse = (byte)MC6854Control2Bits.Pse;             // Prioritized Status Enable — cycles SR2 Rx priority on each ack
        private const byte Cr2TwoByte = (byte)MC6854Control2Bits.TwoByteTransfer; // RDA/TDRA assert only with >=2 FIFO bytes
        private const byte Cr2TdraSelect = (byte)MC6854Control2Bits.TdraSelect;   // SR1b6 select: 0 = TDRA, 1 = FC (frame complete)
        private const byte Cr2TxLast = (byte)MC6854Control2Bits.TxLast;          // mark the current frame's last byte → close frame
        private const byte Cr2ClrRxStatus = (byte)MC6854Control2Bits.ClearRxStatus; // clear Rx status bits
        private const byte Cr2ClrTxStatus = (byte)MC6854Control2Bits.ClearTxStatus; // clear Tx status bits
        private const byte Cr2Rts = (byte)MC6854Control2Bits.Rts;            // Request To Send (enables transmission)

        // ── SR1 bits (mc6854.cpp:117-124) — single source of truth = MC6854Status1Bits ──
        private const byte Sr1Rda = (byte)MC6854Status1Bits.RDA;
        private const byte Sr1S2rq = (byte)MC6854Status1Bits.S2RQ;
        private const byte Sr1Fd = (byte)MC6854Status1Bits.FD;
        private const byte Sr1Cts = (byte)MC6854Status1Bits.CTS;
        private const byte Sr1TxU = (byte)MC6854Status1Bits.TxU;
        private const byte Sr1Tdra = (byte)MC6854Status1Bits.TDRA;
        private const byte Sr1Irq = (byte)MC6854Status1Bits.IRQ;

        // ── SR2 bits (mc6854.cpp:126-137) — single source of truth = MC6854Status2Bits ──
        private const byte Sr2Ap = (byte)MC6854Status2Bits.AP;
        private const byte Sr2Fv = (byte)MC6854Status2Bits.FV;
        private const byte Sr2RxIdle = (byte)MC6854Status2Bits.RxIdle;
        private const byte Sr2RxAbort = (byte)MC6854Status2Bits.RxAbort;
        private const byte Sr2Err = (byte)MC6854Status2Bits.Err;
        private const byte Sr2Dcd = (byte)MC6854Status2Bits.DCD;
        private const byte Sr2Ovrn = (byte)MC6854Status2Bits.Ovrn;
        private const byte Sr2Rda = (byte)MC6854Status2Bits.RDA;

        // Frame buffers grow on demand and are reused across frames (no per-frame alloc).
        private const int InitialFrameCapacity = 512;

        /// <summary>Raised when the guest closes a transmit frame.</summary>
        public event AdlcFrameTransmitted? OnFrameTransmitted;

        /// <summary>Raised when the IRQ output line changes state.</summary>
        public event AdlcInterruptHandler? OnIRQ;

        /// <summary>
        /// Diagnostic trace of every CPU register access, fired AFTER the access has been applied.
        /// Off unless a subscriber attaches; intended for debugging the Econet driver handshake.
        /// </summary>
        public event AdlcRegisterAccessHandler? OnRegisterAccess;

        /// <summary>Diagnostic: bytes still unread in the Rx FIFO (for tracing a stuck receive).</summary>
        public int DebugRxRemaining => _rxLen - _rxPos;

        /// <summary>Diagnostic: the Frame-Valid latch state (for tracing a stuck inactive-idle).</summary>
        public bool DebugFvLatch => _fvLatch;

        private byte _cr1, _cr2, _cr3, _cr4;
        private byte _sr1, _sr2;

        // Transmit-side frame accumulation.
        private byte[] _txFrame = new byte[InitialFrameCapacity];
        private int _txLen;

        // Receive-side frame: bytes pending to be read by the CPU.
        private byte[] _rxFrame = new byte[InitialFrameCapacity];
        private int _rxLen;
        private int _rxPos;

        // A frame that arrived while the receiver was held in reset (the CPU was mid-transmit). Our
        // AUN gateway replies synchronously where a real Econet peer would wait for the line to turn
        // around, so we hold the reply here and deliver it the instant the driver releases RxReset.
        private byte[] _pendingRx = new byte[InitialFrameCapacity];
        private int _pendingRxLen;
        private bool _deliverPendingOnPoll;   // deliver the held frame on the NEXT poll, not instantly on RxReset release

        // Per-byte RX trickle. A real MC6854 receives one byte at a time at the line rate: each byte
        // sets RDA → IRQ, the CPU reads it (RDA clears), the next byte arrives → RDA → IRQ again. The
        // Acorn NFS NMI handler relies on this — it reads a received frame ONE byte per NMI, so every
        // byte needs its OWN IRQ edge. We model it by dropping RDA right after a read (this flag) and
        // re-asserting it on the next line poll, so the IRQ re-edges per byte (BeebEm TimeBetweenBytes).
        private bool _rxBytePending;

        // Per-byte TX trickle — the transmit mirror of _rxBytePending. A real MC6854 sends one byte
        // at the line rate: TDRA (SR1 b6) drops the moment the CPU writes a byte to the Tx FIFO (it
        // is momentarily full) and re-asserts when that byte is serialised, ready for the next. The
        // Acorn NFS DATA half of the four-way is NMI-DRIVEN — its foreground code just spins on the
        // transmit IRQ (BMI loop) while the NMI handler pushes the bytes — so every Tx byte needs its
        // OWN IRQ edge. An always-ready TDRA leaves the edge-triggered Econet NMI permanently high
        // after the first byte (no falling edge), so the second byte's NMI never fires and the
        // transmit stalls reading SR1=C0 forever. We model the byte clock by dropping TDRA on the
        // write (this flag) and re-asserting it on the next line poll — one IRQ edge per byte.
        private bool _txBytePending;

        // Frame-Valid latch (SR2 b1). Set when a received frame's last byte reaches the FIFO head;
        // cleared only by Clear-Rx-Status or Rx-reset (BeebEm Econet.cpp:2299-2304).
        private bool _fvLatch;

        private bool _lastIrq;  // edge-detect so OnIRQ fires only on a real transition

        // ── Econet line-state model (BeebEm Econet.cpp) — what DNFS's "*I AM" line-claim watches ──
        private bool _idle = true;   // the Econet line is inactive-idle (Rx drained, not in Rx reset, no FV)
        private bool _flagFill;      // a frame was just transmitted → line is flag-filling (suppresses the idle bit)
        private int _sr2pse;         // Prioritized-Status-Enable level (0-4): which SR2 Rx bit is currently presented
        private byte _sr1b2cause;    // remembers which SR2 bit(s) raised S2RQ (SR1 b1), so it clears only when they go
        private byte _irqCause;      // remembers which SR1 bit(s) raised IRQ, so IRQ clears only when ALL causes go

        private bool _idleRefresh;   // true only inside PollLine: the free-running poll, not a CPU access, (re)asserts inactive-idle
        private bool _idleIrqArmed = true; // idle raises the INTERRUPT once per idle period; the BIT still toggles for the foreground poll

        // Flag-fill auto-clears after this many line polls if no reply arrives — BeebEm's
        // EconetFlagFillTimeout (~500k CPU cycles ≈ 0.25 s at 2 MHz; PollLine runs every ~128
        // cycles → ~4000 polls). Without it, a transmit whose peer never answers leaves the line
        // permanently flag-filling, so inactive-idle never returns and the driver hangs waiting for
        // an ack instead of timing out with "Not listening".
        private const int FlagFillTimeoutPolls = 4000;
        private int _flagFillPollsRemaining;

        // Status snapshot captured at the START of each register access — BEFORE the control-write
        // side effects clear any bits — so the edge-derived IRQ logic also sees FALLING edges
        // (e.g. a Clear-Rx-Status write dropping S2RQ). Mirrors BeebEm's ADLCtemp snapshot.
        private byte _evalPrevSr1;
        private byte _evalPrevSr2;

        private uint _startAddress;
        private uint _endAddress;
        private ushort _memoryType;

        /// <summary>
        /// Construct an MC6854 ADLC. The chip decodes the low two address lines (RS0/RS1)
        /// of <paramref name="startAddress"/>, mirroring its four registers across the
        /// whole window — so a host can map it at any naturally-aligned span (e.g. the
        /// BBC's <c>$FEA0-$FEBF</c>).
        /// </summary>
        /// <param name="startAddress">First address of the chip's window.</param>
        /// <param name="length">Window length in bytes (mirrors every 4).</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public MC6854ADLC(uint startAddress, uint length, string name = "MC6854ADLC")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;
            ResetState();
        }

        // ── IMemoryDevice ─────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        // ── Diagnostics ───────────────────────────────────────────────────────────

        /// <summary>Status Register 1 — side-effect-free snapshot for the debugger.</summary>
        public byte StatusRegister1 => _sr1;

        /// <summary>Status Register 2 — side-effect-free snapshot for the debugger.</summary>
        public byte StatusRegister2 => _sr2;

        /// <summary>True while the IRQ output is asserted.</summary>
        public bool IrqAsserted => (_sr1 & Sr1Irq) != 0;

        /// <summary>Debug-safe read: returns what <see cref="ReadByte"/> would, without popping the Rx FIFO or touching status / IRQ.</summary>
        /// <param name="address">Register address to peek.</param>
        /// <returns>The byte the guest would see, without side effects.</returns>
        public byte PeekByte(uint address)
        {
            switch ((address - _startAddress) & 0x03)
            {
                case 0: return _sr1;
                case 1: return _sr2;
                default: return _rxPos < _rxLen ? _rxFrame[_rxPos] : (byte)0;
            }
        }

        // ── CPU register access ─────────────────────────────────────────────────────

        /// <summary>
        /// Read a chip register. Offset 0 = SR1, offset 1 = SR2, offsets 2/3 pop the Rx FIFO.
        /// </summary>
        /// <param name="address">Memory-mapped register address.</param>
        /// <returns>The register value.</returns>
        public byte ReadByte(uint address)
        {
            int offset = (int)((address - _startAddress) & 0x03);
            byte value;
            switch (offset)
            {
                case 0:
                    value = _sr1;
                    break;

                case 1:
                    // Reading SR2 acknowledges the S2RQ request (mc6854.cpp:685, 749).
                    value = _sr2;
                    break;

                default:    // offsets 2 and 3 both read the Rx FIFO
                    value = PopReceiveByte();
                    break;
            }

            OnRegisterAccess?.Invoke(false, offset, value, _sr1, _sr2);
            return value;
        }

        /// <summary>
        /// Write a chip register. Offset 0 = CR1; offset 1 = CR2 (AC=0) or CR3 (AC=1);
        /// offset 2 pushes a Tx data byte; offset 3 pushes the Tx LAST byte and closes the
        /// frame (AC=0) or writes CR4 (AC=1).
        /// </summary>
        /// <param name="address">Memory-mapped register address.</param>
        /// <param name="value">Byte to write.</param>
        public void WriteByte(uint address, byte value)
        {
            // Snapshot status BEFORE the control-register side effects so Recompute's edge logic
            // sees both rising and falling status edges (BeebEm ADLCtemp).
            _evalPrevSr1 = _sr1;
            _evalPrevSr2 = _sr2;

            int offset = (int)((address - _startAddress) & 0x03);
            switch (offset)
            {
                case 0:
                    WriteControl1(value);
                    break;

                case 1:
                    if ((_cr1 & Cr1Ac) != 0) _cr3 = value;   // AC=1 → CR3
                    else WriteControl2(value);               // AC=0 → CR2
                    break;

                case 2:
                    PushTransmitByte(value, last: false);
                    break;

                case 3:
                    if ((_cr1 & Cr1Ac) != 0) _cr4 = value;   // AC=1 → CR4
                    else PushTransmitByte(value, last: true); // AC=0 → Tx last → close frame
                    break;
            }

            OnRegisterAccess?.Invoke(true, offset, value, _sr1, _sr2);
        }

        // ── Frame interface (the Econet bus wires to these) ──────────────────────────

        /// <summary>
        /// Deliver an inbound Econet frame to the receiver. The bytes are copied into the
        /// Rx buffer; the CPU then reads them one at a time via the Rx FIFO, with AP set on
        /// the first (address) byte and FV set when the last byte reaches the FIFO head.
        /// Mirrors MAME <c>send_frame()</c> (mc6854.cpp:595).
        /// </summary>
        /// <param name="frame">The frame payload (address + control + data; no flags / CRC).</param>
        /// <returns><c>true</c> if accepted, <c>false</c> if the receiver is reset/busy.</returns>
        public bool InjectFrame(ReadOnlySpan<byte> frame)
        {
            if (frame.Length == 0) return false;

            // Receiver held in reset: the CPU is mid-transmit (mc6854.cpp:796-804 drops it on real
            // hardware). But our AUN gateway synthesises the reply synchronously, where a real peer
            // would not answer until we turned the line around — so HOLD the frame and deliver it the
            // moment the driver releases RxReset (see WriteControl1). One frame is enough: the
            // four-way handshake is strictly one transaction in flight.
            if ((_cr1 & Cr1RxReset) != 0)
            {
                if (_pendingRx.Length < frame.Length)
                    _pendingRx = new byte[frame.Length];
                frame.CopyTo(_pendingRx);
                _pendingRxLen = frame.Length;
                return true;
            }

            _evalPrevSr1 = _sr1;
            _evalPrevSr2 = _sr2;
            LoadReceiveFrame(frame);
            return true;
        }

        /// <summary>Copy an inbound frame into the Rx FIFO and recompute status (RDA/AP/FV + IRQ).</summary>
        /// <param name="frame">The frame payload (address + control + data; no flags / CRC).</param>
        private void LoadReceiveFrame(ReadOnlySpan<byte> frame)
        {
            if (frame.Length > _rxFrame.Length)
                _rxFrame = new byte[frame.Length];
            frame.CopyTo(_rxFrame);
            _rxLen = frame.Length;
            _rxPos = 0;
            _rxBytePending = false;   // first byte is available immediately

            // The peer has replied → our post-transmit flag-fill window is over (Econet.cpp:1709
            // sets it on send; the inbound reply ends it). The line is now carrying data, not idle.
            _flagFill = false;
            _flagFillPollsRemaining = 0;

            Recompute();
        }

        /// <summary>
        /// Free-running line poll — the host calls this at the Econet byte rate (BeebEm's
        /// <c>TimeBetweenBytes</c>, 128 CPU cycles) to refresh the line status, in particular to
        /// (re)assert the inactive-idle bit while the line is quiet.
        /// </summary>
        /// <remarks>
        /// Unlike a CPU register access, the poll is the ONLY thing that asserts inactive-idle, so a
        /// driver that clears Rx status and then polls SR2 sees the bit toggle (cleared by its write,
        /// re-asserted by the next poll) rather than a permanently-marking line. The idle status is
        /// only meaningful once the driver releases the receiver reset, so this is a no-op during a
        /// normal (non-Econet) boot.
        /// </remarks>
        public void PollLine()
        {
            // Flag-fill times out if the peer never replies — the line then falls back to idle and
            // the driver can detect "no response" instead of waiting forever (BeebEm Econet.cpp:
            // 2122-2128). A real inbound reply clears it earlier (see InjectFrame).
            if (_flagFill && _flagFillPollsRemaining > 0)
            {
                _flagFillPollsRemaining--;
                if (_flagFillPollsRemaining == 0)
                    _flagFill = false;
            }

            // Deliver a frame held over the transmit→receive turnaround, one poll after the receiver
            // reset was released (see WriteControl1) — the BeebEm-style delay the driver needs.
            if (_deliverPendingOnPoll && _pendingRxLen > 0)
            {
                _deliverPendingOnPoll = false;
                int len = _pendingRxLen;
                _pendingRxLen = 0;
                _evalPrevSr1 = _sr1;
                _evalPrevSr2 = _sr2;
                LoadReceiveFrame(_pendingRx.AsSpan(0, len));
                return;
            }

            // The next received byte "arrives" — re-assert RDA (a fresh IRQ edge) for the NMI that
            // reads it (see _rxBytePending). One byte per poll = BeebEm's TimeBetweenBytes trickle.
            _rxBytePending = false;

            // The byte clock also drains the transmitter: a byte written since the last poll has now
            // been serialised, so TDRA re-asserts (a fresh Tx IRQ edge) for the NMI to push the next
            // one (see _txBytePending). This is what makes the NMI-driven DATA transmit progress.
            _txBytePending = false;

            _evalPrevSr1 = _sr1;
            _evalPrevSr2 = _sr2;
            _idleRefresh = true;
            Recompute();
            _idleRefresh = false;
        }

        // ── ChipBase ──────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset() => ResetState();

        private void ResetState()
        {
            // Power-on: both receiver and transmitter held in reset (mc6854.cpp:221).
            _cr1 = (byte)(Cr1RxReset | Cr1TxReset);
            _cr2 = _cr3 = _cr4 = 0;
            _sr1 = 0;
            _sr2 = 0;
            _txLen = 0;
            _rxLen = 0;
            _rxPos = 0;
            _pendingRxLen = 0;
            _deliverPendingOnPoll = false;
            _rxBytePending = false;
            _txBytePending = false;
            _fvLatch = false;
            _lastIrq = false;
            _idle = true;
            _idleIrqArmed = true;
            _flagFill = false;
            _flagFillPollsRemaining = 0;
            _sr2pse = 0;
            _sr1b2cause = 0;
            _irqCause = 0;
            _evalPrevSr1 = 0;
            _evalPrevSr2 = 0;
            Recompute();
        }

        // ── Private helpers ─────────────────────────────────────────────────────────

        private void WriteControl1(byte value)
        {
            _cr1 = value;

            // Receiver reset: drop the Rx FIFO + clear Rx status (mc6854.cpp:796-804). Also
            // drop the idle presentation + PSE/S2RQ memory (Econet.cpp:1309-1317): a reset
            // receiver is, by definition, not "inactive-idle".
            if ((value & Cr1RxReset) != 0)
            {
                _rxLen = 0;
                _rxPos = 0;
                _rxBytePending = false;
                _fvLatch = false;
                _sr2 &= unchecked((byte)~(Sr2Ap | Sr2Fv | Sr2RxIdle | Sr2RxAbort | Sr2Err | Sr2Ovrn | Sr2Rda));
                _sr1 &= unchecked((byte)~Sr1Rda);
                _idle = false;
                _sr2pse = 0;
                _sr1b2cause = 0;
            }

            // Discontinue: abort the current Rx frame but keep sync (mc6854.cpp:790-795).
            if ((value & Cr1Disc) != 0)
            {
                _rxLen = 0;
                _rxPos = 0;
                _sr1 &= unchecked((byte)~Sr1Rda);
                _sr2 &= unchecked((byte)~Sr2Rda);
            }

            // Transmitter reset: drop the Tx frame + Tx status (mc6854.cpp:805-811). The line
            // is no longer flag-filling on our behalf.
            if ((value & Cr1TxReset) != 0)
            {
                _txLen = 0;
                _sr1 &= unchecked((byte)~(Sr1TxU | Sr1Tdra));
                _txBytePending = false;
                _flagFill = false;
            }

            // Releasing the receiver reset with a frame held from the transmit turnaround (see
            // InjectFrame): deliver it on the NEXT line poll, not instantly. The driver needs a
            // moment after turning the line around to arm its receiver before the reply lands —
            // delivering it in the same instruction makes it re-scout. This mirrors BeebEm, which
            // injects the synthesised scout-ack from its poll loop a tick AFTER the scout, not inline.
            if ((value & Cr1RxReset) == 0 && _pendingRxLen > 0)
                _deliverPendingOnPoll = true;

            Recompute();
        }

        private void WriteControl2(byte value)
        {
            _cr2 = value;

            // Clear Rx status bits (mc6854.cpp:846-854 / Econet.cpp:1281-1305). This is how
            // DNFS ACKNOWLEDGES the idle interrupt: it clears the Rx status AND advances the
            // PSE priority so the very-much-still-idle line does NOT immediately re-present the
            // idle bit (which is exactly what would otherwise storm the Econet NMI).
            if ((value & Cr2ClrRxStatus) != 0)
            {
                // Acking a COMPLETE frame (FV latched) discards any bytes the driver left unread — the
                // NFS handler reads only what it needs then stops on FV, so a frame can have a trailing
                // byte still queued. Drop it now (the frame is done) so rxRemaining returns to 0; else
                // FV re-arms from the stale byte every Recompute and the line never goes inactive-idle
                // — exactly the "Line Jammed" a *CAT hit right after a successful *I AM login.
                if (_fvLatch && _rxPos < _rxLen)
                {
                    _rxLen = 0;
                    _rxPos = 0;
                    _rxBytePending = false;
                }

                _sr2 &= unchecked((byte)~(Sr2Ap | Sr2Fv | Sr2RxIdle | Sr2RxAbort | Sr2Err | Sr2Ovrn));
                _sr1 &= unchecked((byte)~Sr1S2rq);
                _fvLatch = false;

                if ((_cr2 & Cr2Pse) != 0 && _sr2pse > 0)
                {
                    _sr2pse++;            // advance to the next-lower priority (Econet.cpp:1296-1301)
                    if (_sr2pse > 4) _sr2pse = 0;
                }
                else
                {
                    _sr2pse = 0;
                }

                _sr1b2cause = 0;          // the S2RQ cause has been acknowledged
            }

            // Clear Tx status bits (mc6854.cpp:855-862). Ending the flag-fill window.
            if ((value & Cr2ClrTxStatus) != 0)
            {
                _sr1 &= unchecked((byte)~(Sr1TxU | Sr1Cts));
                _flagFill = false;
            }

            // TxLast: the most-recently-pushed Tx byte is the frame's last → close it now
            // (mc6854.cpp:844-845). The BBC NFS sets this after writing the final data byte.
            if ((value & Cr2TxLast) != 0 && _txLen > 0)
                CloseTransmitFrame();

            Recompute();
        }

        private void PushTransmitByte(byte value, bool last)
        {
            // A transmitter held in reset ignores Tx writes (mc6854.cpp:805-811).
            if ((_cr1 & Cr1TxReset) != 0) return;

            if (_txLen >= _txFrame.Length)
            {
                byte[] grown = new byte[_txFrame.Length * 2];
                Array.Copy(_txFrame, grown, _txLen);
                _txFrame = grown;
            }
            _txFrame[_txLen++] = value;

            // Byte just entered the Tx FIFO — drop TDRA until the next line poll serialises it, so the
            // next byte gets a fresh IRQ edge (see _txBytePending). One NMI per transmitted byte.
            _txBytePending = true;

            if (last)
                CloseTransmitFrame();

            Recompute();
        }

        private void CloseTransmitFrame()
        {
            if (_txLen > 0)
                OnFrameTransmitted?.Invoke(_txFrame.AsSpan(0, _txLen));
            _txLen = 0;

            // Sending a packet puts the peer (and the line) into flag-fill while it deals with
            // the frame (Econet.cpp:1707-1710). This suppresses the inactive-idle bit so that
            // DNFS, having just transmitted, does not immediately re-trip its own idle NMI. It is
            // armed with a TIMEOUT so a peer that never replies eventually lets the line fall back
            // to idle (the driver then reports "Not listening" instead of hanging).
            _flagFill = true;
            _flagFillPollsRemaining = FlagFillTimeoutPolls;
        }

        private byte PopReceiveByte()
        {
            _evalPrevSr1 = _sr1;
            _evalPrevSr2 = _sr2;

            if (_rxPos >= _rxLen)
            {
                Recompute();
                return 0;
            }

            byte value = _rxFrame[_rxPos++];
            // The byte just left the FIFO; the next one has not "arrived" yet. Drop RDA now so the
            // next line poll re-asserts it as a fresh IRQ edge — one NMI per received byte.
            _rxBytePending = true;
            Recompute();
            return value;
        }

        /// <summary>
        /// Recompute the whole CPU-visible status surface (SR1/SR2 + S2RQ + IRQ) from the Rx/Tx
        /// buffers and the line-idle / flag-fill state, then drive the IRQ output.
        /// </summary>
        /// <remarks>
        /// Faithful port of BeebEm's <c>Econet_poll</c> status section (Econet.cpp:2243-2489):
        ///  - TDRA (SR1 b6) tracks transmitter readiness and is NOT gated on RTS.
        ///  - the SR2 Rx bits (AP / FV / inactive-idle / RDA) reflect the receive buffer + line.
        ///  - PSE (CR2 b0) presents ONE Rx priority at a time and is advanced by a Clear-Rx-Status
        ///    write, so an idle line interrupts exactly once instead of storming the NMI.
        ///  - the IRQ is EDGE-derived: a newly-set status bit asserts it, and it clears only once
        ///    every remembered cause (<see cref="_irqCause"/>) has gone away.
        /// </remarks>
        private void Recompute()
        {
            byte prevSr1 = _evalPrevSr1;
            byte prevSr2 = _evalPrevSr2;

            int rxRemaining = _rxLen - _rxPos;
            bool twoByte = (_cr2 & Cr2TwoByte) != 0;
            bool rxReset = (_cr1 & Cr1RxReset) != 0;

            // SR2b5 DCD — the Econet line is up (we always have a gateway seat). Compute first;
            // TDRA depends on it (Econet.cpp:2251).
            SetBit(ref _sr2, Sr2Dcd, false);

            // SR1b3 FLAG_DETECTED — held set while the line is flag-filling (BeebEm Econet.cpp:
            // 2185-2192). The ROM reads this as "the peer received my scout and is holding the line
            // with flags" — the confirmation it needs before it commits the data half of the four-way.
            // Our flag-fill is set when WE transmit (the peer enters flag-fill to deal with it) and
            // cleared when the reply arrives, so FD tracks it directly.
            SetBit(ref _sr1, Sr1Fd, _flagFill);

            // SR1b4 CTS — Clear To Send. THE bit the Acorn NFS line-claim spins on before it will
            // transmit (BeebEm Econet.cpp:2194-2227, "nfs then loops waiting for CTS high!"). On
            // Econet /CTS is a NAND of clock-present (DCD) and collision-detect; with the line up and
            // no collisions it follows !RTS: CTS is HIGH while RTS is de-asserted, and the NFS ROM
            // waits for exactly that before claiming the line, then asserts RTS (which drops CTS) and
            // clears Tx status to start the transmit. The status bit is only CLEARED by the CPU
            // (Clear-Tx-Status, handled in WriteControl2); here we only (re)assert it while the line
            // is high and the receiver is live. Computed before TDRA, which is gated on !CTS.
            if ((_cr1 & Cr1RxReset) == 0 && (_cr2 & Cr2Rts) == 0)
                SetBit(ref _sr1, Sr1Cts, true);
            else if ((_cr2 & Cr2Rts) != 0)
                SetBit(ref _sr1, Sr1Cts, false);   // RTS asserted → clear-to-send → CTS drops (Econet.cpp:2211-2214)

            // ── SR1b6 TDRA — transmitter ready (Econet.cpp:2243-2283). NOT gated on RTS. ──
            if ((_cr1 & Cr1TxReset) == 0)
            {
                if ((_cr2 & Cr2TdraSelect) == 0)   // TDRA (data-register-available) mode
                {
                    // The HLE accumulates the WHOLE frame in _txFrame and only emits it on close, so
                    // unlike real hardware (whose 3-byte Tx FIFO drains as bytes are serialised and
                    // re-asserts TDRA per byte — BeebEm Econet.cpp:2248-2249) our FIFO never blocks.
                    // TDRA must therefore stay ready for as long as the transmitter is enabled and
                    // clear-to-send — otherwise the driver, which writes a byte then waits for TDRA
                    // before the next, stalls after the first byte (in 2-byte mode, after two). So
                    // the only gates are CTS and DCD, NOT an accumulated-length threshold.
                    // Gated on CTS and DCD as before, PLUS the per-byte trickle: a byte written since
                    // the last line poll holds TDRA low (FIFO momentarily full) so it re-asserts as a
                    // fresh IRQ edge on the next poll — the edge the NMI-driven DATA transmit needs.
                    bool ok = !_txBytePending && (_sr1 & Sr1Cts) == 0 && (_sr2 & Sr2Dcd) == 0;
                    SetBit(ref _sr1, Sr1Tdra, ok);
                }
                else                                // FC (frame-complete) mode
                {
                    SetBit(ref _sr1, Sr1Tdra, _txLen == 0);
                }
            }

            // ── SR1b0 / SR2b7 RDA — a byte (or 2 in two-byte mode) waits in the Rx FIFO ──
            // Gated by the per-byte trickle: right after a read the next byte has not "arrived" yet
            // (_rxBytePending), so RDA drops until the next line poll re-asserts it — giving the NMI
            // handler one IRQ edge per received byte (the Acorn NFS frame-receive loop needs this).
            bool rxAvail = rxRemaining > 0 && !_rxBytePending;
            bool rda = rxAvail && (!twoByte || rxRemaining >= 2);
            SetBit(ref _sr1, Sr1Rda, rda);
            SetBit(ref _sr2, Sr2Rda, rda);

            // ── SR2 Rx status (only when the receiver is live) ──
            if (!rxReset)
            {
                // AP — the head byte is the frame's address field (mc6854.cpp:464; Econet.cpp:2287-2297).
                SetBit(ref _sr2, Sr2Ap, rxAvail && _rxPos == 0);

                // FV — Frame Valid. A true LATCH (BeebEm Econet.cpp:2299-2304: "set in rx - only reset
                // by ClearRx or RxReset"): set once the last byte has reached/passed the FIFO head, and
                // NOT recomputed away — the NFS handler reads the final byte and THEN tests FV in the
                // same NMI, so it must still be set after that read, and it must survive until the CPU
                // acks the frame. Cleared in WriteControl1 (Rx-reset) / WriteControl2 (Clear-Rx-Status).
                // Set when the last byte reaches the FIFO head (rxRemaining == 1). The NFS handler reads
                // bytes while RDA is set and tests FV; it legitimately STOPS on FV and may leave the
                // final byte unread. That stale byte is discarded when the CPU acks the frame with
                // Clear-Rx-Status (see WriteControl2) — without that, rxRemaining would stick at 1, FV
                // would re-arm here every Recompute, and the line would never return to inactive-idle
                // (the "Line Jammed" on a *CAT right after a successful *I AM login).
                if (rxRemaining == 1)
                    _fvLatch = true;
                SetBit(ref _sr2, Sr2Fv, _fvLatch);

                // SR2b2 — Inactive-Idle Received (Econet.cpp:2306-2314). The line is idle when the
                // receiver is live, the FIFO is drained and there is no pending frame-valid; the
                // bit is suppressed while WE are flag-filling after a transmit. THIS is the bit
                // DNFS's "*I AM" waits on before it claims the line.
                //
                // It is a LEVEL refreshed by the FREE-RUNNING POLL, not by CPU access — exactly like
                // BeebEm, whose Econet_poll re-evaluates the status every TimeBetweenBytes (128 CPU
                // cycles), NOT on register reads/writes (SHEILA_and_Econet.md §2.2/2.3; Econet.cpp:
                // 2104-2116/2306-2314). The asymmetry is the whole point of the DNFS line-claim:
                //  - a Clear-Rx-Status WRITE clears the bit immediately (the CPU just acked it),
                //  - only the next PollLine() (re)asserts it while the line stays idle.
                // So DNFS, which writes Clear-Rx-Status then polls SR2, sees the bit TOGGLE rather
                // than read a permanently-marking ("jammed") line. The re-assert is a single 0→1 edge
                // per poll, so the edge-derived IRQ below fires at most once per 128 cycles — bounded,
                // never a storm. Line activity (Rx data / FV / our own flag-fill) clears it at once.
                _idle = rxRemaining == 0 && (_sr2 & Sr2Fv) == 0 && !_flagFill;
                if (!_idle)
                {
                    SetBit(ref _sr2, Sr2RxIdle, false);     // activity suppresses idle immediately
                    _idleIrqArmed = true;                   // a NEW idle period may interrupt again
                }
                else if (_idleRefresh)
                    SetBit(ref _sr2, Sr2RxIdle, true);      // only a poll tick (re)asserts it
                // else: idle holds but this is a CPU access, not a poll — leave the bit as last set.
            }

            // SR2b6 OVRN — receive overrun (not modelled in the frame-level HLE; never set here).

            // ── PSE — Prioritized Status Enable (Econet.cpp:2338-2388) ──
            if ((_cr2 & Cr2Pse) != 0)
            {
                if (_sr2pse <= 1 && (_sr2 & (Sr2Fv | Sr2RxAbort | Sr2Err | Sr2Dcd | Sr2Ovrn)) != 0)
                {
                    _sr2pse = 1;
                    _sr2 &= unchecked((byte)~(Sr2Ap | Sr2RxIdle | Sr2Rda));
                }
                else if (_sr2pse <= 2 && (_sr2 & Sr2RxIdle) != 0)
                {
                    _sr2pse = 2;
                    _sr2 &= unchecked((byte)~(Sr2Ap | Sr2Rda));
                }
                else if (_sr2pse <= 3 && (_sr2 & Sr2Ap) != 0)
                {
                    _sr2pse = 3;
                    _sr2 &= unchecked((byte)~Sr2Rda);
                }
                else if ((_sr2 & Sr2Rda) != 0)
                {
                    _sr2pse = 4;
                    _sr2 &= unchecked((byte)~Sr2Fv);
                }
                else
                {
                    _sr2pse = 0;
                }

                // Keep the SR1 RDA copy in step with the (possibly masked) SR2 RDA bit.
                SetBit(ref _sr1, Sr1Rda, (_sr2 & Sr2Rda) != 0);
            }
            else
            {
                _sr2pse = 0;
            }

            // ── S2RQ + IRQ — edge-derived from the status change (Econet.cpp:2397-2485) ──
            if (_sr1 != prevSr1 || _sr2 != prevSr2)
            {
                // S2RQ (SR1b1): a NEW SR2 bit (other than the RDA copy) went up, gated by RIE.
                byte cause = (byte)((_sr2 ^ prevSr2) & _sr2 & ~Sr2Rda);

                // Inactive-idle is special: the BIT toggles every poll (cleared by the driver's
                // Clear-Rx-Status, re-asserted by the next PollLine), but it must raise the NMI only
                // ONCE per idle period. Otherwise a driver that acks-then-waits (as DNFS's "*I AM"
                // line-claim does) re-arms the idle edge every 128 cycles and the recurring NMI
                // starves the very foreground code that would transmit. On real hardware the first
                // idle interrupt prompts a transmit, whose flag-fill then suppresses idle; we model
                // that "fire once, then hold" directly. The bit stays pollable; only its IRQ edge is
                // one-shot until the line next goes active (which re-arms it above).
                if ((cause & Sr2RxIdle) != 0)
                {
                    if (_idleIrqArmed) _idleIrqArmed = false;   // deliver this idle period's interrupt
                    else cause &= unchecked((byte)~Sr2RxIdle);  // already delivered — toggle the bit only
                }

                if ((_cr1 & Cr1Rie) == 0) cause = 0;
                if (cause != 0)
                {
                    _sr1 |= Sr1S2rq;
                    _sr1b2cause |= cause;
                }
                else if ((_sr2 & _sr1b2cause) == 0)
                {
                    _sr1 &= unchecked((byte)~Sr1S2rq);
                    _sr1b2cause = 0;
                }

                // A newly-set SR1 bit asserts IRQ; remember the cause so a persistent level does
                // not re-fire and a multi-cause IRQ clears only when the LAST cause goes away.
                byte s1cause = (byte)((_sr1 ^ prevSr1) & _sr1 & ~Sr1Irq);
                if ((_cr1 & Cr1Rie) == 0) s1cause &= unchecked((byte)~(Sr1Rda | Sr1S2rq | Sr1Fd));
                if ((_cr1 & Cr1Tie) == 0) s1cause &= unchecked((byte)~(Sr1Cts | Sr1TxU | Sr1Tdra));
                if (s1cause != 0)
                {
                    _irqCause |= s1cause;
                    _sr1 |= Sr1Irq;
                }

                // A cleared SR1 bit removes its IRQ cause; IRQ drops once none remain.
                byte gone = (byte)((_sr1 ^ prevSr1) & prevSr1 & ~Sr1Irq);
                if (gone != 0)
                {
                    _irqCause &= unchecked((byte)~gone);
                    if (_irqCause == 0) _sr1 &= unchecked((byte)~Sr1Irq);
                }
            }

            bool irq = (_sr1 & Sr1Irq) != 0;
            if (irq != _lastIrq)
            {
                _lastIrq = irq;
                OnIRQ?.Invoke(irq);
            }
        }

        private static void SetBit(ref byte reg, byte bit, bool on)
        {
            if (on) reg |= bit;
            else reg &= (byte)~bit;
        }
    }
}
