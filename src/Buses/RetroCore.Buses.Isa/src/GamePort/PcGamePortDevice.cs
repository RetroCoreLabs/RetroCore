//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Buses.Isa.GamePort
{
    /// <summary>
    /// A <see cref="PcGamePort"/> as it sits on the machine's I/O bus: every address of its range
    /// is the game port (an Out fires the one-shots, an In reads the buttons and the one-shots).
    /// </summary>
    /// <remarks>
    /// The IBM Game Control Adapter decodes all of A9-A0, so it answers on 201h only; the Sound
    /// Blaster answers on 200h to 207h ("the standard joystick I/O addresses from 200H to 207H",
    /// Sound Blaster User Reference Manual, appendix B). A read has no side effect, so a peek is
    /// the same as a read.
    /// </remarks>
    [Chip(0,
        Name = "PC game port",
        Description = "PC game port: a write fires the four NE558 one-shots, a read gives the four buttons (bits 7-4) and the four one-shot outputs (bits 3-0)",
        Manufacturer = "IBM (circuit); Signetics (NE558)",
        PartNumber = "Game Control Adapter",
        Year = 1981)]
    [ChipRegisterMap(typeof(PcGamePortRegister))]
    public sealed class PcGamePortDevice : ChipBase, IIODevice
    {
        // ── Fields ──

        private readonly PcGamePort _port;
        private readonly uint _startPort;
        private readonly uint _endPort;

        // ── Constructors ──

        /// <summary>
        /// Puts a game port on a range of I/O addresses.
        /// </summary>
        /// <param name="port">
        /// The game port.
        /// </param>
        /// <param name="startPort">
        /// The first address it answers on.
        /// </param>
        /// <param name="endPort">
        /// The last address it answers on.
        /// </param>
        /// <param name="name">
        /// The name on the bus, unique among its devices.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="port"/> is null.
        /// </exception>
        public PcGamePortDevice(PcGamePort port, uint startPort, uint endPort, string name)
        {
            _port = port ?? throw new ArgumentNullException(nameof(port));
            _startPort = startPort;
            _endPort = endPort;
            Name = name;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        // ── Public methods ──

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <summary>
        /// Reads the game port: the buttons and the one-shot outputs.
        /// </summary>
        /// <param name="port">
        /// An address of the range.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public byte ReadPort(uint port) => _port.Read();

        /// <summary>
        /// Reads the game port without changing anything (a read changes nothing anyway).
        /// </summary>
        /// <param name="port">
        /// An address of the range.
        /// </param>
        /// <returns>
        /// What <see cref="ReadPort"/> would return.
        /// </returns>
        public override byte PeekPort(uint port) => _port.Read();

        /// <summary>
        /// Writes the game port: fires the four one-shots, whatever the byte.
        /// </summary>
        /// <param name="port">
        /// An address of the range.
        /// </param>
        /// <param name="value">
        /// The byte written; the port does not look at it.
        /// </param>
        public void WritePort(uint port, byte value) => _port.Fire();

        /// <summary>
        /// Nothing to clear: the game port is not reset by the bus (RESET DRV is not used and the
        /// timer's RESET pin is tied to +5 V).
        /// </summary>
        public override void Reset()
        {
        }
    }
}
