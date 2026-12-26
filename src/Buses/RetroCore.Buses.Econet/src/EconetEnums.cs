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
    /// Delivers a complete Econet frame to a station / host. The span is valid only for
    /// the duration of the synchronous call — a handler that needs to keep the bytes
    /// (e.g. to feed an ADLC) must copy them.
    /// </summary>
    /// <param name="frame">The frame: <c>[destStn, destNet, srcStn, srcNet, control, port, data...]</c>.</param>
    public delegate void EconetFrameHandler(ReadOnlySpan<byte> frame);

    /// <summary>
    /// Low-level bus-activity hook: raised for every frame routed on the bus with the source
    /// and destination station numbers and the frame bytes. The Econet analogue of the IEC
    /// <c>OnBusActivity</c> edge hook — a named delegate with direct parameters, no EventArgs.
    /// </summary>
    /// <param name="sourceStation">The transmitting station's number.</param>
    /// <param name="destStation">The destination station number from the frame header (255 = broadcast).</param>
    /// <param name="frame">The routed frame bytes.</param>
    public delegate void EconetBusActivity(int sourceStation, int destStation, ReadOnlySpan<byte> frame);

    /// <summary>
    /// Raised when a station joins a bus or leaves the one it was on, so the machine that owns
    /// the station can list the bus it is now on (for the bus activity window and the bus.*
    /// commands) no matter who built the link.
    /// </summary>
    /// <param name="previous">
    /// The bus the station was on before, or null when it was on none.
    /// </param>
    /// <param name="current">
    /// The bus the station is on now, or null when it left its bus.
    /// </param>
    public delegate void EconetBusChangedHandler(EconetBus? previous, EconetBus? current);

    /// <summary>Well-known Econet station numbers.</summary>
    public static class EconetStation
    {
        /// <summary>Station 0 is never a valid unicast target on Econet.</summary>
        public const int None = 0;

        /// <summary>Lowest valid station number.</summary>
        public const int Min = 1;

        /// <summary>Highest valid unicast station number.</summary>
        public const int Max = 254;

        /// <summary>The conventional file-server station.</summary>
        public const int FileServer = 254;

        /// <summary>Broadcast — every station receives the frame.</summary>
        public const int Broadcast = 255;
    }

    /// <summary>Well-known Econet ports (the service selector byte in a scout frame).</summary>
    public static class EconetPort
    {
        /// <summary>Immediate operations (peek/poke/halt etc.).</summary>
        public const byte Immediate = 0x00;

        /// <summary>File server.</summary>
        public const byte FileServer = 0x99;

        /// <summary>File-server reply port (common default).</summary>
        public const byte FileServerReply = 0x90;

        /// <summary>Bridge.</summary>
        public const byte Bridge = 0x9C;

        /// <summary>Print server.</summary>
        public const byte PrintServer = 0x9E;
    }
}
