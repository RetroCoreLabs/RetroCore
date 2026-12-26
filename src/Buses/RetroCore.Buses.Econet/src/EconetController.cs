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
    /// The host station on the Econet bus — the seat a machine's MC6854 ADLC occupies.
    /// Bridges the chip and the bus: <see cref="Transmit"/> pushes a frame the ADLC
    /// assembled onto the bus, and a frame the bus delivers is forwarded to the host via
    /// <see cref="OnFrameForHost"/> (which the machine wires to the ADLC's frame-inject).
    /// </summary>
    /// <remarks>
    /// The Econet analogue of <c>IecController</c>: a thin, no-protocol line into the bus
    /// (the four-way handshake lives in the host's ROM, not here).
    /// </remarks>
    public sealed class EconetController : EconetDevice, IEconetHostAdapter
    {
        /// <summary>Construct the host station with its Econet station number (1-254).</summary>
        /// <param name="stationNumber">The host's station address.</param>
        public EconetController(int stationNumber) : base(stationNumber)
        {
        }

        /// <inheritdoc/>
        public event EconetFrameHandler? OnFrameForHost;

        /// <inheritdoc/>
        public void Transmit(ReadOnlySpan<byte> frame)
        {
            SendFrame(frame);
        }

        /// <summary>Forward a bus-delivered frame up to the host (→ ADLC.InjectFrame).</summary>
        /// <param name="frame">The received frame bytes.</param>
        protected override void OnFrameReceived(ReadOnlySpan<byte> frame)
        {
            OnFrameForHost?.Invoke(frame);
        }
    }
}
