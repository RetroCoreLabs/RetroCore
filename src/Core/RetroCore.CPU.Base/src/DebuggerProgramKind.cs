//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// One way a processor tells the programs it runs apart: the value that says whose addresses are in use.
    /// </summary>
    public readonly struct DebuggerProgramKind
    {
        /// <summary>
        /// Creates a kind.
        /// </summary>
        /// <param name="name">
        /// The short name a user writes in front of the value: <c>context</c>, <c>root</c>.
        /// </param>
        /// <param name="description">
        /// What the value is, in plain words.
        /// </param>
        /// <param name="mask">
        /// The bits that tell programs apart. The other bits of a value that is given do not count.
        /// </param>
        /// <param name="highest">
        /// The highest value there can be.
        /// </param>
        public DebuggerProgramKind(string name, string description, ulong mask, ulong highest)
        {
            Name = name;
            Description = description;
            Mask = mask;
            Highest = highest;
        }

        /// <summary>
        /// Gets the short name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets what the value is, in plain words.
        /// </summary>
        public string Description { get; }

        /// <summary>
        /// Gets the bits that tell programs apart.
        /// </summary>
        public ulong Mask { get; }

        /// <summary>
        /// Gets the highest value there can be.
        /// </summary>
        public ulong Highest { get; }
    }
}
