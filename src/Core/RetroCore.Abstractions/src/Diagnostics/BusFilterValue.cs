//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// One name a filter field of the form <see cref="BusFilterFieldForm.Names"/> takes.
    /// </summary>
    public readonly struct BusFilterValue
    {
        /// <summary>
        /// Builds a name.
        /// </summary>
        /// <param name="name">
        /// The name, in lower case, as it is shown and written.
        /// </param>
        /// <param name="mask">
        /// Which numbers of the field the name stands for: bit n is set when it covers the number n. A name for
        /// several, as <c>io</c> for in and out, has several bits set.
        /// </param>
        /// <param name="description">
        /// What it is, in plain words; may be empty.
        /// </param>
        /// <param name="otherNames">
        /// Other spellings that are taken too.
        /// </param>
        public BusFilterValue(string name, long mask, string description, params string[] otherNames)
        {
            Name = name;
            Mask = mask;
            Description = description;
            OtherNames = otherNames ?? Array.Empty<string>();
        }

        /// <summary>Gets the name, in lower case.</summary>
        public string Name { get; }

        /// <summary>Gets the numbers of the field the name stands for, one bit each.</summary>
        public long Mask { get; }

        /// <summary>Gets what it is, in plain words; may be empty.</summary>
        public string Description { get; }

        /// <summary>Gets the other spellings that are taken too.</summary>
        public string[] OtherNames { get; }
    }
}
