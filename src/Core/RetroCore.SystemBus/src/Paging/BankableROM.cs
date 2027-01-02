//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus.Paging
{
    /// <summary>
    /// ROM device that appears at different CPU addresses depending on bank
    /// selection. Designed to be plugged into a <see cref="PageRegion"/> so
    /// the region's banks can point into a single ROM image with different
    /// offsets (Dragon64-style 32K/64K mode switching).
    /// </summary>
    public class BankableROM : IMemoryDevice, IMovableDevice
    {
        private readonly byte[] _data;
        private readonly uint _baseAddress;
        private readonly uint _size;
        private readonly string _name;
        private bool _isEnabled = true;

        /// <inheritdoc/>
        public event AddressesChangedHandler? AddressesChanged;

        /// <inheritdoc/>
        public string Name => _name;

        /// <inheritdoc/>
        public string ChipType => "BankableROM";

        /// <inheritdoc/>
        /// <remarks>
        /// A switched off ROM claims no address, so this moves it as far as the bus is concerned.
        /// </remarks>
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (value == _isEnabled) return;
                _isEnabled = value;
                AddressesChanged?.Invoke();
            }
        }

        /// <inheritdoc/>
        public uint StartAddress => _baseAddress;

        /// <inheritdoc/>
        public uint EndAddress => _baseAddress + _size - 1;

        /// <inheritdoc/>
        public uint Size => _size;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; } = 0;

        /// <summary>Construct a bankable ROM. If <paramref name="data"/> is shorter than <paramref name="size"/>, the remainder is filled with 0xFF.</summary>
        public BankableROM(uint baseAddress, uint size, byte[] data, string name)
        {
            _baseAddress = baseAddress;
            _size = size;
            _name = name;
            _data = new byte[size];

            uint copySize = (uint)System.Math.Min(data.Length, size);
            System.Array.Copy(data, 0, _data, 0, (int)copySize);

            for (uint i = copySize; i < size; i++) _data[i] = 0xFF;
        }

        /// <summary>
        /// Direct access to the backing ROM byte array — used by
        /// <see cref="PagedMemoryMapper"/>'s page-dispatch table to snapshot a ROM
        /// page as a (byte[], offset) pair at (re)build time, so the per-access read
        /// is a plain array index with no virtual call.
        /// </summary>
        internal byte[] RawData => _data;

        /// <summary>The CPU base address the ROM data offset 0 maps to (always 0 here, but kept explicit for the dispatch-table offset maths).</summary>
        internal uint BaseAddress => _baseAddress;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            if (!IsEnabled) return 0xFF;
            uint offset = address - _baseAddress;
            if (offset < _size) return _data[offset];
            return 0xFF;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // ROM is read-only.
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => IsEnabled && address >= _baseAddress && address < _baseAddress + _size;

        /// <inheritdoc/>
        public void Reset()
        {
            // Nothing to reset.
        }
    }
}
