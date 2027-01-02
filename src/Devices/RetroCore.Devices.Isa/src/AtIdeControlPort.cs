//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Buses.ATA;
using RetroCore.Chips.Base;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The one control-block register of an AT IDE channel, as an offset from its port
    /// (0x3F6 primary, 0x376 secondary).
    /// </summary>
    /// <remarks>
    /// From ATA/ATAPI-4 (NCITS 317-1998), the control block: a read is Alternate Status (the
    /// Status bits, without acknowledging the interrupt), a write is Device Control (nIEN and
    /// SRST, see <see cref="AtaDeviceControlBits"/>). The bit decode shown is the read side.
    /// </remarks>
    public enum AtIdeControlRegister
    {
        /// <summary>
        /// Alternate Status (read) / Device Control (write).
        /// </summary>
        [System.ComponentModel.Description("Alternate Status (read, does not clear the interrupt) / Device Control (write: bit 1 nIEN, bit 2 SRST)")]
        [ChipRegisterBits(typeof(AtaStatus), Access = RegisterAccess.ReadWrite)]
        AltStatusDeviceControl = 0,
    }

    /// <summary>
    /// The control block of an AT IDE channel: the single port that reads as Alternate Status
    /// and is written as Device Control.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The port sits inside the floppy controller's 0x3F0-0x3F7 window on the primary channel,
    /// so the machine attaches it with precedence over the floppy controller (see
    /// <c>PcAtMachineBase</c> in the PC/AT package). It is a separate object from <see cref="AtIdeAdapter"/>
    /// because the adapter's ports must be one run of eight, and this port is not next to them.
    /// </para>
    /// <para>
    /// Reading Alternate Status changes nothing in the devices (ATA/ATAPI-4), but the channel reports it as a read of the
    /// guest, so <see cref="PeekPort"/> looks at the status past that report.
    /// </para>
    /// </remarks>
    [Chip(0,
        Name = "AT IDE control",
        Description = "AT IDE (ATA) control block — Alternate Status (read) and Device Control (write) of one channel",
        Manufacturer = "Generic (ISA IDE)",
        PartNumber = "ATA/ATAPI-4 control block",
        Year = 1986)]
    [ChipRegisterMap(typeof(AtIdeControlRegister))]
    public sealed class AtIdeControlPort : ChipBase, IIODevice
    {
        private readonly AtaBus _bus;
        private readonly uint _port;

        /// <summary>
        /// Make the control block of the given channel at one port.
        /// </summary>
        /// <param name="bus">
        /// The ATA channel the port belongs to.
        /// </param>
        /// <param name="port">
        /// The port: 0x3F6 for the primary channel, 0x376 for the secondary.
        /// </param>
        /// <param name="name">
        /// Diagnostic name for logging and the user interface.
        /// </param>
        public AtIdeControlPort(AtaBus bus, uint port, string name)
        {
            _bus = bus;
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
        /// Read Alternate Status: the Status bits of the selected device, without acknowledging
        /// the interrupt.
        /// </summary>
        /// <param name="port">
        /// The control-block port.
        /// </param>
        /// <returns>
        /// The Alternate Status byte.
        /// </returns>
        public byte ReadPort(uint port) => _bus.ReadAltStatus();

        /// <summary>
        /// Looks at Alternate Status without the channel reporting a read of the guest.
        /// </summary>
        /// <param name="port">
        /// The control-block port.
        /// </param>
        /// <returns>
        /// What <see cref="ReadPort"/> would return.
        /// </returns>
        public override byte PeekPort(uint port) => _bus.PeekRegister(AtaRegister.Status);

        /// <summary>
        /// Write Device Control: bit 1 (nIEN) masks the interrupt line, bit 2 (SRST) resets the
        /// devices on the channel.
        /// </summary>
        /// <param name="port">
        /// The control-block port.
        /// </param>
        /// <param name="value">
        /// The Device Control byte.
        /// </param>
        public void WritePort(uint port, byte value) => _bus.WriteDeviceControl(value);

        /// <summary>
        /// Nothing of its own to reset; the state is the channel's, which
        /// <see cref="AtIdeAdapter.Reset"/> resets.
        /// </summary>
        public override void Reset()
        {
        }
    }
}
