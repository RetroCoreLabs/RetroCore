//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The two ports.
    /// </summary>
    public enum PortType
    {
        /// <summary>
        /// Port A, pins PA0 to PA7.
        /// </summary>
        PORT_A = 0,

        /// <summary>
        /// Port B, pins PB0 to PB7.
        /// </summary>
        PORT_B = 1,
    }

    /// <summary>
    /// A port was written, or the level it puts on its pins has changed.
    /// </summary>
    /// <param name="port">
    /// The port.
    /// </param>
    /// <param name="value">
    /// The pins as the chip drives them: outputs at their level, inputs 1.
    /// </param>
    public delegate void CiaPortWrite(PortType port, byte value);

    /// <summary>
    /// Asks the machine for the levels it puts on the pins of a port.
    /// </summary>
    /// <param name="port">
    /// The port.
    /// </param>
    /// <param name="value">
    /// All pins high on the way in; the machine clears the bits it holds low.
    /// </param>
    public delegate void CiaPortRead(PortType port, ref byte value);

    /// <summary>
    /// A register was read by the processor.
    /// </summary>
    /// <param name="register">
    /// Register number, 0 to 15.
    /// </param>
    /// <param name="value">
    /// What the read gave.
    /// </param>
    public delegate void CiaRegisterRead(byte register, byte value);

    /// <summary>
    /// The chip has sent a byte, or was given one to send.
    /// </summary>
    /// <param name="data">
    /// The byte.
    /// </param>
    public delegate void CiaSerialByteSent(byte data);

    /// <summary>
    /// The serial port has received a byte.
    /// </summary>
    /// <param name="data">
    /// The byte.
    /// </param>
    public delegate void CiaSerialByteReceived(byte data);

    /// <summary>
    /// Level of one line of the chip.
    /// </summary>
    /// <param name="state">
    /// True = high.
    /// </param>
    public delegate void CiaLineOutput(bool state);
}
