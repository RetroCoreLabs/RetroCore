//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.NationalSemi
{
    /// <summary>
    /// Which member of the 8250 family the chip is.
    /// </summary>
    public enum Ns16550Variant
    {
        /// <summary>
        /// NS16450: no FIFOs. FCR writes do nothing and IIR bits 7:6 read 0.
        /// </summary>
        Ns16450,

        /// <summary>
        /// NS16550A: 16-byte transmit and receive FIFOs, enabled by FCR bit 0.
        /// </summary>
        Ns16550A,
    }

    /// <summary>
    /// Raised when the chip sends a byte.
    /// </summary>
    /// <param name="value">
    /// The byte.
    /// </param>
    public delegate void Ns16550Transmit(byte value);

    /// <summary>
    /// Raised when the INTR output changes level.
    /// </summary>
    /// <param name="asserted">
    /// True when the line is now high.
    /// </param>
    public delegate void Ns16550InterruptChanged(bool asserted);

    /// <summary>
    /// Reads the machine's time, which runs at the rate given to the <see cref="Ns16550"/> constructor.
    /// </summary>
    /// <returns>
    /// The current time in ticks.
    /// </returns>
    public delegate ulong Ns16550TimeSource();

    /// <summary>
    /// National Semiconductor NS16450 / NS16550A UART: the eight registers, the receive FIFO,
    /// the prioritised interrupts with the receive-FIFO character timeout, the modem lines and loopback.
    /// </summary>
    /// <remarks>
    /// Register behaviour follows the National PC16550D data sheet (registers, IIR priorities,
    /// what reset clears). Registers sit at offsets 0 to 7, shifted left by the board's register
    /// shift; the chip has three address lines, so the pattern repeats through the window.
    /// <para><b>Character timeout</b></para>
    /// With a time source (the constructor that takes one), the chip knows its character time:
    /// start bit, word length, parity and stop bits from LCR, times 16 clocks of the crystal per
    /// bit, times the divisor. In FIFO mode, when at least one byte waits in the receive FIFO
    /// and for four character times no byte has arrived and the CPU has read none, IIR reports
    /// the character timeout (ID 0xC, the same priority as receive data available). Reading a
    /// byte clears it and starts the four character times again (PC16550D, "FIFO Interrupt Mode
    /// Operation"). The machine calls <see cref="Update"/> once its time reaches
    /// <see cref="NextDeadline"/>. With divisor 0 there is no baud clock, so no character time
    /// exists and the timeout never fires. Without a time source there is no timeout either.
    /// <para><b>Transmit timing</b></para>
    /// With a time source, paced transmit turned on by the machine (the board drives a real
    /// serial line) and a divisor other than 0 the transmitter runs at line speed, as the
    /// data sheet's transmitter timing describes. Writing THR clears THRE and TEMT and the THRE
    /// interrupt at once (tHR, at most 175 ns: no CPU instruction sees the old state). An idle
    /// transmitter moves the byte from THR to the transmit shift register 16 BAUDOUT cycles later
    /// (tSI, 16 to 24 BAUDOUT; one BAUDOUT is the crystal divided by the divisor, so 16 of them are
    /// one bit time): THRE and the THRE interrupt come back then, while the shifter sends the
    /// start bit, the data bits, the parity bit and the stop bits, one character time. When the
    /// last stop bit is sent the byte has left (<see cref="OnTransmit"/>, or the receiver in
    /// loopback); a byte waiting in THR moves into the shifter at that moment and THRE comes
    /// back, and the THRE interrupt follows tSTI later (next paragraph); with THR empty TEMT is
    /// set. So INTR drops on every THR write and rises again later (one bit time later on an
    /// idle transmitter, 8 BAUDOUT after the stop bit behind a busy one), the edge an
    /// edge-triggered interrupt controller (the PC/AT's 8259) needs for each byte. In FIFO mode
    /// THR is the 16-byte transmit FIFO and THRE means the FIFO is empty.
    /// <para><b>THRE interrupt for a following byte (tSTI)</b></para>
    /// When a byte waiting in THR moves into the shifter at the end of the previous character's
    /// stop bits, THRE is set at that moment (LSR bit 5: set when a character moves from THR into
    /// the shift register), but the THRE interrupt rises 8 BAUDOUT cycles later, half a bit time:
    /// PC16550D data sheet (TI SNLS378C) page 10, Timing Requirements, TRANSMITTER, tSTI "Delay
    /// from Stop to Interrupt (THRE)" min 8 max 8 BAUDOUT cycles, and page 12, Figure 7
    /// Transmitter Timing, where tSTI runs from the end of STOP (the start of the next START) to
    /// the rise of INTERRUPT (THRE). A THR write in that half bit clears the waiting interrupt
    /// (tHR) before it rises. The data sheet gives no separate time for LSR bit 5 in this case;
    /// the next START begins right at the end of STOP in Figure 7, so the byte is in the shifter
    /// by then, and the model moves it (and sets THRE) at the end of the stop bits. The same
    /// tSTI is listed for the NS16450 and the INS8250A (National application note AN-493, table
    /// of transmitter timings), so it applies to both variants.
    /// <para><b>FIFO-mode transmitter interrupt delay</b></para>
    /// PC16550D data sheet page 16, 8.4.1 FIFO Interrupt Mode Operation, transmitter item 2: the
    /// transmitter FIFO empty indication is delayed one character time minus the last stop bit
    /// time whenever THRE becomes 1 and there have not been at least two bytes at the same time
    /// in the transmit FIFO since the last THRE = 1; the first transmitter interrupt after
    /// changing FCR0 is immediate. Page 10, note (4) on tSI says the same delay lengthens tSI; the
    /// National print of the same data sheet (June 1995, Transmitter timing table, Note 1) puts
    /// that note on tSTI too, so behind a stop bit the interrupt waits tSTI plus the delay. The
    /// delay is applied to the THRE interrupt; LSR bit 5 is set when the FIFO empties, as page 22,
    /// LSR bit 5, says ("In the FIFO mode this bit is set when the XMIT FIFO is empty").
    /// <para><b>Receive errors</b></para>
    /// <see cref="ReceiveFrame"/> takes a character with the parity and stop bit that came with
    /// it; the chip checks parity as LCR bits 3 to 5 say and sees a framing error when the stop
    /// bit is a space (PC16550D page 20 to 21, LCR bits 3 to 5 and LSR bits 2 and 3; the receiver
    /// checks the first stop bit only, page 20, LCR bit 2). <see cref="ReceiveBreak"/> loads the
    /// one zero character a break gives, with BI (page 21, LSR bit 4). Without FIFOs the error bits
    /// show at once. In FIFO mode each byte keeps its own three error bits and they show in LSR
    /// when the byte reaches the top of the FIFO; LSR bit 7 is set while a byte with an error is
    /// in the FIFO and a read of LSR clears it when no later byte has one (page 22, LSR bit 7).
    /// <para><b>Not modelled</b></para>
    /// The 3 RCLK delay of the FIFO status bits for the first byte (page 9, note (3)), what a
    /// transmitted break (LCR bit 6) does on the line (<see cref="OnTransmit"/> carries bytes
    /// only), and the FIFO-mode transmitter delay with 5-bit characters and 1.5 stop bits, where
    /// the data sheet does not say how long "the last stop bit" is: that case throws
    /// <see cref="NotSupportedException"/>. Without a time source, without
    /// paced transmit, or with divisor 0 (no baud clock), a byte written to THR goes out at once
    /// and whole and THRE and TEMT are set again straight away. The RISC-V virt board builds its
    /// UART that way: the board is a virtual one whose UART has no line and sends at once whatever
    /// divisor the guest programs. Measured 2026-11-06: with paced transmit on that board, four
    /// of the OpenSBI-to-Linux lab tests ran past their instruction limits. Receive pacing is the machine's job
    /// (<see cref="CharacterBitClocks"/>, <see cref="CanReceive"/>).
    /// </remarks>
    [Chip(Name = "NS16550A",
        Description = "UART with 16-byte FIFOs (8250 family)",
        Manufacturer = "National Semiconductor",
        PartNumber = "NS16550A",
        Year = 1987)]
    // The map's offsets are for registers one byte apart (register shift 0), the only spacing any
    // machine builds this chip with today (the RISC-V virt board). The attribute is per type, so
    // it cannot follow an instance built with a larger shift: such a machine needs the map's
    // Stride per instance before chip.read can be trusted on it.
    [ChipRegisterMap(typeof(Ns16550Register))]
    [ChipIndirectRegisterMap(typeof(Ns16550LatchRegister), RegionName = "Behind the shared addresses")]
    public sealed class Ns16550 : ChipBase, IMemoryDevice, IIndirectRegisterFile
    {
        /// <summary>
        /// FIFO depth of the NS16550A.
        /// </summary>
        public const int FifoSize = 16;

        // LSR bits.
        private const byte LsrDataReady = 0x01;
        private const byte LsrOverrun = 0x02;
        private const byte LsrErrors = 0x1E;          // overrun, parity, framing, break
        private const byte LsrParityError = 0x04;
        private const byte LsrFramingError = 0x08;
        private const byte LsrBreak = 0x10;
        private const byte LsrThrEmpty = 0x20;
        private const byte LsrTransmitterEmpty = 0x40;
        private const byte LsrFifoError = 0x80;

        // IER bits.
        private const byte IerReceiveData = 0x01;
        private const byte IerThrEmpty = 0x02;
        private const byte IerLineStatus = 0x04;
        private const byte IerModemStatus = 0x08;

        // IIR interrupt IDs, highest priority first; bit 0 set means none pending.
        private const byte IirNone = 0x01;
        private const byte IirLineStatus = 0x06;
        private const byte IirReceiveData = 0x04;
        private const byte IirCharTimeout = 0x0C;
        private const byte IirThrEmpty = 0x02;
        private const byte IirModemStatus = 0x00;
        private const byte IirFifosOn = 0xC0;

        // LCR bits: parity enable, even parity, stick parity (PC16550D page 20, LCR bits 3 to 5).
        private const byte LcrParityEnable = 0x08;
        private const byte LcrEvenParity = 0x10;
        private const byte LcrStickParity = 0x20;

        // LCR bit 7: divisor latch access.
        private const byte LcrDlab = 0x80;

        // MCR bits.
        private const byte McrDtr = 0x01;
        private const byte McrRts = 0x02;
        private const byte McrOut1 = 0x04;
        private const byte McrOut2 = 0x08;
        private const byte McrLoop = 0x10;

        // MSR bits: deltas in 3:0, line levels in 7:4.
        private const byte MsrDeltas = 0x0F;
        private const byte MsrTrailingRi = 0x04;
        private const byte MsrCts = 0x10;
        private const byte MsrDsr = 0x20;
        private const byte MsrRi = 0x40;
        private const byte MsrDcd = 0x80;

        private static readonly int[] s_triggerLevels = { 1, 4, 8, 14 };

        private readonly uint _start;
        private readonly uint _size;
        private readonly int _regShift;
        private readonly Ns16550Variant _variant;
        private readonly Ns16550TimeSource? _time;
        private readonly ulong _timeHz;
        private readonly ulong _crystalHz;
        private readonly bool _pacedTransmit;
        private readonly byte[] _rxFifo = new byte[FifoSize];
        // The parity, framing and break bits (in LSR bit positions) of each byte in _rxFifo
        // (PC16550D page 1: 16 bytes "plus 3 bits of error data per byte in the RCVR FIFO").
        private readonly byte[] _rxErrors = new byte[FifoSize];
        // LSR bit 7 in FIFO mode: a byte with an error has been in the FIFO since LSR was read.
        private bool _lsrFifoError;
        private int _rxHead;
        private int _rxCount;
        private byte _rbr;
        private byte _ier;
        private byte _fcr;
        private byte _lcr;
        private byte _mcr;
        private byte _lsr;
        private byte _msr;
        private byte _scr;
        private byte _dll;
        private byte _dlm;
        private byte _externalModem;   // CTS, DSR, RI, DCD from outside, in MSR bit positions
        private bool _thrInterrupt;
        private bool _rxTimeout;
        private ulong _rxDeadline = ulong.MaxValue;
        // Transmitter: THR (one byte deep, or the 16-byte transmit FIFO), the shift register and
        // the time of its next event. _txLoadPending: a byte waits for the tSI move into the
        // shifter. _tsrBusy: the shifter is sending _tsr and finishes at _txDeadline.
        private readonly byte[] _txFifo = new byte[FifoSize];
        private int _txHead;
        private int _txCount;
        private byte _tsr;
        private bool _tsrBusy;
        private bool _txLoadPending;
        private ulong _txDeadline = ulong.MaxValue;
        // The THRE interrupt waiting to rise at this time (tSTI after a stop bit, or the FIFO-mode
        // delay); ulong.MaxValue when none waits.
        private ulong _thrIntDeadline = ulong.MaxValue;
        // FIFO-mode transmitter delay circuit (PC16550D page 16, 8.4.1): two or more bytes were in
        // the transmit FIFO at the same time since THRE was last 1, and FCR0 changed since the
        // last transmitter interrupt.
        private bool _txTwoSinceThre;
        private bool _txFcrChanged;
        private bool _intr;
        private ushort _memoryType;

        /// <summary>
        /// Raised for every byte the chip sends (not in loopback).
        /// </summary>
        public event Ns16550Transmit? OnTransmit;

        /// <summary>
        /// Raised when INTR changes.
        /// </summary>
        public event Ns16550InterruptChanged? OnInterruptChanged;

        /// <summary>
        /// Builds a UART.
        /// </summary>
        /// <param name="start">
        /// Base address of the register window.
        /// </param>
        /// <param name="size">
        /// Bytes the board decodes for the chip; the eight registers repeat through it.
        /// </param>
        /// <param name="variant">
        /// NS16450 or NS16550A.
        /// </param>
        /// <param name="regShift">
        /// Address bits below the register number (0: registers one byte apart).
        /// </param>
        public Ns16550(uint start, uint size, Ns16550Variant variant = Ns16550Variant.Ns16550A, int regShift = 0)
            : this(start, size, variant, regShift, null, 0, 0)
        {
        }

        /// <summary>
        /// Builds a UART that knows the time, so it has the receive-FIFO character timeout.
        /// </summary>
        /// <param name="start">
        /// Base address of the register window.
        /// </param>
        /// <param name="size">
        /// Bytes the board decodes for the chip; the eight registers repeat through it.
        /// </param>
        /// <param name="variant">
        /// NS16450 or NS16550A.
        /// </param>
        /// <param name="regShift">
        /// Address bits below the register number (0: registers one byte apart).
        /// </param>
        /// <param name="time">
        /// The machine's time; null for none.
        /// </param>
        /// <param name="timeHz">
        /// Ticks per second of <paramref name="time"/>.
        /// </param>
        /// <param name="crystalHz">
        /// The UART's input clock (XIN), which the divisor divides.
        /// </param>
        /// <param name="pacedTransmit">
        /// True when the board drives a real serial line, so the transmitter runs at line speed
        /// (see the class remarks); false for a board whose UART sends at once.
        /// </param>
        public Ns16550(uint start, uint size, Ns16550Variant variant, int regShift,
                       Ns16550TimeSource? time, ulong timeHz, ulong crystalHz, bool pacedTransmit = false)
        {
            _pacedTransmit = pacedTransmit;
            Name = variant == Ns16550Variant.Ns16550A ? "NS16550A" : "NS16450";
            _start = start;
            _size = size;
            _variant = variant;
            _regShift = regShift;
            _time = time;
            _timeHz = timeHz;
            _crystalHz = crystalHz;
            Reset();
        }

        /// <inheritdoc/>
        public override string ChipType => Name;

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _start + _size - 1;

        /// <inheritdoc/>
        public uint Size => _size;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// The level of INTR.
        /// </summary>
        public bool InterruptAsserted => _intr;

        /// <summary>
        /// The time of the chip's next event (the character timeout, a byte moving into the
        /// transmit shifter, a character finished on the line, or a THRE interrupt that rises
        /// later), or <see cref="ulong.MaxValue"/> when none waits. The machine calls
        /// <see cref="Update"/> once its time reaches it.
        /// </summary>
        public ulong NextDeadline
        {
            get
            {
                ulong next = _rxDeadline < _txDeadline ? _rxDeadline : _txDeadline;
                return _thrIntDeadline < next ? _thrIntDeadline : next;
            }
        }

        /// <summary>
        /// Gets the baud-rate divisor the guest programmed (DLM and DLL); 0 before it is set.
        /// </summary>
        /// <remarks>
        /// NS16450 / NS16550A data sheet, baud rate generator: the output frequency is the input
        /// clock over 16 times the divisor, so the speed in bit/s is the crystal over (16 x divisor).
        /// </remarks>
        public int Divisor => (_dlm << 8) | _dll;

        /// <summary>
        /// Gets how long one character takes on the line as the chip is programmed now, in bit
        /// clocks: one bit clock is 16 cycles of the crystal (XIN), the time of one bit at a divisor
        /// of 1. Zero while the divisor is 0.
        /// </summary>
        /// <remarks>
        /// NS16450 / NS16550A data sheet, baud rate generator: the divisor divides the crystal and
        /// each bit lasts 16 of the divided clocks. A character is a start bit, 5 to 8 data bits, an
        /// optional parity bit and 1, 1.5 or 2 stop bits (1.5 only with 5 data bits), so this is
        /// divisor times that many bits, rounded up to a whole bit clock. A machine uses it to hand
        /// the chip received bytes no faster than the line could carry them.
        /// </remarks>
        public ulong CharacterBitClocks
        {
            get
            {
                ulong divisor = (ulong)((_dlm << 8) | _dll);
                if (divisor == 0) return 0;
                int dataBits = 5 + (_lcr & 0x03);
                int parityBits = (_lcr & 0x08) != 0 ? 1 : 0;
                int stopHalfBits = (_lcr & 0x04) == 0 ? 2 : (dataBits == 5 ? 3 : 4);
                ulong halfBits = (ulong)(2 * (1 + dataBits + parityBits) + stopHalfBits);
                return (halfBits * divisor + 1) / 2;
            }
        }

        /// <summary>
        /// True when a byte from outside would be kept: not in loopback, and room in the receive
        /// FIFO (or an empty RBR without FIFOs).
        /// </summary>
        /// <remarks>
        /// The machine feeds host bytes only while this is true, so typed or pasted text is never
        /// lost to an overrun the host could have avoided.
        /// </remarks>
        public bool CanReceive => (_mcr & McrLoop) == 0 && (FifosOn ? _rxCount < FifoSize : (_lsr & LsrDataReady) == 0);

        private bool FifosOn => (_fcr & 0x01) != 0;

        /// <summary>
        /// A byte arrives on the serial input.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <remarks>
        /// In loopback the serial input is cut off and the byte is dropped, as on the chip.
        /// </remarks>
        public void Receive(byte value)
        {
            if ((_mcr & McrLoop) != 0) return;
            Accept(value, 0);
        }

        /// <summary>
        /// A character arrives on the serial input with the parity bit and the stop bit that
        /// came with it, so the receiver can find a parity or framing error.
        /// </summary>
        /// <param name="value">
        /// The data bits; only the low 5 to 8 bits that LCR bits 0 and 1 select were on the line.
        /// </param>
        /// <param name="parityBit">
        /// The parity bit as received (used only while LCR bit 3 enables parity).
        /// </param>
        /// <param name="stopBit">
        /// The first stop bit as received: true for a mark (1), false for a space (0).
        /// </param>
        /// <remarks>
        /// PC16550D data sheet page 20, LCR bits 3 to 5: with bit 3 set the parity bit is checked;
        /// bit 4 picks an even (1) or odd (0) number of ones in the data bits and the parity bit;
        /// with bit 5 also set the parity bit is checked as 0 when bit 4 is 1 and as 1 when bit 4
        /// is 0. Page 21, LSR bit 2: a wrong parity bit is a parity error. Page 21, LSR bit 3: a
        /// stop bit read as 0 is a framing error. Page 20, LCR bit 2: the receiver checks the first
        /// stop bit only. In loopback the serial input is cut off and the character is dropped.
        /// </remarks>
        public void ReceiveFrame(byte value, bool parityBit, bool stopBit)
        {
            if ((_mcr & McrLoop) != 0) return;
            byte errors = 0;
            if ((_lcr & LcrParityEnable) != 0 && parityBit != ExpectedParityBit(value)) errors |= LsrParityError;
            if (!stopBit) errors |= LsrFramingError;
            Accept(value, errors);
        }

        /// <summary>
        /// The serial input has been held at space for longer than one whole character: a break.
        /// The machine calls this once per break.
        /// </summary>
        /// <remarks>
        /// PC16550D data sheet page 21, LSR bit 4: a break sets BI, and only one zero character is
        /// loaded into the FIFO; the next character is taken after the input goes back to mark and
        /// a new start bit comes. The input is space through the whole character, so the stop bit
        /// is read as 0, which LSR bit 3 calls a framing error, and the parity bit is read as 0,
        /// checked against the zero data bits by the rules of LCR bits 3 to 5. In loopback the
        /// serial input is cut off and nothing is received.
        /// </remarks>
        public void ReceiveBreak()
        {
            if ((_mcr & McrLoop) != 0) return;
            byte errors = (byte)(LsrBreak | LsrFramingError);
            if ((_lcr & LcrParityEnable) != 0 && ExpectedParityBit(0)) errors |= LsrParityError;
            Accept(0, errors);
        }

        /// <summary>
        /// Sets the modem-control inputs from outside the chip.
        /// </summary>
        /// <param name="cts">
        /// Clear to send.
        /// </param>
        /// <param name="dsr">
        /// Data set ready.
        /// </param>
        /// <param name="ri">
        /// Ring indicator.
        /// </param>
        /// <param name="dcd">
        /// Data carrier detect.
        /// </param>
        public void SetModemInputs(bool cts, bool dsr, bool ri, bool dcd)
        {
            _externalModem = (byte)((cts ? MsrCts : 0) | (dsr ? MsrDsr : 0) | (ri ? MsrRi : 0) | (dcd ? MsrDcd : 0));
            UpdateModemStatus();
        }

        /// <summary>
        /// Runs every event whose time has come: the receive character timeout, and the
        /// transmitter's moves from THR into the shifter and characters finished on the line.
        /// </summary>
        public void Update()
        {
            if (_time == null) return;
            ulong now = _time();
            if (now >= _rxDeadline)
            {
                _rxDeadline = ulong.MaxValue;
                if (FifosOn && _rxCount > 0)
                {
                    _rxTimeout = true;
                    UpdateInterrupt();
                }
            }
            // A late call can owe several transmitter events; each is timed from the one before,
            // and they run in time order with the THRE interrupts that rise later.
            while (true)
            {
                if (_thrIntDeadline <= _txDeadline)
                {
                    if (now < _thrIntDeadline) break;
                    ThrInterruptEvent();
                }
                else
                {
                    if (now < _txDeadline) break;
                    TransmitterEvent();
                }
            }
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _start < _size;

        /// <inheritdoc/>
        /// <remarks>
        /// Gives what <see cref="ReadByte"/> would, without its side effects: the receive FIFO does
        /// not advance, and the THR-empty interrupt, the LSR error bits and the MSR delta bits stay.
        /// </remarks>
        public override byte PeekByte(uint address) => Read(address, true);

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address, false);

        /// <summary>
        /// Reads a register that shares its bus address with another one.
        /// </summary>
        /// <param name="channel">
        /// Always 0.
        /// </param>
        /// <param name="registerIndex">
        /// The register number.
        /// </param>
        /// <returns>
        /// The byte the chip keeps, whatever the divisor latch bit says.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (Ns16550LatchRegister)registerIndex switch
        {
            Ns16550LatchRegister.DivisorLow => _dll,
            Ns16550LatchRegister.DivisorHigh => _dlm,
            Ns16550LatchRegister.InterruptEnable => _ier,
            Ns16550LatchRegister.FifoControl => _fcr,
            _ => 0,
        };

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            switch (Register(address))
            {
                case 0:
                    if ((_lcr & LcrDlab) != 0)
                    {
                        _dll = value;
                        return;
                    }
                    Transmit(value);
                    return;
                case 1:
                    if ((_lcr & LcrDlab) != 0)
                    {
                        _dlm = value;
                        return;
                    }
                    {
                        // Enabling the THRE interrupt while THR is empty raises it at once.
                        bool thrNowEnabled = (value & IerThrEmpty) != 0 && (_ier & IerThrEmpty) == 0;
                        _ier = (byte)(value & 0x0F);
                        if (thrNowEnabled && (_lsr & LsrThrEmpty) != 0)
                        {
                            _thrInterrupt = true;
                            _txFcrChanged = false;
                        }
                        UpdateInterrupt();
                    }
                    return;
                case 2:
                    WriteFifoControl(value);
                    return;
                case 3:
                    _lcr = value;
                    return;
                case 4:
                    _mcr = (byte)(value & 0x1F);
                    UpdateModemStatus();
                    return;
                case 5:
                    // LSR is for factory test only; writes are not part of normal operation.
                    return;
                case 6:
                    return;   // MSR is read-only
                default:
                    _scr = value;
                    return;
            }
        }

        /// <summary>
        /// Master reset: clears IER, FCR, LCR, MCR, the FIFOs, the error and delta bits and the
        /// interrupts. The divisor latch, scratch register and RBR keep their contents.
        /// </summary>
        public override void Reset()
        {
            _ier = 0;
            _fcr = 0;
            _lcr = 0;
            _mcr = 0;
            _lsr = LsrThrEmpty | LsrTransmitterEmpty;
            _rxHead = 0;
            _rxCount = 0;
            _thrInterrupt = false;
            _rxTimeout = false;
            _rxDeadline = ulong.MaxValue;
            _txHead = 0;
            _txCount = 0;
            _tsrBusy = false;
            _txLoadPending = false;
            _txDeadline = ulong.MaxValue;
            _thrIntDeadline = ulong.MaxValue;
            _txTwoSinceThre = false;
            _txFcrChanged = false;
            _lsrFifoError = false;
            _msr = 0;
            UpdateModemStatus();
            _msr = (byte)(_msr & ~MsrDeltas);
            UpdateInterrupt();
        }

        // One register read. With peek set it gives the same byte and changes nothing: no FIFO
        // advance, no interrupt or status bit cleared, no receive timer restarted.
        private byte Read(uint address, bool peek)
        {
            switch (Register(address))
            {
                case 0:
                    if ((_lcr & LcrDlab) != 0) return _dll;
                    return ReadReceiver(peek);
                case 1:
                    return (_lcr & LcrDlab) != 0 ? _dlm : _ier;
                case 2:
                {
                    byte iir = Iir();
                    // Reading IIR while it reports THR empty clears that interrupt.
                    if (!peek && (iir & 0x0F) == IirThrEmpty)
                    {
                        _thrInterrupt = false;
                        UpdateInterrupt();
                    }
                    return iir;
                }
                case 3:
                    return _lcr;
                case 4:
                    return _mcr;
                case 5:
                {
                    // Reading LSR clears the error bits and the line-status interrupt. Bit 7 reads 0
                    // without FIFOs; in FIFO mode the read clears it unless a byte behind the top of
                    // the FIFO has an error (PC16550D page 22, LSR bit 7).
                    byte lsr = FifosOn && _lsrFifoError ? (byte)(_lsr | LsrFifoError) : _lsr;
                    if (!peek)
                    {
                        _lsr = (byte)(_lsr & ~LsrErrors);
                        if (_lsrFifoError) _lsrFifoError = ErrorBehindTop();
                        UpdateInterrupt();
                    }
                    return lsr;
                }
                case 6:
                {
                    // Reading MSR clears the delta bits and the modem-status interrupt.
                    byte msr = _msr;
                    if (!peek)
                    {
                        _msr = (byte)(_msr & ~MsrDeltas);
                        UpdateInterrupt();
                    }
                    return msr;
                }
                default:
                    return _scr;
            }
        }

        private int Register(uint address) => (int)(((address - _start) >> _regShift) & 7);

        private byte Iir()
        {
            byte id = PendingInterrupt();
            return FifosOn ? (byte)(id | IirFifosOn) : id;
        }

        // The highest-priority pending interrupt's IIR ID, or IirNone.
        private byte PendingInterrupt()
        {
            if ((_ier & IerLineStatus) != 0 && (_lsr & LsrErrors) != 0) return IirLineStatus;
            if ((_ier & IerReceiveData) != 0 && ReceiveDataReady()) return IirReceiveData;
            if ((_ier & IerReceiveData) != 0 && _rxTimeout) return IirCharTimeout;
            if ((_ier & IerThrEmpty) != 0 && _thrInterrupt) return IirThrEmpty;
            if ((_ier & IerModemStatus) != 0 && (_msr & MsrDeltas) != 0) return IirModemStatus;
            return IirNone;
        }

        // With FIFOs, receive data interrupts once the FIFO reaches its trigger level.
        private bool ReceiveDataReady()
        {
            if (!FifosOn) return (_lsr & LsrDataReady) != 0;
            return _rxCount >= s_triggerLevels[_fcr >> 6];
        }

        private void UpdateInterrupt()
        {
            bool level = PendingInterrupt() != IirNone;
            if (level != _intr)
            {
                _intr = level;
                OnInterruptChanged?.Invoke(level);
            }
        }

        private byte ReadReceiver(bool peek)
        {
            byte value;
            if (FifosOn)
            {
                if (_rxCount == 0) return 0;
                value = _rxFifo[_rxHead];
                if (peek) return value;
                _rxHead = (_rxHead + 1) % FifoSize;
                _rxCount--;
                if (_rxCount == 0)
                {
                    _lsr = (byte)(_lsr & ~LsrDataReady);
                }
                else
                {
                    // The next byte is now at the top of the FIFO: its errors show in LSR (PC16550D
                    // page 21, LSR bits 2 to 4, "revealed to the CPU when its associated character
                    // is at the top of the FIFO").
                    _lsr |= _rxErrors[_rxHead];
                }
                // A read clears the timeout and starts the four character times again.
                RestartRxTimer();
            }
            else
            {
                value = _rbr;
                if (peek) return value;
                _lsr = (byte)(_lsr & ~LsrDataReady);
            }
            UpdateInterrupt();
            return value;
        }

        // A character is taken into the receiver with its parity, framing and break bits
        // (LSR bit positions; 0 for a good character).
        private void Accept(byte value, byte errors)
        {
            if (FifosOn)
            {
                if (_rxCount == FifoSize)
                {
                    // Full: the new character is lost and the FIFO keeps what it has.
                    _lsr |= LsrOverrun;
                }
                else
                {
                    int slot = (_rxHead + _rxCount) % FifoSize;
                    _rxFifo[slot] = value;
                    _rxErrors[slot] = errors;
                    _rxCount++;
                    _lsr |= LsrDataReady;
                    // A byte that lands at the top of the FIFO shows its errors at once; a later
                    // one shows them when it reaches the top. LSR bit 7 is set while any byte with
                    // an error is in the FIFO (PC16550D page 21 and 22, LSR bits 2 to 4 and 7).
                    if (_rxCount == 1) _lsr |= errors;
                    if (errors != 0) _lsrFifoError = true;
                }
                // A character arriving starts the four character times again, kept or lost.
                RestartRxTimer();
            }
            else
            {
                // Without FIFOs a new character overwrites an unread one, and its errors show in
                // LSR at once.
                if ((_lsr & LsrDataReady) != 0) _lsr |= LsrOverrun;
                _rbr = value;
                _lsr |= (byte)(LsrDataReady | errors);
            }
            UpdateInterrupt();
        }

        private void Transmit(byte value)
        {
            ulong bit = BitTicks();
            if (bit == 0)
            {
                // No time source or no baud clock (see the class remarks): the byte goes out at
                // once and whole, and THR and the shifter are empty again.
                _thrInterrupt = false;
                SendOut(value);
                _lsr |= LsrThrEmpty | LsrTransmitterEmpty;
                _thrInterrupt = true;
                UpdateInterrupt();
                return;
            }

            // THR (or the transmit FIFO) takes the byte. A 16450 with THR still full keeps the
            // newest byte; a full transmit FIFO has no room and the byte is lost.
            int depth = FifosOn ? FifoSize : 1;
            if (_txCount < depth)
            {
                _txFifo[(_txHead + _txCount) % FifoSize] = value;
                _txCount++;
            }
            else if (!FifosOn)
            {
                _txFifo[_txHead] = value;
            }
            // Two bytes at the same time in the transmit FIFO switch off the FIFO-mode delay for
            // the next THRE (PC16550D page 16, 8.4.1, transmitter item 2).
            if (FifosOn && _txCount >= 2) _txTwoSinceThre = true;

            // tHR: the write clears THRE, TEMT and the THRE interrupt, and a THRE interrupt that
            // was waiting to rise (tSTI, or the FIFO-mode delay) no longer has an empty THR.
            _lsr = (byte)(_lsr & ~(LsrThrEmpty | LsrTransmitterEmpty));
            _thrInterrupt = false;
            _thrIntDeadline = ulong.MaxValue;
            UpdateInterrupt();

            // tSI: an idle transmitter moves the byte into the shifter 16 BAUDOUT (one bit) later.
            if (!_tsrBusy && !_txLoadPending)
            {
                _txLoadPending = true;
                _txDeadline = _time!() + bit;
            }
        }

        // The transmitter's event at _txDeadline: the delayed first move from THR into the
        // shifter, or the end of the character being shifted out.
        private void TransmitterEvent()
        {
            ulong at = _txDeadline;
            if (_txLoadPending)
            {
                // tSI: the first byte moves in; its THRE interrupt is due at once.
                _txLoadPending = false;
                LoadShifter(at, false);
                return;
            }

            _tsrBusy = false;
            _txDeadline = ulong.MaxValue;
            SendOut(_tsr);
            if (_txCount > 0)
            {
                // A following byte moves in at the end of the stop bits; its THRE interrupt is
                // due tSTI later.
                LoadShifter(at, true);
            }
            else
            {
                _lsr |= LsrTransmitterEmpty;
            }
        }

        // Moves the next byte from THR into the shifter at time 'at'. THR (the FIFO) may now be
        // empty, which sets THRE and (now or later, see ThreBecameOne) the THRE interrupt; the
        // character ends one character time on. afterStop: the move happens at the end of the
        // previous character's stop bits, so the interrupt waits tSTI.
        private void LoadShifter(ulong at, bool afterStop)
        {
            if (_txCount == 0)
            {
                // Emptied meanwhile (FCR transmit FIFO reset): nothing to send.
                _txDeadline = ulong.MaxValue;
                _lsr |= LsrThrEmpty | LsrTransmitterEmpty;
                return;
            }
            _tsr = _txFifo[_txHead];
            _txHead = (_txHead + 1) % FifoSize;
            _txCount--;
            _tsrBusy = true;
            _txDeadline = at + CharacterTicks();
            if (_txCount == 0)
            {
                _lsr |= LsrThrEmpty;
                ThreBecameOne(at, afterStop);
            }
        }

        // THRE has just become 1 at time 'at' because the last byte left THR (the FIFO) for the
        // shifter. The THRE interrupt rises then, or later:
        //  - tSTI, 8 BAUDOUT cycles, when the move was at the end of a stop bit (PC16550D page 10,
        //    tSTI min 8 max 8; page 12, Figure 7);
        //  - plus one character time minus the last stop bit time in FIFO mode, when the transmit
        //    FIFO never held two bytes at once since THRE was last 1 and FCR0 has not changed
        //    since the last transmitter interrupt (page 16, 8.4.1, transmitter item 2; page 10,
        //    note (4) on tSI; the National June 1995 print, Transmitter timing table, Note 1 on
        //    both tSI and tSTI, so the two delays add up behind a stop bit).
        private void ThreBecameOne(ulong at, bool afterStop)
        {
            bool delayed = FifosOn && !_txTwoSinceThre && !_txFcrChanged;
            _txTwoSinceThre = false;
            ulong due = at;
            if (afterStop) due += BaudoutTicks(8);
            if (delayed) due += FifoDelayTicks();
            if (due == at)
            {
                _thrInterrupt = true;
                _txFcrChanged = false;
                UpdateInterrupt();
                return;
            }
            _thrIntDeadline = due;
        }

        // A THRE interrupt that waited (tSTI or the FIFO-mode delay) rises, if THR is still empty.
        private void ThrInterruptEvent()
        {
            _thrIntDeadline = ulong.MaxValue;
            if ((_lsr & LsrThrEmpty) == 0) return;
            _thrInterrupt = true;
            _txFcrChanged = false;
            UpdateInterrupt();
        }

        // Ticks of the time source for n BAUDOUT cycles (one BAUDOUT is the crystal divided by
        // the divisor), rounded up, at least one tick.
        private ulong BaudoutTicks(ulong n)
        {
            ulong divisor = (ulong)((_dlm << 8) | _dll);
            ulong clocks = n * divisor;
            ulong ticks = (clocks * _timeHz + _crystalHz - 1) / _crystalHz;
            return ticks == 0 ? 1 : ticks;
        }

        // The FIFO-mode transmitter delay: one character time minus the last stop bit time, in
        // ticks of the time source (PC16550D page 16, 8.4.1, transmitter item 2). With one or two
        // stop bits the last one is one bit time. With 5-bit characters and 1.5 stop bits the
        // data sheet does not say how long "the last stop bit" is, so that case is not modelled.
        private ulong FifoDelayTicks()
        {
            if ((_lcr & 0x03) == 0 && (_lcr & 0x04) != 0)
            {
                throw new NotSupportedException(
                    "NS16550A FIFO-mode transmitter interrupt delay with 5-bit characters and 1.5 stop bits: "
                    + "the PC16550D data sheet does not say how long the last stop bit is (see Nuget/BUGS.md)");
            }
            ulong divisor = (ulong)((_dlm << 8) | _dll);
            ulong clocks = 16ul * (CharacterBitClocks - divisor);
            ulong ticks = (clocks * _timeHz + _crystalHz - 1) / _crystalHz;
            return ticks == 0 ? 1 : ticks;
        }

        // The parity bit a character with these data bits must carry, by LCR bits 3 to 5
        // (PC16550D page 20). Only the 5 to 8 data bits LCR selects count.
        private bool ExpectedParityBit(byte value)
        {
            if ((_lcr & LcrStickParity) != 0)
            {
                // Stick parity: checked as 0 when LCR bit 4 is 1, as 1 when it is 0.
                return (_lcr & LcrEvenParity) == 0;
            }
            int dataBits = 5 + (_lcr & 0x03);
            int bits = value & ((1 << dataBits) - 1);
            int ones = 0;
            while (bits != 0)
            {
                ones += bits & 1;
                bits >>= 1;
            }
            bool oddOnes = (ones & 1) != 0;
            // Even parity: the data bits and the parity bit hold an even number of ones, so the
            // parity bit is 1 when the data bits hold an odd number. Odd parity is the reverse.
            return (_lcr & LcrEvenParity) != 0 ? oddOnes : !oddOnes;
        }

        // True when a byte behind the top of the receive FIFO has a parity, framing or break bit.
        private bool ErrorBehindTop()
        {
            for (int i = 1; i < _rxCount; i++)
            {
                if (_rxErrors[(_rxHead + i) % FifoSize] != 0) return true;
            }
            return false;
        }

        // A finished character leaves the chip: on the serial output, or into the receiver in
        // loopback, where the output is tied back to the input inside the chip.
        private void SendOut(byte value)
        {
            if ((_mcr & McrLoop) != 0)
            {
                // The chip's own frame: parity and stop bits as its LCR makes them, so no errors.
                Accept(value, 0);
            }
            else
            {
                OnTransmit?.Invoke(value);
            }
        }

        // One bit time (16 BAUDOUT cycles) in ticks of the time source, rounded up; 0 with no time
        // source, no paced transmit or divisor 0, where the transmitter has no timing.
        private ulong BitTicks()
        {
            ulong divisor = (ulong)((_dlm << 8) | _dll);
            if (_time == null || !_pacedTransmit || divisor == 0) return 0;
            ulong clocks = 16ul * divisor;
            ulong ticks = (clocks * _timeHz + _crystalHz - 1) / _crystalHz;
            return ticks == 0 ? 1 : ticks;
        }

        // One character time in ticks of the time source, rounded up (at least one tick).
        private ulong CharacterTicks()
        {
            ulong clocks = 16ul * CharacterBitClocks;
            ulong ticks = (clocks * _timeHz + _crystalHz - 1) / _crystalHz;
            return ticks == 0 ? 1 : ticks;
        }

        private void WriteFifoControl(byte value)
        {
            if (_variant == Ns16550Variant.Ns16450) return;   // no FCR on the 16450
            bool wasOn = FifosOn;
            bool on = (value & 0x01) != 0;
            // Turning the FIFOs on or off empties both; bits 1 and 2 empty one each and clear themselves.
            if (wasOn != on || (value & 0x02) != 0)
            {
                _rxHead = 0;
                _rxCount = 0;
                _lsr = (byte)(_lsr & ~LsrDataReady);
            }
            // Turning the FIFOs on or off, or bit 2, empties the transmit FIFO; the shifter keeps
            // the character it is sending.
            if (wasOn != on || (value & 0x04) != 0)
            {
                _txHead = 0;
                _txCount = 0;
                if (_txLoadPending)
                {
                    _txLoadPending = false;
                    _txDeadline = ulong.MaxValue;
                }
                _lsr |= LsrThrEmpty;
                if (!_tsrBusy) _lsr |= LsrTransmitterEmpty;
                // THRE is 1 again: the count of two bytes at once starts over (8.4.1).
                _txTwoSinceThre = false;
            }
            if (wasOn != on)
            {
                // "The first transmitter interrupt after changing FCR0 will be immediate"
                // (PC16550D page 16, 8.4.1, transmitter item 2): one that was waiting rises now.
                _txFcrChanged = true;
                if (_thrIntDeadline != ulong.MaxValue)
                {
                    _thrIntDeadline = ulong.MaxValue;
                    if ((_lsr & LsrThrEmpty) != 0)
                    {
                        _thrInterrupt = true;
                        _txFcrChanged = false;
                    }
                }
            }
            _fcr = on ? (byte)(value & 0xC9) : (byte)0;
            RestartRxTimer();
            UpdateInterrupt();
        }

        // Clears the character timeout and, while bytes wait in the receive FIFO, sets the
        // deadline four character times from now. The caller updates INTR.
        private void RestartRxTimer()
        {
            _rxTimeout = false;
            _rxDeadline = ulong.MaxValue;
            if (_time == null || !FifosOn || _rxCount == 0) return;
            ulong ticks = FourCharacterTicks();
            if (ticks != 0) _rxDeadline = _time() + ticks;
        }

        // Four character times in ticks of the time source, rounded up; 0 when the divisor is 0.
        // A character is a start bit, 5 to 8 data bits, an optional parity bit and 1, 1.5 or 2
        // stop bits (1.5 only with 5 data bits); each bit is 16 crystal clocks times the divisor.
        private ulong FourCharacterTicks()
        {
            ulong divisor = (ulong)((_dlm << 8) | _dll);
            if (divisor == 0) return 0;
            int dataBits = 5 + (_lcr & 0x03);
            int parityBits = (_lcr & 0x08) != 0 ? 1 : 0;
            int stopHalfBits = (_lcr & 0x04) == 0 ? 2 : (dataBits == 5 ? 3 : 4);
            ulong halfBits = (ulong)(2 * (1 + dataBits + parityBits) + stopHalfBits);
            // 4 characters, halfBits / 2 bits each, 16 clocks per bit, times the divisor.
            ulong clocks = 32ul * halfBits * divisor;
            return (clocks * _timeHz + _crystalHz - 1) / _crystalHz;
        }

        private void UpdateModemStatus()
        {
            byte levels;
            if ((_mcr & McrLoop) != 0)
            {
                // Loopback ties DTR->DSR, RTS->CTS, OUT1->RI, OUT2->DCD inside the chip.
                levels = (byte)(((_mcr & McrRts) != 0 ? MsrCts : 0)
                              | ((_mcr & McrDtr) != 0 ? MsrDsr : 0)
                              | ((_mcr & McrOut1) != 0 ? MsrRi : 0)
                              | ((_mcr & McrOut2) != 0 ? MsrDcd : 0));
            }
            else
            {
                levels = _externalModem;
            }
            byte old = (byte)(_msr & 0xF0);
            byte changed = (byte)(old ^ levels);
            byte deltas = (byte)(_msr & MsrDeltas);
            if ((changed & MsrCts) != 0) deltas |= 0x01;
            if ((changed & MsrDsr) != 0) deltas |= 0x02;
            if ((old & MsrRi) != 0 && (levels & MsrRi) == 0) deltas |= MsrTrailingRi;   // RI went high to low
            if ((changed & MsrDcd) != 0) deltas |= 0x08;
            _msr = (byte)(levels | deltas);
            UpdateInterrupt();
        }
    }
}
