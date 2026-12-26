//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// Identifies which I/O port a port hook (<c>OnPortRead</c> / <c>OnPortWrite</c> /
    /// <c>OnTrisChange</c>) refers to.
    /// </summary>
    /// <remarks>
    /// This is a port <i>selector</i>, not a width: the value says which port, not how many
    /// pins it has. Per the PIC16C5x datasheet PORTA is a 4-bit port (RA0-RA3), PORTB is an
    /// 8-bit port (RB0-RB7), and PORTC / PORTD exist only on the larger parts. The values
    /// match the data-memory order (PORTA at file 0x05, PORTB at 0x06, ...). Not a
    /// <c>[Flags]</c> enum because a hook always concerns exactly one port.
    /// </remarks>
    public enum Pic16C5xPort
    {
        /// <summary>
        /// Port A — 4-bit (RA0-RA3) on the standard parts; file register 0x05.
        /// </summary>
        PortA = 0,

        /// <summary>
        /// Port B — 8-bit (RB0-RB7); file register 0x06.
        /// </summary>
        PortB = 1,

        /// <summary>
        /// Port C — 8-bit (RC0-RC7); present on PIC16C55/57 and GI PIC1650/1655; file register 0x07.
        /// </summary>
        PortC = 2,

        /// <summary>
        /// Port D — 8-bit; PIC1650 only; file register 0x08.
        /// </summary>
        PortD = 3
    }

    /// <summary>
    /// Callback invoked when firmware reads a port: returns the external pin levels (a full
    /// byte; the core masks by direction). When unset, reads fall back to the output latch
    /// (read-back).
    /// </summary>
    /// <param name="port">
    /// The port being read (<see cref="Pic16C5xPort.PortA"/>, <see cref="Pic16C5xPort.PortB"/>, ...).
    /// </param>
    /// <returns>
    /// External pin levels for that port.
    /// </returns>
    public delegate byte PortReadHandler(Pic16C5xPort port);

    /// <summary>
    /// Event raised when firmware writes a port: carries the output-latch value and the
    /// direction mask (1 bits = input / high-Z, i.e. not driven).
    /// </summary>
    /// <param name="port">
    /// The port being driven.
    /// </param>
    /// <param name="value">
    /// Output-latch value written.
    /// </param>
    /// <param name="trisMask">
    /// Direction mask — 1 bits are inputs (not driven by the chip).
    /// </param>
    public delegate void PortWriteHandler(Pic16C5xPort port, byte value, byte trisMask);

    /// <summary>
    /// Event raised when a TRIS (direction) register is loaded.
    /// </summary>
    /// <param name="port">
    /// The port whose direction register changed.
    /// </param>
    /// <param name="trisMask">
    /// New direction mask (1 bits = input).
    /// </param>
    public delegate void TrisChangeHandler(Pic16C5xPort port, byte trisMask);
}
