//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.MMU.MOS6510
{
    /// <summary>
    /// The port inside the 6510, 8500 and 8502 processors: the direction register at $00 and the data
    /// register at $01. On a C64 it switches the ROMs and the I/O area and works the datasette.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// What the bits are for is in the Commodore 64 Programmer's Reference Guide, chapter 5, locations 0
    /// and 1. What a bit reads as an input, and that some bits keep a charge, comes from the programs in the
    /// folder CPU/cpuport of the C64 test collection and their notes, with results of real machines. Bit 6
    /// of the C128 is in "Mapping the Commodore 128", location $01.
    /// <para><b>Reading $01</b></para>
    /// An output reads its latch. An input reads its pin:
    ///  - bits 0, 1 and 2 have a pull-up on the board and read 1;
    ///  - bit 4 reads 1, or 0 while a button of the datasette is down;
    ///  - bit 5 is held low by the motor circuit and reads 0;
    ///  - bits 3, 6 and 7 have nothing that drives them. They keep the level they had as an output, and a 1
    ///    becomes a 0 after a while.
    /// <para><b>Time</b></para>
    /// The port only counts clocks, so in a scheduler it sleeps until it is read or written.
    /// </remarks>
    [Chip(0,
        Name = "MOS 6510 CPU I/O Port",
        Description = "Port inside the 6510/8502 processor - memory switching and datasette",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6510",
        Year = 1982)]
    [ChipRegisterMap(typeof(Mos6510PortRegister))]
    public class Mos6510CpuPort : ChipBase, IMemoryDevice, IWakeableDevice
    {
        /// <summary>
        /// The clocks a bit reads 1 after it became an input, unless a machine sets another time.
        /// </summary>
        /// <remarks>
        /// The program delaytime of the C64 test collection found $30000 clocks on one C64, falling to $24000
        /// as it got warm. This is the middle of the two. It was measured for bit 7; that bits 3 and 6 take
        /// as long is a choice, as nothing is published for them. Other machines differ a lot. The cpuport
        /// program of the collection fails when the time is not above 5984 clocks.
        /// </remarks>
        public const int DefaultChargeClocks = 0x2A000;

        private const int BankBits = (int)(Mos6510PortBits.LORAM | Mos6510PortBits.HIRAM | Mos6510PortBits.CHAREN);
        private const int SenseBit = (int)Mos6510PortBits.CassetteSense;
        private const int WriteLine = 3;
        private const int UnusedLine6 = 6;
        private const int UnusedLine7 = 7;
        private const int Bit6 = 1 << UnusedLine6;

        // By bit number; only 3, 6 and 7 are used.
        private readonly int[] _chargeClocks = new int[8];     // how long a charge lasts
        private readonly long[] _chargeEnds = new long[8];     // the clock at which it is gone

        private DeviceWake? _wake;       // brings _clocks up to now
        private long _clocks;
        private byte _direction;
        private byte _latch;
        private byte _portOutput = 0xFF;
        private bool _buttonPressed;
        private bool _isBit6Wired;
        private bool _bit6Level;

        /// <summary>
        /// Creates the port as it is after a reset, at $0000-$0001.
        /// </summary>
        /// <param name="name">
        /// The name it has in the machine.
        /// </param>
        public Mos6510CpuPort(string name = "MOS6510CpuPort")
        {
            Name = name;
            Array.Fill(_chargeClocks, DefaultChargeClocks);
        }

        /// <summary>
        /// Raised when <see cref="PortOutput"/> has changed.
        /// </summary>
        public event CpuPortOutputChanged? OnPortOutputChanged;

        /// <summary>
        /// Raised at every write to one of the two registers, before the port takes the value. The processor
        /// does not put the value on the bus, and the machine gives the RAM below what is there instead.
        /// </summary>
        public event CpuPortWritten? OnPortWritten;

        /// <inheritdoc/>
        public uint StartAddress { get; private set; }

        /// <inheritdoc/>
        public uint EndAddress { get; private set; } = 1;

        /// <inheritdoc/>
        public uint Size => EndAddress - StartAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// Gets the pins as the board sees them: the latch for outputs, 1 for inputs.
        /// </summary>
        public byte PortOutput => _portOutput;

        /// <summary>
        /// Gets a value indicating whether the LORAM line (bit 0) is high.
        /// </summary>
        public bool Loram => (_portOutput & (int)Mos6510PortBits.LORAM) != 0;

        /// <summary>
        /// Gets a value indicating whether the HIRAM line (bit 1) is high.
        /// </summary>
        public bool Hiram => (_portOutput & (int)Mos6510PortBits.HIRAM) != 0;

        /// <summary>
        /// Gets a value indicating whether the CHAREN line (bit 2) is high.
        /// </summary>
        public bool Charen => (_portOutput & (int)Mos6510PortBits.CHAREN) != 0;

        /// <summary>
        /// Puts the port at an address. Even addresses are the direction register, odd ones the data register.
        /// </summary>
        /// <param name="startAddress">
        /// The first address.
        /// </param>
        /// <param name="endAddress">
        /// The last address.
        /// </param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            StartAddress = startAddress;
            EndAddress = endAddress;
            OnAddressesChanged();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

        /// <summary>
        /// Sets how long one of the bits without a driver keeps a 1 after it became an input.
        /// </summary>
        /// <param name="bit">
        /// The bit: 3, 6 or 7.
        /// </param>
        /// <param name="clocks">
        /// The time in clocks of the port. It counts from the next time the bit becomes an input.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Another bit, or a time below zero.
        /// </exception>
        public void SetChargeClocks(int bit, int clocks)
        {
            if (bit != WriteLine && bit != UnusedLine6 && bit != UnusedLine7)
            {
                throw new ArgumentOutOfRangeException(nameof(bit), bit, "Only bits 3, 6 and 7 keep a charge.");
            }
            ArgumentOutOfRangeException.ThrowIfNegative(clocks);
            _chargeClocks[bit] = clocks;
        }

        /// <summary>
        /// Says whether a button of the datasette is down, which pulls bit 4 low.
        /// </summary>
        /// <param name="pressed">
        /// <see langword="true"/> while one is down.
        /// </param>
        public void SetCassetteButtonPressed(bool pressed) => _buttonPressed = pressed;

        /// <summary>
        /// Drives bit 6 from outside, as the CAPS LOCK key of a C128 does. From the first call on the bit has
        /// a wire: as an input it reads this level and keeps no charge. A reset changes neither.
        /// </summary>
        /// <param name="high">
        /// The level of the wire.
        /// </param>
        public void SetBit6Input(bool high)
        {
            _isBit6Wired = true;
            _bit6Level = high;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => PeekByte(address);

        /// <summary>
        /// Gives what a read would; reading changes nothing in this chip.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            if ((address & 1) == 0)
            {
                return _direction;
            }
            if (_direction == 0xFF)
            {
                return _latch;
            }
            _wake?.Invoke();
            return (byte)((_latch & _direction) | (InputPins() & ~_direction));
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            int register = (int)(address & 1);
            OnPortWritten?.Invoke(register);
            if (register == 0)
            {
                _wake?.Invoke();
                SetDirection(value);
            }
            else
            {
                _latch = value;
            }
            UpdatePortOutput();
        }

        /// <summary>
        /// Counts one clock.
        /// </summary>
        public override void Tick() => _clocks++;

        /// <summary>
        /// Counts the clock of a call from the scheduler, and those skipped before it.
        /// </summary>
        /// <param name="tick">
        /// The call.
        /// </param>
        public override void Clock(in SchedulerTick tick) => _clocks += tick.Clocks;

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// The port does nothing on its own clock but count.
        /// </summary>
        /// <returns>
        /// <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork() => IWakeableDevice.NoWorkUntilWoken;

        /// <summary>
        /// The RESET line: all pins become inputs and the latch 0. What is wired to the pins stays.
        /// </summary>
        /// <remarks>
        /// What a reset does to a charge is in no document. That it is gone at once is a choice.
        /// </remarks>
        public override void Reset()
        {
            _direction = 0;
            _latch = 0;
            Array.Clear(_chargeEnds);
            UpdatePortOutput();
        }

        // A bit that stops being an output keeps the level of the latch from here on.
        private void SetDirection(byte value)
        {
            int released = _direction & ~value;
            _direction = value;
            Release(WriteLine, released);
            Release(UnusedLine6, released);
            Release(UnusedLine7, released);
        }

        private void Release(int bit, int released)
        {
            if (((released >> bit) & 1) != 0)
            {
                bool charged = ((_latch >> bit) & 1) != 0;
                _chargeEnds[bit] = charged ? _clocks + _chargeClocks[bit] : 0;
            }
        }

        // What the eight pins read as inputs.
        private int InputPins()
        {
            int pins = BankBits | Charge(WriteLine) | Charge(UnusedLine7);
            if (!_buttonPressed)
            {
                pins |= SenseBit;
            }
            if (!_isBit6Wired)
            {
                pins |= Charge(UnusedLine6);
            }
            else if (_bit6Level)
            {
                pins |= Bit6;
            }
            return pins;
        }

        private int Charge(int bit) => _clocks < _chargeEnds[bit] ? 1 << bit : 0;

        private void UpdatePortOutput()
        {
            byte output = (byte)(_latch | ~_direction);
            if (output != _portOutput)
            {
                _portOutput = output;
                OnPortOutputChanged?.Invoke(output);
            }
        }
    }
}
