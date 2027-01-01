// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Which lines of memory one cache of a 68040 or 68060 holds, and which longs of them wait to be written.
    /// </summary>
    /// <remarks>
    /// It holds no data: see <see cref="Mc68040Caches"/>. Both chips have sets of four lines of 16 bytes, named by the
    /// physical address (M68040 User's Manual, section 4.1; M68060 User's Manual, section 5.1).
    /// </remarks>
    internal sealed class Mc68040Cache
    {
        /// <summary>
        /// Bytes in a line.
        /// </summary>
        internal const uint LineBytes = 16;

        /// <summary>
        /// The answer of <see cref="Find"/> when the line is not inside.
        /// </summary>
        internal const int NotInside = -1;

        private const int LinesInSet = 4;

        // No line starts at an odd address.
        private const uint Empty = 1;

        private readonly uint[] _lines;
        private readonly byte[] _written;
        private readonly uint _lastSet;
        private int _next;

        /// <summary>
        /// Makes an empty cache.
        /// </summary>
        /// <param name="bytes">
        /// Its size.
        /// </param>
        internal Mc68040Cache(int bytes)
        {
            int lines = bytes / (int)LineBytes;
            _lines = new uint[lines];
            _written = new byte[lines];
            _lastSet = (uint)(lines / LinesInSet) - 1;
            System.Array.Fill(_lines, Empty);
        }

        /// <summary>
        /// The number of lines.
        /// </summary>
        internal int Count => _lines.Length;

        /// <summary>
        /// Looks for the line of an address.
        /// </summary>
        /// <param name="address">
        /// The physical address.
        /// </param>
        /// <returns>
        /// Its place, or <see cref="NotInside"/>.
        /// </returns>
        internal int Find(uint address)
        {
            uint line = address & ~(LineBytes - 1);
            int first = FirstOfSet(address);
            for (int i = first; i < first + LinesInSet; i++)
            {
                if (_lines[i] == line) return i;
            }

            return NotInside;
        }

        /// <summary>
        /// Chooses the place for a new line: an empty one of its set, or else the next in turn.
        /// </summary>
        /// <param name="address">
        /// The physical address.
        /// </param>
        /// <param name="isHalf">
        /// True to use only two lines of the set.
        /// </param>
        /// <returns>
        /// The place. What was in it is still there.
        /// </returns>
        /// <remarks>
        /// The 68040 moves its counter on with each access to the cache (section 4.1), which makes the choice nearly
        /// random. Here it moves on with each line that is replaced, as in the 68060 ("pseudo round-robin").
        /// </remarks>
        internal int ChoosePlace(uint address, bool isHalf)
        {
            int first = FirstOfSet(address);
            int count = isHalf ? LinesInSet / 2 : LinesInSet;
            for (int i = first; i < first + count; i++)
            {
                if (_lines[i] == Empty) return i;
            }

            _next++;
            return first + (_next & (count - 1));
        }

        /// <summary>
        /// Puts a line in a place, with nothing waiting to be written.
        /// </summary>
        /// <param name="place">
        /// The place.
        /// </param>
        /// <param name="address">
        /// An address in the line.
        /// </param>
        internal void Put(int place, uint address)
        {
            _lines[place] = address & ~(LineBytes - 1);
            _written[place] = 0;
        }

        /// <summary>
        /// Empties a place.
        /// </summary>
        /// <param name="place">
        /// The place.
        /// </param>
        internal void Remove(int place)
        {
            _lines[place] = Empty;
            _written[place] = 0;
        }

        /// <summary>
        /// Tells whether a place holds a line between two addresses.
        /// </summary>
        /// <param name="place">
        /// The place.
        /// </param>
        /// <param name="address">
        /// An address in the block.
        /// </param>
        /// <param name="mask">
        /// The address bits that name the block: 0 for all of memory.
        /// </param>
        /// <returns>
        /// True when it does.
        /// </returns>
        internal bool IsIn(int place, uint address, uint mask) => _lines[place] != Empty && ((_lines[place] ^ address) & mask) == 0;

        /// <summary>
        /// The address of the line in a place.
        /// </summary>
        /// <param name="place">
        /// The place.
        /// </param>
        /// <returns>
        /// Its first address.
        /// </returns>
        internal uint AddressOf(int place) => _lines[place];

        /// <summary>
        /// Notes that the long of an address is newer than memory.
        /// </summary>
        /// <param name="place">
        /// The place of its line.
        /// </param>
        /// <param name="address">
        /// The address.
        /// </param>
        internal void MarkWritten(int place, uint address) => _written[place] |= (byte)(1 << (int)((address >> 2) & 3));

        /// <summary>
        /// The longs of a line that are newer than memory, a bit for each; then they count as written to memory.
        /// </summary>
        /// <param name="place">
        /// The place.
        /// </param>
        /// <returns>
        /// Bit 0 for the first long.
        /// </returns>
        internal int TakeWritten(int place)
        {
            int written = _written[place];
            _written[place] = 0;
            return written;
        }

        private int FirstOfSet(uint address) => (int)((address / LineBytes) & _lastSet) * LinesInSet;
    }
}
