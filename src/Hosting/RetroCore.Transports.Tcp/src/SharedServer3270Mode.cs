//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the shared serial server.
#if !BROWSER
namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// Whether the telnet side of the shared serial server takes 3270 terminals
    /// (<c>console.mux.3270 auto|on|off</c>).
    /// </summary>
    public enum SharedServer3270Mode
    {
        /// <summary>On when the machine offers at least one 3270 display station or 3287 printer; otherwise off. The default.</summary>
        Auto,

        /// <summary>Always ask each client for its terminal type, even with no 3270 offered (a 3270 client is then refused).</summary>
        On,

        /// <summary>Never ask: every client gets the serial port menu straight away, as before 3270 mode existed.</summary>
        Off,
    }

    /// <summary>
    /// How a 3270 client that names no device address and no group is given a display station
    /// (<c>console.mux.3270.assign first-free|named</c>).
    /// </summary>
    public enum SharedServer3270Assign
    {
        /// <summary>The first free display station of the client's model, not in a group. The default.</summary>
        FirstFree,

        /// <summary>No station unless the client's terminal type names one with <c>@ADDRESS</c> or <c>@GROUP</c>.</summary>
        NamedOnly,
    }
}
#endif
