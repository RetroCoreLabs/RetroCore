//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — excluded from the net10.0-browser build (no host stdin/stdout in the browser).
#if !BROWSER
using System;
using System.IO;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// Concrete <see cref="IConsoleTransport"/> that wires the host
    /// process's <c>Console.In</c> / <c>Console.Out</c> streams to an
    /// emulated machine console port. Output bytes are written as UTF-8
    /// characters; a dedicated background thread reads <c>Console.In</c>
    /// and feeds each character into <see cref="IMachineConsole.TryWriteByte"/>.
    /// </summary>
    /// <remarks>
    /// <para>Intended for the Cli overlay's <c>console.show</c> mode and
    /// for unit-style smoke tests of console wiring. Not suitable when the
    /// host process owns stdin for its own REPL (the Cli host's normal
    /// mode) — those hosts should use a Sdl2 / Avalonia renderer instead.
    /// </para>
    ///
    /// <para><b>Encoding.</b> Bytes are interpreted as UTF-8 for the
    /// outbound path. The port's declared <see cref="IMachineConsole.Encoding"/>
    /// is informational at present; honouring it is Phase 2 work once a
    /// real machine consumes the transport.</para>
    /// </remarks>
    public sealed class StdInOutTransport : IConsoleTransport
    {
        private readonly TextReader _stdin;
        private readonly TextWriter _stdout;
        private IMachineConsole? _console;
        private ConsoleTransportState _state;
        private Thread? _readerThread;
        private volatile bool _shutdown;

        /// <summary>Creates a transport that uses the process's current <c>Console.In</c> and <c>Console.Out</c>.</summary>
        public StdInOutTransport()
            : this(System.Console.In, System.Console.Out)
        {
        }

        /// <summary>Creates a transport with explicit reader / writer — useful for unit tests that inject <see cref="StringReader"/> / <see cref="StringWriter"/>.</summary>
        /// <param name="stdin">Source of host-side input.</param>
        /// <param name="stdout">Destination for machine-side output.</param>
        public StdInOutTransport(TextReader stdin, TextWriter stdout)
        {
            _stdin = stdin ?? throw new ArgumentNullException(nameof(stdin));
            _stdout = stdout ?? throw new ArgumentNullException(nameof(stdout));
            _state = ConsoleTransportState.Idle;
        }

        /// <inheritdoc />
        public string Name => "stdio";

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
            _shutdown = false;
            TransitionTo(ConsoleTransportState.Opening, string.Empty);

            _readerThread = new Thread(ReaderLoop)
            {
                IsBackground = true,
                Name = "StdInOutTransport.Reader",
            };
            _readerThread.Start();

            TransitionTo(ConsoleTransportState.Open, string.Empty);
        }

        /// <inheritdoc />
        public void Detach()
        {
            if (_console == null)
            {
                return;
            }
            _shutdown = true;
            _console.OnByteOutput -= OnByteOutputHandler;
            _console = null;
            // Reader thread exits naturally on next blocking read returning -1
            // or when _shutdown is checked after Read returns.
            _readerThread = null;
            TransitionTo(ConsoleTransportState.Closed, string.Empty);
        }

        private void OnByteOutputHandler(byte b)
        {
            // The host's terminal shows the byte as a terminal of the line's format would: on a 7-bit
            // line (ConsoleLineFormat) the parity bit is dropped.
            _stdout.Write((char)ConsoleLineFormats.Of(_console).ToTerminal(b));
            _stdout.Flush();
        }

        private void ReaderLoop()
        {
            while (!_shutdown)
            {
                int ch;
                try
                {
                    ch = _stdin.Read();
                }
                catch (IOException)
                {
                    break;
                }
                if (ch < 0)
                {
                    break;
                }
                IMachineConsole? port = _console;
                if (port == null)
                {
                    break;
                }
                port.TryWriteByte(ConsoleLineFormats.Of(port).FromTerminal((byte)ch));
            }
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
#endif
