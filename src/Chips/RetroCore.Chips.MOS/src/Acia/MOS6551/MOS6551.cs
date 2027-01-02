//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.Acia.MOS6551
{
    /// <summary>
    /// MOS6551 register layout — four byte-wide registers selected by address bits 0-1.
    /// Register 0 is dual-purpose: Receive-Data on read, Transmit-Data on write. Register 1 is the
    /// Status register on read and a programmed-reset strobe on write. Registers 2 and 3 are the
    /// Command and Control registers.
    /// </summary>
    public enum MOS6551Register
    {
        /// <summary>Offset 0 — Receive Data (read) / Transmit Data (write).</summary>
        [Description("Read: the byte that came in, and its error flags are cleared. Write: the byte to send")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0,

        /// <summary>Offset 1 — Status register (read) / programmed reset (write). Reading clears the IRQ flag.</summary>
        [Description("State of the line. Reading lets the interrupt line go. Writing anything resets the chip")]
        [ChipRegisterBits(typeof(MOS6551StatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        Status = 1,

        /// <summary>Offset 2 — Command register (read/write).</summary>
        [Description("Command register: parity, echo, interrupts, DTR")]
        [ChipRegisterBits(typeof(MOS6551CommandBits), Access = RegisterAccess.ReadWrite)]
        Command = 2,

        /// <summary>Offset 3 — Control register (read/write).</summary>
        [Description("Control register: speed, word length, stop bits")]
        [ChipRegisterBits(typeof(MOS6551ControlBits), Access = RegisterAccess.ReadWrite)]
        Control = 3,
    }

    /// <summary>Bit decode for the MOS6551 Status register (read side of offset 1).</summary>
    [Flags]
    public enum MOS6551StatusBits : byte
    {
        /// <summary>Bit 0 — Parity Error on the most recent receive.</summary>
        [Description("The last byte had a parity error")]
        PE = 1 << 0,
        /// <summary>Bit 1 — Framing Error on the most recent receive.</summary>
        [Description("The last byte had no stop bit (framing error)")]
        FE = 1 << 1,
        /// <summary>Bit 2 — Receiver Overrun.</summary>
        [Description("A byte was lost: the one before it had not been read")]
        OVRN = 1 << 2,
        /// <summary>Bit 3 — Receive Data Register Full (a received byte is waiting).</summary>
        [Description("A byte is ready to be read")]
        RDRF = 1 << 3,
        /// <summary>Bit 4 — Transmit Data Register Empty (ready to accept the next byte).</summary>
        [Description("Ready for the next byte to send")]
        TDRE = 1 << 4,
        /// <summary>Bit 5 — Data Carrier Detect (inverted: 1 = no carrier).</summary>
        [Description("Carrier: 0 = there, 1 = not there")]
        DCD = 1 << 5,
        /// <summary>Bit 6 — Data Set Ready (inverted: 1 = not ready).</summary>
        [Description("Data set: 0 = ready, 1 = not ready")]
        DSR = 1 << 6,
        /// <summary>Bit 7 — Interrupt Request asserted (mirrors the IRQ output pin).</summary>
        [Description("The chip asks for an interrupt")]
        IRQ = 1 << 7,
    }

    /// <summary>
    /// MOS6551 ACIA (Asynchronous Communications Interface Adapter), as fitted to the Commodore LCD
    /// prototype at <c>$F980-$F983</c> (mirrored to <c>$F9FF</c>).
    /// </summary>
    /// <remarks>
    /// <para>This is a deliberately minimal, boot-faithful stub: there is no real modem attached, so
    /// the transmitter is always reported ready (Status bit 4 TDRE = 1) and the receiver is always
    /// empty (bit 3 RDRF = 0). The KERNAL can therefore always "send" (its bytes are accepted and
    /// discarded) and never blocks waiting for input — which is exactly what the boot path needs.
    /// The Command and Control registers are stored verbatim so the firmware reads back what it wrote.</para>
    ///
    /// <para><b>The interrupt is real, and it matters</b></para>
    /// <para>The chip drives <see cref="OnInterruptChanged"/>, and a machine that fits one must wire that
    /// to its processor. Status bit 7 reports whether an enabled condition is present and is
    /// refreshed on every read, so a service routine polling it from the machine's periodic
    /// interrupt sees the transmitter asking to be fed on whichever poll follows the driver
    /// queueing something. The pin is separate: reading the Status register releases it, which is
    /// the processor acknowledging the chip, and it returns on the next event. Tying the pin to the
    /// level instead would re-interrupt the instant the handler returned — this transmitter is
    /// always reported empty — and the machine would never run anything else again.</para>
    ///
    /// <para><b>With a serial line</b></para>
    /// <para>The above is the chip with nothing on its pins. Built with <c>hasLine</c> it is the whole chip:
    /// see MOS6551.Line.cs.</para>
    ///
    /// <para>The chip models the four registers at consecutive offsets and decodes the register select
    /// from address bits 0-1 only, so the MMU's <c>$7C</c> mirror folds harmlessly onto the same four
    /// registers. Without a line there is no serial timing —
    /// it is not needed to boot the Commodore LCD to its built-in applications picker.</para>
    ///
    /// <para>Clean-room from the MOS6551 datasheet; MAME's <c>mos6551.cpp</c> was a behavioural
    /// reference only.</para>
    /// </remarks>
    [Chip(1_843_200,
        Name = "MOS6551 ACIA",
        Description = "Asynchronous Communications Interface Adapter: serial port with its own baud rate generator.",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6551",
        Year = 1977)]
    [ChipRegisterMap(typeof(MOS6551Register))]
    public sealed partial class MOS6551 : ChipBase, IMemoryDevice
    {
        // ── Constants ──────────────────────────────────────────────────────
        // Power-on status: transmitter ready (TDRE), receiver empty (RDRF clear), no carrier / not ready.
        private const byte StatusIdle = (byte)(MOS6551StatusBits.TDRE | MOS6551StatusBits.DCD | MOS6551StatusBits.DSR);

        // ── Fields ─────────────────────────────────────────────────────────
        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        private byte _status;
        private byte _command;
        private byte _control;

        // Whether the IRQ pin is currently pulled low. Held separately from the status bit so the
        // pin only reports a change when it really changes, not on every register touch.
        private bool _irqAsserted;

        // ── Delegates ──────────────────────────────────────────────────────
        /// <summary>
        /// Raised when the chip's interrupt output changes state.
        /// </summary>
        /// <param name="asserted">
        /// <see langword="true"/> while the IRQ pin is pulled low.
        /// </param>
        public delegate void AciaInterruptChangedHandler(bool asserted);

        // ── Events ─────────────────────────────────────────────────────────
        /// <summary>
        /// Fires when the interrupt output changes, so the machine can drive its processor's
        /// interrupt line.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this exists, 10 September 2026</b></para>
        /// The chip had no interrupt output at all, and the Commodore LCD's TERMINAL hung because
        /// of it. TERMINAL programs the command register with <c>$05</c> — transmit and receive
        /// interrupts both enabled — then queues a byte and waits for the ACIA service routine to
        /// send it and clear the pending flag. That routine is only ever reached through the
        /// interrupt vector: nothing in the whole 128 KB ROM calls or jumps to it. With no
        /// interrupt the byte was never sent, the flag never cleared, and TERMINAL sat in a
        /// five-instruction wait loop for ever, reading no keys and answering no soft keys.
        /// </remarks>
        public event AciaInterruptChangedHandler? OnInterruptChanged;

        // ── Constructors ───────────────────────────────────────────────────
        /// <summary>
        /// Construct the ACIA over a memory window. The Commodore LCD maps it at <c>$F980</c> with a
        /// <c>$7C</c> mirror up to <c>$F9FF</c>; the register select uses only address bits 0-1.
        /// </summary>
        /// <param name="startAddress">First mapped address (e.g. <c>$F980</c>).</param>
        /// <param name="length">Window length in bytes (covers the mirror, e.g. <c>0x80</c>).</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        /// <param name="hasLine">
        /// True for a chip with a serial line on it: it must then be clocked at <see cref="BitClockHz"/>.
        /// </param>
        public MOS6551(uint startAddress, uint length, string name = "MOS6551-ACIA", bool hasLine = false)
        {
            _hasLine = hasLine;
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;
            Reset();
        }

        // ── Properties (IMemoryDevice) ─────────────────────────────────────
        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        // ── Public methods ─────────────────────────────────────────────────
        /// <inheritdoc/>
        public override void Reset()
        {
            _status = StatusIdle;
            _command = 0;
            _control = 0;
            if (_hasLine) ResetLine();
            SetInterrupt(false);
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => ReadImpl(address, peek: false);

        /// <inheritdoc/>
        public override byte PeekByte(uint address) => ReadImpl(address, peek: true);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (_hasLine)
            {
                WriteWithLine((MOS6551Register)(address & 0x03), value);
                return;
            }
            switch ((MOS6551Register)(address & 0x03))
            {
                case MOS6551Register.Data:
                    // Transmit: accept the byte and discard it (no modem attached). The transmitter is
                    // modelled as instantly empty again, so TDRE stays set and the guest never blocks.
                    // That "empty again" IS the transmit-done event, so it re-arms the interrupt: a
                    // driver pushing a queue is woken by exactly this to send its next byte.
                    _status |= (byte)MOS6551StatusBits.TDRE;
                    if (TransmitInterruptEnabled) SetInterrupt(true);
                    break;

                case MOS6551Register.Status:
                    // Writing the status address is the MOS6551 "programmed reset": it clears the command
                    // register and the interrupt flag but leaves the control register untouched.
                    _command = 0;
                    _status = StatusIdle;
                    SetInterrupt(false);
                    break;

                case MOS6551Register.Command:
                    _command = value;

                    // Enabling the transmit interrupt while the transmitter is already empty asserts
                    // straight away. This is what gets a transmission going at all: the driver never
                    // writes the data register from its main path, only from inside the interrupt, so
                    // without this first assert nothing would ever be sent.
                    if (TransmitInterruptEnabled && (_status & (byte)MOS6551StatusBits.TDRE) != 0)
                    {
                        SetInterrupt(true);
                    }
                    else if (!TransmitInterruptEnabled && !ReceiveInterruptEnabled)
                    {
                        SetInterrupt(false);
                    }

                    break;

                case MOS6551Register.Control:
                    _control = value;
                    break;
            }
        }

        // ── Private methods ────────────────────────────────────────────────
        // Shared read path. Reading Status clears the IRQ flag (bit 7); peek does not.
        private byte ReadImpl(uint address, bool peek)
        {
            if (_hasLine) return ReadWithLine((MOS6551Register)(address & 0x03), peek);
            switch ((MOS6551Register)(address & 0x03))
            {
                case MOS6551Register.Data:
                    // No receiver — there is never any data to hand back.
                    return 0x00;

                case MOS6551Register.Status:
                    // Bit 7 reports whether an enabled condition is PRESENT, refreshed on every
                    // look. It is not a one-shot: a service routine that polls this register from
                    // the machine's periodic interrupt has to be able to see "the transmitter wants
                    // feeding" on whichever poll comes after the driver queued something. Latching
                    // it to the single moment the interrupt was enabled is what left the Commodore
                    // LCD's TERMINAL waiting for ever — measured 10 September 2026 as exactly one
                    // assert and one release, both before the application had anything to send.
                    RefreshInterruptFlag();
                    byte value = _status;

                    // The PIN, unlike the flag, is released by the read — that is the processor
                    // acknowledging the chip. It comes back on the next event and never on its own:
                    // an output that simply followed the level would re-interrupt the instant the
                    // handler returned, and since this transmitter is always reported empty the
                    // machine would never get to run anything else again.
                    if (!peek) ReleaseInterruptPin();
                    return value;

                case MOS6551Register.Command:
                    return _command;

                default: // Control
                    return _control;
            }
        }

        // Command register bits 3-2 select the transmitter's interrupt and RTS behaviour; only the
        // %01 pattern enables the transmit interrupt.
        private bool TransmitInterruptEnabled => ((_command >> 2) & 0x03) == 0x01;

        // Command register bit 1 is the receiver interrupt DISABLE, so 0 means enabled.
        private bool ReceiveInterruptEnabled => (_command & 0x02) == 0;

        // Whether an enabled interrupt condition is present right now.
        private bool InterruptConditionPresent
        {
            get
            {
                if (TransmitInterruptEnabled && (_status & (byte)MOS6551StatusBits.TDRE) != 0) return true;
                if (ReceiveInterruptEnabled && (_status & (byte)MOS6551StatusBits.RDRF) != 0) return true;
                return false;
            }
        }

        // Bring status bit 7 up to date with the present condition, without touching the pin.
        private void RefreshInterruptFlag()
        {
            if (InterruptConditionPresent) _status |= (byte)MOS6551StatusBits.IRQ;
            else _status &= unchecked((byte)~(byte)MOS6551StatusBits.IRQ);
        }

        // Drive the interrupt output, keeping status bit 7 in step, and tell the machine only when
        // the pin actually changes.
        private void SetInterrupt(bool asserted)
        {
            if (asserted) _status |= (byte)MOS6551StatusBits.IRQ;
            else _status &= unchecked((byte)~(byte)MOS6551StatusBits.IRQ);

            if (asserted == _irqAsserted) return;
            _irqAsserted = asserted;
            OnInterruptChanged?.Invoke(asserted);
        }

        // Release the pin on acknowledgement, leaving the flag to RefreshInterruptFlag.
        private void ReleaseInterruptPin()
        {
            if (!_irqAsserted) return;
            _irqAsserted = false;
            OnInterruptChanged?.Invoke(false);
        }
    }
}
