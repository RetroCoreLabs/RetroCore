//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// One serial port of a card, as <see cref="IIsaCard.GetSerialPorts"/> reports it, so the
    /// machine can list every serial port of every fitted card in one place.
    /// </summary>
    /// <remarks>
    /// A port's connection setting belongs to the card and the port's <see cref="Number"/> on it
    /// (decision D5 of the ISA design), not to the name the guest sees: moving or adding cards
    /// never moves a port's connection.
    /// </remarks>
    public sealed class IsaSerialPort
    {
        /// <summary>
        /// Describes a port.
        /// </summary>
        /// <param name="number">
        /// The port's number on its card, from 1.
        /// </param>
        /// <param name="guestName">
        /// The name the guest gives the port for these jumper settings (for example <c>COM1</c>).
        /// </param>
        /// <param name="uart">
        /// The UART chip behind the port.
        /// </param>
        /// <param name="console">
        /// The console the host connects to the port.
        /// </param>
        public IsaSerialPort(int number, string guestName, IChip uart, IMachineConsole console)
        {
            Number = number;
            GuestName = guestName;
            Uart = uart;
            Console = console;
        }

        /// <summary>
        /// Gets the port's number on its card, from 1.
        /// </summary>
        public int Number { get; }

        /// <summary>
        /// Gets the name the guest gives the port (for example <c>COM1</c>).
        /// </summary>
        public string GuestName { get; }

        /// <summary>
        /// Gets the UART chip behind the port.
        /// </summary>
        public IChip Uart { get; }

        /// <summary>
        /// Gets the console the host connects to the port.
        /// </summary>
        public IMachineConsole Console { get; }
    }
}
