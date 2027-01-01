//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Network;
using RetroIO.Network.Ethernet;

namespace RetroCore.Chips.ThreeCom
{
    /// <summary>
    /// Gives a 3Com 3C400 board the shape every Ethernet controller has in a machine, so that one
    /// <c>Register</c> call joins it to the machine's network.
    /// </summary>
    public sealed class E3C400EthernetController : IEthernetController, IEthernetStationAddress
    {
        private readonly E3C400 _board;

        /// <inheritdoc/>
        public event EthernetFrameHandler? FrameTransmitted;

        /// <summary>
        /// Joins a board to the machine's network.
        /// </summary>
        /// <param name="name">
        /// The name of the interface, for example <c>ec</c>.
        /// </param>
        /// <param name="board">
        /// The board.
        /// </param>
        public E3C400EthernetController(string name, E3C400 board)
        {
            Name = name;
            _board = board;
            // The transmit buffer holds the packet without check bytes (manual p. 4-9), as a host network wants it.
            _board.OnPacketTransmit += (packet, offset, length) => FrameTransmitted?.Invoke(packet, offset, length);
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        /// <remarks>
        /// The board compares with its address RAM once the software has given it the address (AMSW).
        /// </remarks>
        public bool TryGetStationAddress(Span<byte> address)
        {
            if ((_board.CSR & (ushort)E3C400CsrBits.AddressRamInUse) == 0) return false;
            _board.MacAddressRAM.CopyTo(address);
            return true;
        }

        /// <inheritdoc/>
        public void DeliverFrame(byte[] frame, int offset, int length)
        {
            _board.ReceivePacket(frame, offset, length);
        }
    }
}
