//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Adapters.Console.Zilog
{
    /// <summary>
    /// The SCC modem inputs a serial printer holds active through its cable while it is on the
    /// line (<see cref="Z8530ChannelConsole.AttachPrinter"/>). An input not named here is left
    /// alone: the machine's own wiring keeps driving it.
    /// </summary>
    /// <remarks>
    /// Which inputs a printer reaches is the machine's wiring. On the Sun machines the ttyb
    /// connector brings both CTS and DCD out, so the printer holds both. On the Macintosh the
    /// printer's DTR reaches the SCC's CTS through the HSKi pin, but on the Macintosh Plus and
    /// earlier the SCC's DCD inputs are the mouse and are not on the connector at all (Guide to
    /// the Macintosh Family Hardware, 2nd edition 1990, chapter 10, pages 360-362), so a printer
    /// there must leave DCD alone.
    /// </remarks>
    [Flags]
    public enum Z8530PrinterHandshake
    {
        /// <summary>The printer drives no SCC input.</summary>
        None = 0,

        /// <summary>The printer holds the channel's CTS input active (RR0 bit 5).</summary>
        Cts = 1,

        /// <summary>The printer holds the channel's DCD input active (RR0 bit 3).</summary>
        Dcd = 2,

        /// <summary>The printer holds both CTS and DCD active (the Sun ttyb cable).</summary>
        CtsAndDcd = Cts | Dcd,
    }
}
