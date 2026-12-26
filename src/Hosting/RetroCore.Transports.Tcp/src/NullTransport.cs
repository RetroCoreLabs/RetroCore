//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// Concrete <see cref="IConsoleTransport"/> that silently discards every
    /// byte the machine emits and never delivers any input. Useful in
    /// headless unit-test scenarios where a port must be attached to
    /// SOMETHING but no rendering / network activity is wanted.
    /// </summary>
    /// <remarks>
    /// <para>The transport subscribes to <see cref="IMachineConsole.OnByteOutput"/>
    /// when attached so that diagnostics like <c>PendingOutputCount</c> are
    /// drained as if a real consumer were listening; the bytes are simply
    /// dropped on the floor.</para>
    ///
    /// <para>State transitions on <see cref="Attach"/>:
    /// <c>Idle → Opening → Open</c>. On <see cref="Detach"/>:
    /// <c>Open → Closed</c>.</para>
    /// </remarks>
    public sealed class NullTransport : IConsoleTransport
    {
        private IMachineConsole? _console;
        private ConsoleTransportState _state;

        /// <summary>Creates a new headless null transport in <see cref="ConsoleTransportState.Idle"/>.</summary>
        public NullTransport()
        {
            _state = ConsoleTransportState.Idle;
        }

        /// <inheritdoc />
        public string Name => "null";

        /// <inheritdoc />
        public ConsoleTransportState State => _state;

        /// <inheritdoc />
        public event ConsoleTransportStateChanged? OnStateChanged;

        /// <inheritdoc />
        public void Attach(IMachineConsole console)
        {
            if (console == null) throw new ArgumentNullException(nameof(console));
            if (ReferenceEquals(console, _console))
            {
                return;
            }

            if (_console != null)
            {
                Detach();
            }

            _console = console;
            _console.OnByteOutput += OnByteOutputHandler;
            TransitionTo(ConsoleTransportState.Opening, string.Empty);
            TransitionTo(ConsoleTransportState.Open, string.Empty);
        }

        /// <inheritdoc />
        public void Detach()
        {
            if (_console == null)
            {
                return;
            }
            _console.OnByteOutput -= OnByteOutputHandler;
            _console = null;
            TransitionTo(ConsoleTransportState.Closed, string.Empty);
        }

        private void OnByteOutputHandler(byte b)
        {
            // Discard. The whole point.
        }

        private void TransitionTo(ConsoleTransportState next, string reason)
        {
            if (_state == next)
            {
                return;
            }
            _state = next;
            OnStateChanged?.Invoke(next, reason);
        }
    }
}
