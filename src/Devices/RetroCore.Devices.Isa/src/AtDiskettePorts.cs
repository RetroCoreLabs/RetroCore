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
    /// The diskette ports base + 0 to 5 of an <see cref="AtFixedDiskDisketteCard"/>: the card's
    /// address decoder in front of its uPD765 floppy controller.
    /// </summary>
    /// <remarks>
    /// <para>The decoder answers the six ports from the base the diskette jumper selects (3F0h or
    /// 370h) and hands the controller the same register in its own window, so the controller is
    /// the same whatever the jumper says. Base + 6 is the fixed disk register of the same card
    /// (<see cref="AtIdeControlPort"/>), base + 7 is <see cref="AtDisketteControlPort"/>.</para>
    /// <para>The register map is the controller's (<see cref="Upd765Register"/>, offsets 0 to 5),
    /// and a peek reads the controller without its side effects (<see cref="UPD765FDC.PeekPort"/>),
    /// so the chip browser can show the ports without taking a result byte.</para>
    /// </remarks>
    [Chip(0,
        Name = "Diskette ports",
        Description = "Diskette function of the AT Fixed Disk and Diskette Drive Adapter: the uPD765 floppy controller at base + 0 to 5 (DOR, main status, data)",
        Manufacturer = "NEC (controller); IBM PC AT Fixed Disk and Diskette Drive Adapter",
        PartNumber = "uPD765A",
        Year = 1984)]
    [ChipRegisterMap(typeof(AtDisketteRegister))]
    public sealed class AtDiskettePorts : ChipBase, IIODevice
    {
        private readonly UPD765FDC _fdc;
        private readonly uint _base;

        /// <summary>
        /// Builds the decoder at one base port.
        /// </summary>
        /// <param name="fdc">
        /// The card's floppy controller.
        /// </param>
        /// <param name="basePort">
        /// The diskette base, 3F0h or 370h.
        /// </param>
        /// <param name="name">
        /// The name on the bus, unique among its devices.
        /// </param>
        public AtDiskettePorts(UPD765FDC fdc, uint basePort, string name)
        {
            _fdc = fdc;
            _base = basePort;
            Name = name;
        }

        /// <inheritdoc/>
        public uint StartPort => _base;

        /// <inheritdoc/>
        public uint EndPort => _base + 5;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port - _base < 6;

        /// <summary>
        /// Reads a controller register. A read of the data register takes a result byte; the
        /// controller does that itself.
        /// </summary>
        /// <param name="port">
        /// One of the six ports.
        /// </param>
        /// <returns>
        /// The register's value.
        /// </returns>
        public byte ReadPort(uint port) => _fdc.ReadPort(ControllerPort(port));

        /// <summary>
        /// Reads a controller register without changing anything.
        /// </summary>
        /// <param name="port">
        /// One of the six ports.
        /// </param>
        /// <returns>
        /// What <see cref="ReadPort"/> would return.
        /// </returns>
        public override byte PeekPort(uint port) => _fdc.PeekPort(ControllerPort(port));

        /// <summary>
        /// Writes a controller register.
        /// </summary>
        /// <param name="port">
        /// One of the six ports.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        public void WritePort(uint port, byte value) => _fdc.WritePort(ControllerPort(port), value);

        /// <summary>
        /// Nothing of its own to reset: the controller is the card's.
        /// </summary>
        public override void Reset()
        {
        }

        // The controller's port for a card port: the same register in the controller's window.
        private uint ControllerPort(uint port) => _fdc.StartPort + (port - _base);
    }
}
