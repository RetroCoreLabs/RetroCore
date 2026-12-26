//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// Which terminal type forms a <see cref="Tn3270ServerSession"/> takes. The defaults are what
    /// the session took before these options existed, so the per-device server is unchanged.
    /// </summary>
    public sealed class Tn3270SessionOptions
    {
        /// <summary>
        /// Gets or sets a value indicating whether a type ending in <c>-E</c> (<c>IBM-3278-2-E</c>,
        /// RFC 1576 section 4) is taken. Default true.
        /// </summary>
        public bool AcceptExtended { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether a type may carry the shared serial server's
        /// selector, <c>@ADDRESS</c> or <c>@GROUP</c> (<c>IBM-3278-2@0C0</c>), which is then left out
        /// when the model is read. Default false: the per-device server refuses such a type, as before.
        /// </summary>
        public bool AllowSelector { get; set; }

        /// <summary>
        /// Gets or sets the model a type with no model number (<c>IBM-3278</c>, <c>IBM-3279</c>)
        /// stands for; 0 (the default) refuses such a type, as before.
        /// </summary>
        public int UnnamedModel { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the display takes the model the client names
        /// (2 to 5) instead of only the one it was made with: the session then runs at the
        /// client's model (<see cref="Tn3270ServerSession.Model"/>). This is how a local 3270 on
        /// the reference mainframe emulator works: it gives a client any free display and sets
        /// the display's model from the client's terminal type, so a 3278-4 client gets a 43-row
        /// screen on a display that was not set up as a model 4. Default false: the display takes
        /// only its own model, as before. Not for a printer session.
        /// </summary>
        public bool TakeClientModel { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the session is for a 3287 printer: then the only
        /// type taken is <c>IBM-3287-1</c>, read as model 1, and no display type is taken. Default
        /// false. The name is the printer device type of RFC 2355 section 7.1 (TN3270E); RFC 1576
        /// (plain TN3270) names no printer type, so a plain TN3270 printer client sending it as its
        /// telnet terminal type is the form this package takes, not an RFC rule.
        /// </summary>
        public bool Printer { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the session offers TN3270E (RFC 2355): after the
        /// terminal type is read it sends <c>IAC DO TN3270E</c>; a client that agrees goes through
        /// the DEVICE-TYPE and FUNCTIONS negotiation and every record then carries the 5-byte
        /// header; a client that refuses goes on in plain TN3270 (RFC 2355 section 2). Default
        /// false, so a session made without it negotiates exactly as before.
        /// </summary>
        /// <remarks>
        /// The order (terminal type first, then TN3270E) is this package's: RFC 2355 section 13.2
        /// lets either side start TN3270E at any time, and starting with the terminal type keeps
        /// the shared serial server's first question (<see cref="Tn3270ServerSession.Resume"/>)
        /// the same for both kinds of client.
        /// </remarks>
        public bool OfferTn3270E { get; set; }

        /// <summary>
        /// Gets or sets the device name the session returns in <c>DEVICE-TYPE IS ... CONNECT</c>
        /// (RFC 2355 section 7.1.4): the station's device address, such as <c>0C0</c>. A
        /// <c>CONNECT</c> naming it is taken. Required when <see cref="OfferTn3270E"/> is on.
        /// </summary>
        public string DeviceName { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the resource name of the pool the station belongs to: its shared-server
        /// group, or empty for none. A <c>CONNECT</c> naming it is taken and answered with
        /// <see cref="DeviceName"/> (RFC 2355 section 7.1.2: a resource name may name a pool).
        /// </summary>
        public string ResourceName { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets, for a printer session, the device name of the display station this
        /// printer is the partner of, or empty for none. A <c>DEVICE-TYPE REQUEST IBM-3287-1
        /// ASSOCIATE</c> naming it is taken (RFC 2355 section 7.1.3); with none set, every
        /// ASSOCIATE is refused with UNSUPPORTED-REQ (section 7.1.5).
        /// </summary>
        public string PartnerDisplay { get; set; } = string.Empty;
    }
}
