//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// Names one port in <see cref="Pic16C5xCpu.OnPortRead"/>, <see cref="Pic16C5xCpu.OnPortWrite"/> and
    /// <see cref="Pic16C5xCpu.OnTrisChange"/>.
    /// </summary>
    public enum Pic16C5xPort
    {
        /// <summary>
        /// Port A, file 05h: four pins, eight on the PIC1650A.
        /// </summary>
        PortA = 0,

        /// <summary>
        /// Port B, file 06h: eight pins.
        /// </summary>
        PortB = 1,

        /// <summary>
        /// Port C, file 07h: eight pins, on the PIC16C55, PIC16C57, PIC1650A and PIC1655A.
        /// </summary>
        PortC = 2,

        /// <summary>
        /// Port D, file 08h: eight pins, on the PIC1650A.
        /// </summary>
        PortD = 3
    }

    /// <summary>
    /// Gives the levels the outside puts on the pins of a port, asked for each time the program reads it.
    /// </summary>
    /// <param name="port">
    /// The port.
    /// </param>
    /// <returns>
    /// The levels, a 1 for high. The CPU adds what it drives itself.
    /// </returns>
    public delegate byte PortReadHandler(Pic16C5xPort port);

    /// <summary>
    /// Tells that the program has written to a port.
    /// </summary>
    /// <param name="port">
    /// The port.
    /// </param>
    /// <param name="value">
    /// The levels the CPU drives; 0 for the pins that are inputs on a CMOS part.
    /// </param>
    /// <param name="trisMask">
    /// The pins it does not drive, a 1 for each. Always 0 on the NMOS parts, which have no direction register.
    /// </param>
    public delegate void PortWriteHandler(Pic16C5xPort port, byte value, byte trisMask);

    /// <summary>
    /// Tells that the direction of a port was set, by TRIS or by a reset.
    /// </summary>
    /// <param name="port">
    /// The port.
    /// </param>
    /// <param name="trisMask">
    /// The new direction, a 1 for an input.
    /// </param>
    public delegate void TrisChangeHandler(Pic16C5xPort port, byte trisMask);
}
