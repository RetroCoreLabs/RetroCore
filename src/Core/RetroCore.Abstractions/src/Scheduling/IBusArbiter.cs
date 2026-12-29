//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Scheduling
{
    /// <summary>
    /// Decides when the CPU gets a bus that it shares with other chips (display, sound, disk).
    /// </summary>
    public interface IBusArbiter
    {
        /// <summary>
        /// Asks for the bus at this moment.
        /// </summary>
        /// <param name="address">
        /// The address the CPU wants.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        /// <returns>
        /// 0 when the CPU has the bus now: the arbiter counts it as used. Otherwise the CPU clocks to
        /// wait before asking again.
        /// </returns>
        int RequestBus(uint address, bool isWrite);

        /// <summary>
        /// Tells how wide the memory at an address is, for a CPU with a 32-bit data bus.
        /// </summary>
        /// <param name="address">
        /// The address on the bus.
        /// </param>
        /// <returns>
        /// True when a long there moves in one access; false when it takes two words.
        /// </returns>
        bool Is32BitsWide(uint address) => false;
    }
}
