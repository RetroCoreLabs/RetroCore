//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// What a printer port hands its bytes to: the printer at the end of the cable. Any machine
    /// with a printer port (parallel, serial, the Commodore IEC bus, a special controller) feeds one
    /// of these, so a printer slot looks the same on every machine.
    /// </summary>
    /// <remarks>
    /// The port does its own handshake on its own wires (STROBE, BUSY, ACKNLG on a parallel port; the
    /// CLK and DATA lines on the IEC bus) and calls <see cref="Receive"/> once per byte it hands over.
    /// It asks <see cref="IsReady"/> to know whether the printer can take a byte now. The receiver
    /// knows nothing about the wires. Single-threaded: the machine's thread calls every member.
    /// </remarks>
    public interface IPrinterByteReceiver
    {
        /// <summary>
        /// Gets a value indicating whether the printer can take a byte now (false while busy).
        /// </summary>
        bool IsReady { get; }

        /// <summary>
        /// Takes one byte the guest sent to the printer.
        /// </summary>
        /// <param name="value">
        /// The byte, exactly as the port received it.
        /// </param>
        void Receive(byte value);

        /// <summary>
        /// Tells the printer the port was closed (for example a Commodore <c>CLOSE</c> of the
        /// printer's file), which ends the print job in progress.
        /// </summary>
        void PortClosed();
    }
}
