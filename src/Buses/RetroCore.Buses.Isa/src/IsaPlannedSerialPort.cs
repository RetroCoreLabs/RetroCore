//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// One row of the "Serial ports" list of a card list (decision D6 of the ISA design): a
    /// serial port of a card in the list, which slot that card is in, the name the guest gives
    /// the port, and what it is set to be connected to.
    /// </summary>
    /// <remarks>
    /// Built by <see cref="IsaCardSetup.SerialPorts"/> before anything is fitted, so a window
    /// shows the ports of the cards as the user sets them up.
    /// </remarks>
    public sealed class IsaPlannedSerialPort
    {
        /// <summary>
        /// Describes a row.
        /// </summary>
        /// <param name="slot">
        /// The slot the card is in, from 1.
        /// </param>
        /// <param name="cardName">
        /// The card's name.
        /// </param>
        /// <param name="number">
        /// The port's number on its card, from 1.
        /// </param>
        /// <param name="guestName">
        /// The name the guest gives the port (for example <c>COM3</c>).
        /// </param>
        /// <param name="connection">
        /// What the port is set to be connected to, or null for the machine's default.
        /// </param>
        public IsaPlannedSerialPort(int slot, string cardName, int number, string guestName, string? connection)
        {
            Slot = slot;
            CardName = cardName ?? string.Empty;
            Number = number;
            GuestName = guestName ?? string.Empty;
            Connection = connection;
        }

        /// <summary>
        /// Gets the slot the card is in, from 1.
        /// </summary>
        public int Slot { get; }

        /// <summary>
        /// Gets the card's name.
        /// </summary>
        public string CardName { get; }

        /// <summary>
        /// Gets the port's number on its card, from 1.
        /// </summary>
        public int Number { get; }

        /// <summary>
        /// Gets the name the guest gives the port.
        /// </summary>
        public string GuestName { get; }

        /// <summary>
        /// Gets what the port is set to be connected to, or null for the machine's default.
        /// </summary>
        public string? Connection { get; }
    }
}
