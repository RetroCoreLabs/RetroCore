//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.Shell
{
    /// <summary>
    /// One row of the machine list: a heading or a machine.
    /// </summary>
    public sealed class MachineListRow
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="MachineListRow"/> class.
        /// </summary>
        /// <param name="kind">What the row is.</param>
        /// <param name="text">The heading, or the machine's name.</param>
        /// <param name="entry">The machine, or null for a heading.</param>
        public MachineListRow(MachineListRowKind kind, string text, MachineCatalogueEntry? entry)
        {
            Kind = kind;
            Text = text;
            Entry = entry;
        }

        /// <summary>Gets what the row is.</summary>
        public MachineListRowKind Kind { get; }

        /// <summary>Gets the heading, or the machine's name.</summary>
        public string Text { get; }

        /// <summary>Gets the machine, or null for a heading.</summary>
        public MachineCatalogueEntry? Entry { get; }
    }
}
