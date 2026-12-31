//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus;

namespace RetroCore.Machines.CpmZ80
{
    /// <summary>
    /// The disk controller of the board as the processor sees it, at ports 0x08 to 0x0F.
    /// </summary>
    /// <remarks>
    /// It keeps nothing itself: the machine carries out every access. The class is there so that tools can show the
    /// ports by name.
    /// </remarks>
    [Chip(0,
        Name = "Disk controller",
        Description = "Disk controller of the board")]
    [ChipRegisterMap(typeof(CpmDiskRegister))]
    internal sealed class CpmDiskPorts : IIODevice
    {
        private readonly LambdaIOReadHandler _read;
        private readonly LambdaIOWriteHandler _write;
        private readonly LambdaIOReadHandler _peek;

        /// <summary>
        /// Builds the ports.
        /// </summary>
        /// <param name="read">
        /// Carries out a read by the processor.
        /// </param>
        /// <param name="write">
        /// Carries out a write by the processor.
        /// </param>
        /// <param name="peek">
        /// Looks at a port without changing anything.
        /// </param>
        /// <param name="name">
        /// The name of the device.
        /// </param>
        internal CpmDiskPorts(LambdaIOReadHandler read, LambdaIOWriteHandler write, LambdaIOReadHandler peek, string name)
        {
            _read = read;
            _write = write;
            _peek = peek;
            Name = name;
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public string ChipType => nameof(CpmDiskPorts);

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public uint StartPort => 0x08;

        /// <inheritdoc/>
        public uint EndPort => 0x0F;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= StartPort && port <= EndPort;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => _read(port);

        /// <inheritdoc/>
        public byte PeekPort(uint port) => _peek(port);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => _write(port, value);

        /// <inheritdoc/>
        public void Reset()
        {
            // Nothing is kept here. The machine resets what stands behind the ports.
        }
    }
}
