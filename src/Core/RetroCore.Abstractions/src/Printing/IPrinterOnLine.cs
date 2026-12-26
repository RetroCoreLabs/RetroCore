//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// A printer model that can go off line by a command it receives (a deselect code), so the
    /// port's ready line follows it: <see cref="PortPrinter.IsReady"/> is false while
    /// <see cref="OnLine"/> is false.
    /// </summary>
    /// <remarks>
    /// <para>A model without this interface is always on line. The port decides which wire the
    /// state reaches: a serial printer's DTR (the Apple ImageWriter II, whose DTR goes false when
    /// it is deselected, Technical Reference Manual p.193), a parallel printer's busy line.</para>
    /// <para>Single-threaded: the machine's thread reads it, after each byte it sends.</para>
    /// </remarks>
    public interface IPrinterOnLine
    {
        /// <summary>
        /// Gets a value indicating whether the printer is selected and takes data.
        /// </summary>
        bool OnLine { get; }
    }
}
