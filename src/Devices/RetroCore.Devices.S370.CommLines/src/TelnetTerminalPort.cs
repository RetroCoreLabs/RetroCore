//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetroIO.Protocols.Telnet;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// The person at a start-stop terminal, over telnet: one TCP port, one connection at a time; the
    /// connection is the terminal switched on and its call up. Telnet's byte layer and option
    /// negotiation are RetroIO's shared <see cref="TelnetReader"/>, <see cref="TelnetEncoder"/> and
    /// <see cref="TelnetOptionNegotiator"/>.
    /// </summary>
    /// <remarks>
    /// <para>The port offers to echo and to suppress go-ahead and accepts the client's suppress
    /// go-ahead: the terminal prints what is typed itself, so the client must not. Other options are
    /// refused, as RFC 1143 lets a server do.</para>
    /// <para>Network virtual terminal end of line (RFC 854): CR LF and CR NUL come in as one CR, the
    /// terminal's return key. BREAK and IP come in as <see cref="TerminalInput.Break"/>.</para>
    /// <para>The socket is read on a host thread; <see cref="TryTake"/> and <see cref="Print"/> come on
    /// the machine thread. A client that does not read cannot hold the machine thread for more than
    /// a second (the send time-out).</para>
    /// </remarks>
    public sealed class TelnetTerminalPort : ITerminalHost, IDisposable
    {
        private readonly ConcurrentQueue<int> _input = new ConcurrentQueue<int>();
        private readonly ArrayBufferWriter<byte> _out = new ArrayBufferWriter<byte>(256);
        private readonly object _writeLock = new object();
        private readonly string _listenAddress;
        private readonly int _requestedPort;
        private TcpListener? _listener;
        private Thread? _thread;
        private volatile TcpClient? _client;
        private volatile NetworkStream? _stream;
        private volatile bool _connected;
        private volatile bool _disposed;

        /// <summary>Make the port; <see cref="Start"/> listens.</summary>
        /// <param name="listenAddress">The address to listen on.</param>
        /// <param name="port">The port; 0 takes a free one.</param>
        public TelnetTerminalPort(string listenAddress, int port)
        {
            ArgumentNullException.ThrowIfNull(listenAddress);
            _listenAddress = listenAddress;
            _requestedPort = port;
        }

        /// <inheritdoc/>
        public bool Connected => _connected;

        /// <summary>Gets the port it listens on, or -1 before <see cref="Start"/>.</summary>
        public int Port { get; private set; } = -1;

        /// <summary>Start listening.</summary>
        public void Start()
        {
            TcpListener listener = new TcpListener(IPAddress.Parse(_listenAddress), _requestedPort);
            listener.Start(1);
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _listener = listener;
            _thread = new Thread(Accept) { IsBackground = true, Name = "Terminal telnet " + Port };
            _thread.Start();
        }

        /// <inheritdoc/>
        public bool TryTake(out int input) => _input.TryDequeue(out input);

        /// <inheritdoc/>
        public void Print(ReadOnlySpan<byte> text)
        {
            NetworkStream? stream = _stream;
            if (stream == null || !_connected) return;
            lock (_writeLock)
            {
                _out.Clear();
                TelnetEncoder.WriteData(_out, text);
                WriteOut(stream);
            }
        }

        /// <inheritdoc/>
        public void HangUp()
        {
            _connected = false;
            _client?.Close();
        }

        /// <summary>Stop listening and close the connection.</summary>
        public void Dispose()
        {
            _disposed = true;
            _listener?.Stop();
            _client?.Close();
            if (_thread != null && _thread != Thread.CurrentThread) _thread.Join(2000);
        }

        private void WriteOut(NetworkStream stream)
        {
            try
            {
                stream.Write(_out.WrittenSpan);
            }
            catch (IOException)
            {
                // The reader sees the connection go.
            }
            catch (ObjectDisposedException)
            {
                // The same.
            }
        }

        private void Accept()
        {
            while (!_disposed)
            {
                TcpClient client;
                try
                {
                    client = _listener!.AcceptTcpClient();
                }
                catch (SocketException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                Serve(client);
            }
        }

        private void Serve(TcpClient client)
        {
            Session session = new Session(this);
            try
            {
                client.NoDelay = true;
                client.SendTimeout = 1000;
                NetworkStream stream = client.GetStream();
                _client = client;
                _stream = stream;
                session.Begin();
                _connected = true;
                byte[] buffer = new byte[512];
                while (!_disposed)
                {
                    int n = stream.Read(buffer, 0, buffer.Length);
                    if (n == 0) break;
                    session.Feed(buffer.AsSpan(0, n));
                }
            }
            catch (IOException)
            {
                // The connection went (or HangUp or Dispose closed it).
            }
            catch (ObjectDisposedException)
            {
                // The same.
            }
            catch (InvalidOperationException)
            {
                // Closed between the accept and the first read.
            }
            finally
            {
                _connected = false;
                _stream = null;
                _client = null;
                client.Close();
            }
        }

        /// <summary>One telnet connection: the reader, the negotiation, and the end-of-line folding.</summary>
        private sealed class Session : ITelnetReaderHandler, ITelnetOptionPolicy
        {
            private readonly TelnetTerminalPort _port;
            private readonly TelnetReader _reader;
            private readonly TelnetOptionNegotiator _negotiator;
            private bool _afterCr;

            public Session(TelnetTerminalPort port)
            {
                _port = port;
                _reader = new TelnetReader(this);
                _negotiator = new TelnetOptionNegotiator(this, SendNegotiation);
            }

            public void Begin()
            {
                _negotiator.RequestLocalEnable(TelnetOption.Echo);
                _negotiator.RequestLocalEnable(TelnetOption.SuppressGoAhead);
                _negotiator.RequestRemoteEnable(TelnetOption.SuppressGoAhead);
            }

            public void Feed(ReadOnlySpan<byte> bytes) => _reader.Feed(bytes);

            public void OnData(ReadOnlySpan<byte> data)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    byte b = data[i];
                    bool afterCr = _afterCr;
                    _afterCr = b == '\r';

                    // RFC 854: CR LF is end of line and CR NUL a lone CR; both are the return key.
                    if (afterCr && (b == '\n' || b == 0)) continue;
                    _port._input.Enqueue(b);
                }
            }

            public void OnEndOfRecord()
            {
            }

            public void OnNegotiation(byte verb, byte option) => _negotiator.Receive(verb, option);

            public void OnSubnegotiation(byte option, ReadOnlySpan<byte> parameters)
            {
            }

            public void OnCommand(byte command)
            {
                if (command == TelnetCommand.Break || command == TelnetCommand.InterruptProcess) _port._input.Enqueue(TerminalInput.Break);
            }

            public bool AcceptLocal(byte option) => option == TelnetOption.Echo || option == TelnetOption.SuppressGoAhead;

            public bool AcceptRemote(byte option) => option == TelnetOption.SuppressGoAhead;

            private void SendNegotiation(byte verb, byte option)
            {
                NetworkStream? stream = _port._stream;
                if (stream == null) return;
                lock (_port._writeLock)
                {
                    _port._out.Clear();
                    TelnetEncoder.WriteNegotiation(_port._out, verb, option);
                    _port.WriteOut(stream);
                }
            }
        }
    }
}
