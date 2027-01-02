//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// One plane of a P4 screen card, as memory of its own: a machine puts it at the plane's address.
    /// </summary>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // The SunOS header sundev/p4reg.h that this package names was not found to read: the text rests on the code.
    [Chip(0,
        Name = "P4 screen card plane",
        Description = "One plane of the memory of a P4 colour screen card: the overlay, the enable or the colour plane.")]
    internal sealed class SunP4Plane : IMemoryDevice, IMovableDevice
    {
        public event AddressesChangedHandler? AddressesChanged;

        private readonly byte[] _bytes;
        private readonly string _name;
        private readonly string _chipType;
        private uint _startAddress;

        internal SunP4Plane(int size, string name, string chipType)
        {
            _bytes = new byte[size];
            _name = name;
            _chipType = chipType;
        }

        public string Name { get => _name; set { /* read-only */ } }

        public string ChipType => _chipType;

        public bool IsEnabled { get; set; } = true;

        public uint StartAddress => _startAddress;

        public uint EndAddress => _startAddress + (uint)_bytes.Length - 1;

        public uint Size => (uint)_bytes.Length;

        public ushort MemoryType { get; set; }

        public void SetBaseAddress(uint baseAddress)
        {
            _startAddress = baseAddress;
            AddressesChanged?.Invoke();
        }

        public bool IsMappedAddress(uint address) => address - _startAddress < (uint)_bytes.Length;

        public byte ReadByte(uint address) => ReadDirect(address - _startAddress);

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public byte PeekByte(uint address) => ReadByte(address);

        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _startAddress;
            if (offset < (uint)_bytes.Length)
            {
                _bytes[offset] = value;
            }
        }

        public void Reset() => Array.Clear(_bytes);

        internal byte ReadDirect(uint offset) => offset < (uint)_bytes.Length ? _bytes[offset] : (byte)0;
    }
}
