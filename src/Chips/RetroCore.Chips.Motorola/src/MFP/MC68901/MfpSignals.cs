//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    /// <summary>
    /// Tells that the interrupt request output (IRQ) of the MC68901 changed.
    /// </summary>
    /// <param name="asserted">
    /// True while the chip asks for an interrupt, false when it no longer does. The pin itself is low while it asks.
    /// </param>
    public delegate void MfpInterruptRequestHandler(bool asserted);

    /// <summary>
    /// Tells which lines of the general purpose port the chip drives high.
    /// </summary>
    /// <param name="drivenHigh">
    /// One bit for each line I0 to I7: 1 for a line that is an output and holds a one.
    /// </param>
    public delegate void MfpPortOutputHandler(byte drivenHigh);

    /// <summary>
    /// Lets the board give the levels of the port's input lines at the moment the program reads the port.
    /// </summary>
    /// <param name="pins">
    /// The levels the chip holds for lines I0 to I7. The board changes the bits of the lines it drives.
    /// </param>
    public delegate void MfpPortReadHandler(ref byte pins);

    /// <summary>
    /// Hands over one character that left the transmitter.
    /// </summary>
    /// <param name="data">
    /// The character, with the bits above the word length at zero.
    /// </param>
    public delegate void MfpSerialByteHandler(byte data);

    /// <summary>
    /// Tells that a time-out of a timer made its interrupt channel pending.
    /// </summary>
    /// <param name="timer">
    /// The timer that timed out.
    /// </param>
    public delegate void MfpTimerInterruptHandler(MfpTimerName timer);

    /// <summary>
    /// Tells the new level of a timer's output pin (TAO, TBO, TCO or TDO).
    /// </summary>
    /// <param name="timer">
    /// The timer the output belongs to.
    /// </param>
    /// <param name="level">
    /// True for high, false for low.
    /// </param>
    public delegate void MfpTimerOutputHandler(MfpTimerName timer, bool level);

    /// <summary>
    /// Tells that the program wrote a register.
    /// </summary>
    /// <param name="register">
    /// The register that was written.
    /// </param>
    /// <param name="value">
    /// The byte on the data bus.
    /// </param>
    public delegate void MfpRegisterWriteHandler(MFPRegister register, byte value);

    /// <summary>
    /// Asks the next device of an interrupt daisy chain for its vector number.
    /// </summary>
    /// <returns>
    /// The vector number that device puts on the data bus.
    /// </returns>
    public delegate byte MfpDaisyChainHandler();
}
