//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// The I/O bus timing of the IBM PC/AT system board with its 6 MHz 80286: a fixed number of
    /// wait states per bus cycle, in CPU clocks.
    /// </summary>
    /// <remarks>
    /// IBM Personal Computer AT Technical Reference (1502494, March 1984), System Board p.1-7,
    /// System Performance: "A bus cycle requires three clock cycles (which includes 1 wait state)
    /// so that a 500-nanosecond, 16-bit, microprocessor cycle time is achieved. 8-bit bus
    /// operations to 8-bit devices take 6 clock cycles (which include 4 wait states) ... 16-bit
    /// bus operations to 8-bit devices take 12 clock cycles (which include 10 I/O wait states)";
    /// p.1-27: I/O CS16 makes "a 16-bit, 1 wait-state, I/O cycle". The bus runs on the processor's
    /// own clock ("Machine cycles are extended by an integral number of clock cycles (167
    /// nanoseconds)", I/O CH RDY, p.1-24), so there is nothing to wait for before a cycle starts. The 80286's
    /// own bus cycle is two clocks, which its instruction counts hold; each further cycle of the
    /// same access costs its whole length.
    /// </remarks>
    public sealed class IbmAtIoBusTiming : PcAtIoBusTiming
    {
        /// <summary>
        /// Clocks of one 8-bit bus cycle: 2 plus 4 wait states (p.1-7).
        /// </summary>
        public const int EightBitCycleClocks = 6;

        /// <summary>
        /// Clocks of one 16-bit I/O cycle: 2 plus 1 wait state (p.1-7, p.1-27).
        /// </summary>
        public const int SixteenBitCycleClocks = 3;

        /// <summary>
        /// Clocks of the 80286's own zero wait state bus cycle, already in its instruction counts.
        /// </summary>
        public const int ProcessorCycleClocks = 2;

        /// <summary>
        /// Time the board's I/O accesses by the AT's fixed wait states.
        /// </summary>
        /// <param name="bus">
        /// The machine's system bus.
        /// </param>
        public IbmAtIoBusTiming(RetroCore.SystemBus.SystemBus bus)
            : base(bus)
        {
        }

        /// <inheritdoc/>
        protected override int BusCycleClocks(int cycles, bool sixteenBit, long startClock)
            => cycles * (sixteenBit ? SixteenBitCycleClocks : EightBitCycleClocks) - ProcessorCycleClocks;
    }
}
