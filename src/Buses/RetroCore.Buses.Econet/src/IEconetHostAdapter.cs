//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.Econet
{
    /// <summary>
    /// The contract a host machine wires its MC6854 ADLC to in order to join the Econet
    /// bus. The machine connects the ADLC's transmitted-frame event to
    /// <see cref="Transmit"/> and the adapter's <see cref="OnFrameForHost"/> back to the
    /// ADLC's frame-inject entry point.
    /// </summary>
    /// <remarks>
    /// The Econet analogue of <c>IIECHostAdapter</c>: it is the seam between the chip and
    /// the bus, so a machine never references the bus internals directly.
    /// </remarks>
    public interface IEconetHostAdapter
    {
        /// <summary>This host's Econet station number.</summary>
        int StationNumber { get; }

        /// <summary>Transmit a frame the ADLC just assembled onto the bus.</summary>
        /// <param name="frame">The frame bytes (header + data).</param>
        void Transmit(ReadOnlySpan<byte> frame);

        /// <summary>
        /// Raised when the bus delivers a frame addressed to this host. The machine wires
        /// this to its ADLC's frame-inject entry point.
        /// </summary>
        event EconetFrameHandler OnFrameForHost;
    }
}
