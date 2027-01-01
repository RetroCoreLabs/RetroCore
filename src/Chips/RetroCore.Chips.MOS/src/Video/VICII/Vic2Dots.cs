//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// Eight dots side by side in one 64-bit word, a byte for each, the leftmost dot in the lowest byte.
    /// </summary>
    /// <remarks>
    /// <para>The picture leaves the chip in cells of eight dots, one cell in each clock. A cell is such a word. As a mask a
    /// byte is $FF or 0. As a picture a byte says where the colour of the dot comes from: 0 to 15 is that colour itself, and
    /// $20 to $2E is the colour register with that number. So a colour register can change between two dots of a cell
    /// without the parts that made the dots knowing of it.</para>
    /// </remarks>
    internal static class Vic2Dots
    {
        /// <summary>
        /// Dots in a cell.
        /// </summary>
        internal const int InCell = 8;

        /// <summary>
        /// The mask of a whole cell.
        /// </summary>
        internal const ulong All = ulong.MaxValue;

        /// <summary>
        /// The mask of the last dot of a cell.
        /// </summary>
        internal const ulong Last = 0xFFUL << 56;

        private const ulong Each = 0x0101010101010101;

        private static readonly ulong[] s_single = MakeSingle();
        private static readonly ulong[] s_pairHigh = MakePairs(1);
        private static readonly ulong[] s_pairLow = MakePairs(0);

        /// <summary>
        /// Gives all eight dots the same byte.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <returns>
        /// The cell.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong Fill(uint value) => value * Each;

        /// <summary>
        /// The dots from the first one up to, not including, a dot.
        /// </summary>
        /// <param name="dot">
        /// 0 to 7.
        /// </param>
        /// <returns>
        /// The mask.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong Before(int dot) => (1UL << (dot * 8)) - 1;

        /// <summary>
        /// Eight bits as single dots, bit 7 first.
        /// </summary>
        /// <param name="bits">
        /// The bits.
        /// </param>
        /// <returns>
        /// The mask of the bits that are 1.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong Single(byte bits) => s_single[bits];

        /// <summary>
        /// Eight bits as four pairs, each two dots wide: the high bit of each pair.
        /// </summary>
        /// <param name="bits">
        /// The bits.
        /// </param>
        /// <returns>
        /// The mask of the dots whose pair has its high bit set.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong PairHigh(byte bits) => s_pairHigh[bits];

        /// <summary>
        /// Eight bits as four pairs, each two dots wide: the low bit of each pair.
        /// </summary>
        /// <param name="bits">
        /// The bits.
        /// </param>
        /// <returns>
        /// The mask of the dots whose pair has its low bit set.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong PairLow(byte bits) => s_pairLow[bits];

        private static ulong[] MakeSingle()
        {
            ulong[] table = new ulong[256];
            for (int bits = 0; bits < table.Length; bits++)
            {
                for (int dot = 0; dot < InCell; dot++)
                {
                    table[bits] |= (bits & (0x80 >> dot)) != 0 ? 0xFFUL << (dot * 8) : 0;
                }
            }
            return table;
        }

        private static ulong[] MakePairs(int bit)
        {
            ulong[] table = new ulong[256];
            for (int bits = 0; bits < table.Length; bits++)
            {
                for (int pair = 0; pair < InCell / 2; pair++)
                {
                    int value = (bits >> (6 - (2 * pair))) & 3;
                    table[bits] |= ((value >> bit) & 1) != 0 ? 0xFFFFUL << (pair * 16) : 0;
                }
            }
            return table;
        }
    }
}
