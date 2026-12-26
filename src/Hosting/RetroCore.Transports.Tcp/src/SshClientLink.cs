//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the FxSsh SSH endpoint; excluded from the net10.0-browser build.
#if !BROWSER
using System;
using System.Collections.Generic;
using System.Threading;
using FxSsh;
using FxSsh.Services;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// An SSH client of the shared serial server: the shell channel it opened after logging in.
    /// </summary>
    /// <remarks>
    /// FxSsh hands typed data over on its own receive thread (<see cref="Channel.DataReceived"/>);
    /// it is queued here so the client's session can wait for it the same way it waits on a
    /// telnet socket.
    /// </remarks>
    internal sealed class SshClientLink : SharedClientLink
    {
        private readonly Session _session;
        private readonly SessionChannel _channel;
        private readonly string _holder;
        private readonly object _lock = new object();
        private readonly object _writeLock = new object();
        private readonly Queue<byte[]> _incoming = new Queue<byte[]>();

        private byte[]? _current;
        private int _currentAt;

        // No more input will come: the client closed its side, the connection dropped, or Close ran.
        private bool _closed;

        // The connection is down (FxSsh raised Disconnected): nothing may be sent any more.
        private volatile bool _disconnected;

        // Close has run once.
        private int _closeOnce;

        /// <summary>Makes the link for a shell channel.</summary>
        /// <param name="session">The SSH connection the channel belongs to.</param>
        /// <param name="channel">The shell channel.</param>
        /// <param name="user">The user name the client logged in with, for the port list.</param>
        internal SshClientLink(Session session, SessionChannel channel, string user)
        {
            _session = session;
            _channel = channel;
            _holder = "ssh login " + user;
            channel.DataReceived += OnData;
            channel.CloseReceived += OnGone;
            channel.EofReceived += OnGone;
            session.Disconnected += OnDisconnected;
        }

        /// <inheritdoc />
        internal override string Holder => _holder;

        /// <inheritdoc />
        internal override int Read(byte[] buffer)
        {
            lock (_lock)
            {
                while (_current == null)
                {
                    if (_incoming.Count > 0)
                    {
                        _current = _incoming.Dequeue();
                        _currentAt = 0;
                        break;
                    }
                    if (_closed) return -1;
                    Monitor.Wait(_lock);
                }
                int n = Math.Min(buffer.Length, _current.Length - _currentAt);
                Buffer.BlockCopy(_current, _currentAt, buffer, 0, n);
                _currentAt += n;
                if (_currentAt >= _current.Length) _current = null;
                return n;
            }
        }

        /// <inheritdoc />
        internal override void Write(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length == 0) return;
            // FxSsh may keep the memory until the client confirms the channel, so it gets its own copy.
            byte[] copy = bytes.ToArray();
            lock (_writeLock)
            {
                if (_disconnected) return;
                try { _channel.SendData(copy); }
                catch (Exception ex) when (ex is ObjectDisposedException || ex is System.Net.Sockets.SocketException || ex is InvalidOperationException || ex is SshConnectionException || ex is NullReferenceException)
                {
                    // The connection went down while sending; the reader sees the close and the
                    // session ends. NullReferenceException is in the list because FxSsh 1.4.0's
                    // Session.Disconnect sets its socket to null BEFORE it raises Disconnected, so a
                    // send in that gap fails inside FxSsh with that exception.
                }
            }
        }

        /// <inheritdoc />
        internal override void Close()
        {
            MarkGone();
            if (Interlocked.Exchange(ref _closeOnce, 1) != 0) return;
            lock (_writeLock)
            {
                if (!_disconnected)
                {
                    try { _channel.SendClose(0); }
                    catch (Exception ex) when (ex is ObjectDisposedException || ex is System.Net.Sockets.SocketException || ex is InvalidOperationException || ex is SshConnectionException || ex is NullReferenceException)
                    {
                        // Already gone (see Write for why NullReferenceException is here).
                    }
                }
            }
            _session.Disconnect();
        }

        private void OnData(object? sender, ReadOnlyMemory<byte> data)
        {
            if (data.Length == 0) return;
            byte[] copy = data.ToArray();   // FxSsh reuses its receive buffer
            lock (_lock)
            {
                _incoming.Enqueue(copy);
                Monitor.PulseAll(_lock);
            }
        }

        private void OnGone(object? sender, EventArgs e)
        {
            MarkGone();
        }

        private void OnDisconnected(object? sender, EventArgs e)
        {
            _disconnected = true;
            MarkGone();
        }

        // The client closed its side: a waiting read returns -1 once what it typed is read.
        private void MarkGone()
        {
            lock (_lock)
            {
                _closed = true;
                Monitor.PulseAll(_lock);
            }
        }
    }
}
#endif
