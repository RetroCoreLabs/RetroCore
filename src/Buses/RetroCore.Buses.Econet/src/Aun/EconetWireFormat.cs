//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.Econet.Aun
{
    /// <summary>
    /// How an <see cref="EconetAunGateway"/> frames Econet on the wire, so it can match the
    /// peer it talks to.
    /// </summary>
    public enum EconetWireFormat
    {
        /// <summary>
        /// AUN (Acorn Universal Networking): the Econet data is wrapped in the 8-byte AUN
        /// header (type, port, control, pad, sequence). Interoperates with real AUN hosts and
        /// BeebEm's <c>AUNMODE</c>.
        /// </summary>
        Aun,

        /// <summary>
        /// BeebEm "native" / raw mode: the whole Econet frame
        /// (<c>dest-stn, dest-net, src-stn, src-net, control, port, data…</c>) is sent verbatim
        /// as the UDP datagram, with no AUN header. This is BeebEm's simple BeebEm-to-BeebEm
        /// dialect (<c>AUNMODE</c> off) and is the easiest way to talk to another BeebEm.
        /// </summary>
        BeebEmRaw
    }
}
