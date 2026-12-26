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
using System.Net.Sockets;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// TCP client transport — dials out to <see cref="RemoteHost"/>:<see cref="RemotePort"/>
    /// and bridges the resulting byte stream to an attached
    /// <see cref="IMachineConsole"/>. Reconnects with exponential backoff
    /// when the remote disconnects or refuses.
    /// </summary>
    /// <remarks>
    /// <para>Backoff progression on failed connect / disconnect: 1s, 2s,
    /// 4s, 8s, 16s, then 30s cap. Reset to 1s on a successful connect.
    /// Backoff is interruptible via <see cref="Detach"/> so shutdown
    /// doesn't have to wait the full sleep.</para>
    /// </remarks>
    public sealed class TcpConnectTransport : IConsoleTransport
    {
        private static readonly int[] BackoffSeconds = new int[] { 1, 2, 4, 8, 16, 30 };

        private readonly object _socketLock = new object();
        private IMachineConsole? _console;
        private ConsoleTransportState _state;
        private TcpClient? _client;
        private NetworkStream? _stream;
        private Thread? _workerThread;
        private TelnetIacFilter? _filter;
        private ManualResetEventSlim? _shutdownSignal;
        private volatile bool _shutdown;

        /// <summary>The remote host to dial — DNS name or IP literal.</summary>
        public string RemoteHost { get; }

        /// <summary>The remote TCP port.</summary>
        public int RemotePort { get; }

        /// <summary>When <c>true</c>, RFC 854 telnet IAC sequences are stripped from the inbound stream.</summary>
        public bool StripTelnetIac { get; }

        /// <summary>
        /// Creates a TCP connect transport targeting
        /// <paramref name="remoteHost"/>:<paramref name="remotePort"/>.
        /// </summary>
        /// <param name="remoteHost">Hostname or IP literal of the remote endpoint.</param>
        /// <param name="remotePort">Remote TCP port. Must be 1..65535.</param>
        /// <param name="stripTelnetIac"><c>true</c> (default) to filter RFC 854 telnet IAC bytes. Set <c>false</c> for raw 8-bit binary streams.</param>
        public TcpConnectTransport(string remoteHost, int remotePort, bool stripTelnetIac = true)
        {
            if (string.IsNullOrWhiteSpace(remoteHost)) throw new ArgumentException("Remote host must be non-empty.", nameof(remoteHost));
            if (remotePort < 1 || remotePort > 65535) throw new ArgumentOutOfRangeException(nameof(remotePort), remotePort, "TCP port must be 1..65535");
            RemoteHost = remoteHost;
            RemotePort = remotePort;
            StripTelnetIac = stripTelnetIac;
            _state = ConsoleTransportState.Idle;
        }

        /// <inheritdoc />
        public string Name => "tcp-connect:" + RemoteHost + ":" + RemotePort;

        /// <inheritdoc />
        public ConsoleTransportState State => _state;

        /// <inheritdoc />
        public event ConsoleTransportStateChanged? OnStateChanged;

        /// <inheritdoc />
        public void Attach(IMachineConsole console)
        {
            if (console == null) throw new ArgumentNullException(nameof(console));
            if (ReferenceEquals(console, _console)) return;
            if (_console != null) Detach();

            _console = console;
            _console.OnByteOutput += OnByteOutputHandler;
            _shutdown = false;
            _shutdownSignal = new ManualResetEventSlim(false);
            _filter = StripTelnetIac ? new TelnetIacFilter() : null;

            TransitionTo(ConsoleTransportState.Opening, string.Empty);

            _workerThread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "TcpConnectTransport.Worker:" + RemoteHost + ":" + RemotePort,
            };
            _workerThread.Start();
        }

        /// <inheritdoc />
        public void Detach()
        {
            if (_console == null && _workerThread == null) return;

            _shutdown = true;
            _shutdownSignal?.Set();
            CloseActiveClient();

            if (_console != null)
            {
                _console.OnByteOutput -= OnByteOutputHandler;
                _console = null;
            }

            _workerThread = null;
            _filter = null;
            _shutdownSignal?.Dispose();
            _shutdownSignal = null;

            TransitionTo(ConsoleTransportState.Closed, string.Empty);
        }

        private void WorkerLoop()
        {
            int backoffIndex = 0;

            while (!_shutdown)
            {
                TcpClient client = new TcpClient();
                try
                {
                    client.Connect(RemoteHost, RemotePort);
                }
                catch (Exception ex)
                {
                    try { client.Close(); } catch { }
                    if (_shutdown) break;
                    TransitionTo(ConsoleTransportState.Failed, ex.Message);
                    if (!Sleep(BackoffSeconds[backoffIndex] * 1000)) break;
                    if (backoffIndex < BackoffSeconds.Length - 1) backoffIndex++;
                    if (!_shutdown) TransitionTo(ConsoleTransportState.Opening, "retrying");
                    continue;
                }

                lock (_socketLock)
                {
                    _client = client;
                    _stream = client.GetStream();
                    _filter?.Reset();
                }

                backoffIndex = 0;
                TransitionTo(ConsoleTransportState.Open, string.Empty);

                ReaderLoop();

                CloseActiveClient();
                if (_shutdown) break;

                TransitionTo(ConsoleTransportState.Closed, "remote disconnected");
                if (!Sleep(BackoffSeconds[backoffIndex] * 1000)) break;
                if (backoffIndex < BackoffSeconds.Length - 1) backoffIndex++;
                if (!_shutdown) TransitionTo(ConsoleTransportState.Opening, "reconnecting");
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

                if (_filter != null)
                {
                    int payload = _filter.Filter(buffer.AsSpan(0, read), filtered);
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
                    // Worker loop will observe and reconnect.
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

        private bool Sleep(int milliseconds)
        {
            ManualResetEventSlim? signal = _shutdownSignal;
            if (signal == null) return false;
            return !signal.Wait(milliseconds);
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
