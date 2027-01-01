//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Scheduling
{
    /// <summary>
    /// What a CPU tells the outside world about time: how many clocks have passed, before each of
    /// its memory accesses and at the end of each instruction.
    /// </summary>
    /// <remarks>
    /// The CPU knows nothing of the machine, the scheduler or any chip. It only reports its own
    /// clocks here and adds the wait clocks it is given to the length of the instruction. The other
    /// side brings the chips up to the moment of the access, so a register read in the middle of an
    /// instruction sees the chip as it is at that moment.
    /// </remarks>
    public interface ICpuAccessClock
    {
        /// <summary>
        /// Called before the CPU moves data to or from memory.
        /// </summary>
        /// <param name="clocks">
        /// CPU clocks since the last report, up to the moment the access needs the bus.
        /// </param>
        /// <param name="address">
        /// The address on the bus.
        /// </param>
        /// <param name="isWrite">
        /// True for a write. A CPU such as the 6502 can finish its writes while it is held, so the
        /// answer may depend on it.
        /// </param>
        /// <returns>
        /// Clocks the CPU had to wait for the bus. They have already passed when the call returns.
        /// </returns>
        int BeforeAccess(int clocks, uint address, bool isWrite);

        /// <summary>
        /// Called when an instruction, an interrupt entry or a trap is finished.
        /// </summary>
        /// <param name="clocks">
        /// The clocks of it that were not reported yet; 0 when all were.
        /// </param>
        void AfterInstruction(int clocks);

        /// <summary>
        /// Tells a CPU with a 32-bit data bus how wide the memory at an address is.
        /// </summary>
        /// <param name="address">
        /// The address on the bus.
        /// </param>
        /// <returns>
        /// True when a long there moves in one access; false when it takes two words.
        /// </returns>
        bool Is32BitsWide(uint address) => false;

        /// <summary>
        /// Tells a CPU with caches whether the device at an address lets it keep what it reads there. A device that does
        /// not pulls a line of the bus, TCI on a 68040.
        /// </summary>
        /// <param name="address">
        /// The address on the bus.
        /// </param>
        /// <param name="isInstruction">
        /// True for the cache of instructions, false for the one of data.
        /// </param>
        /// <returns>
        /// True when it may be kept.
        /// </returns>
        bool MayCache(uint address, bool isInstruction) => true;

        /// <summary>
        /// Called instead of <see cref="AfterInstruction"/> while the CPU only waits for an interrupt:
        /// lets clocks pass up to and including the next one on which a chip has work.
        /// </summary>
        /// <remarks>
        /// Only a chip can end the wait, so no clock before that one can matter to the CPU. Without
        /// its own version one clock passes for each call.
        /// </remarks>
        /// <param name="most">
        /// The most clocks to let pass, 1 or more.
        /// </param>
        /// <returns>
        /// The clocks that passed, 1 or more.
        /// </returns>
        int WhileWaiting(int most)
        {
            AfterInstruction(1);
            return 1;
        }
    }
}
