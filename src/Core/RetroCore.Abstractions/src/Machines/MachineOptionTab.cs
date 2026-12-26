//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// The page of a machine settings window an option is shown on
    /// (<see cref="MachineOptionAttribute.Tab"/>).
    /// </summary>
    /// <remarks>
    /// <para>Decided by Ronny 2026-11-18: the settings window has fixed pages in this order:
    /// General, Cards, Ports, Printers, Controllers, Media, and a page with the whole <c>.ini</c>
    /// text. An option names the page it belongs on; one that names none is on General, so an
    /// option written before the pages existed still shows.</para>
    /// <para>Only where the option is shown changes; its name, its value and how the machine reads
    /// it stay the same, and the command line, the <c>.ini</c> file and <c>machine.info</c> do not
    /// care which page it is on.</para>
    /// </remarks>
    public enum MachineOptionTab
    {
        /// <summary>
        /// The machine itself: model, memory, speed, screen, ROMs. The page an option is on when it
        /// names none.
        /// </summary>
        General = 0,

        /// <summary>
        /// The expansion cards and their settings (for example a network card's station address).
        /// </summary>
        Cards = 1,

        /// <summary>
        /// What the machine's connections lead to: serial and parallel ports, a network, a link to
        /// another computer over TCP.
        /// </summary>
        Ports = 2,

        /// <summary>
        /// The printers.
        /// </summary>
        Printers = 3,

        /// <summary>
        /// Joysticks, paddles, the mouse, and how the host's pointer drives them.
        /// </summary>
        Controllers = 4,

        /// <summary>
        /// Disks, cartridges, tapes, SD cards and how the machine starts from them.
        /// </summary>
        Media = 5,
    }
}
