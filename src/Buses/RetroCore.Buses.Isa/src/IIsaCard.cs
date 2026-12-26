//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// A plug-in card for the PC's ISA bus: a board with its own chips, ports, memory windows,
    /// interrupt and DMA lines and jumpers.
    /// </summary>
    /// <remarks>
    /// <para>The class carries <see cref="IsaCardAttribute"/>, one <see cref="IsaJumperAttribute"/>
    /// per jumper and one <see cref="IsaCardRomAttribute"/> per ROM.</para>
    /// <para>Lifetime: <see cref="GetResources"/> may be called any time, before the card is in a
    /// slot, so a configuration window can check two cards against each other. The bus then calls
    /// <see cref="Install"/>, where the card puts its chips on the machine through the slot, and
    /// <see cref="Uninstall"/> when it comes out. <see cref="Reset"/> follows the bus RESET DRV
    /// line while the card is in a slot.</para>
    /// </remarks>
    public interface IIsaCard
    {
        /// <summary>
        /// Gets what the card claims on the bus for a setting of its jumpers. Pure: it changes
        /// nothing and works before <see cref="Install"/>.
        /// </summary>
        /// <param name="settings">
        /// The jumper values.
        /// </param>
        /// <returns>
        /// The ports, memory windows, option ROM, interrupt lines and DMA channels.
        /// </returns>
        IsaResources GetResources(IsaJumperSettings settings);

        /// <summary>
        /// Gets the serial ports the card has for a setting of its jumpers; empty for a card
        /// without serial ports.
        /// </summary>
        /// <param name="settings">
        /// The jumper values.
        /// </param>
        /// <returns>
        /// One entry per port, in the order of their numbers on the card.
        /// </returns>
        IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings);

        /// <summary>
        /// Puts the card's chips on the machine: ports, memory, interrupt and DMA lines, clocks and
        /// sound, all through <paramref name="slot"/>.
        /// </summary>
        /// <param name="slot">
        /// The slot the card is in.
        /// </param>
        /// <param name="settings">
        /// The jumper values; the same ones the bus checked with <see cref="GetResources"/>.
        /// </param>
        /// <param name="roms">
        /// The images found for the card's ROM slots.
        /// </param>
        void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms);

        /// <summary>
        /// The card comes out of its slot. The slot itself takes off everything the card put on
        /// the machine through it, after this returns.
        /// </summary>
        void Uninstall();

        /// <summary>
        /// The bus RESET DRV line: the card's chips go to their power-on state.
        /// </summary>
        void Reset();
    }
}
