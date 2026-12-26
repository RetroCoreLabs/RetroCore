//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — excluded from the net10.0-browser build (no raw host sockets in the browser;
// browsers reach TCP via the WebSocket-gateway transport instead).
#if !BROWSER
using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// TCP server transport — binds a local port, accepts one telnet /
    /// raw-TCP client at a time, and bridges its byte stream to an
    /// attached <see cref="IMachineConsole"/>.
    /// </summary>
    /// <remarks>
    /// <para>Accept loop runs on a dedicated background thread; while a
    /// client is connected, a second thread pumps inbound socket bytes
    /// through <see cref="TelnetIacFilter"/> (when <see cref="StripTelnetIac"/>
    /// is set) into the port's <c>TryWriteByte</c>. Outbound bytes are
    /// delivered by subscribing to the port's <c>OnByteOutput</c> event
    /// and writing each byte to the socket. After the client disconnects
    /// the transport returns to <see cref="ConsoleTransportState.Opening"/>
    /// and accepts the next client.</para>
    /// </remarks>
    public sealed class TcpListenTransport : IConsoleTransport
    {
        private readonly object _socketLock = new object();
        private IMachineConsole? _console;
        private ConsoleTransportState _state;
        private TcpListener? _listener;
        private TcpClient? _client;
        private NetworkStream? _stream;
        private Thread? _acceptThread;
        private Thread? _readerThread;
        private TelnetIacFilter? _filter;
        private volatile bool _shutdown;

        /// <summary>The TCP port the transport listens on.</summary>
        public int LocalPort { get; }

        /// <summary>When <c>true</c>, RFC 854 telnet IAC sequences are stripped from the inbound stream via <see cref="TelnetIacFilter"/>.</summary>
        public bool StripTelnetIac { get; }

        /// <summary>
        /// Creates a TCP listen transport bound to <paramref name="localPort"/>.
        /// </summary>
        /// <param name="localPort">TCP port to bind. Must be 1..65535.</param>
        /// <param name="stripTelnetIac"><c>true</c> (default) to filter RFC 854 telnet IAC bytes. Set <c>false</c> for raw 8-bit binary streams.</param>
        public TcpListenTransport(int localPort, bool stripTelnetIac = true)
        {
            if (localPort < 1 || localPort > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(localPort), localPort, "TCP port must be 1..65535");
            }
            LocalPort = localPort;
            StripTelnetIac = stripTelnetIac;
            _state = ConsoleTransportState.Idle;
        }

        /// <inheritdoc />
        public string Name => "tcp-listen:" + LocalPort;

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
            _filter = StripTelnetIac ? new TelnetIacFilter() : null;

            try
            {
                _listener = new TcpListener(IPAddress.Any, LocalPort);
                _listener.Start();
            }
            catch (Exception ex)
            {
                _console.OnByteOutput -= OnByteOutputHandler;
                _console = null;
                TransitionTo(ConsoleTransportState.Failed, ex.Message);
                return;
            }

            TransitionTo(ConsoleTransportState.Opening, string.Empty);

            _acceptThread = new Thread(AcceptLoop)
            {
                IsBackground = true,
                Name = "TcpListenTransport.Accept:" + LocalPort,
            };
            _acceptThread.Start();
        }

        /// <inheritdoc />
        public void Detach()
        {
            if (_console == null && _listener == null)
            {
                return;
            }

            _shutdown = true;

            try { _listener?.Stop(); } catch { }
            CloseActiveClient();

            if (_console != null)
            {
                _console.OnByteOutput -= OnByteOutputHandler;
                _console = null;
            }

            _acceptThread = null;
            _readerThread = null;
            _listener = null;
            _filter = null;

            TransitionTo(ConsoleTransportState.Closed, string.Empty);
        }

        private void AcceptLoop()
        {
            while (!_shutdown)
            {
                TcpClient incoming;
                try
                {
                    TcpListener? listener = _listener;
                    if (listener == null) break;
                    incoming = listener.AcceptTcpClient();
                }
                catch (SocketException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (InvalidOperationException)
                {
                    break;
                }

                if (_shutdown)
                {
                    try { incoming.Close(); } catch { }
                    break;
                }

                lock (_socketLock)
                {
                    _client = incoming;
                    _stream = incoming.GetStream();
                    _filter?.Reset();
                }

                TransitionTo(ConsoleTransportState.Open, string.Empty);

                _readerThread = new Thread(ReaderLoop)
                {
                    IsBackground = true,
                    Name = "TcpListenTransport.Reader:" + LocalPort,
                };
                _readerThread.Start();
                _readerThread.Join();

                CloseActiveClient();

                if (!_shutdown)
                {
                    TransitionTo(ConsoleTransportState.Opening, "client disconnected");
                }
            }
        }

        private void ReaderLoop()
        {
            byte[] buffer = new byte[4096];
            byte[] filtered = new byte[4096];
            NetworkStream? stream = _stream;
            if (stream == null) return;

            while (!_shutdown)
            {
                int read;
                try
                {
                    read = stream.Read(buffer, 0, buffer.Length);
                }
                catch
                {
                    break;
                }
                if (read <= 0) break;

                IMachineConsole? port = _console;
                if (port == null) break;

                int payload;
                if (_filter != null)
                {
                    payload = _filter.Filter(buffer.AsSpan(0, read), filtered);
                    for (int i = 0; i < payload; i++)
                    {
                        if (!Deliver(port, filtered[i])) return;
                    }
                }
                else
                {
                    for (int i = 0; i < read; i++)
                    {
                        if (!Deliver(port, buffer[i])) return;
                    }
                }
            }
        }

        /// <summary>
        /// Hands one byte from the network to the machine, waiting while the machine's input is full.
        /// </summary>
        /// <param name="port">
        /// The machine's port the byte goes to.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <returns>
        /// True when the byte was taken; false when the transport is shutting down or was moved to
        /// another port while it waited.
        /// </returns>
        /// <remarks>
        /// The result of handing the byte over used to be thrown away, so a machine slower than the
        /// network lost bytes with nothing reporting it. Waiting leaves the bytes in the socket's own
        /// receive buffer, and TCP then slows the sender down. Same rule as the serial port line.
        /// </remarks>
        private bool Deliver(IMachineConsole port, byte value)
        {
            // The client is a terminal: on a 7-bit line (ConsoleLineFormat) each byte it types reaches
            // the machine with the parity bit, as a real terminal of that format sends it.
            value = ConsoleLineFormats.Of(port).FromTerminal(value);
            if (port.TryWriteByte(value))
            {
                return true;
            }
            while (!_shutdown)
            {
                Thread.Sleep(1);
                if (!ReferenceEquals(_console, port))
                {
                    return false;
                }
                if (port.TryWriteByte(value))
                {
                    return true;
                }
            }
            return false;
        }

        private void OnByteOutputHandler(byte b)
        {
            lock (_socketLock)
            {
                NetworkStream? stream = _stream;
                if (stream == null) return;
                try
                {
                    // The client is a terminal: on a 7-bit line (ConsoleLineFormat) the parity bit is dropped.
                    stream.WriteByte(ConsoleLineFormats.Of(_console).ToTerminal(b));
                }
                catch
                {
                    // Reader loop will observe the broken stream and exit.
                }
            }
        }

        private void CloseActiveClient()
        {
            lock (_socketLock)
            {
                try { _stream?.Dispose(); } catch { }
                try { _client?.Close(); } catch { }
                _stream = null;
                _client = null;
            }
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
