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
    /// The contract for a high-level Econet bus monitor. The bus feeds it every routed
    /// frame; a monitor decodes the protocol and raises its own events. Passive — it never
    /// transmits.
    /// </summary>
    public interface IEconetBusMonitor
    {
        /// <summary>Observe a frame routed on the bus.</summary>
        /// <param name="sourceStation">The transmitting station's number.</param>
        /// <param name="destStation">The destination station from the frame header (255 = broadcast).</param>
        /// <param name="frame">The frame bytes.</param>
        void OnFrame(int sourceStation, int destStation, ReadOnlySpan<byte> frame);
    }

    /// <summary>
    /// A passive Econet protocol sniffer: decodes the standard frame header
    /// (<c>destStn, destNet, srcStn, srcNet, control, port</c>) and raises a high-level
    /// event per frame for a debugger / UI / unit test.
    /// </summary>
    /// <remarks>
    /// The Econet analogue of <c>IecBusSniffer</c>. Attach via
    /// <see cref="EconetBus.AttachMonitor"/>. It reconstructs the transaction from the
    /// wire, so it works for HLE stations and real-ROM hosts alike.
    /// </remarks>
    public sealed class EconetBusSniffer : IEconetBusMonitor
    {
        /// <summary>Raised for each observed frame with its decoded header fields.</summary>
        /// <param name="sourceStation">The transmitting station's number.</param>
        /// <param name="destStation">The destination station (255 = broadcast).</param>
        /// <param name="control">The control byte (header offset 4), or -1 if the frame is too short.</param>
        /// <param name="port">The port byte (header offset 5), or -1 if the frame is too short.</param>
        /// <param name="length">The total frame length in bytes.</param>
        public delegate void EconetFrameObserved(int sourceStation, int destStation, int control, int port, int length);

        /// <summary>Raised for every frame the bus routes.</summary>
        public event EconetFrameObserved? OnFrameObserved;

        /// <inheritdoc/>
        public void OnFrame(int sourceStation, int destStation, ReadOnlySpan<byte> frame)
        {
            // Standard Econet frame header: dest-stn, dest-net, src-stn, src-net, control, port.
            // The control + port are only meaningful in a scout frame; later frames in the
            // handshake carry just the 4-byte address header, so decode defensively.
            int control = frame.Length > 4 ? frame[4] : -1;
            int port = frame.Length > 5 ? frame[5] : -1;
            OnFrameObserved?.Invoke(sourceStation, destStation, control, port, frame.Length);
        }
    }
}
