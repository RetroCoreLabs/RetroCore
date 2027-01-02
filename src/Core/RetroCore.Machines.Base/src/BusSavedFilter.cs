//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


namespace RetroCore.Machines.Base
{
    /// <summary>A bus monitor filter somebody saved under a name, for one kind of bus.</summary>
    public readonly struct BusSavedFilter
    {
        /// <summary>Makes a saved filter.</summary>
        /// <param name="kind">The kind of bus it is for, as <see cref="BusFilterStore.KindName"/> writes it.</param>
        /// <param name="name">Its name.</param>
        /// <param name="text">The filter.</param>
        public BusSavedFilter(string kind, string name, string text)
        {
            Kind = kind;
            Name = name;
            Text = text;
        }

        /// <summary>Gets the kind of bus the filter is for: iec, scsi, ata, isa, econet or memory.</summary>
        public string Kind { get; }

        /// <summary>Gets the name it was saved under.</summary>
        public string Name { get; }

        /// <summary>Gets the filter, in the words the bus hands out.</summary>
        public string Text { get; }
    }
}
