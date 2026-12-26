//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// One row of a machine's serial-port list: a port, the card it is on and that card's slot.
    /// </summary>
    public sealed class IsaSlotSerialPort
    {
        /// <summary>
        /// Describes a row.
        /// </summary>
        /// <param name="slotNumber">
        /// The slot the card is in, from 1.
        /// </param>
        /// <param name="cardName">
        /// The card's name.
        /// </param>
        /// <param name="port">
        /// The port.
        /// </param>
        public IsaSlotSerialPort(int slotNumber, string cardName, IsaSerialPort port)
        {
            SlotNumber = slotNumber;
            CardName = cardName;
            Port = port;
        }

        /// <summary>
        /// Gets the slot the card is in, from 1.
        /// </summary>
        public int SlotNumber { get; }

        /// <summary>
        /// Gets the card's name.
        /// </summary>
        public string CardName { get; }

        /// <summary>
        /// Gets the port.
        /// </summary>
        public IsaSerialPort Port { get; }
    }
}
