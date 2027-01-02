//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Machines.Tiki100.Video;

namespace RetroCore.Machines.Tiki100.Peripherals
{
    /// <summary>
    /// The system register of the TIKI-100, ports <c>0x1C</c> to <c>0x1F</c>.
    /// </summary>
    public enum TikiSystemPortRegister
    {
        /// <summary>
        /// The one register. It can only be written.
        /// </summary>
        [Description("Floppy drives, memory paging and lamps. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(TikiSystemFields))]
        System = 0x00,
    }

    /// <summary>
    /// Holds the system register of the TIKI-100 and hands each write to the machine.
    /// </summary>
    [Chip(0,
        Name = "TIKI-100 system register",
        Manufacturer = "Tiki Data",
        Description = "Latch for floppy drive select and motor, memory paging and two keyboard lamps",
        PartNumber = "SystemControl")]
    [ChipIndirectRegisterMap(typeof(TikiSystemPortRegister))]
    public sealed class TikiSystemPort : ChipBase, IIODevice, IIndirectRegisterFile
    {
        private readonly PortWritten _onWrite;
        private byte _value;

        /// <summary>
        /// Called when the program has written the register.
        /// </summary>
        /// <param name="port">
        /// The port written, one of the four.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public delegate void PortWritten(uint port, byte value);

        /// <summary>
        /// Creates the register.
        /// </summary>
        /// <param name="onWrite">
        /// What the machine does with a write.
        /// </param>
        public TikiSystemPort(PortWritten onWrite)
        {
            _onWrite = onWrite;
            Name = "SystemControl";
        }

        /// <inheritdoc/>
        public uint StartPort => 0x1C;

        /// <inheritdoc/>
        public uint EndPort => 0x1F;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= StartPort && port <= EndPort;

        /// <summary>
        /// The register can only be written; a read gives an empty bus.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <returns>
        /// Always 0xFF.
        /// </returns>
        public byte ReadPort(uint port) => 0xFF;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekPort(uint port) => ReadPort(port);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            _value = value;
            _onWrite(port, value);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _value = 0;
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            return channel == 0 && registerIndex == (int)TikiSystemPortRegister.System ? _value : (byte)0;
        }
    }
}
