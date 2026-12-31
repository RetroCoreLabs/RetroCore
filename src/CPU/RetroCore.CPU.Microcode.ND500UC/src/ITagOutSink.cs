//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The 5015 TAG-OUT dataway seam: what the microengine strobes when a microword
    /// executes <c>W,IO</c> with a TAG code latched via <c>D,TAG</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The physical dataway is 16 bits wide (DBU 0-15 cable pairs). One
    /// <c>W,IO</c> strobe moves exactly one 16-bit value in one direction, selected
    /// by the latched TAG value (integration doc
    /// <c>ND500-5015-MICROCODE-INTEGRATION.md</c> section 3, byte-verified carve):
    /// </para>
    /// <list type="bullet">
    /// <item>bits 0-2 = the TAG-OUT code (0-7);</item>
    /// <item>bit 3 = 0 selects the ND-100 interface (all mailbox-path tags have it 0);</item>
    /// <item>bit 7 (+200B) = MOST-half select: which 16-bit half of the CPU's 32-bit
    ///   IODIN/IODOUT latches participates in the transfer. The 32-bit access idiom is
    ///   two strobes, MOST first: sub 007543 reads 206B then 6, sub 007546 writes
    ///   207B then 7 (both in CONT-STORE-10611).</item>
    /// </list>
    /// <para>
    /// Even codes (0 read MAR, 2 read STATUS, 4 read CONTROL, 6 DMA read) return data;
    /// odd codes (1 write MAR, 3 write STATUS, 7 DMA write) consume it; 5 (reset
    /// activate) is a pure strobe.
    /// </para>
    /// </remarks>
    public interface ITagOutSink
    {
        /// <summary>
        /// Executes one TAG-OUT bus transaction (a <c>W,IO</c> strobe).
        /// </summary>
        /// <param name="tag">
        /// The full latched TAG register value (bits 0-2 code, bit 3 unit select,
        /// bit 7 MOST-half select).
        /// </param>
        /// <param name="dataOut">
        /// The selected 16-bit half of IODOUT - the data for write codes (1/3/7);
        /// ignored by read codes and code 5.
        /// </param>
        /// <param name="dataIn">
        /// The 16-bit value returned by read codes (0/2/4/6); undefined for the rest.
        /// </param>
        /// <returns>
        /// True when the strobe produced data (read codes) - the engine then latches
        /// <paramref name="dataIn"/> into the TAG-selected half of IODIN, preserving
        /// the other half (that is what makes the two-strobe 32-bit reads work).
        /// </returns>
        bool TagStrobe(int tag, ushort dataOut, out ushort dataIn);

        /// <summary>
        /// The microorder UNLOCK: a pulse on a line of its own in the cable (DUNLOCK, 5015 sheet 3). It clears the flip-flop LOCKED of the
        /// interface, status bit 5, and nothing else (3022 sheet 3, 18A).
        /// </summary>
        void Unlock();
    }
}
