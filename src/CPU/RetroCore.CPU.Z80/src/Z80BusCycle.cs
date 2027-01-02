//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// What the Z80 does on its bus in the T-states it reports to an <see cref="IZ80BusClock"/>.
    /// </summary>
    /// <remarks>
    /// The machine cycles and their T-states are those of Zilog, "Z80 CPU User Manual", UM008011-0816,
    /// "Timing", p. 7 to 15.
    /// </remarks>
    public enum Z80BusCycle : byte
    {
        /// <summary>
        /// T1 and T2 of the fetch of an opcode or a prefix byte (M1): the program counter is on the address bus, and the
        /// byte is taken at the end of T2 (p. 8, figure 5).
        /// </summary>
        OpcodeFetch,

        /// <summary>
        /// T3 and T4 of the same cycle: I and R are on the address bus to refresh dynamic memory (p. 8, figure 5).
        /// </summary>
        Refresh,

        /// <summary>
        /// A memory read of three T-states; the byte is taken in the last one (p. 9, figure 6).
        /// </summary>
        MemoryRead,

        /// <summary>
        /// A memory write of three T-states; the byte is written in the second one (p. 9, figure 6).
        /// </summary>
        MemoryWrite,

        /// <summary>
        /// T1 of a port read: the port address is on the address bus (p. 10, figure 7).
        /// </summary>
        PortRead,

        /// <summary>
        /// T1 of a port write; the byte is written in T2 (p. 10, figure 7).
        /// </summary>
        PortWrite,

        /// <summary>
        /// T2 of a port cycle.
        /// </summary>
        PortT2,

        /// <summary>
        /// The wait state that the Z80 adds to every port cycle by itself, TW (p. 10).
        /// </summary>
        PortTW,

        /// <summary>
        /// T3 of a port cycle, the last one; a port read takes its byte here.
        /// </summary>
        PortT3,

        /// <summary>
        /// The first four T-states of the cycle that accepts a maskable interrupt, two of them wait states: the program
        /// counter is on the address bus, and the device gives its byte at the end (p. 12, figure 9).
        /// </summary>
        /// <remarks>
        /// A <see cref="Refresh"/> follows.
        /// </remarks>
        InterruptAcknowledge,

        /// <summary>
        /// One T-state in which the Z80 works inside and moves no data, while an address still stands on the bus.
        /// </summary>
        Internal,
    }
}
