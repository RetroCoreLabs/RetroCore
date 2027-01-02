//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Buses.SPI;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Rictor.Spi65
{
    /// <summary>
    /// Raised when the 65SPI /IRQ output changes.
    /// </summary>
    /// <param name="asserted">
    /// True when /IRQ is pulled low.
    /// </param>
    public delegate void Spi65InterruptHandler(bool asserted);

    /// <summary>
    /// The 65SPI SPI master, a CPLD design for 65xx-family buses by Daryl Rictor, in the four-select "/B" form by
    /// Andre Fachat.
    /// </summary>
    /// <remarks>
    /// Source: 65SPI/B datasheet Rev 4/B 1.1, 26 January 2013 (www.6502.org/users/andre/spi65b), which carries
    /// Rictor's original register descriptions. Every rule below is from that datasheet unless the comment names
    /// another source.
    ///
    /// Registers (base + 0 to 3): data, status/control, clock divisor, slave select and interrupt enable.
    ///
    /// A shift is started by writing the data register, or, with FRX set, also by reading it; FRX resends the last
    /// byte written ("Note 2": "The controller will automatically send the last byte written after each read").
    /// While a byte shifts BSY is 1; when the last bit is in, BSY drops and TC is set. TC is cleared by reading the
    /// data register; in the /B variant writing it clears TC too ("Note 4").
    ///
    /// Shift time: SCLK is the shift clock source divided by 2 * (divisor + 1). The datasheet gives "$00 = CLK / 2"
    /// and the feature list "CLK/2 through CLK/16"; the SDBOOT loader for the MOOH writes divisor 1 and calls it
    /// "divide by 4" (gitlab.com/tormod/sdboot, mooh branch, spi.s, _sd_spi_clock), which fits the same formula. A
    /// byte takes eight SCLK periods. The source is PHI2 (one <see cref="ChipBase.Tick"/> per PHI2 cycle) or, with
    /// ECE set, the external clock pin, whose rate the board supplies in the constructor.
    ///
    /// The divisor is kept as the low four bits written. The datasheet text for the /B variant says three bits; which
    /// width a given board's CPLD has is not known here, and every program read for this model writes 0 or 1.
    ///
    /// Not modelled, and refused loudly instead of guessed: starting a shift while one is in progress (the datasheet
    /// says the byte in flight is corrupted and the new one is not shifted, but not how it is corrupted), and shifting
    /// with TMO set (MOSI floats; what the slave then reads depends on the board).
    ///
    /// Reset (/RES low): every register 0 except the slave selects, which go to 1, inactive ("Chip Initialization").
    /// </remarks>
    [Chip(14_000_000,
        Name = "65SPI",
        Description = "65SPI SPI master (D. Rictor; /B variant A. Fachat) - data, status/control, SCLK divisor, slave select/IRQ enable",
        Manufacturer = "Daryl Rictor (design)",
        PartNumber = "65SPI/B",
        Year = 2008)]
    [ChipRegisterMap(typeof(Spi65Register))]
    public sealed class Spi65Controller : ChipBase, IMemoryDevice
    {
        // Control bits that a control-register write sets; TC (bit 7) and BSY (bit 5) are status only.
        private const byte ControlWritableMask = 0x5F;

        private readonly SpiBus _bus;
        private readonly uint _startAddress;
        private readonly double _externalPerPhi2;
        private ushort _memoryType;

        private byte _rx;
        private byte _tx;
        private byte _control;
        private byte _divisor;
        private byte _select = 0x0F;
        private byte _intInputs;
        private bool _tc;
        private bool _bsy;
        private bool _irq;

        private byte _shiftOut;
        private double _sourceClocksLeft;
        private double _sourcePerTick;

        /// <summary>
        /// Creates a 65SPI.
        /// </summary>
        /// <param name="baseAddress">
        /// Address of the data register; the chip decodes four bytes from here.
        /// </param>
        /// <param name="bus">
        /// The SPI bus whose select lines and MISO the chip drives and reads.
        /// </param>
        /// <param name="phi2Hz">
        /// The PHI2 (CPU bus) clock in Hz, which is also the rate <see cref="ChipBase.Tick"/> is called at.
        /// </param>
        /// <param name="externalClockHz">
        /// The rate of the clock wired to the EXTCLK pin, in Hz, or 0 when the pin is not connected.
        /// </param>
        /// <param name="name">
        /// Diagnostic name.
        /// </param>
        public Spi65Controller(uint baseAddress, SpiBus bus, double phi2Hz, double externalClockHz, string name = "65SPI")
        {
            if (phi2Hz <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(phi2Hz), "PHI2 must be a positive rate.");
            }

            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _startAddress = baseAddress;
            _externalPerPhi2 = externalClockHz / phi2Hz;
            Name = name;
            Reset();
        }

        /// <summary>
        /// Raised when the /IRQ output changes.
        /// </summary>
        public event Spi65InterruptHandler? OnInterrupt;

        /// <summary>
        /// The SPI bus the chip drives.
        /// </summary>
        public SpiBus Bus => _bus;

        /// <summary>
        /// True while a byte is being shifted.
        /// </summary>
        public bool Busy => _bsy;

        /// <summary>
        /// The current /IRQ output, true = asserted.
        /// </summary>
        public bool InterruptAsserted => _irq;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + 3;

        /// <inheritdoc/>
        public uint Size => 4;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _startAddress + 3;

        /// <inheritdoc/>
        public override void Reset()
        {
            _rx = 0;
            _tx = 0;
            _control = 0;
            _divisor = 0;
            _select = 0x0F;
            _tc = false;
            _bsy = false;
            _sourceClocksLeft = 0;
            _bus.SetSelectLines(SelectLevels());
            UpdateIrq();
        }

        /// <summary>
        /// Sets the level of one of the INT0-INT3 interrupt inputs (high = active).
        /// </summary>
        /// <param name="input">
        /// The input, 0 to 3.
        /// </param>
        /// <param name="active">
        /// True when the input is high.
        /// </param>
        public void SetInterruptInput(int input, bool active)
        {
            if (input < 0 || input > 3)
            {
                throw new ArgumentOutOfRangeException(nameof(input));
            }

            int bit = 1 << input;
            _intInputs = active ? (byte)(_intInputs | bit) : (byte)(_intInputs & ~bit);
            UpdateIrq();
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => ReadImpl(address, peek: false);

        /// <inheritdoc/>
        public override byte PeekByte(uint address) => ReadImpl(address, peek: true);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            switch (address - _startAddress)
            {
                case 0:
                    _tx = value;
                    StartShift(value);
                    break;

                case 1:
                    _control = (byte)(value & ControlWritableMask);
                    UpdateIrq();
                    break;

                case 2:
                    _divisor = (byte)(value & 0x0F);
                    break;

                case 3:
                    _select = value;
                    _bus.SetSelectLines(SelectLevels());
                    UpdateIrq();
                    break;
            }
        }

        /// <summary>
        /// Advances the shifter by one PHI2 cycle.
        /// </summary>
        public override void Tick()
        {
            if (!_bsy)
            {
                return;
            }

            _sourceClocksLeft -= _sourcePerTick;
            if (_sourceClocksLeft > 0)
            {
                return;
            }

            // Last bit in: exchange the byte with the selected slave.
            _rx = _bus.Exchange(_shiftOut, CurrentMode());
            _bsy = false;
            _tc = true;
            UpdateIrq();
        }

        private byte ReadImpl(uint address, bool peek)
        {
            switch (address - _startAddress)
            {
                case 0:
                {
                    byte value = _rx;
                    if (!peek)
                    {
                        _tc = false;
                        UpdateIrq();
                        if ((_control & (byte)Spi65StatusBits.Frx) != 0)
                        {
                            StartShift(_tx);
                        }
                    }

                    return value;
                }

                case 1:
                    return (byte)(_control
                        | (_tc ? (byte)Spi65StatusBits.Tc : (byte)0)
                        | (_bsy ? (byte)Spi65StatusBits.Bsy : (byte)0));

                case 2:
                    return (byte)((_intInputs << 4) | _divisor);

                case 3:
                    return _select;

                default:
                    return 0xFF;
            }
        }

        private void StartShift(byte value)
        {
            if (_bsy)
            {
                throw new InvalidOperationException(
                    "65SPI: a shift was started while one was in progress. The datasheet says the byte in flight is "
                    + "corrupted and the new one is not shifted; that is not modelled.");
            }

            if ((_control & (byte)Spi65StatusBits.Tmo) != 0)
            {
                throw new NotSupportedException("65SPI: shifting with TMO (MOSI tri-stated) is not modelled.");
            }

            // /B variant: writing (or, with FRX, reading) the data register clears TC (datasheet Note 4).
            _tc = false;
            _shiftOut = value;
            _bsy = true;
            _sourceClocksLeft = 8.0 * 2.0 * (_divisor + 1);
            _sourcePerTick = (_control & (byte)Spi65StatusBits.Ece) != 0 ? _externalPerPhi2 : 1.0;
            if (_sourcePerTick <= 0)
            {
                throw new InvalidOperationException("65SPI: ECE selects the external clock, but no external clock is connected.");
            }

            UpdateIrq();
        }

        private SpiMode CurrentMode()
        {
            bool cpol = (_control & (byte)Spi65StatusBits.Cpol) != 0;
            bool cpha = (_control & (byte)Spi65StatusBits.Cpha) != 0;
            if (cpol)
            {
                return cpha ? SpiMode.Mode3 : SpiMode.Mode2;
            }

            return cpha ? SpiMode.Mode1 : SpiMode.Mode0;
        }

        // The chip has four select outputs; lines 4-7 of the bus stay inactive.
        private byte SelectLevels() => (byte)(0xF0 | (_select & 0x0F));

        private void UpdateIrq()
        {
            // "CPU interrupt = TC and IER, or IENn and INTn" (datasheet, "Slave Interrupt Handling").
            bool irq = (_tc && (_control & (byte)Spi65StatusBits.Ier) != 0)
                || (((_select >> 4) & _intInputs) != 0);
            if (irq == _irq)
            {
                return;
            }

            _irq = irq;
            OnInterrupt?.Invoke(irq);
        }
    }
}
