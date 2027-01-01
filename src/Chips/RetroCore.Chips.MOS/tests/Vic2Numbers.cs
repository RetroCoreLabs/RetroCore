//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Numbers that look random and are the same in every run.
    /// </summary>
    internal sealed class Vic2Numbers
    {
        private uint _state;

        /// <summary>
        /// Starts a row of numbers.
        /// </summary>
        /// <param name="seed">
        /// Which row.
        /// </param>
        internal Vic2Numbers(int seed)
        {
            _state = ((uint)seed * 2654435761u) ^ 0x9E3779B9u;
            _state = _state == 0 ? 1 : _state;
        }

        /// <summary>
        /// The next number.
        /// </summary>
        /// <param name="below">
        /// It is smaller than this.
        /// </param>
        /// <returns>
        /// The number, 0 or more.
        /// </returns>
        internal int Next(int below)
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return (int)((_state >> 4) % (uint)below);
        }

        /// <summary>
        /// Fills a memory with 12-bit values.
        /// </summary>
        /// <param name="memory">
        /// The memory.
        /// </param>
        internal void Fill(ushort[] memory)
        {
            for (int i = 0; i < memory.Length; i++)
            {
                memory[i] = (ushort)Next(0x1000);
            }
        }
    }
}
