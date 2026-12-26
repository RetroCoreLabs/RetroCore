//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the shared serial server.
#if !BROWSER
using System;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// Watches what a shared-server client types while it is on a port for the menu sequence: the
    /// menu key (default Ctrl+^) and then M. Everything else goes to the guest unchanged.
    /// </summary>
    /// <remarks>
    /// The menu key is held back until the next key shows what was meant: M (either case) asks
    /// for the menu; the menu key again sends ONE menu key to the guest (so a program that uses
    /// it, such as vi, still gets it); any other key sends the held menu key and that key.
    /// Single-threaded: one filter per client, fed from that client's reader thread.
    /// </remarks>
    public sealed class MenuKeyFilter
    {
        private readonly byte _menuKey;
        private bool _held;

        /// <summary>Makes a filter for a menu key.</summary>
        /// <param name="menuKey">The menu key, a control character.</param>
        public MenuKeyFilter(byte menuKey)
        {
            _menuKey = menuKey;
        }

        /// <summary>Forgets a held menu key (the client left the port).</summary>
        public void Reset()
        {
            _held = false;
        }

        /// <summary>Takes one typed byte.</summary>
        /// <param name="b">The byte.</param>
        /// <param name="toGuest">Where the bytes for the guest go: room for two.</param>
        /// <param name="count">How many bytes were put in <paramref name="toGuest"/> (0 to 2).</param>
        /// <returns>True when the menu sequence is complete: the client wants the menu.</returns>
        public bool Feed(byte b, Span<byte> toGuest, out int count)
        {
            count = 0;
            if (_held)
            {
                _held = false;
                if (b == SharedSerialServerOptions.MenuSecondKey || b == (byte)char.ToUpperInvariant((char)SharedSerialServerOptions.MenuSecondKey))
                {
                    return true;
                }
                toGuest[count++] = _menuKey;
                if (b != _menuKey) toGuest[count++] = b;
                return false;
            }
            if (b == _menuKey)
            {
                _held = true;
                return false;
            }
            toGuest[count++] = b;
            return false;
        }
    }
}
#endif
