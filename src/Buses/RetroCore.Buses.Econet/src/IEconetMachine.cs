//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.Econet
{
    /// <summary>
    /// A machine that has an Econet interface, exposing the station seat its MC6854 ADLC plugs into.
    /// </summary>
    /// <remarks>
    /// A host checks for this capability to join the machine to an Econet network — either an
    /// in-process <see cref="EconetBus"/> or a UDP network via <c>EconetUdpLink</c> — without
    /// knowing anything machine-specific. Set the seat's <c>StationNumber</c> before joining.
    /// </remarks>
    public interface IEconetMachine
    {
        /// <summary>
        /// Gets the machine's Econet station seat (the controller its ADLC frame-in/frame-out is wired to).
        /// </summary>
        /// <value>
        /// The Econet station controller.
        /// </value>
        EconetController EconetStation { get; }
    }
}
