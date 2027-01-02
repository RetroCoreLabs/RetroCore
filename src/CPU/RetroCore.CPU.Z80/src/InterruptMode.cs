//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Z80 interrupt mode, selected by the <c>IM 0</c>, <c>IM 1</c> and <c>IM 2</c> instructions. Determines how the
    /// CPU responds to a maskable interrupt.
    /// </summary>
    /// <remarks>
    /// The modes:
    ///  - <see cref="Mode0"/>: the external device places an opcode on the data bus and the CPU executes it (usually an
    ///    <c>RST n</c>).
    ///  - <see cref="Mode1"/>: fixed restart at <c>0x0038</c>, regardless of the data bus.
    ///  - <see cref="Mode2"/>: vectored. The I register supplies the high byte and the data bus the low byte; together
    ///    they point into a jump table in memory.
    /// </remarks>
    public enum InterruptMode : byte
    {
        /// <summary>
        /// Mode 0 — execute the opcode the external device places on the data bus (typically RST n).
        /// </summary>
        Mode0 = 0,

        /// <summary>
        /// Mode 1 — always restart at 0x0038.
        /// </summary>
        Mode1 = 1,

        /// <summary>
        /// Mode 2 — indirect through I register + data-bus byte; reads a 16-bit vector from memory.
        /// </summary>
        Mode2 = 2,
    }
}
