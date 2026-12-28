//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Intelx86
{
    /// <summary>
    /// The clocks a board's memory takes for the bus cycles of the 486, so the processor can wait for them.
    /// </summary>
    /// <remarks>
    /// <para>Intel's clock counts of the 486 hold only while every access is found in the on-chip cache
    /// and no write has to wait. A board that knows its memory timing gives the CPU one of these
    /// (<see cref="Cpu8086.MemoryBusTiming"/>); the processor then keeps the state of its cache and its
    /// write buffers and waits where the real one does
    /// (<see cref="CycleTiming.MemoryClock486"/>). Without one, memory never makes it wait.</para>
    /// <para>The processor asks once per bus cycle, in the order the program makes the accesses, so an
    /// implementation can keep state of its own, such as the row its DRAM has open.</para>
    /// </remarks>
    public interface IMemoryBusTiming
    {
        /// <summary>
        /// The clocks of a read, which the processor may turn into a burst of four 4-byte words.
        /// </summary>
        /// <param name="address">Physical address of the first word wanted.</param>
        /// <returns>The clocks of the first and of each further word, and whether the 486 may keep the line.</returns>
        MemoryReadCycle ReadCycle(uint address);

        /// <summary>
        /// The clocks of a write of up to 4 bytes, from the start of the bus cycle until the bus is free.
        /// </summary>
        /// <param name="address">Physical address.</param>
        /// <returns>Clocks, 2 or more.</returns>
        int WriteClocks(uint address);
    }

    /// <summary>
    /// One read on the 486's bus, as Intel writes it: r clocks for the first word and b for each further
    /// one of a burst (Embedded Intel486 Processor Family Developer's Manual, 273021-001, page 12-15).
    /// </summary>
    /// <param name="First">Clocks from the start of the bus cycle to the first word.</param>
    /// <param name="Next">Clocks to each further word of the burst.</param>
    /// <param name="Cacheable">The board's KEN# signal: true when the 486 may keep the line in its cache.</param>
    public readonly record struct MemoryReadCycle(int First, int Next, bool Cacheable);
}
