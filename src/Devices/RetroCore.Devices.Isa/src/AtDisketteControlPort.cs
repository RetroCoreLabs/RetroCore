//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Nec.Floppy.UPD765;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The register at diskette base + 7 (3F7h or 377h) of the AT Fixed Disk and Diskette Drive
    /// Adapter.
    /// </summary>
    /// <remarks>
    /// IBM PC AT Technical Reference, March 1984, the adapter's chapter, Interfaces: a read is
    /// the digital input register (bit 7 diskette change, p.10-11), a write the diskette control
    /// register (the data rate).
    /// </remarks>
    public enum AtDisketteControlRegister
    {
        /// <summary>
        /// Digital input register (read) / diskette control register (write).
        /// </summary>
        [System.ComponentModel.Description("Digital input register (read) / Diskette control register (write, bits 1-0 the data rate, 0 = 500, 1 = 300, 2 = 250 kbit/s)")]
        [ChipRegisterBits(typeof(AtDisketteInputBits), Access = RegisterAccess.ReadWrite)]
        DigitalInputControl = 0,
    }

    /// <summary>
    /// Diskette base + 7 of an <see cref="AtFixedDiskDisketteCard"/>, handed to the floppy
    /// controller's own register 7.
    /// </summary>
    /// <remarks>
    /// A port of its own because base + 6, between it and the other diskette ports
    /// (<see cref="AtDiskettePorts"/>), is the card's fixed disk register. A peek reads the
    /// controller without side effects (<see cref="UPD765FDC.PeekPort"/>).
    /// </remarks>
    [Chip(0,
        Name = "Diskette control",
        Description = "Diskette function of the AT Fixed Disk and Diskette Drive Adapter: digital input register (read) and diskette control register (write) at base + 7",
        Manufacturer = "NEC (controller); IBM PC AT Fixed Disk and Diskette Drive Adapter",
        PartNumber = "uPD765A",
        Year = 1984)]
    [ChipRegisterMap(typeof(AtDisketteControlRegister))]
    public sealed class AtDisketteControlPort : ChipBase, IIODevice
    {
        // The controller's register number for the digital input / control register.
        private const uint ControllerOffset = 7;

        private readonly UPD765FDC _fdc;
        private readonly uint _port;

        /// <summary>
        /// Builds the port.
        /// </summary>
        /// <param name="fdc">
        /// The card's floppy controller.
        /// </param>
        /// <param name="port">
        /// 3F7h or 377h.
        /// </param>
        /// <param name="name">
        /// The name on the bus, unique among its devices.
        /// </param>
        public AtDisketteControlPort(UPD765FDC fdc, uint port, string name)
        {
            _fdc = fdc;
            _port = port;
            Name = name;
        }

        /// <inheritdoc/>
        public uint StartPort => _port;

        /// <inheritdoc/>
        public uint EndPort => _port;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port == _port;

        /// <summary>
        /// Reads the digital input register.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <returns>
        /// The register's value.
        /// </returns>
        public byte ReadPort(uint port) => _fdc.ReadPort(_fdc.StartPort + ControllerOffset);

        /// <summary>
        /// Reads the digital input register without changing anything.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <returns>
        /// What <see cref="ReadPort"/> would return.
        /// </returns>
        public override byte PeekPort(uint port) => _fdc.PeekPort(_fdc.StartPort + ControllerOffset);

        /// <summary>
        /// Writes the diskette control register.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        public void WritePort(uint port, byte value) => _fdc.WritePort(_fdc.StartPort + ControllerOffset, value);

        /// <summary>
        /// Nothing of its own to reset: the controller is the card's.
        /// </summary>
        public override void Reset()
        {
        }
    }
}
