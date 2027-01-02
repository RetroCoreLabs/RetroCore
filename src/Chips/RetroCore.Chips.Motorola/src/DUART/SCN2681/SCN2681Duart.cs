//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The baud rate tables are from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/mc68681.cpp
//   license:BSD-3-Clause, copyright-holders:Mariusz Wojcieszek, R. Belmont, Joseph Zatarski
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

/*
 * SCN2681 Emulation — deliberate simplifications
 * ---------------------------------------------
 * Serial is modelled at BYTE level, exactly like the sibling MC6850ACIA in this
 * package, and NOT at bit level. MAME's mc68681 drives device_serial_interface
 * and shifts individual bits at the programmed baud rate; that machinery is not
 * ported here. Characters move as whole bytes.
 *
 * What that means in practice:
 *   - CSR (baud rate) is stored and decoded for reporting, but does not pace
 *     anything. A host that wants realistic pacing applies its own delay.
 *   - TxRDY/TxEMT go true as soon as the byte is handed to the host.
 *   - Parity / framing errors are never synthesised, only reportable if a host
 *     injects them.
 *
 * This is sufficient for the ACCP console and every test in the Phase 1/3 plan.
 * The receive FIFO is the real 3 deep, the MR pointer really does auto-advance,
 * and the interrupt logic is faithful — those are the parts firmware depends on.
 *
 * Register semantics cross-checked against MAME src/devices/machine/mc68681.cpp
 * (duart_channel::read_chan_reg / write_chan_reg / write_CR, and the
 * mc68681_base_device read/write handlers).
 */

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Motorola.DUART.SCN2681
{
    /// <summary>
    /// Raised when a DUART channel has sent a character: its last stop bit has left the TxD pin.
    /// </summary>
    /// <param name="channel">0 = channel A, 1 = channel B.</param>
    /// <param name="value">Byte the guest wrote to the transmit holding register.</param>
    public delegate void DuartTransmitHandler(int channel, byte value);

    /// <summary>
    /// Gives the next character that waits at the other end of a channel's receive line.
    /// </summary>
    /// <param name="channel">0 = channel A, 1 = channel B.</param>
    /// <param name="value">The character, when there is one.</param>
    /// <returns>True when a character was given.</returns>
    public delegate bool DuartReceiveLineHandler(int channel, out byte value);

    /// <summary>
    /// Raised when the DUART's INTRN output changes state.
    /// </summary>
    /// <param name="asserted">True when the chip is requesting an interrupt.</param>
    public delegate void DuartInterruptHandler(bool asserted);

    /// <summary>
    /// Signetics / Philips SCN2681 Dual Asynchronous Receiver/Transmitter.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Parked in the Motorola package on purpose: MAME shares one core
    /// (<c>duart_base_device</c>) between <c>scn2681_device</c> and
    /// <c>mc68681_device</c>, and splitting them here would duplicate that core.
    /// The two parts are register-compatible for everything modelled below. The
    /// split is reversible if the MC68681 ever lands separately.
    /// </para>
    /// <para>
    /// <b>Address decode.</b> This chip exposes a canonical 16-byte window with
    /// consecutive register offsets. Hosts that wire it on a strided bus — the ND
    /// ACCP puts register N at <c>0xDD0000 + 2N + 1</c> — should wrap it in
    /// <c>RetroCore.SystemBus.GappedAddressDecoder</c>
    /// (<c>shift: 1, mask: 0xF</c>) rather than teach the chip about gaps.
    /// </para>
    /// </remarks>
    [Chip(SCN2681Duart.CrystalHz,
        Name = "SCN2681 DUART",
        Description = "Dual Asynchronous Receiver/Transmitter — two full-duplex channels, 3-deep RX FIFOs, 16-bit counter/timer",
        Manufacturer = "Signetics/Philips",
        PartNumber = "SCN2681",
        Year = 1983)]
    [ChipRegisterMap(typeof(SCN2681Register))]
    [ChipIndirectRegisterMap(typeof(SCN2681WrittenRegister), RegionName = "Written")]
    public sealed class SCN2681Duart : ChipBase, IMemoryDevice, IWakeableDevice, IIndirectRegisterFile
    {
        // ── Constants ─────────────────────────────────────────────────────────

        /// <summary>The crystal on X1, in Hz: 3.6864 MHz in the data sheet (electrical characteristics, fCLK, and table 3).</summary>
        public const int CrystalHz = 3_686_400;

        // ACR bit 6 selects the timer; bits 6-4 select what is counted (data sheet, table 4).
        private const int AcrTimerMode = 0x40;

        /// <summary>Depth of each channel's receive FIFO, in characters. Three on real silicon.</summary>
        public const int RxFifoDepth = 3;

        // Status-clear masks. Declared with unchecked() because C# folds ~(byte)X to
        // a negative int, which will not implicitly narrow back to byte.
        private const byte ClearRxAndErrors = unchecked((byte)~(byte)(SCN2681StatusBits.RxRdy
                                                                    | SCN2681StatusBits.FFull
                                                                    | SCN2681StatusBits.Overrun
                                                                    | SCN2681StatusBits.ParityError
                                                                    | SCN2681StatusBits.FramingError
                                                                    | SCN2681StatusBits.ReceivedBreak));

        private const byte ClearErrorsOnly = unchecked((byte)~(byte)(SCN2681StatusBits.Overrun
                                                                   | SCN2681StatusBits.ParityError
                                                                   | SCN2681StatusBits.FramingError
                                                                   | SCN2681StatusBits.ReceivedBreak));

        private const byte ClearRxRdy = unchecked((byte)~(byte)SCN2681StatusBits.RxRdy);

        private const byte ClearFifoFull = unchecked((byte)~(byte)SCN2681StatusBits.FFull);

        /// <summary>Value the real part returns from the 1X/16X test register at offset 0x0A.</summary>
        private const byte TestRegisterValue = 0x61;

        /// <summary>
        /// Baud rates selected by CSR when ACR bit 7 = 0. Index is the 4-bit clock
        /// select. Copied from MAME <c>baud_rate_ACR_0</c> (mc68681.cpp:82).
        /// Zero entries are "unsupported / external clock".
        /// </summary>
        private static readonly int[] BaudRatesAcr0 =
            { 50, 110, 134, 200, 300, 600, 1200, 1050, 2400, 4800, 7200, 9600, 38400, 0, 0, 0 };

        /// <summary>
        /// Baud rates selected by CSR when ACR bit 7 = 1. Copied from MAME
        /// <c>baud_rate_ACR_1</c> (mc68681.cpp:84). The ACCP uses ACR = 0xE0 and
        /// CSR = 0xBB, i.e. this table index 0x0B = 9600 baud on both channels.
        /// </summary>
        private static readonly int[] BaudRatesAcr1 =
            { 75, 110, 134, 150, 300, 600, 1200, 2000, 2400, 4800, 1800, 9600, 19200, 0, 0, 0 };

        // ── Fields ────────────────────────────────────────────────────────────

        private readonly DuartChannel _chanA;
        private readonly DuartChannel _chanB;

        private uint _startAddress;
        private uint _endAddress;
        private ushort _memoryType;

        private byte _isr;      // interrupt status
        private byte _imr;      // interrupt mask (write-only on real hardware; shadowed here)
        private byte _acr;      // auxiliary control
        private byte _ipcr;     // input port change
        private byte _opcr;     // output port configuration
        private byte _opr;      // output port register
        private byte _ivr;      // interrupt vector
        private byte _inputPort;

        private ushort _counterPreload;
        private ushort _counterValue;
        private bool _counterRunning;
        private bool _timerSecondHalf;     // timer mode: the second half of the square wave is running
        private long _counterFraction;     // the part of a pulse left over, in 1/CrystalHz of a pulse
        private DeviceWake? _wake;
        private bool _irqAsserted;

        // ── Delegates / events ────────────────────────────────────────────────

        /// <summary>Raised when either channel transmits a byte.</summary>
        public event DuartTransmitHandler? OnTransmit;

        /// <summary>Raised when the chip's interrupt output changes state.</summary>
        public event DuartInterruptHandler? OnInterrupt;

        /// <summary>
        /// The sender at the other end of the receive lines. The chip asks it for the next character when a
        /// line is free, and each character takes its time on the line.
        /// </summary>
        public DuartReceiveLineHandler? ReceiveLine { get; set; }

        // ── Constructors ──────────────────────────────────────────────────────

        /// <summary>Creates a DUART mapped at <paramref name="startAddress"/> for 16 consecutive bytes.</summary>
        /// <param name="startAddress">Base address of the canonical 16-byte register window.</param>
        public SCN2681Duart(uint startAddress = 0)
        {
            _startAddress = startAddress;
            _endAddress = startAddress + 0x0F;
            _chanA = new DuartChannel(this, 0);
            _chanB = new DuartChannel(this, 1);
            Reset();
        }

        // ── Properties ────────────────────────────────────────────────────────

        /// <summary>Gets the first address of the register window.</summary>
        public uint StartAddress => _startAddress;

        /// <summary>Gets the last address of the register window.</summary>
        public uint EndAddress => _endAddress;

        /// <summary>Gets the size of the register window in bytes (always 16).</summary>
        public uint Size => _endAddress - _startAddress + 1;

        /// <summary>Gets or sets the memory-type tag carried by this device.</summary>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>Gets the current interrupt status register value.</summary>
        public byte InterruptStatus => _isr;

        /// <summary>Gets the current interrupt mask. Write-only on hardware; exposed here for tests and the debugger.</summary>
        public byte InterruptMask => _imr;

        /// <summary>Gets the auxiliary control register value.</summary>
        public byte AuxiliaryControl => _acr;

        /// <summary>Gets whether the chip is currently asserting its interrupt output.</summary>
        public bool InterruptAsserted => _irqAsserted;

        /// <summary>Gets the 16-bit counter/timer preload value (CTUR:CTLR).</summary>
        public ushort CounterPreload => _counterPreload;

        /// <summary>Gets whether the counter/timer is running.</summary>
        public bool CounterRunning => _counterRunning;

        // ── Public methods ────────────────────────────────────────────────────

        /// <summary>Re-bases the register window. Used when a machine maps the chip after construction.</summary>
        /// <param name="startAddress">New base address.</param>
        public void SetBaseAddress(uint startAddress)
        {
            _startAddress = startAddress;
            _endAddress = startAddress + 0x0F;
            OnAddressesChanged();
        }

        /// <summary>Returns the chip to its power-on state.</summary>
        public override void Reset()
        {
            _wake?.Invoke();
            _chanA.Reset();
            _chanB.Reset();
            _isr = 0;
            _imr = 0;
            _acr = 0;
            _ipcr = 0;
            _opcr = 0;
            _opr = 0;
            _ivr = 0x0F;
            _inputPort = 0;
            _counterPreload = 0;
            _counterValue = 0;
            _counterRunning = false;
            _timerSecondHalf = false;
            _counterFraction = 0;
            UpdateInterrupt();
        }

        /// <summary>Determines whether <paramref name="address"/> falls inside the register window.</summary>
        /// <param name="address">Bus address to test.</param>
        /// <returns><see langword="true"/> when the address is within the window.</returns>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <summary>
        /// Delivers a received byte to a channel's FIFO, as if it had arrived on RxD.
        /// </summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <param name="value">The received character.</param>
        /// <returns><see langword="false"/> when the FIFO was full and the byte was lost (overrun).</returns>
        public bool ReceiveByte(int channel, byte value)
        {
            DuartChannel ch = channel == 0 ? _chanA : _chanB;
            bool accepted = ch.PushReceive(value);
            UpdateInterrupt();
            return accepted;
        }

        /// <summary>
        /// The sender of <see cref="ReceiveLine"/> has something to send. A line that is free starts with it;
        /// a busy one goes on by itself.
        /// </summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        public void LookAtReceiveLine(int channel)
        {
            _wake?.Invoke();
            (channel == 0 ? _chanA : _chanB).StartReceive();
        }

        /// <summary>Gets the status register of a channel without side effects.</summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <returns>The channel's SR value.</returns>
        public byte GetChannelStatus(int channel) => (channel == 0 ? _chanA : _chanB).Status;

        /// <summary>Gets the number of characters queued in a channel's receive FIFO.</summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <returns>0..<see cref="RxFifoDepth"/>.</returns>
        public int GetReceiveCount(int channel) => (channel == 0 ? _chanA : _chanB).ReceiveCount;

        /// <summary>Gets whether a channel's receiver is enabled.</summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <returns><see langword="true"/> when the receiver is enabled.</returns>
        public bool IsReceiverEnabled(int channel) => (channel == 0 ? _chanA : _chanB).ReceiverEnabled;

        /// <summary>Gets whether a channel's transmitter is enabled.</summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <returns><see langword="true"/> when the transmitter is enabled.</returns>
        public bool IsTransmitterEnabled(int channel) => (channel == 0 ? _chanA : _chanB).TransmitterEnabled;

        /// <summary>Gets a channel's MR1 register.</summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <returns>MR1 value.</returns>
        public byte GetMr1(int channel) => (channel == 0 ? _chanA : _chanB).Mr1;

        /// <summary>Gets a channel's MR2 register.</summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <returns>MR2 value.</returns>
        public byte GetMr2(int channel) => (channel == 0 ? _chanA : _chanB).Mr2;

        /// <summary>Gets a channel's clock-select register (CSR).</summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <returns>CSR value.</returns>
        public byte GetCsr(int channel) => (channel == 0 ? _chanA : _chanB).Csr;

        /// <summary>
        /// Decodes a channel's programmed receive baud rate from CSR and ACR bit 7.
        /// </summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <returns>Baud rate in bits per second, or 0 when the selection is unsupported / external.</returns>
        public int GetReceiveBaudRate(int channel)
        {
            byte csr = GetCsr(channel);
            int index = (csr >> 4) & 0x0F;
            return ((_acr & 0x80) != 0 ? BaudRatesAcr1 : BaudRatesAcr0)[index];
        }

        /// <summary>
        /// Decodes a channel's programmed transmit baud rate from CSR and ACR bit 7.
        /// </summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <returns>Baud rate in bits per second, or 0 when the selection is unsupported / external.</returns>
        public int GetTransmitBaudRate(int channel)
        {
            byte csr = GetCsr(channel);
            int index = csr & 0x0F;
            return ((_acr & 0x80) != 0 ? BaudRatesAcr1 : BaudRatesAcr0)[index];
        }

        /// <summary>
        /// Takes the clocks of the crystal (X1) and moves the characters on the lines, and the
        /// counter/timer by what its clock source makes of them.
        /// </summary>
        /// <param name="tick">The call of the scheduler; its clocks are clocks of <see cref="CrystalHz"/>.</param>
        public override void Clock(in SchedulerTick tick)
        {
            _chanA.Advance(tick.Clocks);
            _chanB.Advance(tick.Clocks);
            ClockCounter(tick.Clocks);
            UpdateInterrupt();
        }

        private void ClockCounter(long clocks)
        {
            int rate = CounterRateHz;
            if (!_counterRunning || rate == 0) return;

            // Kept as a fraction of a second, so that a rate that does not divide the crystal loses nothing.
            _counterFraction += clocks * rate;
            long pulses = _counterFraction / CrystalHz;
            _counterFraction -= pulses * CrystalHz;
            CountPulses(pulses);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// How many crystal clocks go by before the counter/timer reaches zero or a character is through
        /// its line; the clocks before it only count.
        /// </summary>
        /// <returns>The clocks to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/> when nothing goes on.</returns>
        public long ClocksUntilWork()
            => Math.Min(ClocksUntilCounter(), Math.Min(_chanA.ClocksUntilCharacter(), _chanB.ClocksUntilCharacter()));

        private long ClocksUntilCounter()
        {
            int rate = CounterRateHz;
            if (!_counterRunning || rate == 0) return IWakeableDevice.NoWorkUntilWoken;

            long needed = (long)PulsesToZero * CrystalHz - _counterFraction;
            return (needed + rate - 1) / rate - 1;
        }

        /// <summary>
        /// Advances the counter/timer by <paramref name="ticks"/> pulses of its clock source.
        /// </summary>
        /// <remarks>
        /// SCN2681 data sheet, "CTUR and CTLR" and "ISR[3] Counter Ready". In timer mode (ACR bit 6 set) the
        /// count starts again from the preload value at each zero, and the chip is ready once each square
        /// wave, which is every other zero. In counter mode it is ready at zero and counts on past it.
        /// </remarks>
        /// <param name="ticks">Number of pulses to apply.</param>
        public void TickCounter(int ticks)
        {
            if (_counterRunning && ticks > 0) CountPulses(ticks);
        }

        /// <summary>
        /// Debug-safe read: returns what <see cref="ReadByte"/> would return without
        /// consuming the receive FIFO, clearing status, or running a counter command.
        /// </summary>
        /// <param name="address">Bus address inside the register window.</param>
        /// <returns>The register value.</returns>
        public override byte PeekByte(uint address) => ReadInternal(address, peek: true);

        /// <inheritdoc/>
        /// <remarks>
        /// The registers a program can write and not read, and both mode registers whichever comes next.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            switch ((SCN2681WrittenRegister)registerIndex)
            {
                case SCN2681WrittenRegister.Mode1A: return _chanA.Mr1;
                case SCN2681WrittenRegister.Mode2A: return _chanA.Mr2;
                case SCN2681WrittenRegister.ClockSelectA: return _chanA.Csr;
                case SCN2681WrittenRegister.Mode1B: return _chanB.Mr1;
                case SCN2681WrittenRegister.Mode2B: return _chanB.Mr2;
                case SCN2681WrittenRegister.ClockSelectB: return _chanB.Csr;
                case SCN2681WrittenRegister.AuxiliaryControl: return _acr;
                case SCN2681WrittenRegister.InterruptMask: return _imr;
                case SCN2681WrittenRegister.CounterPreloadHigh: return (byte)(_counterPreload >> 8);
                case SCN2681WrittenRegister.CounterPreloadLow: return (byte)_counterPreload;
                case SCN2681WrittenRegister.OutputConfiguration: return _opcr;
                case SCN2681WrittenRegister.OutputBits: return _opr;
                default: return 0;
            }
        }

        /// <summary>Reads a register, applying all documented side effects.</summary>
        /// <param name="address">Bus address inside the register window.</param>
        /// <returns>The register value.</returns>
        public byte ReadByte(uint address)
        {
            _wake?.Invoke();
            return ReadInternal(address, peek: false);
        }

        /// <summary>Writes a register.</summary>
        /// <param name="address">Bus address inside the register window.</param>
        /// <param name="value">Value to write.</param>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            int reg = (int)((address - _startAddress) & 0x0F);
            switch (reg)
            {
                case 0x0: _chanA.WriteMr(value); break;
                case 0x1: _chanA.Csr = value; break;
                case 0x2: _chanA.WriteCommand(value); break;
                case 0x3: _chanA.WriteTransmit(value); break;

                case 0x4:
                    // "In timer mode the C/T runs continuously" and "can only be restarted" (data sheet,
                    // CTUR and CTLR): selecting the timer sets it going without a start command.
                    if ((value & AcrTimerMode) != 0 && (_acr & AcrTimerMode) == 0) StartCounter();
                    _acr = value;
                    break;

                case 0x5:
                    _imr = value;
                    break;

                case 0x6:
                    _counterPreload = (ushort)((_counterPreload & 0x00FF) | (value << 8));
                    break;

                case 0x7:
                    _counterPreload = (ushort)((_counterPreload & 0xFF00) | value);
                    break;

                case 0x8: _chanB.WriteMr(value); break;
                case 0x9: _chanB.Csr = value; break;
                case 0xA: _chanB.WriteCommand(value); break;
                case 0xB: _chanB.WriteTransmit(value); break;

                case 0xC:
                    _ivr = value;
                    break;

                case 0xD:
                    _opcr = value;
                    break;

                case 0xE:
                    // Set output-port bits: written bits are SET, others unchanged.
                    _opr |= value;
                    break;

                case 0xF:
                    // Clear output-port bits: written bits are CLEARED.
                    _opr &= (byte)~value;
                    break;
            }

            UpdateInterrupt();
        }

        // ── Internal methods ──────────────────────────────────────────────────

        /// <summary>Sets bits in the ISR and re-evaluates the interrupt output.</summary>
        /// <param name="bits">Bits to set.</param>
        internal void SetIsrBits(byte bits)
        {
            _isr |= bits;
            UpdateInterrupt();
        }

        /// <summary>Clears bits in the ISR and re-evaluates the interrupt output.</summary>
        /// <param name="bits">Bits to clear.</param>
        internal void ClearIsrBits(byte bits)
        {
            _isr &= (byte)~bits;
            UpdateInterrupt();
        }

        /// <summary>Raises <see cref="OnTransmit"/> for a channel.</summary>
        /// <param name="channel">0 = channel A, 1 = channel B.</param>
        /// <param name="value">Byte being transmitted.</param>
        internal void RaiseTransmit(int channel, byte value)
        {
            OnTransmit?.Invoke(channel, value);
        }

        // ── Private methods ───────────────────────────────────────────────────

        /// <summary>
        /// Pulses a second of the source that ACR bits 6-4 select (data sheet, table 4); 0 for the external
        /// input IP2, which this model does not count.
        /// </summary>
        private int CounterRateHz
        {
            get
            {
                switch ((_acr >> 4) & 0x07)
                {
                    case 1: return GetTransmitBaudRate(0);
                    case 2: return GetTransmitBaudRate(1);
                    case 3: return CrystalHz / 16;
                    case 6: return CrystalHz;
                    case 7: return CrystalHz / 16;
                    default: return 0;
                }
            }
        }

        // From zero the 16-bit count goes round the long way.
        private int PulsesToZero => _counterValue == 0 ? 0x10000 : _counterValue;

        // The data sheet's lowest value is 2; for 0 the count is held at 1, so that it still moves.
        private ushort ReloadValue => _counterPreload == 0 ? (ushort)1 : _counterPreload;

        private void StartCounter()
        {
            _counterValue = ReloadValue;
            _counterRunning = true;
            _timerSecondHalf = false;
        }

        private void CountPulses(long pulses)
        {
            bool timerMode = (_acr & AcrTimerMode) != 0;
            while (pulses >= PulsesToZero)
            {
                pulses -= PulsesToZero;
                if (!timerMode || _timerSecondHalf) _isr |= (byte)SCN2681InterruptBits.CounterReady;
                _timerSecondHalf = timerMode && !_timerSecondHalf;
                _counterValue = timerMode ? ReloadValue : (ushort)0;
            }
            _counterValue = (ushort)(_counterValue - pulses);
            UpdateInterrupt();
        }

        private byte ReadInternal(uint address, bool peek)
        {
            int reg = (int)((address - _startAddress) & 0x0F);
            byte result;

            switch (reg)
            {
                case 0x0: return _chanA.ReadMr(peek);
                case 0x1: return _chanA.Status;
                case 0x2: return 0xFF;               // CSRA is write-only; reading is prohibited
                case 0x3: result = _chanA.ReadReceive(peek); break;

                case 0x4:
                    result = _ipcr;
                    if (!peek)
                    {
                        // Reading IPCR clears the four change bits and the ISR flag.
                        _ipcr &= 0x0F;
                        ClearIsrBits((byte)SCN2681InterruptBits.InputPortChange);
                    }
                    return result;

                case 0x5: return _isr;
                case 0x6: return (byte)(_counterValue >> 8);
                case 0x7: return (byte)(_counterValue & 0xFF);

                case 0x8: return _chanB.ReadMr(peek);
                case 0x9: return _chanB.Status;
                case 0xA: return TestRegisterValue;  // 1X/16X test register
                case 0xB: result = _chanB.ReadReceive(peek); break;

                case 0xC: return _ivr;

                case 0xD:
                    // Input port; bit 7 reads as 1 on the real part.
                    return (byte)(_inputPort | 0x80);

                case 0xE:
                    // START COUNTER — the READ is the command.
                    if (!peek) StartCounter();
                    return 0xFF;

                case 0xF:
                    // STOP COUNTER — the READ is the command. ACCP DuartInit does
                    // exactly this and discards the returned byte. In timer mode the command
                    // "does not stop the counter/timer" (data sheet, ISR[3]).
                    if (!peek)
                    {
                        if ((_acr & AcrTimerMode) == 0) _counterRunning = false;
                        ClearIsrBits((byte)SCN2681InterruptBits.CounterReady);
                    }
                    return 0xFF;

                default:
                    return 0xFF;
            }

            if (!peek) UpdateInterrupt();
            return result;
        }

        private void UpdateInterrupt()
        {
            // Channel status feeds the ISR; recompute the RX/TX bits from the
            // channels so callers never have to remember to do it.
            byte isr = (byte)(_isr & (byte)(SCN2681InterruptBits.DeltaBreakA
                                          | SCN2681InterruptBits.DeltaBreakB
                                          | SCN2681InterruptBits.CounterReady
                                          | SCN2681InterruptBits.InputPortChange));

            if (_chanA.TransmitterReady) isr |= (byte)SCN2681InterruptBits.TxRdyA;
            if (_chanA.ReceiverInterruptActive) isr |= (byte)SCN2681InterruptBits.RxRdyA;
            if (_chanB.TransmitterReady) isr |= (byte)SCN2681InterruptBits.TxRdyB;
            if (_chanB.ReceiverInterruptActive) isr |= (byte)SCN2681InterruptBits.RxRdyB;

            _isr = isr;

            bool asserted = (_isr & _imr) != 0;
            if (asserted != _irqAsserted)
            {
                _irqAsserted = asserted;
                OnInterrupt?.Invoke(asserted);
            }
        }

        // ── Nested types ──────────────────────────────────────────────────────

        /// <summary>
        /// One of the DUART's two identical channels. Holds the mode/status/command
        /// registers, the 3-deep receive FIFO, and the MR pointer.
        /// </summary>
        private sealed class DuartChannel
        {
            private readonly SCN2681Duart _parent;
            private readonly int _index;
            private readonly byte[] _rxFifo = new byte[RxFifoDepth];

            private int _rxCount;
            private int _rxReadPtr;
            private int _rxWritePtr;

            private byte _mr1;
            private byte _mr2;
            private byte _csr;
            private byte _status;
            private bool _mrPointerAtMr2;
            private bool _rxEnabled;
            private bool _txEnabled;

            // The transmitter's holding and shift registers, and the character coming in. What is left of
            // each is in 16ths of a bit times CrystalHz, so that no baud rate loses a part of a clock.
            private byte _holding;
            private bool _holdingFull;
            private byte _leaving;
            private bool _sending;
            private long _sendLeft;
            private byte _arriving;
            private bool _receiving;
            private long _receiveLeft;

            internal DuartChannel(SCN2681Duart parent, int index)
            {
                _parent = parent;
                _index = index;
                Reset();
            }

            internal byte Mr1 => _mr1;
            internal byte Mr2 => _mr2;
            // A transmitter that is off shows neither bit; switched on it is ready while the holding register is
            // empty, and empty when nothing is on the line either (data sheet, SRA[2] and SRA[3]).
            internal byte Status
            {
                get
                {
                    byte status = _status;
                    if (TransmitterReady) status |= (byte)SCN2681StatusBits.TxRdy;
                    if (TransmitterReady && !_sending) status |= (byte)SCN2681StatusBits.TxEmt;
                    return status;
                }
            }

            internal int ReceiveCount => _rxCount;
            internal bool ReceiverEnabled => _rxEnabled;
            internal bool TransmitterEnabled => _txEnabled;

            internal byte Csr
            {
                get => _csr;
                set => _csr = value;
            }

            /// <summary>True when the transmitter can accept another byte AND is enabled.</summary>
            internal bool TransmitterReady => _txEnabled && !_holdingFull;

            /// <summary>
            /// The length of a character on the line, in 16ths of a bit: a start bit, 5 to 8 data bits, a
            /// parity bit unless MR1 has it off, and the stop bits of MR2 bits 3-0 (data sheet, table 2:
            /// from 9/16 of a bit up, or from 17/16 for 5 data bits, and 25/16 to 2 bits from 8 on).
            /// </summary>
            private int CharacterLength
            {
                get
                {
                    int dataBits = 5 + (_mr1 & 0x03);
                    int parityBits = (_mr1 & 0x18) == 0x10 ? 0 : 1;
                    int select = _mr2 & 0x0F;
                    int stop = select + (select >= 8 ? 17 : dataBits == 5 ? 17 : 9);
                    return 16 * (1 + dataBits + parityBits) + stop;
                }
            }

            /// <summary>Moves the characters on the two lines by a number of crystal clocks.</summary>
            /// <param name="clocks">The clocks that went by.</param>
            internal void Advance(long clocks)
            {
                if (_sending)
                {
                    long time = clocks * 16 * _parent.GetTransmitBaudRate(_index);
                    while (_sending && time >= _sendLeft)
                    {
                        time -= _sendLeft;
                        FinishTransmit();
                    }
                    if (_sending) _sendLeft -= time;
                }

                if (_receiving)
                {
                    long time = clocks * 16 * _parent.GetReceiveBaudRate(_index);
                    while (_receiving && time >= _receiveLeft)
                    {
                        time -= _receiveLeft;
                        _receiving = false;
                        PushReceive(_arriving);
                        StartReceive();
                    }
                    if (_receiving) _receiveLeft -= time;
                }
            }

            /// <summary>How many crystal clocks only count, before a character is through its line.</summary>
            internal long ClocksUntilCharacter()
            {
                long send = _sending ? ClocksFor(_sendLeft, _parent.GetTransmitBaudRate(_index)) : IWakeableDevice.NoWorkUntilWoken;
                long receive = _receiving ? ClocksFor(_receiveLeft, _parent.GetReceiveBaudRate(_index)) : IWakeableDevice.NoWorkUntilWoken;
                return Math.Min(send, receive);
            }

            private static long ClocksFor(long left, int baud)
                => baud == 0 ? IWakeableDevice.NoWorkUntilWoken : (left + 16L * baud - 1) / (16L * baud) - 1;

            private void StartTransmit(byte value)
            {
                _leaving = value;
                _sending = true;
                _sendLeft = (long)CharacterLength * CrystalHz;
            }

            private void FinishTransmit()
            {
                byte sent = _leaving;
                _sending = false;
                if (_holdingFull)
                {
                    _holdingFull = false;
                    StartTransmit(_holding);
                }
                _parent.RaiseTransmit(_index, sent);
            }

            /// <summary>
            /// Takes the next character from the sender when the line is free. The sender is taken to use the
            /// channel's own character length, and to wait while the FIFO is full or the receiver off, so that
            /// typed or pasted text is not lost. That wait is a choice for the host's keyboard: a real line
            /// does not wait, and the chip would lose the character and set the overrun bit (see
            /// <see cref="PushReceive"/>).
            /// </summary>
            internal void StartReceive()
            {
                if (_receiving || !_rxEnabled || _rxCount >= RxFifoDepth || _parent.GetReceiveBaudRate(_index) == 0) return;
                if (_parent.ReceiveLine == null || !_parent.ReceiveLine(_index, out _arriving)) return;

                _receiving = true;
                _receiveLeft = (long)CharacterLength * CrystalHz;
            }

            /// <summary>
            /// True when the receiver should be driving its interrupt. MR1 bit 6
            /// selects whether that means "any character available" (RxRDY) or
            /// "FIFO full" (FFULL).
            /// </summary>
            internal bool ReceiverInterruptActive
            {
                get
                {
                    if ((_mr1 & (byte)SCN2681Mr1Bits.RxIntOnFifoFull) != 0)
                    {
                        return _rxCount >= RxFifoDepth;
                    }
                    return _rxCount > 0;
                }
            }

            internal void Reset()
            {
                _mr1 = 0;
                _mr2 = 0;
                _csr = 0;
                _mrPointerAtMr2 = false;
                _rxEnabled = false;
                _txEnabled = false;
                _holdingFull = false;
                _sending = false;
                _receiving = false;
                FlushReceive();
                // The reset pin "clears internal registers (SRA, SRB, ...)" (data sheet, pin description).
                _status = 0;
            }

            /// <summary>
            /// Reads MR1 or MR2 depending on the pointer, advancing it on the first
            /// access exactly like the real part.
            /// </summary>
            internal byte ReadMr(bool peek)
            {
                if (_mrPointerAtMr2) return _mr2;
                if (!peek) _mrPointerAtMr2 = true;
                return _mr1;
            }

            /// <summary>
            /// Writes MR1 or MR2 depending on the pointer, then advances it.
            /// </summary>
            /// <remarks>
            /// This auto-advance is load-bearing for the ACCP: DuartInit writes MR1
            /// and MR2 through the SAME address, relying on the pointer moving after
            /// the first write and on command 1 in CR resetting it. A model that
            /// ignores the pointer silently programs the wrong character length and
            /// parity, and the console then emits plausible-looking garbage instead
            /// of failing loudly.
            /// </remarks>
            internal void WriteMr(byte value)
            {
                if (_mrPointerAtMr2)
                {
                    _mr2 = value;
                }
                else
                {
                    _mr1 = value;
                    _mrPointerAtMr2 = true;
                }
            }

            internal void WriteCommand(byte value)
            {
                // Bits 6-4 are a command code.
                switch ((value >> 4) & 0x07)
                {
                    case 0:
                        break;                       // no command

                    case 1:
                        _mrPointerAtMr2 = false;     // reset MR pointer to MR1
                        break;

                    case 2:                          // reset receiver, flush FIFO
                        _rxEnabled = false;
                        _receiving = false;
                        _status &= ClearRxAndErrors;
                        FlushReceive();
                        break;

                    case 3:                          // reset transmitter: "operation ceases immediately"
                        _txEnabled = false;
                        _holdingFull = false;
                        _sending = false;
                        _parent.ClearIsrBits(_index == 0
                            ? (byte)SCN2681InterruptBits.TxRdyA
                            : (byte)SCN2681InterruptBits.TxRdyB);
                        break;

                    case 4:                          // reset error status
                        _status &= ClearErrorsOnly;
                        break;

                    case 5:                          // reset break-change interrupt
                        _parent.ClearIsrBits(_index == 0
                            ? (byte)SCN2681InterruptBits.DeltaBreakA
                            : (byte)SCN2681InterruptBits.DeltaBreakB);
                        break;

                    case 6:                          // start TX break — not modelled at byte level
                        break;

                    case 7:                          // stop TX break — not modelled at byte level
                        break;
                }

                // Bits 3-0 are enable/disable flags and may accompany a command in
                // the same write (the ACCP writes 0x1A = reset MR ptr + disable both).
                // Disable wins over enable, matching the datasheet.
                if ((value & (byte)SCN2681CommandBits.EnableRx) != 0) _rxEnabled = true;
                if ((value & (byte)SCN2681CommandBits.DisableRx) != 0)
                {
                    _rxEnabled = false;
                    _receiving = false;              // "a character being received will be lost"
                    _status &= ClearRxRdy;
                }

                // A transmitter that is switched off sends what it already has (data sheet, CRA[3]).
                if ((value & (byte)SCN2681CommandBits.EnableTx) != 0) _txEnabled = true;
                if ((value & (byte)SCN2681CommandBits.DisableTx) != 0) _txEnabled = false;
            }

            internal void WriteTransmit(byte value)
            {
                if (!_txEnabled) return;

                // "Data is transferred from the holding register to transmit shift register when it is
                // idle or has completed transmission of the previous character" (data sheet, Transmitter).
                if (_sending)
                {
                    _holding = value;
                    _holdingFull = true;
                }
                else
                {
                    StartTransmit(value);
                }
            }

            internal byte ReadReceive(bool peek)
            {
                if (_rxCount == 0) return 0;

                byte value = _rxFifo[_rxReadPtr];
                if (peek) return value;

                _rxReadPtr = (_rxReadPtr + 1) % RxFifoDepth;
                _rxCount--;

                if (_rxCount == 0) _status &= ClearRxRdy;
                _status &= ClearFifoFull;
                StartReceive();                      // there is room again for a sender that waited
                return value;
            }

            internal bool PushReceive(byte value)
            {
                if (!_rxEnabled) return false;

                if (_rxCount >= RxFifoDepth)
                {
                    // FIFO full: the character is lost and overrun latches.
                    _status |= (byte)SCN2681StatusBits.Overrun;
                    return false;
                }

                _rxFifo[_rxWritePtr] = value;
                _rxWritePtr = (_rxWritePtr + 1) % RxFifoDepth;
                _rxCount++;

                _status |= (byte)SCN2681StatusBits.RxRdy;
                if (_rxCount >= RxFifoDepth) _status |= (byte)SCN2681StatusBits.FFull;
                return true;
            }

            private void FlushReceive()
            {
                _rxCount = 0;
                _rxReadPtr = 0;
                _rxWritePtr = 0;
            }
        }
    }
}
