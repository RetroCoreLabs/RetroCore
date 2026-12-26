//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// The bit clock of a line in machine time: bit n begins at n seconds divided by the speed,
    /// worked out from n each time, so a speed that is no whole number of nanoseconds does not drift.
    /// </summary>
    /// <remarks>
    /// The speed is kept in thousandths of a bit a second, so a speed that is no whole number of
    /// bits a second runs exactly too: the IBM 2741 line runs at 134.5 bits a second (IBM 2703
    /// component description GA27-2703-2, "Line-Speed Options", page 36.1).
    /// </remarks>
    public readonly struct LineClock
    {
        // Bit times are counted from the start of each block of 1000 seconds: a block holds a
        // whole number of bits for every speed given in thousandths of a bit a second, so the
        // clock begins no new bit early at a block's start. Products go through Int128.
        private const long Block = 1_000_000_000_000;

        /// <summary>Thousandths of a bit in a second.</summary>
        private readonly long _milli;

        /// <summary>Make a clock.</summary>
        /// <param name="bitsPerSecond">Its speed.</param>
        public LineClock(int bitsPerSecond)
            : this(bitsPerSecond * 1000L)
        {
        }

        /// <summary>Make a clock whose speed is given in thousandths of a bit a second (134.5 bits a second is 134500).</summary>
        /// <param name="milliBitsPerSecond">Its speed in thousandths of a bit a second.</param>
        public LineClock(long milliBitsPerSecond)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(milliBitsPerSecond);
            _milli = milliBitsPerSecond;
        }

        /// <summary>Gets the speed in whole bits a second (rounded down).</summary>
        public int BitsPerSecond => (int)(_milli / 1000);

        /// <summary>Gets the speed in thousandths of a bit a second.</summary>
        public long MilliBitsPerSecond => _milli;

        /// <summary>The first bit time after a time.</summary>
        /// <param name="time">Machine time in nanoseconds.</param>
        /// <returns>The bit time, later than <paramref name="time"/>.</returns>
        public long NextAfter(long time)
        {
            long block = time / Block;

            // Bits of this block that have begun: (ns into the block) * thousandths / 1e12.
            long within = (long)((Int128)(time % Block) * _milli / Block);
            long next = TimeOf(block, within);
            while (next <= time) next = TimeOf(block, ++within);
            return next;
        }

        /// <summary>Machine time of bit <paramref name="bit"/> of block <paramref name="block"/>.</summary>
        private long TimeOf(long block, long bit) => (block * Block) + (long)((Int128)bit * Block / _milli);
    }
}
