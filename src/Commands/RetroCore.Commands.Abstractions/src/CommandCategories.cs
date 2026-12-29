//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// The groups the help shows the commands in, and their order.
    /// </summary>
    /// <remarks>
    /// A command module names its group in <see cref="CommandModuleAttribute.Category"/>; one command of it
    /// may name another in <see cref="CommandAttribute.Category"/>. A module with a group of its own (a
    /// plug-in) is shown after these, and one with no group under <see cref="Other"/>.
    /// </remarks>
    public static class CommandCategories
    {
        /// <summary>Choosing, starting and stopping a machine, and its saved setups.</summary>
        public const string Machine = "Start, stop and set up a machine";

        /// <summary>What is put in a machine: disks, tapes, cartridges, ROMs and cards.</summary>
        public const string Media = "Disks, tapes, ROMs and cards";

        /// <summary>The machine's consoles, terminals and the lines to them.</summary>
        public const string Console = "Consoles and terminals";

        /// <summary>Typing, mouse and game pads.</summary>
        public const string Input = "Keyboard, mouse and game pads";

        /// <summary>The picture, the sound and the operator panel.</summary>
        public const string ScreenAndSound = "Screen, sound and operator panel";

        /// <summary>Network connections.</summary>
        public const string Network = "Network";

        /// <summary>Break points, stepping, memory, registers, symbols.</summary>
        public const string Debugger = "Debugger";

        /// <summary>The chips, the buses and the address translation of the machine.</summary>
        public const string Hardware = "Chips and buses";

        /// <summary>Commands made for one kind of machine.</summary>
        public const string ThisMachine = "Only for one kind of machine";

        /// <summary>The program itself: help, window, settings, files, scripts, log.</summary>
        public const string Program = "RetroCore itself: window, settings, scripts, log";

        /// <summary>Commands that name no group.</summary>
        public const string Other = "Other";

        private static readonly string[] Order =
        {
            Machine, Media, Console, Input, ScreenAndSound, Network, Debugger, Hardware, ThisMachine, Program,
        };

        /// <summary>
        /// Tells whether a group is one of those named here.
        /// </summary>
        /// <param name="category">The group.</param>
        /// <returns><see langword="true"/> when it is; <see langword="false"/> for <see cref="Other"/> too.</returns>
        public static bool IsKnown(string? category)
        {
            return Array.IndexOf(Order, category) >= 0;
        }

        /// <summary>
        /// Compares two groups by the place the help shows them in.
        /// </summary>
        /// <param name="a">One group.</param>
        /// <param name="b">The other group.</param>
        /// <returns>Less than zero when <paramref name="a"/> comes first.</returns>
        public static int Compare(string a, string b)
        {
            int byPlace = Place(a).CompareTo(Place(b));
            return byPlace != 0 ? byPlace : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // The named groups in their order, then the groups of plug-ins, then the commands with no group.
        private static int Place(string category)
        {
            int at = Array.IndexOf(Order, category);
            if (at >= 0) return at;
            return category == Other ? Order.Length + 1 : Order.Length;
        }
    }
}
