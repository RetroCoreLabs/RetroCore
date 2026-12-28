//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Threading;

namespace RetroCore.Debugger.Dap.Server.Monitoring
{
    /// <summary>
    /// What the server counts for one client connection: who it is, when it came and went, and
    /// how much went each way.
    /// </summary>
    /// <remarks>
    /// The bytes are those of the message bodies (the JSON text), as the old server counted
    /// them; the "Content-Length" header lines in front of each body are not counted.
    /// The counters may be read while the connection is in use.
    /// </remarks>
    public sealed class DapClientConnectionInfo
    {
        private long _bytesReceived;
        private long _bytesSent;
        private int _requestsReceived;
        private int _responsesSent;
        private int _eventsSent;
        private long _disconnectedTicks;

        /// <summary>Makes the record of a connection that has just come.</summary>
        /// <param name="clientAddress">The client's address as text.</param>
        /// <param name="clientPort">The client's port.</param>
        public DapClientConnectionInfo(string clientAddress, int clientPort)
        {
            ClientAddress = clientAddress ?? string.Empty;
            ClientPort = clientPort;
            ConnectedAtUtc = DateTime.UtcNow;
        }

        /// <summary>The client's address as text.</summary>
        public string ClientAddress { get; }

        /// <summary>The client's port.</summary>
        public int ClientPort { get; }

        /// <summary>When the client came (UTC, the host's clock).</summary>
        public DateTime ConnectedAtUtc { get; }

        /// <summary>When the client went, or null while it is still there.</summary>
        public DateTime? DisconnectedAtUtc
        {
            get
            {
                long ticks = Interlocked.Read(ref _disconnectedTicks);
                return ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc);
            }
        }

        /// <summary>True while the client is still there.</summary>
        public bool IsConnected => Interlocked.Read(ref _disconnectedTicks) == 0;

        /// <summary>Bytes of message bodies that came from the client.</summary>
        public long BytesReceived => Interlocked.Read(ref _bytesReceived);

        /// <summary>Bytes of message bodies sent to the client.</summary>
        public long BytesSent => Interlocked.Read(ref _bytesSent);

        /// <summary>Requests that came from the client.</summary>
        public int RequestsReceived => Volatile.Read(ref _requestsReceived);

        /// <summary>Answers sent to the client.</summary>
        public int ResponsesSent => Volatile.Read(ref _responsesSent);

        /// <summary>Events sent to the client.</summary>
        public int EventsSent => Volatile.Read(ref _eventsSent);

        /// <summary>How long the client has been there, or was there.</summary>
        /// <returns>The time from coming to going, or to now.</returns>
        public TimeSpan GetConnectionDuration()
        {
            return (DisconnectedAtUtc ?? DateTime.UtcNow) - ConnectedAtUtc;
        }

        /// <summary>Counts one message body that came from the client.</summary>
        /// <param name="bytes">Its length.</param>
        /// <param name="isRequest">True when the message is a request.</param>
        public void NoteReceived(int bytes, bool isRequest)
        {
            Interlocked.Add(ref _bytesReceived, bytes);
            if (isRequest) Interlocked.Increment(ref _requestsReceived);
        }

        /// <summary>Counts one answer sent to the client.</summary>
        /// <param name="bytes">The length of its body.</param>
        public void NoteResponseSent(int bytes)
        {
            Interlocked.Add(ref _bytesSent, bytes);
            Interlocked.Increment(ref _responsesSent);
        }

        /// <summary>Counts one event sent to the client.</summary>
        /// <param name="bytes">The length of its body.</param>
        public void NoteEventSent(int bytes)
        {
            Interlocked.Add(ref _bytesSent, bytes);
            Interlocked.Increment(ref _eventsSent);
        }

        /// <summary>Counts one other message sent to the client (a request from the server to the client).</summary>
        /// <param name="bytes">The length of its body.</param>
        public void NoteOtherSent(int bytes)
        {
            Interlocked.Add(ref _bytesSent, bytes);
        }

        /// <summary>Notes that the client went. Only the first call counts.</summary>
        /// <returns>True for the first call.</returns>
        public bool NoteDisconnected()
        {
            return Interlocked.CompareExchange(ref _disconnectedTicks, DateTime.UtcNow.Ticks, 0) == 0;
        }
    }

    /// <summary>Which way a message went, seen from the server.</summary>
    public enum DapMessageDirection
    {
        /// <summary>From a client to the server.</summary>
        Received,

        /// <summary>From the server to a client.</summary>
        Sent,
    }

    /// <summary>One message that went over a TCP connection, with its size.</summary>
    public sealed class DapCommunicationEvent
    {
        /// <summary>Makes the record of one message.</summary>
        /// <param name="direction">Which way it went.</param>
        /// <param name="kind">Request, answer or event.</param>
        /// <param name="command">The request's or event's name.</param>
        /// <param name="bytes">The size of the message body.</param>
        /// <param name="success">For an answer: whether the request went well. True otherwise.</param>
        public DapCommunicationEvent(DapMessageDirection direction, DapServerHistoryKind kind, string command, int bytes, bool success)
        {
            TimestampUtc = DateTime.UtcNow;
            Direction = direction;
            Kind = kind;
            Command = command ?? string.Empty;
            Bytes = bytes;
            Success = success;
        }

        /// <summary>When (UTC, the host's clock).</summary>
        public DateTime TimestampUtc { get; }

        /// <summary>Which way it went.</summary>
        public DapMessageDirection Direction { get; }

        /// <summary>Request, answer or event.</summary>
        public DapServerHistoryKind Kind { get; }

        /// <summary>The request's or event's name.</summary>
        public string Command { get; }

        /// <summary>The size of the message body in bytes.</summary>
        public int Bytes { get; }

        /// <summary>For an answer: whether the request went well. True otherwise.</summary>
        public bool Success { get; }
    }

    /// <summary>
    /// The server's counts: when its TCP port was opened, every client connection it has
    /// had with what went each way, and the last 20 messages with their size.
    /// </summary>
    /// <remarks>
    /// Only connections over TCP are counted, as in the old server. Safe to use from several
    /// threads.
    /// </remarks>
    public sealed class DapServerStatistics
    {
        private readonly object _lock = new object();
        private readonly List<DapClientConnectionInfo> _connections = new List<DapClientConnectionInfo>();
        private DateTime? _serverStartedAtUtc;
        private int _serverPort;

        /// <summary>How many of the last messages are kept.</summary>
        public const int MaxRecentEvents = 20;

        private readonly DapCommunicationEvent[] _recent = new DapCommunicationEvent[MaxRecentEvents];
        private int _recentHead;
        private int _recentCount;

        /// <summary>Notes one message that went over a TCP connection.</summary>
        /// <param name="message">The record of it.</param>
        public void RecordMessage(DapCommunicationEvent message)
        {
            if (message == null) return;
            lock (_lock)
            {
                _recent[_recentHead] = message;
                _recentHead = (_recentHead + 1) % _recent.Length;
                if (_recentCount < _recent.Length) _recentCount++;
            }
        }

        /// <summary>A copy of the last messages, oldest first.</summary>
        /// <returns>At most <see cref="MaxRecentEvents"/> records.</returns>
        public DapCommunicationEvent[] GetRecentMessages()
        {
            lock (_lock)
            {
                DapCommunicationEvent[] result = new DapCommunicationEvent[_recentCount];
                int start = (_recentHead - _recentCount + _recent.Length) % _recent.Length;
                for (int i = 0; i < _recentCount; i++)
                {
                    result[i] = _recent[(start + i) % _recent.Length];
                }
                return result;
            }
        }

        /// <summary>When the TCP port was opened (UTC), or null while it has not been.</summary>
        public DateTime? ServerStartedAtUtc { get { lock (_lock) { return _serverStartedAtUtc; } } }

        /// <summary>The TCP port, or 0 while none is open.</summary>
        public int ServerPort { get { lock (_lock) { return _serverPort; } } }

        /// <summary>How many client connections there have been.</summary>
        public int TotalConnections { get { lock (_lock) { return _connections.Count; } } }

        /// <summary>How many clients are there right now.</summary>
        public int ActiveConnections
        {
            get
            {
                lock (_lock)
                {
                    int active = 0;
                    for (int i = 0; i < _connections.Count; i++)
                    {
                        if (_connections[i].IsConnected) active++;
                    }
                    return active;
                }
            }
        }

        /// <summary>Bytes of message bodies received over all connections.</summary>
        public long TotalBytesReceived
        {
            get
            {
                lock (_lock)
                {
                    long sum = 0;
                    for (int i = 0; i < _connections.Count; i++) sum += _connections[i].BytesReceived;
                    return sum;
                }
            }
        }

        /// <summary>Bytes of message bodies sent over all connections.</summary>
        public long TotalBytesSent
        {
            get
            {
                lock (_lock)
                {
                    long sum = 0;
                    for (int i = 0; i < _connections.Count; i++) sum += _connections[i].BytesSent;
                    return sum;
                }
            }
        }

        /// <summary>The newest connection that is still there, or null.</summary>
        public DapClientConnectionInfo? CurrentConnection
        {
            get
            {
                lock (_lock)
                {
                    for (int i = _connections.Count - 1; i >= 0; i--)
                    {
                        if (_connections[i].IsConnected) return _connections[i];
                    }
                    return null;
                }
            }
        }

        /// <summary>Notes that the TCP port was opened.</summary>
        /// <param name="port">The port.</param>
        public void Initialize(int port)
        {
            lock (_lock)
            {
                _serverStartedAtUtc = DateTime.UtcNow;
                _serverPort = port;
            }
        }

        /// <summary>Takes in the record of a client that has just come.</summary>
        /// <param name="connection">The record.</param>
        public void RecordConnection(DapClientConnectionInfo connection)
        {
            if (connection == null) return;
            lock (_lock) { _connections.Add(connection); }
        }

        /// <summary>A copy of the list of connections, oldest first.</summary>
        /// <returns>The records.</returns>
        public DapClientConnectionInfo[] GetConnections()
        {
            lock (_lock) { return _connections.ToArray(); }
        }
    }
}
