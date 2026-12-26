//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Transports.Tcp.Tests
{
    /// <summary>
    /// Minimal <see cref="ICharacterDeviceRegistry"/> for the port-selector tests (telnet + ssh):
    /// real attach/detach so <see cref="IsBusy"/> and binding tracking behave like the manager.
    /// </summary>
    internal sealed class FakeCharacterDeviceRegistry : ICharacterDeviceRegistry
    {
        private readonly List<IMachineConsole> _devices = new List<IMachineConsole>();
        private readonly List<KeyValuePair<string, IConsoleTransport>> _attached = new List<KeyValuePair<string, IConsoleTransport>>();
        private readonly object _lock = new object();

        public void Add(IMachineConsole d) => _devices.Add(d);

        public IReadOnlyList<IMachineConsole> Devices => _devices;

        public bool IsBusy(string deviceName)
        {
            lock (_lock)
            {
                for (int i = 0; i < _attached.Count; i++)
                    if (string.Equals(_attached[i].Key, deviceName, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public bool Attach(string deviceName, IConsoleTransport transport, string spec)
        {
            IMachineConsole? d = null;
            for (int i = 0; i < _devices.Count; i++)
                if (string.Equals(_devices[i].Name, deviceName, StringComparison.OrdinalIgnoreCase)) { d = _devices[i]; break; }
            if (d == null) return false;
            transport.Attach(d);
            lock (_lock) { _attached.Add(new KeyValuePair<string, IConsoleTransport>(deviceName, transport)); }
            return true;
        }

        // Every device of the fake is offered by the shared server (as every free device was before
        // the per-port "shared" choice, 2026-11-18).
        public bool IsShared(string deviceName) => true;

        // The fake has no machine thread: requests are carried out at once.
        public void PostAttach(string deviceName, IConsoleTransport transport, string spec) => Attach(deviceName, transport, spec);

        public void PostDetach(IConsoleTransport transport)
        {
            lock (_lock)
            {
                for (int i = _attached.Count - 1; i >= 0; i--)
                {
                    if (!ReferenceEquals(_attached[i].Value, transport)) continue;
                    try { transport.Detach(); } catch { }
                    _attached.RemoveAt(i);
                }
            }
        }

        public int Detach(string? deviceName)
        {
            int n = 0;
            lock (_lock)
            {
                for (int i = _attached.Count - 1; i >= 0; i--)
                {
                    if (deviceName != null && !string.Equals(_attached[i].Key, deviceName, StringComparison.OrdinalIgnoreCase)) continue;
                    try { _attached[i].Value.Detach(); } catch { }
                    _attached.RemoveAt(i);
                    n++;
                }
            }
            return n;
        }
    }
}
