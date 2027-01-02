//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Atari.Cartridge
{
    /// <summary>
    /// Atari ST cartridge port — the 128 KB ROM window at <c>$FA0000-$FBFFFF</c>.
    /// </summary>
    /// <remarks>
    /// The ST exposes a 128 KB cartridge window. When no cartridge is inserted
    /// every byte reads back <c>0xFF</c> (open bus / floating ROM data lines) and
    /// writes are ignored — TOS reads the first words of the window during boot
    /// to detect a diagnostic / application cartridge and, seeing <c>0xFF</c>,
    /// continues the normal startup. When a cartridge image is installed via
    /// <see cref="InsertCartridge"/> the window serves the image bytes (the image
    /// is length-clipped to the 128 KB window; any tail beyond the image still
    /// reads <c>0xFF</c>).
    ///
    /// This is a pure ROM window — writes never take effect (the cartridge is
    /// read-only silicon).
    /// </remarks>
    [Chip(0,
        Name = "Atari ST Cartridge",
        Description = "128 KB cartridge ROM window ($FA0000-$FBFFFF) — reads 0xFF when empty",
        Manufacturer = "Atari",
        PartNumber = "ST-CART",
        Year = 1985)]
    public sealed class AtariSTCartridge : ChipBase, IMemoryDevice
    {
        /// <summary>Empty / open-bus byte returned when no cartridge is present (or past the image tail).</summary>
        private const byte OpenBus = 0xFF;

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        // Inserted cartridge image, or null when the slot is empty.
        private byte[]? _image;

        /// <summary>
        /// Construct the cartridge window at its standard Atari ST address.
        /// </summary>
        /// <param name="startAddress">First byte of the window (default <c>0xFA0000</c>).</param>
        /// <param name="length">Window length in bytes (default <c>0x20000</c> = 128 KB, $FA0000-$FBFFFF).</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public AtariSTCartridge(uint startAddress = 0xFA0000, uint length = 0x20000, string name = "AtariST-Cartridge")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;
        }

        /// <summary>True when a cartridge image is currently inserted.</summary>
        public bool IsInserted => _image != null;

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

        /// <summary>
        /// Insert a cartridge image. The image is served from the window base;
        /// bytes beyond the image length (up to the 128 KB window) read <c>0xFF</c>.
        /// </summary>
        /// <param name="image">Cartridge ROM bytes. Must not be null.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="image"/> is null.</exception>
        public void InsertCartridge(byte[] image)
        {
            _image = image ?? throw new ArgumentNullException(nameof(image));
        }

        /// <summary>Remove any inserted cartridge — the window reverts to all-<c>0xFF</c>.</summary>
        public void RemoveCartridge() => _image = null;

        /// <inheritdoc/>
        public override void Reset()
        {
            // Reset does NOT eject the cartridge — physical media survives a warm
            // reset on real hardware.
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            if (_image == null) return OpenBus;
            uint offset = address - _startAddress;
            return offset < (uint)_image.Length ? _image[offset] : OpenBus;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // Cartridge ROM is read-only — writes are silently ignored.
        }
    }
}
