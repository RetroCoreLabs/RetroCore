//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Tiny generic adapter for the SLAVIO misc / aux 1-byte register
    /// windows (APC, AUX1, AUX2, CFG, DIAG, MDM). Each window is one byte
    /// wide and acts as a single register. The 4-byte SYSCTRL register
    /// uses <see cref="SlavioMiscSysCtrlBusAdapter"/> instead, because its
    /// clear-on-read semantics require the buffered <see cref="MmioRegisterAdapter"/>
    /// pattern.
    /// </summary>
    /// <remarks>
    /// The adapter holds two delegates supplied by the machine: one read
    /// callback and one write callback. The machine binds them to the
    /// matching <see cref="SlavioMisc"/> accessor (e.g.
    /// <c>SlavioMisc.ReadCfg</c> / <c>SlavioMisc.WriteCfg</c>) at install
    /// time. Lets us cover all eight register windows with a single
    /// adapter class instead of eight near-identical subclasses.
    /// </remarks>
    public sealed class SlavioMiscBusAdapter : ChipBase, IMemoryDevice
    {
        private readonly Func<uint, byte> _readByte;
        private readonly Action<uint, byte> _writeByte;
        private readonly uint _baseAddress;
        private readonly uint _windowSize;

        /// <summary>
        /// Construct an adapter at <paramref name="baseAddress"/> covering
        /// <paramref name="windowSize"/> bytes (typically 1, 2, or 4),
        /// bound to <paramref name="readByte"/> / <paramref name="writeByte"/>
        /// for byte-level traffic. The offset passed to the callbacks is
        /// relative to <paramref name="baseAddress"/>.
        /// </summary>
        public SlavioMiscBusAdapter(string name, uint baseAddress, uint windowSize,
                                    Func<uint, byte> readByte, Action<uint, byte> writeByte)
        {
            Name = name;
            _baseAddress = baseAddress;
            _windowSize = windowSize;
            _readByte = readByte;
            _writeByte = writeByte;
        }

        /// <inheritdoc/>
        public uint StartAddress => _baseAddress;

        /// <inheritdoc/>
        public uint EndAddress => _baseAddress + _windowSize - 1;

        /// <summary>Total number of bytes mapped by this device.</summary>
        public uint Size => _windowSize;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
            => address >= _baseAddress && address < _baseAddress + _windowSize;

        /// <summary>Memory-type tag.</summary>
        public ushort MemoryType { get; set; }

        /// <summary>No internal state — chip owns it.</summary>
        public override void Reset() { }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _readByte(address - _baseAddress);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _writeByte(address - _baseAddress, value);
    }
}
