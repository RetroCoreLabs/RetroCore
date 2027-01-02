//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Sun-3 Architecture Manual, Revision 2.0 Preliminary, May 1985, section 5.14 "Ethernet Interface"
//   Sun-2 Architecture Manual, December 1983, section 6.13 "Ethernet Interface": the same register, with its reset
//   Engineering Manual for the Sun 2/50, October 1984, sections 3.11.7 and 3.13
//   Intel 82586 Reference Manual, 210891-002, section 5.2: the pins CA and RESET
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Intel;

namespace RetroCore.Chips.Sun.Ethernet
{
    /// <summary>
    /// The interrupt line of the Ethernet interface to the processor.
    /// </summary>
    /// <param name="asserted">
    /// True when the interface asks for an interrupt.
    /// </param>
    public delegate void SunOBIEInterruptChanged(bool asserted);

    /// <summary>
    /// The Ethernet interface on the Sun processor board: an Intel 82586 and one register of eight bits for its pins.
    /// </summary>
    /// <remarks>
    /// The 82586 is a bus master with 24 address bits. The board puts them in the top 16 MB of the supervisor data
    /// space and swaps the two bytes of each word, so bytes keep their order in memory. That wiring belongs to the one
    /// who sets <see cref="Intel82586.DmaRead"/> and <see cref="Intel82586.DmaWrite"/> of <see cref="Chip"/>, and who
    /// tells <see cref="SignalBusError"/> when such an access fails.
    /// </remarks>
    [Chip(0, Description = "Sun Onboard Intel Ethernet (OBIE) - single 16-bit CSR wrapping the Intel 82586 with RESET / CA / IE gating",
        Manufacturer = "Sun Microsystems", PartNumber = "OBIE", Name = "Sun OBIE Board", Year = 1985)]
    [ChipRegisterMap(typeof(SunOBIERegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class SunOBIE : ChipBase, IMemoryDevice
    {
        private const int RegisterBytes = 2;

        // INT, ERR and the two unused bits are read only.
        private const SunOBIEControlBits WritableBits = SunOBIEControlBits.NoReset | SunOBIEControlBits.NoLoopback
            | SunOBIEControlBits.ChannelAttention | SunOBIEControlBits.InterruptEnable;

        private uint _startAddress;
        private uint _endAddress;
        private SunOBIEControlBits _control;
        private bool _chipInterrupt;
        private bool _error;
        private bool _interruptLine;

        /// <summary>
        /// Builds the interface as it is after a reset, with the 82586 held in reset.
        /// </summary>
        /// <param name="startAddress">
        /// The address of the register.
        /// </param>
        /// <param name="length">
        /// The number of addresses it answers at.
        /// </param>
        /// <param name="name">
        /// The name of this interface.
        /// </param>
        public SunOBIE(uint startAddress = 0, uint length = RegisterBytes, string name = "Sun OBIE")
        {
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;
            Name = name;
            Chip = new Intel82586(name: name + " 82586");
            Chip.OnInterrupt += OnChipInterrupt;
            Reset();
        }

        /// <summary>
        /// The interrupt line to the processor changes.
        /// </summary>
        public event SunOBIEInterruptChanged? OnInterrupt;

        /// <summary>
        /// The Ethernet chip.
        /// </summary>
        public Intel82586 Chip { get; }

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// Every reset of the board clears the register, and that holds the 82586 in reset.
        /// </summary>
        public override void Reset() => SetControl(0);

        /// <inheritdoc/>
        public override void Tick()
        {
            if (IsEnabled) Chip.Tick();
        }

        /// <summary>
        /// Moves the register to other addresses.
        /// </summary>
        /// <param name="startAddress">
        /// The first address.
        /// </param>
        /// <param name="endAddress">
        /// The last address.
        /// </param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        /// <summary>
        /// A memory access of the 82586 ended in a bus error.
        /// </summary>
        /// <remarks>
        /// The error stays, and the 82586 gets no more bus cycles, until the program resets the 82586.
        /// </remarks>
        public void SignalBusError()
        {
            // The reset holds the error flip-flop cleared (Sun 2/50 manual, 3.13.3).
            if ((_control & SunOBIEControlBits.NoReset) == 0) return;
            SetError(true);
            UpdateInterrupt();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <summary>
        /// Reads the register.
        /// </summary>
        /// <param name="address">
        /// The address. The register is a byte at the first one; the manual has nothing at the second, which reads 0.
        /// </param>
        /// <returns>
        /// The byte, or FFH away from the register.
        /// </returns>
        public byte Read(uint address)
        {
            uint offset = address - _startAddress;
            if (offset >= RegisterBytes) return 0xFF;
            return offset == 0 ? (byte)((int)Status >> 8) : (byte)0;
        }

        /// <summary>
        /// Writes the register.
        /// </summary>
        /// <param name="address">
        /// The address. Only the first one has something to write.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Write(uint address, byte value)
        {
            if (address == _startAddress) SetControl((SunOBIEControlBits)(value << 8) & WritableBits);
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address);

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => Write(address, value);

        // INT is the interrupt of the 82586 or ERR, and does not look at INTEN.
        private SunOBIEControlBits Status => _control
            | (_chipInterrupt || _error ? SunOBIEControlBits.Interrupt : 0)
            | (_error ? SunOBIEControlBits.Error : 0);

        private void SetControl(SunOBIEControlBits control)
        {
            SunOBIEControlBits fallen = _control & ~control;
            _control = control;
            bool reset = (control & SunOBIEControlBits.NoReset) == 0;
            if (reset) SetError(false);
            Chip.SignalReset(reset);
            Chip.FrontEndLoopback = (control & SunOBIEControlBits.NoLoopback) == 0;
            // The bit is the CA pin, and the 82586 takes the edge from high to low.
            if ((fallen & SunOBIEControlBits.ChannelAttention) != 0) Chip.SignalCA();
            UpdateInterrupt();
        }

        private void SetError(bool error)
        {
            _error = error;
            Chip.BusInhibited = error;
        }

        private void OnChipInterrupt(bool asserted)
        {
            _chipInterrupt = asserted;
            UpdateInterrupt();
        }

        private void UpdateInterrupt()
        {
            bool line = (_control & SunOBIEControlBits.InterruptEnable) != 0
                && (Status & SunOBIEControlBits.Interrupt) != 0;
            if (line == _interruptLine) return;
            _interruptLine = line;
            OnInterrupt?.Invoke(line);
        }
    }
}
