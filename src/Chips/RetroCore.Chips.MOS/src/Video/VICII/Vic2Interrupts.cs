//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The interrupt flags of $D019, the mask of $D01A and the interrupt output ([B] 3.12).
    /// </summary>
    internal sealed class Vic2Interrupts
    {
        private int _flags;
        private int _mask;

        private const int Sources = 0x0F;
        private const int OutputFlag = 0x80;

        /// <summary>
        /// Raised when the output changes, and only then.
        /// </summary>
        internal event InterruptLineChanged? OutputChanged;

        /// <summary>
        /// True while the output is active: a flag is set and its mask bit too.
        /// </summary>
        internal bool Output { get; private set; }

        /// <summary>
        /// $D019 as stored: the four flags, and the state of the output in bit 7.
        /// </summary>
        internal int Flags => Output ? _flags | OutputFlag : _flags;

        /// <summary>
        /// $D01A.
        /// </summary>
        internal int Mask => _mask;

        /// <summary>
        /// Clears flags and mask.
        /// </summary>
        internal void Reset()
        {
            _flags = 0;
            _mask = 0;
            Update();
        }

        /// <summary>
        /// Sets a flag.
        /// </summary>
        /// <param name="source">
        /// The source.
        /// </param>
        internal void Raise(Vic2InterruptBits source)
        {
            _flags |= (int)source;
            Update();
        }

        /// <summary>
        /// The program writes $D019: each 1 clears a flag.
        /// </summary>
        /// <param name="value">
        /// The value written.
        /// </param>
        internal void Acknowledge(int value)
        {
            _flags &= ~value;
            Update();
        }

        /// <summary>
        /// The program writes $D01A.
        /// </summary>
        /// <param name="value">
        /// The value written.
        /// </param>
        internal void SetMask(int value)
        {
            _mask = value & Sources;
            Update();
        }

        private void Update()
        {
            bool output = (_flags & _mask) != 0;
            if (output != Output)
            {
                Output = output;
                OutputChanged?.Invoke(output);
            }
        }
    }
}
