//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>One line of a bus at one moment.</summary>
    public readonly struct BusLineState
    {
        private readonly int[]? _holders;

        /// <summary>Builds the state of a line.</summary>
        /// <param name="name">The line's name.</param>
        /// <param name="isLow">True while it is pulled low.</param>
        /// <param name="holders">Who pulls it, as the bus numbers its members; -1 for the computer.</param>
        public BusLineState(string name, bool isLow, int[] holders)
        {
            Name = name;
            IsLow = isLow;
            _holders = holders;
        }

        /// <summary>Gets the line's name.</summary>
        public string Name { get; }

        /// <summary>Gets whether it is pulled low.</summary>
        public bool IsLow { get; }

        /// <summary>Gets who pulls it, as the bus numbers its members; -1 for the computer.</summary>
        public int[] Holders => _holders ?? Array.Empty<int>();
    }
}
