//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// What an SNA 3274 needs to know about an outbound 3270 data stream before it applies it to
    /// the screen (the SNA command codes of GA23-0061-2 chapter 1: the first byte of the chain).
    /// </summary>
    public static class Sna3270Streams
    {
        /// <summary>The SNA command code of Write Structured Field (GA23-0061-2 chapter 1).</summary>
        public const byte WriteStructuredField = 0xF3;

        /// <summary>
        /// Whether a whole outbound chain is a Write Structured Field holding a Read Partition
        /// Query or Query List. GA23-0061-2 page 1-35: such a chain without change direction, or
        /// with end bracket, is rejected with negative response X'0829'.
        /// </summary>
        /// <param name="chain">The chain: the SNA command code, then its data.</param>
        /// <returns>True when the chain asks for a query reply.</returns>
        public static bool HoldsQuery(ReadOnlySpan<byte> chain)
        {
            if (chain.Length < 2 || chain[0] != WriteStructuredField) return false;

            // A length that runs past the end is left to the screen model to refuse.
            return Ibm3274Streams.Scan(chain.Slice(1), out bool query, out _, out _) && query;
        }
    }
}
