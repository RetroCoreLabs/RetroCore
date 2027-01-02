//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// The main board's end of the link to the TD720 graphics board: data port 80, status port 90.
    /// </summary>
    /// <remarks>
    /// Read in U32: 96D6 tests port 90 bit 0 (a byte from the board waits) and 96DF reads it from
    /// port 80; 96E9 tests port 90 bit 1 (the board can take a byte) and 96F1 writes port 80. Every
    /// one of those routines first checks that set-up byte 0Bh (RAM 5953) is <c>G</c>, so with the
    /// byte anything else the firmware never touches these ports. Only 80 and 90 are decoded; the
    /// main board's own decoding of 80-9F is not known.
    /// </remarks>
    [Chip(0,
        Name = "TD720 link, main board side",
        Description = "Data and status port of the link to the graphics board",
        Manufacturer = "Tandberg",
        PartNumber = "TD720")]
    [ChipRegisterMap(typeof(Td720MainRegister))]
    public sealed class Td720MainPorts : ChipBase, IIODevice, IChipHost
    {
        private readonly Td720Link _link;

        /// <summary>
        /// Creates the two ports on a link.
        /// </summary>
        /// <param name="link">
        /// The link shared with the graphics board.
        /// </param>
        public Td720MainPorts(Td720Link link)
        {
            _link = link ?? throw new ArgumentNullException(nameof(link));
            Name = "TD720 link (main board)";
        }

        /// <summary>
        /// The chips of the graphics board, when it is fitted. The board has a bus of its own.
        /// </summary>
        public IReadOnlyList<object> ChipsOnBoard => _link.Board != null ? _link.Board.ChipsOnBoard : Array.Empty<object>();

        /// <summary>
        /// First port.
        /// </summary>
        public uint StartPort => 0x80;

        /// <summary>
        /// Last port.
        /// </summary>
        public uint EndPort => 0x90;

        /// <summary>
        /// True for 80 and 90.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <returns>
        /// True when decoded here.
        /// </returns>
        public bool IsMappedPort(uint port)
        {
            port &= 0xFF;
            return port == 0x80 || port == 0x90;
        }

        /// <summary>
        /// A processor read: port 80 takes the board's byte, port 90 is the status.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte ReadPort(uint port) => (port & 0xFF) == 0x80 ? _link.MainRead() : _link.MainStatus;

        /// <summary>
        /// A debugger read: the latch is left full.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public override byte PeekPort(uint port) => (port & 0xFF) == 0x80 ? _link.MainPeek() : _link.MainStatus;

        /// <summary>
        /// A processor write to port 80 goes to the board; port 90 takes no writes.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WritePort(uint port, byte value)
        {
            if ((port & 0xFF) == 0x80)
            {
                _link.MainWrite(value);
            }
        }

        /// <summary>
        /// Nothing of its own to reset; the owner resets the link.
        /// </summary>
        public override void Reset()
        {
        }
    }
}
