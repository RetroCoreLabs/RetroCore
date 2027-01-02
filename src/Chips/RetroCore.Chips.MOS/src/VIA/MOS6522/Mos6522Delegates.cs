//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// Raised when the 6522 IRQ output line changes state. The host wires this to the CPU interrupt input.
    /// </summary>
    /// <param name="asserted">
    /// New state of the IRQ output, logical and not electrical: true = asserted (an enabled IFR bit is set),
    /// false = released.
    /// </param>
    public delegate void Mos6522InterruptChanged(bool asserted);

    /// <summary>
    /// Raised when the VIA drives an output port (Port A or Port B).
    /// </summary>
    /// <param name="data">
    /// Output Register value the guest wrote.
    /// </param>
    /// <param name="mask">
    /// Data Direction Register. The bits that are set are the output pins, the bits the chip really drives; the
    /// consumer ignores the others.
    /// </param>
    public delegate void Mos6522PortOutput(byte data, byte mask);

    /// <summary>
    /// Raised when the chip changes the level it gives to CA2, CB1 or CB2.
    /// </summary>
    /// <param name="state">
    /// New logical state of the control line.
    /// </param>
    public delegate void Mos6522ControlOutput(bool state);

    /// <summary>
    /// Raised when the guest READS Port A (<see cref="Register.RA"/> or <see cref="Register.RANoHandshake"/>, real
    /// bus access only — not a debug peek). A peripheral can use this to model a side effect of the read.
    /// </summary>
    /// <remarks>
    /// The 1571's disk gate array, while the drive CPU is in 2 MHz "acceleration" mode, FORCES the GCR byte-ready on
    /// a read of the disk-controller VIA's Port A (clean-room reference): the automatic byte-ready is held off at
    /// 2 MHz and the CPU paces the read by reading the data port.
    /// </remarks>
    /// <param name="value">
    /// The byte this Port A read returns.
    /// </param>
    public delegate void Mos6522PortReadNotify(byte value);

    /// <summary>
    /// Raised by the shift register just before it samples the CB2 input pin on a serial shift-IN under the VIA's
    /// own clock (SR modes 001 / 010). It comes once for each shifted bit, just before the chip raises CB1.
    /// </summary>
    /// <remarks>
    /// A peripheral that feeds the VIA serially while the VIA generates the bit clock (a matrix keyboard scanned over
    /// the SR, e.g. the Commodore LCD) subscribes and drives the next data bit onto CB2 via
    /// <see cref="MOS6522VIA.SetCb2Input"/> in the handler.
    /// </remarks>
    public delegate void Mos6522ShiftInClock();
}
