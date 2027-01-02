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
    [Chip(0,
        Name = "SLAVIO control register",
        Description = "One of the small control registers of the SLAVIO, each in a window of its own",
        Manufacturer = "Sun Microsystems",
        PartNumber = "SLAVIO",
        Year = 1992)]
    [ChipRegisterMap(typeof(SlavioAuxiliary1Register), RegionName = Auxiliary1Region)]
    [ChipRegisterMap(typeof(SlavioAuxiliary2Register), RegionName = Auxiliary2Region)]
    [ChipRegisterMap(typeof(SlavioConfigurationRegister), RegionName = ConfigurationRegion)]
    [ChipRegisterMap(typeof(SlavioDiagnosticRegister), RegionName = DiagnosticMessageRegion)]
    [ChipRegisterMap(typeof(SlavioModemRegister), RegionName = ModemRegion)]
    [ChipRegisterMap(typeof(SlavioPowerDownRegister), RegionName = PowerDownRegion)]
    [ChipRegisterMap(typeof(SlavioLedRegister), RegionName = DiagnosticLedsRegion, RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class SlavioMiscBusAdapter : ChipBase, IMemoryDevice, IRegisterRegionFilter
    {
        /// <summary>
        /// Register map of the window: auxiliary register 1.
        /// </summary>
        public const string Auxiliary1Region = "Auxiliary 1";

        /// <summary>
        /// Register map of the window: auxiliary register 2.
        /// </summary>
        public const string Auxiliary2Region = "Auxiliary 2";

        /// <summary>
        /// Register map of the window: the configuration register of the chip.
        /// </summary>
        public const string ConfigurationRegion = "Configuration";

        /// <summary>
        /// Register map of the window: the diagnostic message register.
        /// </summary>
        public const string DiagnosticMessageRegion = "Diagnostic message";

        /// <summary>
        /// Register map of the window: the modem register.
        /// </summary>
        public const string ModemRegion = "Modem";

        /// <summary>
        /// Register map of the window: the power-down register.
        /// </summary>
        public const string PowerDownRegion = "Power down (APC)";

        /// <summary>
        /// Register map of the window: the diagnostic LED register, two bytes wide.
        /// </summary>
        public const string DiagnosticLedsRegion = "Diagnostic LEDs";

        private readonly Func<uint, byte> _readByte;
        private readonly Action<uint, byte> _writeByte;
        private readonly uint _baseAddress;
        private readonly uint _windowSize;
        private readonly string? _registerRegion;

        /// <summary>
        /// Construct an adapter at <paramref name="baseAddress"/> covering
        /// <paramref name="windowSize"/> bytes (typically 1, 2, or 4),
        /// bound to <paramref name="readByte"/> / <paramref name="writeByte"/>
        /// for byte-level traffic. The offset passed to the callbacks is
        /// relative to <paramref name="baseAddress"/>.
        /// </summary>
        /// <param name="name">
        /// The name of the window.
        /// </param>
        /// <param name="baseAddress">
        /// The first address of the window.
        /// </param>
        /// <param name="windowSize">
        /// The size of the window in bytes.
        /// </param>
        /// <param name="readByte">
        /// Reads one byte of the register. It changes nothing: a peek uses it too.
        /// </param>
        /// <param name="writeByte">
        /// Writes one byte of the register.
        /// </param>
        /// <param name="registerRegion">
        /// Which register the window holds, one of the region names of this class, or null for a window that stands for
        /// no register of the SLAVIO. Tools show the registers of that map.
        /// </param>
        public SlavioMiscBusAdapter(string name, uint baseAddress, uint windowSize,
                                    Func<uint, byte> readByte, Action<uint, byte> writeByte,
                                    string? registerRegion = null)
        {
            Name = name;
            _baseAddress = baseAddress;
            _windowSize = windowSize;
            _readByte = readByte;
            _writeByte = writeByte;
            _registerRegion = registerRegion;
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

        /// <inheritdoc/>
        public bool HasRegisterRegion(string? regionName) => _registerRegion != null && regionName == _registerRegion;

        /// <summary>No internal state — chip owns it.</summary>
        public override void Reset() { }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _readByte(address - _baseAddress);

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _writeByte(address - _baseAddress, value);
    }
}
