//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the shared serial server.
#if !BROWSER
using System;
using System.Collections.Generic;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// Which of a machine's shared serial ports a client of the shared server holds, and who that
    /// client is (<c>telnet from 192.168.1.20</c>). One user per port (Ronny, 2026-11-12).
    /// </summary>
    /// <remarks>
    /// A port is taken here the moment a client picks it, before the machine thread has attached
    /// the client's transport, so a second client can never pick the same port in between. Safe
    /// from any thread.
    /// </remarks>
    public sealed class SharedPortTable
    {
        private readonly object _lock = new object();
        private readonly Dictionary<string, string> _holders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets the number of ports held now.</summary>
        public int Count
        {
            get
            {
                lock (_lock)
                {
                    return _holders.Count;
                }
            }
        }

        /// <summary>Takes a port for a client, unless another client holds it.</summary>
        /// <param name="deviceName">The port's device name.</param>
        /// <param name="holder">Who takes it, such as <c>telnet from 192.168.1.20</c>.</param>
        /// <returns>True when the port was free and is now this client's.</returns>
        public bool TryTake(string deviceName, string holder)
        {
            lock (_lock)
            {
                if (_holders.ContainsKey(deviceName)) return false;
                _holders[deviceName] = holder ?? string.Empty;
                return true;
            }
        }

        /// <summary>Frees a port.</summary>
        /// <param name="deviceName">The port's device name.</param>
        public void Free(string deviceName)
        {
            lock (_lock)
            {
                _holders.Remove(deviceName);
            }
        }

        /// <summary>Gets who holds a port, or null when no client of the server does.</summary>
        /// <param name="deviceName">The port's device name.</param>
        /// <returns>The holder text, or null.</returns>
        public string? HolderOf(string deviceName)
        {
            lock (_lock)
            {
                return _holders.TryGetValue(deviceName, out string? holder) ? holder : null;
            }
        }
    }
}
#endif
