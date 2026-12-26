//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// A device on the DBRI's concentration highway (CHI): it takes the bits the DBRI drives on
    /// CHIDX during one frame and puts its own bits on CHIDR.
    /// </summary>
    /// <remarks>
    /// <para><b>Bit positions</b></para>
    /// Index 0 is the first bit time after the frame sync is sampled. That is receive cycle 0 and
    /// transmit cycle n, where n is the number of bit times in the frame; transmit and receive
    /// cycle k (1 to n - 1) are index k (DBRI data sheet, "Concentration Highway Interface",
    /// Figures 5 to 8, page 10 and 11).
    /// <para><b>Line levels</b></para>
    /// Each entry is 0 or 1, or <see cref="Undriven"/> when nobody drives the wire in that bit
    /// time. The clock edges inside a bit time (the FE, FD, RCE and XCE choices) are not
    /// modelled: a bit driven in a bit time is the bit sampled in it.
    /// </remarks>
    public interface ISunChiDevice
    {
        /// <summary>
        /// The value of a bit time in which nobody drives the wire.
        /// </summary>
        public const byte Undriven = 0xFF;

        /// <summary>
        /// One CHI frame: the device reads what the DBRI drove and drives its own bits.
        /// </summary>
        /// <param name="bitsPerFrame">
        /// The number of bit times (CHICK cycles) in this frame.
        /// </param>
        /// <param name="chidx">
        /// What the DBRI drove on CHIDX, one entry per bit time.
        /// </param>
        /// <param name="chidr">
        /// Filled by the device: what it drives on CHIDR, one entry per bit time. It arrives
        /// filled with <see cref="Undriven"/>, so a device only writes the bit times it drives.
        /// </param>
        void ExchangeFrame(int bitsPerFrame, ReadOnlySpan<byte> chidx, Span<byte> chidr);

        /// <summary>
        /// Whether the device drives CHICK and CHIFS, as it does when the DBRI is a CHI slave, and
        /// at what rate.
        /// </summary>
        /// <param name="bitsPerFrame">
        /// The number of bit times (CHICK cycles) between two frame syncs.
        /// </param>
        /// <param name="frameRateHz">
        /// The frame sync rate.
        /// </param>
        /// <returns>
        /// True when the device drives the clock and frame sync; false when it does not.
        /// </returns>
        bool TryGetClock(out int bitsPerFrame, out double frameRateHz);
    }
}
