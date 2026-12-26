//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Intelx86
{
    /// <summary>
    /// The time the board's bus takes for an I/O access by the CPU, beyond the zero wait state
    /// bus cycle the processor's own clock counts already hold.
    /// </summary>
    /// <remarks>
    /// <para>Intel's clock counts for IN, OUT, INS and OUTS assume the bus answers at once. On a
    /// PC board an I/O access goes out on the slower expansion bus, and the processor waits for
    /// it (wait states, or RDY# held off). How long that is belongs to the board: its bus
    /// controller, its bus clock and the card that answers. A board that knows its timing gives
    /// the CPU one of these (<see cref="Cpu8086.IoBusTiming"/>), and every port access adds the
    /// clocks it returns to the instruction, so the machine's devices see the time pass.</para>
    /// <para>Without one, an access costs nothing beyond the instruction's own count, which is
    /// what the processor does with a bus that never inserts a wait state.</para>
    /// </remarks>
    public interface IIoBusTiming
    {
        /// <summary>
        /// The extra CPU clocks one I/O access takes on this board's bus.
        /// </summary>
        /// <param name="port">
        /// The first port of the access.
        /// </param>
        /// <param name="bytes">
        /// The width of the access the processor made: 1, 2 or 4 bytes.
        /// </param>
        /// <param name="startClock">
        /// The CPU clock at which the access starts, counted as <c>CpuBase.TotalCycles</c> counts them (from the last reset), for a bus
        /// whose clock is not the CPU's and has to be waited for.
        /// </param>
        /// <returns>
        /// The CPU clocks the access takes beyond a zero wait state bus cycle; 0 or more.
        /// </returns>
        int IoAccessClocks(ushort port, int bytes, long startClock);
    }
}
