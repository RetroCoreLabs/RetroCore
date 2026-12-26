//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — excluded from the net10.0-browser build (no raw host sockets in the browser).
#if !BROWSER
using System;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Transports.Tcp
{
    /// <summary>Raised when a binding was detached by the machine side, not because its client left.</summary>
    /// <param name="binding">The binding that was detached.</param>
    public delegate void SharedPortBindingClosed(SharedPortBinding binding);

    /// <summary>
    /// One client of the shared serial server on one port: the transport attached to the port
    /// while the client is on it. It carries the port's output to the client; the client's session
    /// carries the typed bytes the other way.
    /// </summary>
    /// <remarks>
    /// <para>Its <see cref="Name"/> says who is on the port (<c>shared server: telnet from
    /// 192.168.1.20</c>, <c>shared server: ssh login lab</c>), which is what the app's serial ports
    /// window shows for the port.</para>
    /// <para>It is attached and detached on the machine thread (the session asks with
    /// <see cref="ICharacterDeviceRegistry.PostAttach"/> / <see cref="ICharacterDeviceRegistry.PostDetach"/>).
    /// When the client leaves, the session calls <see cref="Leave"/> first, so nothing the port
    /// sends after that reaches the menu. When something on the machine side detaches it while
    /// the client is still on, <see cref="OnClosed"/> fires so the session can tell the client.</para>
    /// <para>Up to 2026-11-18 this was <c>TelnetMuxBinding</c> and wrote to a telnet socket; it now
    /// writes through the client's link, so the SSH side uses the same class.</para>
    /// </remarks>
    public sealed class SharedPortBinding : IConsoleTransport
    {
        private readonly SharedClientLink _link;
        private readonly string _deviceName;
        private readonly byte[] _one = new byte[1];

        private IMachineConsole? _console;
        private ConsoleTransportState _state;
        private volatile bool _leaving;

        /// <summary>Makes a binding for a client that has picked a port.</summary>
        /// <param name="link">The client's connection.</param>
        /// <param name="deviceName">The port's device name.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="link"/> is null.</exception>
        internal SharedPortBinding(SharedClientLink link, string deviceName)
        {
            _link = link ?? throw new ArgumentNullException(nameof(link));
            _deviceName = deviceName ?? string.Empty;
            _state = ConsoleTransportState.Idle;
        }

        /// <summary>Fired once when the machine side detached the binding while its client was still on the port.</summary>
        public event SharedPortBindingClosed? OnClosed;

        /// <inheritdoc />
        public event ConsoleTransportStateChanged? OnStateChanged;

        /// <summary>Gets the port's device name.</summary>
        public string DeviceName => _deviceName;

        /// <summary>Gets who is on the port, such as <c>telnet from 192.168.1.20</c>.</summary>
        public string Holder => _link.Holder;

        /// <inheritdoc />
        public string Name => "shared server: " + _link.Holder;

        /// <inheritdoc />
        public ConsoleTransportState State => _state;

        /// <inheritdoc />
        public void Attach(IMachineConsole console)
        {
            if (console == null) throw new ArgumentNullException(nameof(console));
            if (_console != null) return;
            _console = console;
            console.OnByteOutput += OnByteOutputHandler;   // port -> client
            TransitionTo(ConsoleTransportState.Open, string.Empty);
        }

        /// <inheritdoc />
        public void Detach()
        {
            IMachineConsole? console = _console;
            if (console == null) return;
            console.OnByteOutput -= OnByteOutputHandler;
            _console = null;
            TransitionTo(ConsoleTransportState.Closed, string.Empty);
            if (!_leaving)
            {
                // Not asked by the client's session: the port was taken away on the machine side.
                OnClosed?.Invoke(this);
            }
        }

        /// <summary>
        /// The client is leaving the port (menu key, or it disconnected): from now on nothing the
        /// port sends reaches the client, and the coming detach is not reported as a take-away.
        /// </summary>
        public void Leave()
        {
            _leaving = true;
        }

        // port -> client: the port's byte out to the client. Runs on the machine thread, which is
        // the only thread that raises OnByteOutput, so the one-byte buffer is not shared.
        private void OnByteOutputHandler(byte b)
        {
            if (_leaving) return;
            // The client is a terminal: on a 7-bit line (ConsoleLineFormat) the parity bit is dropped.
            _one[0] = ConsoleLineFormats.Of(_console).ToTerminal(b);
            _link.Write(_one);
        }

        private void TransitionTo(ConsoleTransportState next, string reason)
        {
            if (_state == next) return;
            _state = next;
            OnStateChanged?.Invoke(next, reason);
        }
    }
}
#endif
