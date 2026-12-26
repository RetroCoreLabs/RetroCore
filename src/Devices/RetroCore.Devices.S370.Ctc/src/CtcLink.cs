//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace RetroCore.Devices.S370.Ctc
{
    /// <summary>What the link tells the adapter side that owns it. Called on the link's own threads.</summary>
    internal interface ICtcLinkHandler
    {
        /// <summary>The other machine is there and said it is the other side.</summary>
        void LinkUp();

        /// <summary>One message from the other machine.</summary>
        /// <param name="type">The message type.</param>
        /// <param name="payload">The bytes after the type; only valid during the call.</param>
        void LinkMessage(byte type, ReadOnlySpan<byte> payload);

        /// <summary>The connection is gone (only after <see cref="LinkUp"/>).</summary>
        void LinkDown();

        /// <summary>Something went wrong that the user should hear about.</summary>
        /// <param name="message">What, in plain words.</param>
        void LinkProblem(string message);
    }

    /// <summary>
    /// The TCP connection between the two machines of one adapter: listen or connect, one
    /// connection at a time, framed messages (README "Wire protocol"). The first message each way
    /// is Hello with the protocol version and the side; a peer that is the same side, or speaks
    /// another version, is refused.
    /// </summary>
    internal sealed class CtcLink : IDisposable
    {
        /// <summary>The Hello message type.</summary>
        public const byte HelloType = 0x01;

        /// <summary>The wire protocol version this code speaks.</summary>
        public const byte ProtocolVersion = 2;

        private readonly CtcSettings _settings;
        private readonly ICtcLinkHandler _handler;
        private readonly object _sendLock = new object();
        private readonly object _stateLock = new object();
        private TcpListener? _listener;
        private Thread? _acceptThread;
        private TcpClient? _client;
        private NetworkStream? _stream;
        private bool _up;
        private volatile bool _disposed;
        private int _boundPort = -1;

        /// <summary>Create the link.</summary>
        /// <param name="settings">The settings (validated by the caller).</param>
        /// <param name="handler">Who hears what happens.</param>
        public CtcLink(CtcSettings settings, ICtcLinkHandler handler)
        {
            _settings = settings;
            _handler = handler;
        }

        /// <summary>Gets the port the link listens on, or -1 when it connects instead.</summary>
        public int ListenPort => _boundPort;

        /// <summary>Gets a value indicating whether the other machine is connected and said Hello.</summary>
        public bool IsUp
        {
            get
            {
                lock (_stateLock)
                {
                    return _up;
                }
            }
        }

        /// <summary>Start listening, or start trying to connect.</summary>
        public void Start()
        {
            if (_settings.ListenPort >= 0)
            {
                _listener = new TcpListener(IPAddress.Parse(_settings.ListenAddress), _settings.ListenPort);
                _listener.Start(1);
                _boundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
                _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "CTC listen " + _boundPort };
            }
            else
            {
                _acceptThread = new Thread(ConnectLoop) { IsBackground = true, Name = "CTC connect " + _settings.ConnectHost + ":" + _settings.ConnectPort };
            }

            _acceptThread.Start();
        }

        /// <summary>Send one message; dropped when the link is not up.</summary>
        /// <param name="type">The message type.</param>
        /// <param name="payload">The bytes after the type.</param>
        /// <returns>False when nothing was sent.</returns>
        public bool Send(byte type, ReadOnlySpan<byte> payload)
        {
            NetworkStream? stream;
            lock (_stateLock)
            {
                stream = _up ? _stream : null;
            }

            return stream != null && Write(stream, type, payload);
        }

        /// <summary>Drop the current connection (the listening or connecting goes on).</summary>
        public void Drop()
        {
            TcpClient? client;
            lock (_stateLock)
            {
                client = _client;
            }

            client?.Close();
        }

        /// <summary>Stop listening and connecting and close the connection.</summary>
        public void Dispose()
        {
            _disposed = true;
            _listener?.Stop();
            Drop();
            if (_acceptThread != null && _acceptThread != Thread.CurrentThread)
            {
                _acceptThread.Join(2000);
            }
        }

        /// <summary>Write one framed message: two bytes of length (type plus payload, big end first), the type, the payload.</summary>
        /// <param name="stream">The stream.</param>
        /// <param name="type">The type.</param>
        /// <param name="payload">The payload.</param>
        /// <returns>False when the write failed (the reader then sees the connection go).</returns>
        private bool Write(NetworkStream stream, byte type, ReadOnlySpan<byte> payload)
        {
            int length = payload.Length + 1;
            Span<byte> frame = stackalloc byte[3 + payload.Length];
            frame[0] = (byte)(length >> 8);
            frame[1] = (byte)length;
            frame[2] = type;
            payload.CopyTo(frame.Slice(3));
            lock (_sendLock)
            {
                try
                {
                    stream.Write(frame);
                    return true;
                }
                catch (IOException)
                {
                    return false;
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
            }
        }

        /// <summary>Take one connection at a time and serve it until it goes.</summary>
        private void AcceptLoop()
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

        /// <summary>Connect, serve the connection until it goes, wait, connect again.</summary>
        private void ConnectLoop()
        {
            while (!_disposed)
            {
                TcpClient client = new TcpClient();
                try
                {
                    client.Connect(_settings.ConnectHost!, _settings.ConnectPort);
                }
                catch (SocketException)
                {
                    client.Dispose();
                    Thread.Sleep(_settings.ConnectRetryMilliseconds);
                    continue;
                }

                Serve(client);
                if (!_disposed)
                {
                    Thread.Sleep(_settings.ConnectRetryMilliseconds);
                }
            }
        }

        /// <summary>Hello both ways, then read messages until the connection goes.</summary>
        /// <param name="client">The connection.</param>
        private void Serve(TcpClient client)
        {
            client.NoDelay = true;
            NetworkStream stream = client.GetStream();
            lock (_stateLock)
            {
                _client = client;
                _stream = stream;
            }

            byte[] buffer = new byte[65536];
            bool up = false;
            try
            {
                Span<byte> hello = stackalloc byte[2];
                hello[0] = ProtocolVersion;
                hello[1] = (byte)_settings.Side;
                if (!Write(stream, HelloType, hello))
                {
                    return;
                }

                while (!_disposed)
                {
                    if (!ReadExactly(stream, buffer, 2))
                    {
                        return;
                    }

                    int length = (buffer[0] << 8) | buffer[1];
                    if (length < 1 || !ReadExactly(stream, buffer, length))
                    {
                        return;
                    }

                    byte type = buffer[0];
                    ReadOnlySpan<byte> payload = buffer.AsSpan(1, length - 1);
                    if (!up)
                    {
                        if (type != HelloType || payload.Length < 2 || payload[0] != ProtocolVersion || payload[1] == (byte)_settings.Side)
                        {
                            _handler.LinkProblem("The other machine on the channel-to-channel link is not the other side of the adapter (or speaks another protocol version); the connection is closed.");
                            return;
                        }

                        // LinkUp first, while sends are still refused: the adapter resets its
                        // per-connection counts before anything can go out on this connection.
                        up = true;
                        _handler.LinkUp();
                        lock (_stateLock)
                        {
                            _up = true;
                        }

                        continue;
                    }

                    _handler.LinkMessage(type, payload);
                }
            }
            catch (IOException)
            {
                // The connection went.
            }
            catch (ObjectDisposedException)
            {
                // Closed by Drop or Dispose.
            }
            finally
            {
                lock (_stateLock)
                {
                    _up = false;
                    _client = null;
                    _stream = null;
                }

                client.Close();
                if (up)
                {
                    _handler.LinkDown();
                }
            }
        }

        /// <summary>Read exactly <paramref name="count"/> bytes into the start of the buffer.</summary>
        /// <param name="stream">The stream.</param>
        /// <param name="buffer">The buffer.</param>
        /// <param name="count">How many.</param>
        /// <returns>False at the end of the stream.</returns>
        private static bool ReadExactly(NetworkStream stream, byte[] buffer, int count)
        {
            int got = 0;
            while (got < count)
            {
                int n = stream.Read(buffer, got, count - got);
                if (n <= 0)
                {
                    return false;
                }

                got += n;
            }

            return true;
        }
    }
}
